# Repository governance

## Branches and delivery

Use a focused lowercase branch such as `fix/preview-cancellation` without a `codex/` prefix. Keep commits independently reviewable and use Conventional Commit subjects. Sign local commits with SSH and check that GitHub recognizes the signing key.

Apply the [changelog review](releases.md#changelog-editing-workflow) to the complete batch before acceptance and again before pushing to `dev`, or when opening or updating a PR.

Maintainers with write access can deliver an approved batch through the long-lived `dev` branch. Keep one batch in flight and coordinate external merges so that neither branch diverges while validation runs.

1. Fetch both remote heads. Start from the current `main` and preserve every pending commit on `dev`. If a squash merge advanced `main`, incorporate it locally with the next batch. Push the complete candidate once to `dev`. An empty sync to the current `main` is not a candidate.
2. Record both the base SHA and candidate SHA. The validation range includes all commits since `main`, including commits from a superseded push. Wait for successful Validation and CodeQL push runs on the same repository, `dev` ref and exact candidate. Inspect the five required checks, both processed scans and all three artifacts. A skipped check, pending analysis or missing artifact prevents promotion.
3. Fetch again. Require unchanged remote heads, a clean approved candidate, and the recorded base as its ancestor. Push the verified SHA to `refs/heads/main` by ordinary fast-forward with the authorized maintainer identity. Do not merge, squash, rebase, force an update or substitute a moving branch name. Branch rules check the commit, while the maintainer verifies its source and approval. A new SHA needs fresh validation.
4. Wait for the main workflows. Check the exact main commit, both CodeQL categories and the Codecov upload. If a report fails, stop further delivery and repair that step. Preserve the original dev runs and artifact identities. Revalidate the entire affected source workflow when a partial rerun cannot supply both current SARIF files. Keep both branches.

Outside contributors and release preparation continue to use pull requests against main. Use the [PR template](../../.github/PULL_REQUEST_TEMPLATE.md), link resolved issues and record the final behavior, verification evidence and remaining limits. The repository permits squash merges only, with no automatic merge or automatic branch deletion. Sign the submitted commits. Keep the PR number out of the title and retain the generated `(#number)` in the final squash subject. A squash creates a different SHA, so main runs full checks when there is no dev push for that SHA. Tag publication has its own authorization and validation.

## Branch rules

Both branches require verified signatures and linear history, block deletion and non-fast-forward updates, and have no bypass actors. The repository uses branch rulesets. A classic-protection 404 does not imply an unprotected branch.

Only main requires the five strict GitHub Actions checks (integration ID `15368`), including on creation. Their names are `Supply chain security`, `Commit messages`, `build-test-package`, `CodeQL (csharp)` and `CodeQL (actions)`. Keep the native CodeQL scanning rule at high or higher for security alerts. Check both language jobs independently even when GitHub reports that the native scanning rule passed. The dev branch accepts signed candidates before CI runs. The main rules do not require a pull request for an already verified fast-forward.

## Updating governance

Enable a proposed check and verify its real emitted context, integration and successful runs before making it required. Preserve the existing safety boundaries for credentials, signing, publication and security scanning. Never create a temporary bypass to merge a failing change.

Before an authorized change read repository metadata, full rulesets, effective branch rules and legacy protection. Save recoverable private snapshots, use portable payloads without generated identity fields and preserve unrelated settings. Read back repository settings, rulesets and effective rules. Report the mapping and any verification limits.
