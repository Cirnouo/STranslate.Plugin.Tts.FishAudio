import { appendFileSync, readdirSync, statSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { setTimeout as delay } from 'node:timers/promises';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const partitions = ['core', 'native-settings', 'native-input', 'native-popups', 'native-cards'];
const checks = {
  validation: ['Supply chain security', 'Commit messages', 'build-test-package',
    ...partitions.map(name => `Regression (${name})`)],
  codeql: ['CodeQL (csharp)', 'CodeQL (actions)'],
};

function requireValue(condition, reason) {
  if (!condition) throw new Error(reason);
}

function positive(n) {
  return Number.isSafeInteger(n) && n > 0;
}

function git(...args) {
  return execFileSync('git', args, { encoding: 'utf8' }).trim();
}

export function devBase(sha, run = git) {
  const base = run('rev-parse', 'refs/remotes/origin/main');
  requireValue(/^[a-f0-9]{40}$/.test(base) && base !== sha, 'Expected new commits beyond main');
  run('merge-base', '--is-ancestor', base, sha);
  return base;
}

// Select only the dev push of this exact commit. Never look for an older green attempt.
export async function source(get, repoId, sha, kind) {
  const workflow = kind === 'coverage' ? 'validation' : 'codeql';
  requireValue(['coverage', 'csharp', 'actions'].includes(kind), 'Unknown promotion artifact');
  const data = await get(`actions/workflows/${workflow}.yml/runs?event=push&branch=dev&head_sha=${sha}&per_page=100`);
  if (data.total_count === 0 && data.workflow_runs.length === 0) {
    // A squash merge (for example a release preparation PR) has a new commit SHA.
    const dev = await get('git/ref/heads/dev');
    requireValue(dev.object.type === 'commit' && /^[a-f0-9]{40}$/.test(dev.object.sha) && dev.object.sha !== sha, 'Missing dev run for current candidate');
    return { mode: 'full' };
  }

  const [run] = data.workflow_runs;
  requireValue(data.total_count === 1 && data.workflow_runs.length === 1 &&
    run.path === `.github/workflows/${workflow}.yml` && run.head_repository?.id === repoId &&
    run.repository.id === repoId && run.head_branch === 'dev' && run.head_sha === sha &&
    run.event === 'push' && run.status === 'completed' && run.conclusion === 'success' &&
    positive(run.id) && positive(run.run_attempt), 'Missing, ambiguous or unsuccessful dev validation');

  const api = `actions/runs/${run.id}`;
  const jobs = await get(`${api}/jobs?filter=latest&per_page=100`);
  requireValue(jobs.total_count === jobs.jobs.length, 'Incomplete dev jobs list');
  for (const name of checks[workflow]) {
    const matched = jobs.jobs.filter(job => job.name === name);
    const [job] = matched;
    requireValue(matched.length === 1 && job.head_sha === sha && job.run_id === run.id &&
      job.status === 'completed' && job.conclusion === 'success', `Unverified dev job: ${name}`);
  }

  const suffix = `${sha}-${run.id}-${run.run_attempt}`;
  const name = kind === 'coverage' ? `coverage-${suffix}` : `sarif-${suffix}-${kind}`;
  const list = await get(`${api}/artifacts?name=${name}&per_page=100`);
  const [file] = list.artifacts;
  requireValue(list.total_count === 1 && list.artifacts.length === 1 &&
    file.name === name && file.expired === false && positive(file.id) &&
    /^sha256:[a-f0-9]{64}$/.test(file.digest) && file.workflow_run.id === run.id &&
    file.workflow_run.head_sha === sha && file.workflow_run.head_branch === 'dev' &&
    file.workflow_run.repository_id === repoId && file.workflow_run.head_repository_id === repoId,
    'Missing, expired or mismatched artifact. Revalidate the entire source workflow');
  return { mode: 'reuse', run: run.id, artifact: file.id };
}

export function verifyCoverage(directory) {
  const names = readdirSync(directory);
  requireValue(names.length === partitions.length && partitions.every(part => {
    const name = part + '.cobertura.xml';
    if (!names.includes(name)) return false;
    const entry = statSync(resolve(directory, name));
    return entry.isFile() && entry.size > 0;
  }), 'Expected exactly five coverage partitions');
}

export async function verifyScan(get, ref, sha, language, id, pause = delay) {
  requireValue(['actions', 'csharp'].includes(language) && /^[a-f0-9-]{36}$/i.test(id), 'Invalid analysis identity');
  const query = `ref=${encodeURIComponent(ref)}`;
  for (let attempt = 0; ; attempt++) {
    const reports = await get(`code-scanning/analyses?${query}&sarif_id=${id}`);
    if (reports.length === 0 && attempt < 5) {
      await pause(3000);
      continue;
    }
    const [report] = reports;
    requireValue(reports.length === 1 && report.ref === ref && report.commit_sha === sha &&
      report.sarif_id === id && report.tool.name === 'CodeQL' && !report.error &&
      report.category === `/language:${language}` && report.analysis_key === '.github/workflows/codeql.yml:analyze',
      'Analysis missing or associated with a different ref, workflow or language');
    break;
  }
  for (const level of ['critical', 'high']) {
    const alerts = await get(`code-scanning/alerts?${query}&tool_name=CodeQL&state=open&severity=${level}&per_page=1`);
    requireValue(Array.isArray(alerts) && !alerts.length, `Unresolved ${level} CodeQL alerts`);
  }
}

async function main(command, env) {
  const { GITHUB_REPOSITORY: repo, GITHUB_REF: ref, GITHUB_SHA: sha, GITHUB_TOKEN: token } = env;
  const repoId = Number(env.GITHUB_REPOSITORY_ID);
  requireValue(/^[\w.-]+\/[\w.-]+$/.test(repo) && positive(repoId) && /^[a-f0-9]{40}$/.test(sha) &&
    env.GITHUB_EVENT_NAME === 'push' && ['refs/heads/main', 'refs/heads/dev'].includes(ref), 'Invalid promotion context');
  async function get(path) {
    requireValue(token, 'Missing GitHub token');
    const response = await fetch(`https://api.github.com/repos/${repo}/${path}`, {
      headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28' },
      redirect: 'error', signal: AbortSignal.timeout(30000),
    });
    requireValue(response.ok, `GitHub evidence request failed (HTTP ${response.status})`);
    return response.json();
  }
  if (command === 'scan') return verifyScan(get, ref, sha, env.LANGUAGE_ID, env.SARIF_ID);
  if (command === 'coverage') return verifyCoverage(env.COVERAGE_DIR);
  requireValue(command === 'route', 'Unexpected promotion command');
  const result = ref === 'refs/heads/dev' ? { base: devBase(sha) } : await source(get, repoId, sha, env.ARTIFACT_KIND);
  for (const [key, value] of Object.entries(result)) appendFileSync(env.GITHUB_OUTPUT, `${key}=${value}\n`);
}

if (resolve(process.argv[1]) === fileURLToPath(import.meta.url)) await main(process.argv[2], process.env);
