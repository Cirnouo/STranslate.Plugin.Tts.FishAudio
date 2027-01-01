import { appendFileSync, readdirSync, statSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { setTimeout as delay } from 'node:timers/promises';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const partitions = ['core', 'native-settings', 'native-input', 'native-popups', 'native-cards'];
const checks = {
  validation: ['Verify delivery context', 'Supply chain security', 'Commit messages', 'build-test-package',
    ...partitions.map(name => `Regression (${name})`)],
  codeql: ['CodeQL (csharp)', 'CodeQL (actions)'],
};

export function requireValue(condition, reason) {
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

// Both completion events can wake the promoter. Never fall back to an older green attempt.
export async function devRun(get, repoId, sha, workflow) {
  requireValue(['validation', 'codeql'].includes(workflow) && /^[a-f0-9]{40}$/.test(sha), 'Invalid dev query');
  const path = `actions/workflows/${workflow}.yml/runs?event=push&branch=dev&head_sha=${sha}&per_page=100`;
  const data = await get(path);
  if (data.total_count === 0 && data.workflow_runs.length === 0) return null;
  const [run] = data.workflow_runs;
  requireValue(data.total_count === 1 && data.workflow_runs.length === 1 &&
    run.path === `.github/workflows/${workflow}.yml` && run.head_repository?.id === repoId &&
    run.repository.id === repoId && run.head_branch === 'dev' && run.head_sha === sha &&
    run.event === 'push' && positive(run.id) && positive(run.run_attempt), 'Ambiguous or invalid dev run');
  return run;
}

async function verifiedJobs(get, run, workflow) {
  requireValue(run.status === 'completed' && run.conclusion === 'success', 'Unsuccessful dev validation');
  const jobs = await get(`actions/runs/${run.id}/attempts/${run.run_attempt}/jobs?per_page=100`);
  requireValue(jobs.total_count === jobs.jobs.length, 'Incomplete dev jobs list');
  for (const name of checks[workflow]) {
    const matched = jobs.jobs.filter(job => job.name === name);
    const [job] = matched;
    requireValue(matched.length === 1 && job.head_sha === run.head_sha && job.run_id === run.id &&
      job.run_attempt === run.run_attempt && job.status === 'completed' && job.conclusion === 'success',
      `Unverified dev job: ${name}`);
    if (workflow === 'codeql') {
      for (const step of ['Analyze maintained code', 'Require this scan and check open security alerts']) {
        requireValue(job.steps?.some(s => s.name === step && s.conclusion === 'success'), `Missing ${name} step: ${step}`);
      }
    }
  }
}

// A dev aggregate records the main commit used to select the validation range.
// The main push path keeps its original name for the downstream Coverage workflow.
async function artifact(get, run, kind) {
  const suffix = `${run.head_sha}-${run.id}-${run.run_attempt}`;
  const coverage = kind === 'coverage';
  const prefix = coverage ? `coverage-${suffix}-` : `sarif-${suffix}-${kind}`;
  const filter = coverage ? '' : `name=${prefix}&`;
  const list = await get(`actions/runs/${run.id}/artifacts?${filter}per_page=100`);
  requireValue(list.total_count === list.artifacts.length, 'Incomplete artifact listing');
  const matches = list.artifacts.filter(f => coverage ? f.name.startsWith(prefix) : f.name === prefix);
  const [file] = matches;
  requireValue(matches.length === 1 && file.expired === false && positive(file.id) &&
    /^sha256:[a-f0-9]{64}$/.test(file.digest) && file.workflow_run.id === run.id &&
    file.workflow_run.head_sha === run.head_sha && file.workflow_run.head_branch === 'dev' &&
    file.workflow_run.repository_id === run.repository.id && file.workflow_run.head_repository_id === run.repository.id,
    'Missing, expired or mismatched artifact. Revalidate the entire source workflow');
  const result = { run: run.id, attempt: run.run_attempt, artifact: file.id, digest: file.digest };
  if (coverage) {
    result.base = file.name.slice(prefix.length);
    requireValue(/^[a-f0-9]{40}$/.test(result.base) && result.base !== run.head_sha, 'Invalid dev validation base');
  }
  return result;
}

export async function devEvidence(get, run, workflow) {
  await verifiedJobs(get, run, workflow);
  const kinds = workflow === 'validation' ? ['coverage'] : ['csharp', 'actions'];
  const files = {};
  for (const kind of kinds) files[kind] = await artifact(get, run, kind);
  return files;
}

export async function source(get, repoId, sha, kind) {
  requireValue(['coverage', 'csharp', 'actions'].includes(kind), 'Unknown promotion artifact');
  const workflow = kind === 'coverage' ? 'validation' : 'codeql';
  const run = await devRun(get, repoId, sha, workflow);
  if (!run) {
    // A squash merge (for example a release preparation PR) has a new commit SHA.
    const dev = await get('git/ref/heads/dev');
    requireValue(dev.object.type === 'commit' && /^[a-f0-9]{40}$/.test(dev.object.sha) && dev.object.sha !== sha, 'Missing dev run for current candidate');
    return { mode: 'full' };
  }
  await verifiedJobs(get, run, workflow);
  return { mode: 'reuse', ...await artifact(get, run, kind) };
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

export function github(env, request = fetch) {
  const { GITHUB_REPOSITORY: repo, GITHUB_TOKEN: token } = env;
  requireValue(/^[\w.-]+\/[\w.-]+$/.test(repo) && token, 'Invalid repository or token');
  return async (path, method = 'GET', body) => {
    const response = await request(`https://api.github.com/repos/${repo}/${path}`, {
      method, body: body && JSON.stringify(body),
      headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json',
        'Content-Type': 'application/json', 'X-GitHub-Api-Version': '2022-11-28' },
      redirect: 'error', signal: AbortSignal.timeout(30000),
    });
    requireValue(response.ok, `GitHub ${method} ${path.split('?')[0]} failed (HTTP ${response.status})`);
    return response.status === 204 ? null : response.json();
  };
}

export function outputs(env, values) {
  for (const [key, value] of Object.entries(values)) {
    requireValue(!/[\r\n]/.test(String(value)), 'Invalid workflow output');
    appendFileSync(env.GITHUB_OUTPUT, `${key}=${value}\n`);
  }
}

async function main(command, env) {
  const { GITHUB_REF: ref, GITHUB_SHA: sha } = env;
  const repoId = Number(env.GITHUB_REPOSITORY_ID);
  requireValue(positive(repoId) && /^[a-f0-9]{40}$/.test(sha) && ['refs/heads/main', 'refs/heads/dev'].includes(ref) &&
    (env.GITHUB_EVENT_NAME === 'push' || (command === 'scan' && ref === 'refs/heads/main' &&
      env.GITHUB_EVENT_NAME === 'workflow_dispatch')), 'Invalid promotion context');
  if (command === 'coverage') return verifyCoverage(env.COVERAGE_DIR);
  const get = github(env);
  if (command === 'scan') return verifyScan(get, ref, sha, env.LANGUAGE_ID, env.SARIF_ID);
  requireValue(command === 'route', 'Unexpected promotion command');
  const result = ref === 'refs/heads/dev' ? { base: devBase(sha) } : await source(get, repoId, sha, env.ARTIFACT_KIND);
  outputs(env, result);
}

if (resolve(process.argv[1]) === fileURLToPath(import.meta.url)) await main(process.argv[2], process.env);
