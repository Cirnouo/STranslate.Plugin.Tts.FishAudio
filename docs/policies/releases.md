# Versions, changelog and publication

This is the canonical release policy. It adapts the [reference repository's policy](https://github.com/Cirnouo/debugging-cdp-targets/blob/859808b66a7cf691f34a12344b209feee384c705/docs/policies/releases.md) to the STranslate package and host contract. Enabling automation does not authorize a tag or publication. Create an annotated release tag or GitHub Release only when the user has explicitly authorized that publication; ordinary commit, push and PR authorization is separate.

## Version ownership and host compatibility

[plugin.json](../../STranslate.Plugin.Tts.FishAudio/plugin.json) owns the distributable version. The SDK dependency version and settings schema are independent. Do not add a second version owner, automatically bump a version, or rewrite the manifest during packaging.

Use canonical stable `major.minor.patch` versions under [SemVer 2.0.0](https://semver.org/spec/v2.0.0.html), with no leading zero except a component equal to zero. Every component must also fit `System.Version`'s nonnegative Int32 range. The source manifest, packaged manifest and annotated `v<version>` tag must agree exactly. A newly published stable version must exceed the latest published stable version so installed plugins can upgrade; an already-published matching rerun remains a checked skip. A public release is immutable; prepare a new version rather than replacing its tag or asset.

Current STranslate 2.0.10 upgrades require `System.Version.TryParse` and an incoming version greater than the installed version. Its marketplace constructs the release download tag directly from the manifest version. Therefore this repository's installable publication accepts only three-component stable versions: no prerelease suffix, build metadata, fourth component, whitespace or implicit normalization. The reference repository's prerelease support cannot be transferred safely by stripping a suffix or mapping it to a fourth component. A future prerelease channel needs its own researched host/version design. See [DD-063](../adr/current/DD-063.md).

## Changelog editing workflow

Maintain [Unreleased](../../CHANGELOG.md#unreleased) during development. Include user-visible additions, changes, deprecations, removals, fixes and security improvements in the same change that delivers them. Revise the existing entry as the feature evolves. Internal refactoring, test changes and documentation edits with no user impact usually need no entry.

Before editing `CHANGELOG.md` or reviewing a candidate for delivery:

1. Verify the latest **published stable/full release** using authoritative GitHub Releases records or the releases API. Inspect enough history to establish the baseline, excluding drafts and prereleases. Local tags, commits and dated changelog entries alone do not prove publication. Resolve uncertain status before choosing categories.
2. Compare the final delivered behavior against that baseline. `Unreleased` records cumulative **net changes**, not individual commits, the previous experiment or the previous prerelease. Consolidate repeated work on one capability into its final behavior. If an unreleased capability is withdrawn, remove its entry rather than adding `Removed`.
3. Use the applicable canonical English headings, in this order: `Added`, `Changed`, `Deprecated`, `Removed`, `Fixed`, `Security`. Omit empty categories. Write the entries in Chinese. Do not use translated category names or an `Engineering` category. Keep `Unreleased` first, followed by dated releases newest first, with valid ISO calendar dates, following [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/).

Review the whole candidate against `Unreleased` before presenting it for acceptance and again immediately before pushing to `dev`. For a pull request, check before opening it and on each update. Add missing entries, correct outdated ones and remove withdrawn changes. Reassess the net changes if the published baseline advances.

Record the baseline, evidence, category choices and remaining limits in the batch verification summary or the PR's `Verification` section. If no entry is needed, briefly explain why. Passing tests alone cannot confirm completeness.

`Fixed` describes a defect present in the published baseline. Correcting a feature introduced during the same unreleased cycle belongs in that feature's final `Added` or `Changed` entry. Do not list abandoned approaches, temporary dependency repairs, test-race fixes, repeated visual tuning, commit narratives or internal directory cleanup merely because they appear in development history. Commits, ADRs and evidence retain that history. A lasting developer capability can be a meaningful project change; describe the delivered capability rather than its repair sequence.

Preserve already-published sections and their original categories, dates, wording and ordering. During authorized stable release preparation, archive the final cumulative net changes in exactly one nonempty `## [<version>] - YYYY-MM-DD` section and remove delivered entries from `Unreleased`. The publisher reads that section; it never edits the changelog or invents a release date.

## Preparing a stable release PR

Finish any pending dev promotion and report uploads before dispatch. Coordinate with maintainers to keep other dev pushes and main merges on hold until the release is published or the candidate is withdrawn. The release checks require the reviewed commit to remain at the tip of main. The automatic promoter does not enforce a release freeze.

At release preparation, give the [curated entries](#changelog-editing-workflow) a final review and confirm the version and date for archival. Run [Release](../../.github/workflows/dotnet.yml) manually on main and supply the exact stable version and changelog date. The workflow checks the version against the latest published stable release, uses the selected main SHA, and archives only the existing entries. It keeps the changelog history and updates only the manifest version.

The workflow creates a single GitHub-verified commit and opens or recovers a matching PR as `github-actions[bot]` using the built-in token. It requires the repository setting **Allow GitHub Actions to create and approve pull requests**, with read-only workflow defaults and job-specific contents and pull request write permissions. A maintainer with write access approves the native Validation and CodeQL workflows from the PR's **Approve workflows to run** control. Review the diff and require the existing main gates before merging. Treat a different branch head or a closed or mismatched PR as a conflict. Rerun with the same inputs on the same main SHA to recover an already-created matching branch, commit or PR. If main has advanced, review the candidate against the new baseline before resolving any existing branch or PR.

Squash with the original subject and PR number, for example `chore(release): prepare v1.2.3 (#123)`. A successful main Validation starts the [draft and review phase](#reviewed-publication) of the same workflow. Keep the release commit at the tip of main until the review ends. Starting preparation authorizes creation of a private draft after merge. Public release requires a separate approval.

## Release notes

The release title is the exact tag. The body is:

```markdown
## What's Changed

<the matching changelog section's body, retaining its categories and Markdown>

## New Contributors

<generated contributor bullets, only when nonempty>

**Full Changelog**: <latest published stable tag...current tag comparison URL>
```

Omit the entire contributors section when there are no qualifying contributor bullets. Do not append GitHub's generated PR change list. When there is no published stable baseline, link the current tag's commit history. Release-note scaffolding is English; the changelog body remains Chinese.

Extraction ignores headings inside fenced code blocks. Require exactly one matching real H2 version/date heading, a valid calendar date and nonempty bullet changes; stop at the next real H2 heading. Do not silently select the first duplicate or treat a fake fenced heading as a release.

## Reviewed publication

### Configure once

Use an environment named `release` with at least one designated **user** as a [required reviewer](https://docs.github.com/en/actions/reference/workflows-and-actions/deployments-and-environments#required-reviewers). Restrict deployments to main and disable administrator bypass. For a sole maintainer who dispatches their own release, permit self-review. Environment configuration requires separate authorization. Use only the built-in token. No repository signing secret or tag-object variable is required by this workflow. Existing releases retain their original workflow and tag history.

### Review the draft

1. Wait for the Release continuation on main. It verifies the merged preparation PR, the main Validation attempt, both CodeQL jobs and the matching Coverage upload. A normal push, tag push, PR validation or manual dispatch cannot publish. The release tool uses the validated main package without rebuilding it.
2. Follow the draft URL in the job summary. Compare the exact notes and PR, main SHA, asset ID and SHA-256 with the intended release. Verify the actual package, version identity, dependencies, licenses, clean installation and upgrade from the latest stable release before approval.
3. Use **Review deployments** on that Release run. Approve the `release` environment only with explicit publication authorization. This authorizes creation of the annotated tag and stable publication of the reviewed draft. Reject or cancel to leave the draft private without a new tag. Keep the draft intact. Publishing through the Releases page bypasses the automated safeguards.
4. After publication check the tag target, latest stable release, immutable classification, notes, and downloaded asset against the validation artifact. Report live installation and publication evidence separately from offline tests.

### Recovery

- If no protected environment exists, the draft and package remain available and the draft job stops. Configure the required user reviewer before retrying. A team alone cannot satisfy the review identity check.
- If the draft already exists, choose **Re-run all jobs** on the Release continuation. This reads the original Validation artifact, rechecks the unchanged draft and requests a fresh approval. Retrying only the publish job has a stale receipt. An edited, replaced or deleted draft cannot be published by an outstanding approval.
- If the first attempt stopped **before** creating a draft, inspect the cause, tag and release history. A rerun cannot silently recreate a missing draft. After confirming the intended release is still current, rerun main Validation with a new complete attempt to produce a fresh artifact and Release run. The package retention request is 35 days. Check actual retention and approval deadlines.
- If a write fails after tag creation, preserve the existing annotation. A fresh review can resume only the matching tag and draft. A verified, already published version is a read-only skip. Never move a tag, overwrite an asset, delete remote state as failure cleanup or bypass a missing check.
- To abandon an unpublished candidate permanently, first cancel review and confirm no tag or publication exists. Use a reviewed recovery PR to restore the published manifest version and fold only the unpublished changes back into `Unreleased`. Reconcile later edits against the stable baseline. Preserve published history. Resolve conflicting drafts or tags explicitly before preparing another version.

The [implementation specification](../specs/build-and-release.md) and [release tool](../../tools/FishAudioRelease/README.md) describe identity checks and offline verification. Repository immutability settings remain under maintainer control.
