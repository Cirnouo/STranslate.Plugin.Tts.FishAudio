# Repository governance

## Branches and delivery

Use a focused lowercase branch such as `fix/preview-cancellation` without a `codex/` prefix. Keep commits independently reviewable and use Conventional Commit subjects. Sign local commits with SSH and check that GitHub recognizes the signing key.

Apply the [changelog review](releases.md#changelog-editing-workflow) to the complete batch before acceptance and again before pushing to `dev`, or when opening or updating a PR.

### Automatic delivery through dev

Maintainers approve the complete batch **before** pushing to the long-lived `dev` branch. That push authorizes automatic delivery to `main` after verification. Keep one batch in flight through report processing. Coordinate PR merges with that batch. Finish delivery before opening a release preparation PR. Pause other dev pushes and main merges until publication or cancellation is complete so the candidate stays at the main tip.

1. Fetch both heads and record the full `main` base and candidate SHAs. Build on current `main`, preserving every pending `dev` commit. After a squash merge include the new main history in the next batch. Check the entire `main..candidate` range, including any superseded push, signatures and local verification. Push the approved candidate once to `dev` by fast-forward. A sync with no new work is not a candidate.
2. Monitor the two same-repository push runs for that SHA. Validation must pass the audit, commit checks, all five regression partitions and package verification. CodeQL must process both languages and pass the security checks. Each completion can wake [Promote](../../.github/workflows/promote.yml) on the default branch. An early wake-up may wait for the second completion. A skipped, failed, incomplete or mismatched check cannot authorize an update.
3. Promote verifies the recorded base, ancestry, both branch tips, latest successful attempts and three immutable artifacts. Only its update job requests `contents: write`. It uses `github-actions[bot]` and the built-in `GITHUB_TOKEN` to fast-forward `main` to that exact SHA, with `force: false`, and reads the ref back. Do not push `main` manually. GitHub's ref update prevents a non-fast-forward but cannot atomically compare both old tips.
4. Confirm that remote `main` equals the approved SHA. A separate job dispatches CodeQL and Coverage against `main` because the bot update does not start ordinary push workflows. Monitor both receivers until both analyses have the original workflow key and language categories under `main` and Codecov has processed all five reports for that SHA. A successful dispatch only confirms acceptance. Keep both branches.

### Recovery

Stop the next delivery on any failure. Record the candidate, base, run IDs, attempts and artifact identities from the gate log. Resolve a changed base or superseded tip by checking the new range and validating the updated candidate. Never reset a protected branch to repair a report.

- **Before fast-forward** check both source runs. If a notification was missed or a transient failure cleared, run **Promote** on `main` with `operation=promote` and the full lowercase 40-character candidate SHA. It repeats the gates. If a partial rerun lacks the current jobs or artifacts, rerun the complete affected source workflow while the base is still current.
- **After fast-forward** retry the failed report job first to reuse the pinned evidence. For a missed dispatch use **Promote** on `main` with the same SHA and `repair-codeql`, `repair-coverage` or `repair-both`. Repair checks only the requested sources and never advances a branch. It resolves the latest fully verified attempt for that SHA again. Compare its identities with the original log. Keep the dev runs intact during recovery.
- **Expired or inconsistent evidence** blocks reuse. Artifacts are retained for seven days. Investigate before continuing. A new batch needs fresh verification. Do not rerun dev Validation against an already promoted tip or substitute artifacts from another SHA.

### Pull requests

Use a PR to install or change delivery infrastructure, including `.github/workflows/`, `.github/actions/`, `tools/ci/` and mise configuration or task definitions. The listener must be present on the default branch first. Privileged jobs use the trusted main checkout. Keep these changes separate from ordinary dev batches.

Outside contributors and release preparation continue to use pull requests against main. Use the [PR template](../../.github/PULL_REQUEST_TEMPLATE.md), link resolved issues and record the final behavior, verification evidence and remaining limits. The repository permits squash merges only, with no automatic merge or automatic branch deletion. Maintainers sign local commits with SSH. External PRs may contain unsigned commits. Verify the GitHub signature on the final squash before starting the next dev batch. Keep the PR number out of the title and retain the generated `(#number)` in the final squash subject. A squash creates a different SHA, so main runs full checks when there is no dev push for that SHA. The [release review](releases.md#reviewed-publication) authorizes the tag and publication after verification of the exact main package.

## Branch rules

Both branches require linear history, block deletion and non-fast-forward updates, and have no bypass actors. Only dev requires verified signatures. Check the signatures of every new commit in the range from the remote dev tip to the candidate, including any intervening main commits. The repository uses branch rulesets. A classic-protection 404 does not imply an unprotected branch.

Only main requires the five strict GitHub Actions checks (integration ID `15368`), including on creation. Their names are `Supply chain security`, `Commit messages`, `build-test-package`, `CodeQL (csharp)` and `CodeQL (actions)`. Keep the native CodeQL scanning rule at high or higher for security alerts. Check both language jobs independently even when GitHub reports that the native scanning rule passed. The dev branch accepts signed candidates before CI runs. The main rules permit a verified fast-forward. The automatic route is an operating policy. These checks do not give the built-in bot exclusive write access or distinguish it from other workflows with the same token permissions. Keep workflow changes under review.

## Updating governance

Enable a proposed check and verify its real emitted context, integration and successful runs before making it required. Preserve the existing safety boundaries for credentials, signing, publication and security scanning. Never create a temporary bypass to merge a failing change.

Before an authorized change read repository metadata, full rulesets, effective branch rules and legacy protection. Save recoverable private snapshots, use portable payloads without generated identity fields and preserve unrelated settings. Read back repository settings, rulesets and effective rules. Report the mapping and any verification limits.
