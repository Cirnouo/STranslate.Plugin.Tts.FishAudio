import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { devBase, source, verifyCoverage, verifyScan } from './promotion.mjs';

const sha = 'a'.repeat(40);
const partitions = ['core', 'native-settings', 'native-input', 'native-popups', 'native-cards'];
const scanId = '11111111-1111-1111-1111-111111111111';

function fixture(kind) {
  const coverage = kind === 'coverage';
  const workflow = coverage ? 'validation' : 'codeql';
  const jobs = coverage ? ['Supply chain security', 'Commit messages', 'build-test-package',
    ...partitions.map(p => `Regression (${p})`)] : ['CodeQL (actions)', 'CodeQL (csharp)'];
  const run = { id: 21, run_attempt: 2, head_branch: 'dev', head_sha: sha, status: 'completed',
    conclusion: 'success', repository: { id: 4 }, head_repository: { id: 4 },
    event: 'push', path: `.github/workflows/${workflow}.yml` };
  const name = coverage ? `coverage-${sha}-21-2` : `sarif-${sha}-21-2-${kind}`;
  const data = {
    run: { total_count: 1, workflow_runs: [run] },
    jobs: { total_count: jobs.length, jobs: jobs.map(n => ({ name: n, status: 'completed', conclusion: 'success', head_sha: sha, run_id: 21 })) },
    artifact: { total_count: 1, artifacts: [{ name, id: 33, expired: false, digest: 'sha256:' + '0'.repeat(64),
      workflow_run: { id: 21, head_sha: sha, head_branch: 'dev', repository_id: 4, head_repository_id: 4 } }] },
  };
  data.get = async path => {
    if (path === `actions/workflows/${workflow}.yml/runs?event=push&branch=dev&head_sha=${sha}&per_page=100`) return data.run;
    if (path === 'actions/runs/21/jobs?filter=latest&per_page=100') return data.jobs;
    if (path === `actions/runs/21/artifacts?name=${name}&per_page=100`) return data.artifact;
    throw new Error('Unexpected endpoint');
  };
  return data;
}

test('push range includes the entire batch since main and rejects divergence', () => {
  const base = 'b'.repeat(40);
  const calls = [];
  assert.equal(devBase(sha, (...args) => { calls.push(args); return base; }), base);
  assert.deepEqual(calls, [['rev-parse', 'refs/remotes/origin/main'], ['merge-base', '--is-ancestor', base, sha]]);
  assert.throws(() => devBase(sha, () => sha));
  assert.throws(() => devBase(sha, op => { if (op === 'rev-parse') return base; throw Error('diverged'); }));
});

test('only an exact dev push, latest successful jobs and matching artifact are reusable', async () => {
  for (const kind of ['coverage', 'actions', 'csharp']) {
    assert.deepEqual(await source(fixture(kind).get, 4, sha, kind), { mode: 'reuse', run: 21, artifact: 33 });
    for (const patch of [{ conclusion: 'failure' }, { head_repository: { id: 5 } }, { event: 'pull_request' },
      { head_branch: 'main' }, { path: 'other' }, { head_sha: 'other' }, { run_attempt: 1 }]) {
      const data = fixture(kind);
      Object.assign(data.run.workflow_runs[0], patch);
      await assert.rejects(source(data.get, 4, sha, kind));
    }
    for (const patch of [{ expired: true }, { digest: 'bad' }, { name: 'prior' }, { workflow_run: { id: 22 } }]) {
      const data = fixture(kind);
      Object.assign(data.artifact.artifacts[0], patch);
      await assert.rejects(source(data.get, 4, sha, kind));
    }
    const data = fixture(kind);
    data.jobs.jobs[0].conclusion = 'skipped';
    await assert.rejects(source(data.get, 4, sha, kind));
    data.jobs.jobs.shift();
    data.jobs.total_count--;
    await assert.rejects(source(data.get, 4, sha, kind));
  }
});

test('a new main SHA needs full checks, missing evidence for a dev tip blocks reuse', async () => {
  const missing = tip => async path => path === 'git/ref/heads/dev'
    ? { object: { type: 'commit', sha: tip } } : { total_count: 0, workflow_runs: [] };
  assert.equal((await source(missing('b'.repeat(40)), 4, sha, 'coverage')).mode, 'full');
  await assert.rejects(source(missing(sha), 4, sha, 'coverage'));
  await assert.rejects(source(missing(undefined), 4, sha, 'coverage'));
});

test('upload matches its own ref, workflow and language and blocks open high alerts', async () => {
  const ref = 'refs/heads/main';
  const report = { ref, commit_sha: sha, sarif_id: scanId, tool: { name: 'CodeQL' },
    category: '/language:csharp', analysis_key: '.github/workflows/codeql.yml:analyze' };
  const check = (patch, severity) => verifyScan(async path => {
    if (path.includes('/analyses?')) return [{ ...report, ...patch }];
    return severity && path.includes('severity=' + severity) ? [{}] : [];
  }, ref, sha, 'csharp', scanId);
  await check({});
  for (const patch of [{ ref: 'refs/heads/dev' }, { commit_sha: 'stale' }, { sarif_id: 'other' },
    { category: '/language:actions' }, { analysis_key: '(default)' }, { error: 'bad' }]) {
    await assert.rejects(check(patch));
  }
  for (const severity of ['critical', 'high']) await assert.rejects(check({}, severity));
});

test('the verified coverage directory must contain five nonempty reports only', t => {
  const dir = mkdtempSync(join(tmpdir(), 'coverage-partitions-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  assert.throws(() => verifyCoverage(dir));
  for (const part of partitions) writeFileSync(join(dir, part + '.cobertura.xml'), '<coverage/>');
  verifyCoverage(dir);
  writeFileSync(join(dir, 'extra'), '');
  assert.throws(() => verifyCoverage(dir));
});
