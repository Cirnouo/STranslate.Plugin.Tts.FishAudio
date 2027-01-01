import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { advance, checkRange, context, dispatch, gate, report, verifyFiles } from './delivery.mjs';
import { devBase, github, source, verifyCoverage, verifyScan } from './promotion.mjs';

const base = 'b'.repeat(40);
const sha = 'a'.repeat(40);
const partitions = ['core', 'native-settings', 'native-input', 'native-popups', 'native-cards'];
const scanId = '11111111-1111-1111-1111-111111111111';

const repository = 1222466183;
const digest = 'sha256:' + '0'.repeat(64);
const env = { GITHUB_SHA: base, GITHUB_EVENT_NAME: 'workflow_run', GITHUB_REPOSITORY_ID: String(repository),
  GITHUB_REF: 'refs/heads/main' };

function fixture(kind) {
  const coverage = kind === 'coverage';
  const workflow = coverage ? 'validation' : 'codeql';
  const id = coverage ? 21 : 22;
  const jobs = coverage ? ['Verify delivery context', 'Supply chain security', 'Commit messages', 'build-test-package',
    ...partitions.map(p => `Regression (${p})`)] : ['CodeQL (actions)', 'CodeQL (csharp)'];
  const run = { id, run_attempt: 2, head_branch: 'dev', head_sha: sha, status: 'completed',
    conclusion: 'success', repository: { id: repository }, head_repository: { id: repository },
    event: 'push', path: `.github/workflows/${workflow}.yml` };
  const name = coverage ? `coverage-${sha}-21-2-${base}` : `sarif-${sha}-22-2-${kind}`;
  const data = {
    run: { total_count: 1, workflow_runs: [run] },
    jobs: { total_count: jobs.length, jobs: jobs.map(n => ({ name: n, status: 'completed', conclusion: 'success',
      head_sha: sha, run_id: id, run_attempt: 2, steps: coverage ? [] :
        ['Analyze maintained code', 'Require this scan and check open security alerts']
          .map(name => ({ name, conclusion: 'success' })) })) },
    artifact: { total_count: 1, artifacts: [{ name, id: kind === 'actions' ? 34 : coverage ? 33 : 35,
      expired: false, digest, workflow_run: { id, head_sha: sha, head_branch: 'dev',
        repository_id: repository, head_repository_id: repository } }] },
  };
  data.get = async path => {
    if (path === `actions/workflows/${workflow}.yml/runs?event=push&branch=dev&head_sha=${sha}&per_page=100`) return data.run;
    if (path === `actions/runs/${id}/attempts/2/jobs?per_page=100`) return data.jobs;
    const filter = coverage ? '' : 'name=' + name + '&';
    if (path === `actions/runs/${id}/artifacts?${filter}per_page=100`) return data.artifact;
    throw new Error('Unexpected endpoint ' + path);
  };
  return data;
}

test('push range includes the entire batch since main and rejects divergence', () => {
  const calls = [];
  assert.equal(devBase(sha, (...args) => { calls.push(args); return base; }), base);
  assert.deepEqual(calls, [['rev-parse', 'refs/remotes/origin/main'], ['merge-base', '--is-ancestor', base, sha]]);
  assert.throws(() => devBase(sha, () => sha));
  assert.throws(() => devBase(sha, op => { if (op === 'rev-parse') return base; throw Error('diverged'); }));
});

test('only an exact dev push, latest successful jobs and matching artifact are reusable', async () => {
  for (const kind of ['coverage', 'actions', 'csharp']) {
    const item = fixture(kind).artifact.artifacts[0];
    assert.deepEqual(await source(fixture(kind).get, repository, sha, kind), { mode: 'reuse',
      run: item.workflow_run.id, attempt: 2, artifact: item.id, digest, ...(kind === 'coverage' ? { base } : {}) });
    for (const patch of [{ conclusion: 'failure' }, { head_repository: { id: 5 } }, { event: 'pull_request' },
      { head_branch: 'main' }, { path: 'other' }, { head_sha: 'other' }, { run_attempt: 1 }]) {
      const data = fixture(kind);
      Object.assign(data.run.workflow_runs[0], patch);
      await assert.rejects(source(data.get, repository, sha, kind));
    }
    for (const patch of [{ expired: true }, { digest: 'bad' }, { name: 'prior' }, { workflow_run: { id: 22 } }]) {
      const data = fixture(kind);
      Object.assign(data.artifact.artifacts[0], patch);
      await assert.rejects(source(data.get, repository, sha, kind));
    }
    const data = fixture(kind);
    data.jobs.jobs[0].conclusion = 'skipped';
    await assert.rejects(source(data.get, repository, sha, kind));
    data.jobs.jobs.shift();
    data.jobs.total_count--;
    await assert.rejects(source(data.get, repository, sha, kind));
  }
});

