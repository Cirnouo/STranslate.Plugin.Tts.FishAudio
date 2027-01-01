import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync } from 'node:fs';
import { setTimeout as delay } from 'node:timers/promises';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { devEvidence, devRun, github, outputs, requireValue, source, verifyCoverage } from './promotion.mjs';

const repository = 1222466183;
const commit = /^[a-f0-9]{40}$/;
const reports = ['codeql', 'coverage'];

export function context(env, event) {
  const trigger = event.workflow_run;
  const automatic = env.GITHUB_EVENT_NAME === 'workflow_run';
  requireValue(Number(env.GITHUB_REPOSITORY_ID) === repository && env.GITHUB_REF === 'refs/heads/main' &&
    commit.test(env.GITHUB_SHA) && event.repository.id === repository, 'Expected a trusted main checkout');
  if (automatic) {
    requireValue(trigger.event === 'push' && trigger.head_branch === 'dev' && trigger.conclusion === 'success' &&
      trigger.head_repository?.id === repository, 'Expected a successful local dev push');
  } else {
    requireValue(env.GITHUB_EVENT_NAME === 'workflow_dispatch', 'Invalid delivery event');
  }
  const sha = automatic ? trigger.head_sha : event.inputs.candidate;
  const operation = automatic ? 'promote' : event.inputs.operation;
  requireValue(commit.test(sha) && ['promote', 'repair-codeql', 'repair-coverage', 'repair-both'].includes(operation),
    'Expected an exact candidate SHA and a known operation');
  return { sha, trigger: automatic ? trigger : null, operation, checkout: env.GITHUB_SHA };
}

async function tip(api, branch) {
  const { object } = await api('git/ref/heads/' + branch);
  requireValue(object.type === 'commit' && commit.test(object.sha), 'Missing branch head');
  return object.sha;
}

export async function target(api, sha) {
  requireValue(await tip(api, 'main') === sha, 'main moved away from the expected commit');
}

// Inspect only Git objects. No code, actions or configuration from dev run on a privileged runner.
export function checkRange(base, sha, run = (...args) => execFileSync('git', args)) {
  run('merge-base', '--is-ancestor', base, sha);
  try {
    run('diff', '--quiet', '--no-ext-diff', '--no-textconv', base, sha, '--',
      '.github/workflows', '.github/actions', 'tools/ci',
      'mise*.toml', '.mise*.toml', '.mise', 'mise-tasks', '.config/mise', '.config/mise*.toml');
  } catch (cause) {
    throw new Error('Delivery infrastructure changes require a pull request', { cause });
  }
}

function selected(operation) {
  return reports.filter(name => ['promote', 'repair-both', 'repair-' + name].includes(operation));
}

async function evidence(api, ctx, pause = delay) {
  const { sha, trigger, operation } = ctx;
  const workflows = selected(operation).map(name => name === 'coverage' ? 'validation' : name);
  // A completion webhook can overtake the runs API. Allow bounded propagation
  // before leaving the other live workflow to wake us on its own completion.
  let runs;
  for (let retry = 0; ; retry++) {
    runs = await Promise.all(workflows.map(w => devRun(api, repository, sha, w)));
    if (!trigger) break;
    const origin = runs.find(run => run && run.id === trigger.id && run.path === trigger.path);
    if (origin?.run_attempt > trigger.run_attempt) return null;
    if (origin && origin.run_attempt === trigger.run_attempt && runs.every(r => r?.status === 'completed')) break;
    if (retry === 3) {
      requireValue(origin && origin.run_attempt === trigger.run_attempt && origin.status === 'completed' &&
        runs.every(Boolean), 'Unrecognized or delayed dev run. Resume Promote after checking both runs');
      return null;
    }
    await pause(3000);
  }
  const proof = { sha };
  for (const [index, run] of runs.entries()) {
    requireValue(run, 'Missing dev push');
    Object.assign(proof, await devEvidence(api, run, workflows[index]));
  }
  return proof;
}

export async function gate(api, ctx, inspect = checkRange, pause = delay) {
  const { sha, trigger, checkout, operation } = ctx;
  const promote = operation === 'promote';
  const main = await tip(api, 'main');
  if (trigger && main === sha) return { state: 'already-promoted' };
  if (promote) {
    const dev = await tip(api, 'dev');
    if (trigger && dev !== sha) return { state: 'superseded' };
    requireValue(dev === sha && main !== sha, 'Expected an unpromoted dev tip');
  } else {
    requireValue(main === sha, 'Only the current main commit can be repaired');
  }
  requireValue(checkout === main, 'Stale main checkout');
  const proof = await evidence(api, ctx, pause);
  if (!proof) return { state: 'waiting' };
  if (promote) {
    requireValue(proof.coverage.base === main, 'Validation used a different main base');
    inspect(main, sha);
  }
  return { state: promote ? 'ready' : 'repair', proof: JSON.stringify(proof) };
}

