# Fish Audio release tooling

This BCL-only .NET 10 console tool implements the [release policy](../../docs/policies/releases.md). It prepares release files and pull requests, verifies packages, and publishes reviewed drafts. Its GitHub operations use GitHub APIs and its package checks use repository inputs.

Run the deterministic offline protocol tests:

```text
mise run test:release
```

The self-test uses in-memory GitHub and fake HTTP boundaries. It covers version and changelog validation, bot PR provenance, candidate identity, source attempts, package reproducibility, review rejection and replay, draft tampering, partial tag creation, verified published skips, and credential isolation on redirects. It never reads a token or contacts GitHub.

## Review a release

Use the single [Release workflow](../../.github/workflows/dotnet.yml) on main. See the [operator checklist and recovery procedure](../../docs/policies/releases.md#reviewed-publication). The workflow has two entry events and three tasks.

| Task | Trigger and checks |
| --- | --- |
| `ci:prepare-release-pr` | Manual dispatch on main with version and date. Prepare or recover the exact bot PR. |
| `ci:draft` | Successful main Validation of a release squash. Check the merged PR, original tree, generated blobs, CodeQL and Coverage. Upload the validated package to a private draft and record its review identity. |
| `ci:publish` | Protected deployment after a new approval. Compare the draft, asset and validation identity, create or verify the annotation and publish. A missing or stale receipt fails closed. |

Both continuation jobs run `ci:prepare-release` before the authenticated task. The source Validation job runs `ci:canonicalize-package` offline, normalizing ZIP metadata while preserving all payloads. It writes an artifact named with the merge SHA, run and attempt. Each continuation job downloads the same artifact outside its checkout and verifies the package without rebuilding. Never copy an asset over an existing one.

Only exact canonical `vM.m.p` stable tags with Int32 components are accepted. STranslate 2.0.10 upgrades use `System.Version`, and the marketplace constructs the download tag from the package manifest. Prerelease/build suffixes, leading zeros, fourth components and suffix-stripping mappings are deliberately rejected. `plugin.json` remains the sole package version owner. The SDK's string metadata type does not establish host prerelease compatibility.

The adapter uses fixed GitHub API/upload origins and disables automatic redirects. GitHub asset downloads may return HTTP 302; the tool follows only an HTTPS `release-assets.githubusercontent.com` location, without forwarding authorization. Signed URLs, token values and API response bodies are withheld from diagnostics. The HTTP protocol behavior follows the [GitHub release-asset API](https://docs.github.com/en/rest/releases/assets).

Workflow action revisions are immutable pins. The checkout/upload/CodeQL pins follow the reviewed reference workflow at `859808b66a7cf691f34a12344b209feee384c705`; mise-action and download-artifact v7 were resolved from their official repositories. CodeQL C# uses manual Windows .NET 10 compilation of all maintained projects, following [CodeQL compiled-language build guidance](https://docs.github.com/en/code-security/reference/code-scanning/codeql/build-options-for-compiled-languages) and its [.NET 10 support matrix](https://codeql.github.com/docs/codeql-overview/supported-languages-and-frameworks/). Separate CodeQL checks need successful main/PR scans and finding review before becoming required governance checks.

## Prepare a pull request

Use the [Release workflow](../../.github/workflows/dotnet.yml) under the [release policy](../../docs/policies/releases.md#preparing-a-stable-release-pr). The dispatch takes an exact version and date, verifies the published baseline on GitHub and archives the existing curated Unreleased body. The built-in Actions bot creates the branch, commit and PR. The workflow uses `mise run ci:prepare-release-pr` in its authenticated main-only job.

To preview the same file conversion offline, pass the target version, date, verified published baseline tag, reviewed source directory and an existing empty destination. For a byte-for-byte historical replay, extract the source and expected output from Git blobs or archives without checkout line-ending conversion.

```powershell
mise exec -- dotnet run --project tools/FishAudioRelease -c Release -- --prepare-files 1.5.1 2026-12-24 v1.5.0 $reviewedSource $emptyOutput
```

The release self-test uses a fake GitHub transport to verify the two-file commit inputs, conflict rejection and recovery after lost responses.