test('a new main SHA needs full checks, missing evidence for a dev tip blocks reuse', async () => {
  const missing = tip => async path => path === 'git/ref/heads/dev'
    ? { object: { type: 'commit', sha: tip } } : { total_count: 0, workflow_runs: [] };
  assert.equal((await source(missing('b'.repeat(40)), repository, sha, 'coverage')).mode, 'full');
  await assert.rejects(source(missing(sha), repository, sha, 'coverage'));
  await assert.rejects(source(missing(undefined), repository, sha, 'coverage'));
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

function batch() {
  const coverage = fixture('coverage');
  const csharp = fixture('csharp');
  const actions = fixture('actions');
  const event = { repository: { id: repository }, workflow_run: structuredClone(coverage.run.workflow_runs[0]) };
  const refs = { dev: sha, main: base };
  const writes = [];
  const api = async (path, method = 'GET', body) => {
    if (method !== 'GET') writes.push({ path, method, body });
    if (path === 'git/refs/heads/main' && method === 'PATCH') {
      refs.main = body.sha;
      return { ref: 'refs/heads/main', object: { sha: body.sha } };
    }
    if (method === 'POST') return null;
    if (path.startsWith('git/ref/heads/')) return { object: { type: 'commit', sha: refs[path.slice('git/ref/heads/'.length)] } };
    if (path.includes('validation.yml') || path.includes('/21/')) return coverage.get(path);
    return path.includes('-actions&') ? actions.get(path) : csharp.get(path);
  };
  const manual = (operation, checkout = refs.main) => context({ ...env, GITHUB_EVENT_NAME: 'workflow_dispatch',
    GITHUB_SHA: checkout }, { repository: event.repository, inputs: { candidate: sha, operation } });
  return { coverage, csharp, actions, api, refs, writes, event, ctx: context(env, event), manual };
}

const noDelay = async () => {};
const inspect = (from, to) => assert.deepEqual([from, to], [base, sha]);
const receiver = kind => ({ ...env, GITHUB_EVENT_NAME: 'workflow_dispatch', GITHUB_SHA: sha, ARTIFACT_KIND: kind });

test('both completion orders pin one batch, fast-forward once and dispatch two exact main reports', async () => {
  for (const first of ['coverage', 'csharp']) {
    const b = batch();
    const second = first === 'coverage' ? 'csharp' : 'coverage';
    const trigger = key => context(env, { ...b.event, workflow_run: b[key].run.workflow_runs[0] });
    const last = b[second].run.workflow_runs[0];
    last.status = 'in_progress';
    assert.equal((await gate(b.api, trigger(first), inspect, noDelay)).state, 'waiting');
    assert.equal(b.writes.length, 0);
    last.status = 'completed';
    const ctx = trigger(second);
    const { state, proof } = await gate(b.api, ctx, inspect, noDelay);
    assert.equal(state, 'ready');
    await advance(b.api, ctx, proof);
    assert.deepEqual(b.writes, [{ path: 'git/refs/heads/main', method: 'PATCH', body: { sha, force: false } }]);
    await dispatch(b.api, ctx, proof);
    assert.deepEqual(b.writes.slice(1), ['codeql', 'coverage'].map(name => ({
      path: 'actions/workflows/' + name + '.yml/dispatches', method: 'POST',
      body: { ref: 'main', inputs: { candidate: sha, proof } },
    })));
    for (const kind of ['coverage', 'csharp', 'actions']) {
      const result = await report(b.api, receiver(kind), { candidate: sha, proof });
      assert.deepEqual(result, { mode: 'reuse', ...JSON.parse(proof)[kind] });
    }
    assert.equal((await gate(b.api, trigger(first), inspect, noDelay)).state, 'already-promoted');
    assert.equal(b.writes.length, 3);
  }
});

test('reject other repositories, events, branches, unexpected sources and inputs', async () => {
  const b = batch();
  for (const patch of [{ GITHUB_REF: 'refs/heads/dev' }, { GITHUB_REPOSITORY_ID: '5' },
    { GITHUB_EVENT_NAME: 'push' }, { GITHUB_SHA: 'main' }]) {
    assert.throws(() => context({ ...env, ...patch }, b.event));
  }
  for (const patch of [{ head_sha: 'dev' }, { head_repository: { id: 1 } }, { event: 'pull_request' },
    { head_branch: 'main' }, { conclusion: 'cancelled' }]) {
    assert.throws(() => context(env, { ...b.event, workflow_run: { ...b.event.workflow_run, ...patch } }));
  }
  b.ctx.trigger.path = '.github/workflows/other.yml';
  await assert.rejects(gate(b.api, b.ctx, inspect, noDelay), /Unrecognized/);
  assert.throws(() => b.manual('force'));
  assert.equal(b.writes.length, 0);
});

test('no write on supersession, stale completion, partial rerun, ambiguous evidence or failed checks', async () => {
  const old = batch();
  old.refs.dev = base;
  assert.equal((await gate(old.api, old.ctx, inspect, noDelay)).state, 'superseded');
  await assert.rejects(gate(old.api, old.manual('promote'), inspect, noDelay));
  old.refs.dev = sha;
  old.ctx.trigger.run_attempt--;
  assert.equal((await gate(old.api, old.ctx, inspect, noDelay)).state, 'waiting');
  for (const change of [
    b => b.refs.main = 'd'.repeat(40),
    b => b.coverage.artifact.artifacts[0].name = 'coverage-' + sha + '-21-2-' + 'c'.repeat(40),
    b => b.coverage.artifact.total_count++,
    b => b.coverage.jobs.jobs[2].run_attempt--,
    b => b.csharp.run.total_count++,
    b => b.csharp.jobs.jobs[1].steps[1].conclusion = 'skipped',
    b => b.csharp.jobs.jobs[0].steps.shift(),
    b => b.actions.artifact.artifacts[0].expired = true,
    b => b.csharp.run.workflow_runs[0].conclusion = 'failure',
  ]) {
    const b = batch();
    change(b);
    await assert.rejects(gate(b.api, b.ctx, inspect, noDelay));
    assert.equal(b.writes.length, 0);
  }
});

test('inspect ancestry and prohibit changes to privileged inputs in a dev batch', () => {
  const calls = [];
  checkRange(base, sha, (...args) => calls.push(args));
  assert.deepEqual(calls[0], ['merge-base', '--is-ancestor', base, sha]);
  for (const path of ['.github/workflows', '.github/actions', 'tools/ci', 'mise*.toml', '.mise*.toml', '.config/mise']) {
    assert.ok(calls[1].includes(path));
  }
  assert.throws(() => checkRange(base, sha, () => { throw Error('diverged'); }), /diverged/);
  assert.throws(() => checkRange(base, sha, op => { if (op === 'diff') throw Error(); }), /pull request/);
});

test('manual resume rechecks attempts, digest, refs and post-write tip without forcing or retrying', async () => {
  for (const change of [
    b => b.refs.main = 'd'.repeat(40),
    b => b.refs.dev = base,
    b => b.coverage.artifact.artifacts[0].digest = 'sha256:' + '9'.repeat(64),
    b => b.actions.artifact.artifacts[0].id++,
    b => b.csharp.run.workflow_runs[0].run_attempt++,
  ]) {
    const b = batch();
    const ctx = b.manual('promote');
    const { proof } = await gate(b.api, ctx, inspect, noDelay);
    change(b);
    await assert.rejects(advance(b.api, ctx, proof));
    assert.equal(b.writes.length, 0);
  }
  const b = batch();
  const { proof } = await gate(b.api, b.ctx, inspect, noDelay);
  await assert.rejects(advance(async (...args) => {
    const result = await b.api(...args);
    if (args[1] === 'PATCH') b.refs.main = base;
    return result;
  }, b.ctx, proof), /main moved/);
  assert.equal(b.writes.length, 1);
  await assert.rejects(dispatch(b.api, b.ctx, proof), /main moved/);
  assert.equal(b.writes.length, 1);
});

test('report failures are isolated and targeted repairs never write a branch or require unrelated evidence', async () => {
  const b = batch();
  await assert.rejects(gate(b.api, b.manual('repair-both'), inspect, noDelay));
  const { proof } = await gate(b.api, b.ctx, inspect, noDelay);
  b.refs.main = sha;
  await assert.rejects(dispatch(async (...args) => {
    if (args[0].includes('codeql.yml/dispatches')) throw Error('denied');
    return b.api(...args);
  }, b.ctx, proof), /denied/);
  assert.equal(b.writes[0].path, 'actions/workflows/coverage.yml/dispatches');
  for (const name of ['codeql', 'coverage']) {
    const r = batch();
    r.refs.main = sha;
    r.refs.dev = 'e'.repeat(40);
    r[name === 'coverage' ? 'csharp' : 'coverage'].artifact.artifacts[0].expired = true;
    const ctx = r.manual('repair-' + name);
    const result = await gate(r.api, ctx, inspect, noDelay);
    assert.equal(result.state, 'repair');
    await assert.rejects(advance(r.api, ctx, result.proof), /Repair/);
    await dispatch(r.api, ctx, result.proof);
    assert.deepEqual(r.writes.map(w => w.path), ['actions/workflows/' + name + '.yml/dispatches']);
  }
});

test('dispatch never falls back to full CI on stale, missing or substituted evidence', async () => {
  const b = batch();
  const { proof } = await gate(b.api, b.ctx, inspect, noDelay);
  const receive = (candidate, value) => report(b.api, receiver('coverage'), { candidate, proof: value });
  await assert.rejects(receive(sha, proof), /main moved/);
  b.refs.main = sha;
  await assert.rejects(receive(base, proof));
  await assert.rejects(receive(sha, proof.replace('"artifact":33', '"artifact":45')));
  b.refs.dev = base;
  b.coverage.run = { total_count: 0, workflow_runs: [] };
  await assert.rejects(receive(sha, proof), /changed or missing/);
  assert.deepEqual(await report(b.api, { ...receiver('coverage'), GITHUB_EVENT_NAME: 'push' }), { mode: 'full' });
});

test('preflight checks exact report file sets and the CodeQL producer', t => {
  const root = mkdtempSync(join(tmpdir(), 'promoted-sarif-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const proof = { csharp: {}, actions: {} };
  for (const lang of Object.keys(proof)) {
    mkdirSync(join(root, lang));
    writeFileSync(join(root, lang, lang + '.sarif'),
      JSON.stringify({ version: '2.1.0', runs: [{ tool: { driver: { name: 'CodeQL' } } }] }));
  }
  verifyFiles(root, proof);
  writeFileSync(join(root, 'csharp', 'csharp.sarif'), '{"version":"2.1.0","runs":[]}');
  assert.throws(() => verifyFiles(root, proof));
  writeFileSync(join(root, 'actions', 'extra'), '');
  assert.throws(() => verifyFiles(root, { actions: {} }));
});

test('GitHub client accepts no-content dispatches and never retries failed writes', async () => {
  const calls = [];
  const api = github({ GITHUB_REPOSITORY: 'org/example', GITHUB_TOKEN: 'fixture' }, async (url, options) => {
    calls.push({ url, options });
    return { ok: calls.length === 1, status: calls.length === 1 ? 204 : 403 };
  });
  assert.equal(await api('dispatch', 'POST', { ref: 'main' }), null);
  await assert.rejects(api('ref', 'PATCH', { sha, force: false }), /HTTP 403/);
  assert.equal(calls.length, 2);
  assert.equal(calls[1].options.redirect, 'error');
  assert.equal(calls[1].options.body, JSON.stringify({ sha, force: false }));
});

test('short API propagation delays do not lose the last successful completion', async () => {
  const b = batch();
  const full = b.csharp.run;
  b.csharp.run = { total_count: 0, workflow_runs: [] };
  let reads = 0;
  const result = await gate(b.api, b.ctx, inspect, async () => {
    reads++;
    b.csharp.run = full;
  });
  assert.equal(result.state, 'ready');
  assert.equal(reads, 1);
  b.csharp.run = { total_count: 0, workflow_runs: [] };
  await assert.rejects(gate(b.api, b.ctx, inspect, noDelay), /Resume Promote/);
  assert.equal(b.writes.length, 0);
});