function verifySarif(directory, language) {
  const files = readdirSync(directory);
  requireValue(files.length === 1 && files[0] === language + '.sarif', 'Unexpected SARIF file set');
  const data = JSON.parse(readFileSync(join(directory, files[0]), 'utf8'));
  requireValue(data.version === '2.1.0' && data.runs?.length > 0 &&
    data.runs.every(run => run.tool?.driver?.name === 'CodeQL'), 'Invalid CodeQL SARIF');
}

export function verifyFiles(directory, proof) {
  if (proof.coverage) verifyCoverage(join(directory, 'coverage'));
  for (const language of ['csharp', 'actions']) {
    if (proof[language]) verifySarif(join(directory, language), language);
  }
}

export async function advance(api, ctx, pinned) {
  const { operation, sha, checkout } = ctx;
  requireValue(operation === 'promote', 'Repair cannot update refs');
  const current = await evidence(api, ctx);
  requireValue(current && JSON.stringify(current) === pinned && current.coverage.base === checkout,
    'The validated attempt, artifacts or base changed');
  requireValue(await tip(api, 'dev') === sha, 'dev moved');
  await target(api, checkout);
  const result = await api('git/refs/heads/main', 'PATCH', { sha, force: false });
  requireValue(result.ref === 'refs/heads/main' && result.object.sha === sha, 'Unexpected fast-forward result');
  await target(api, sha);
}

export async function dispatch(api, ctx, pinned) {
  const { sha, operation } = ctx;
  requireValue(JSON.parse(pinned).sha === sha, 'Mismatched delivery proof');
  // Try both independent receivers even when one rejects its dispatch.
  const results = await Promise.allSettled(selected(operation).map(async name => {
    await target(api, sha);
    await api('actions/workflows/' + name + '.yml/dispatches', 'POST',
      { ref: 'main', inputs: { candidate: sha, proof: pinned } });
    console.log('Dispatched ' + name + ' for main at ' + sha);
  }));
  const failed = results.filter(result => result.status === 'rejected');
  if (failed.length) throw new Error(failed.map(result => result.reason.message).join(', '));
}

// A report dispatch must reuse the exact checked artifact. Only a regular push can request full CI.
export async function report(api, env, inputs) {
  const { GITHUB_SHA: sha, GITHUB_REF: ref, GITHUB_EVENT_NAME: event, ARTIFACT_KIND: kind } = env;
  const repoId = Number(env.GITHUB_REPOSITORY_ID);
  requireValue(ref === 'refs/heads/main' && commit.test(sha), 'Expected main');
  if (event === 'push') return source(api, repoId, sha, kind);
  requireValue(event === 'workflow_dispatch' && repoId === repository && inputs.candidate === sha,
    'Unexpected report target');
  const proof = JSON.parse(inputs.proof);
  requireValue(proof.sha === sha && proof[kind], 'Missing artifact identity');
  const { mode, ...file } = await source(api, repoId, sha, kind);
  requireValue(mode === 'reuse' && JSON.stringify(proof[kind]) === JSON.stringify(file),
    'Report evidence changed or missing');
  await target(api, sha);
  return { mode, ...file };
}

async function main(command, env) {
  if (command === 'files') return verifyFiles(env.EVIDENCE_DIR, JSON.parse(env.PROOF));
  const api = github(env);
  const event = JSON.parse(readFileSync(env.GITHUB_EVENT_PATH, 'utf8'));
  if (command === 'report') return outputs(env, await report(api, env, event.inputs));
  if (command === 'target') {
    requireValue(env.GITHUB_REF === 'refs/heads/main', 'Expected main report');
    if (env.COVERAGE_DIR) verifyCoverage(env.COVERAGE_DIR);
    return target(api, env.GITHUB_SHA);
  }
  const ctx = context(env, event);
  if (command === 'advance') return advance(api, ctx, env.PROOF);
  if (command === 'dispatch') return dispatch(api, ctx, env.PROOF);
  requireValue(command === 'gate', 'Unexpected delivery command');
  const result = await gate(api, ctx);
  console.log(ctx.sha + ' ' + result.state);
  if (result.state === 'waiting') console.log('Waiting for another completion. If both runs are already green, resume Promote with this SHA.');
  if (result.proof) console.log('Verified artifact identities: ' + result.proof);
  outputs(env, result);
}

if (resolve(process.argv[1]) === fileURLToPath(import.meta.url)) await main(process.argv[2], process.env);
