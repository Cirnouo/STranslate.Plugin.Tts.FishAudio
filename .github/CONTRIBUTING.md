# Development and contributions

Start with [Prepare and build](#prepare-and-build) to set up the Windows development environment for Fish Audio TTS for STranslate. For installation and configuration, use the [user overview](../README.md) and [user guide](../docs/user-guide/README.en.md). This project targets Windows/WPF and .NET 10, uses STranslate.Plugin 1.0.16, and maintains the public plugin identity, settings compatibility and localized UI contracts.

The root [AGENTS.md](../AGENTS.md) supplies common repository boundaries and a conditional reading map. Follow the canonical owners below for the operation at hand instead of loading or copying every policy into each task.

## Start with the current contract

Read the [domain glossary](../docs/glossary.md) and [current specification index](../docs/specs/README.md) before changing behavior. Each specification links its code owners and regression suites:

- [Architecture and initialization lifecycle](../docs/specs/architecture-and-lifecycle.md): state publication, settings write leases and operation snapshots.
- [Settings and model policy](../docs/specs/settings-and-model-policy.md): schema interpretation, normalization, format migration, removal of obsolete proxy fields and time-dependent defaults.
- [Formal TTS and credit](../docs/specs/tts-and-credit.md): entry preflight, replacement, cancellation and account activity.
- [Native streaming session](../docs/specs/streaming-session.md), [text preparation](../docs/specs/streaming-text.md) and [incremental playback](../docs/specs/streaming-playback.md): protocol, ownership, resource bounds and output completion.
- [Voice browsing and preview](../docs/specs/voice-browsing-and-preview.md) covers search windows, magnifier lookup versus tick Apply/cross Clear, local Likes, selected/browse-card state, metadata, sample URLs and covers. Tick/cross state synchronizes by Voice ID across the selected card, Search, By ID and Favorites. A matching cross clears selection independently of Likes. Input Paste controls sit inside the right edge without overlapping text. [DD-054](../docs/adr/current/DD-054.md) records the storage and ownership decisions for ordered IDs, public display snapshots and live metadata. Regressions cover [favorite state](../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Voice/FavoriteVoicesSuite.cs), [ID storage and metadata cache](../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Voice/FavoriteStorageCacheSuite.cs), [settings integration](../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Voice/FavoriteSettingsIntegrationSuite.cs) and [settings layout](../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Settings/SettingsLayoutSuite.cs). Clearing shared covers preserves IDs and metadata.
- [Build and release](../docs/specs/build-and-release.md): package content, command modes, CI and tagged publication.

Use the [ADR register](../docs/adr/README.md) for rationale and current/history relationships. Historical decisions explain replaced behavior; they are not instructions to restore it.

## Maintenance policies

Apply the canonical policies rather than copying their rules into a new contributor checklist:

| Policy | Use it for |
|---|---|
| [C# maintenance](../docs/policies/csharp.md) | Ownership, cancellation, concurrency, settings I/O, [settings schema versioning](../docs/policies/csharp.md#settings-schema-versioning), localization and diagnostics. |
| [Documentation](../docs/policies/documentation.md) | Document roles, language, links, ADR amendments and historical releases. |
| [Verification](../docs/policies/verification.md) | Meaningful tests, final-state checks and distributable dependencies. |
| [Versions and releases](../docs/policies/releases.md) | Published stable baseline, net changelog categories, release notes and guarded tag publication. |
| [Repository governance](../docs/policies/repository-governance.md) | Conventional subjects, PRs, squash references, real required checks and main rules. |
| [Streaming verification](../docs/policies/streaming-validation.md) | Framing, decoding, backpressure, startup, drain and failure cleanup. |
| [API evidence and zero-cost testing](../docs/policies/api-evidence.md) | Live-run authorization, exact free-model guards, redaction and measured boundaries. |

Provider contracts belong in [API references](../docs/references/README.md); actual observations belong in the [evidence index](../docs/evidences/README.md). A provider capability, passing offline scenario and physical audio measurement support different conclusions. The [probe guide](../tools/FishAudioProbe/README.md) documents the evidence tool; ordinary development does not require a credential or live synthesis.

## Prepare and build

Clone the repository with Git for Windows. Review changes in the checkout before trusting its tasks. Run commands from the repository root on a focused branch based on current main.

### Set up with mise

Install [mise](https://mise.jdx.dev/installing-mise.html) 2026.12.10 or later, for example with `winget install jdx.mise`. Open a fresh terminal and check `mise --version`. Review [mise.toml](../mise.toml) and [global.json](../global.json). Use `mise trust` if needed.

```text
mise run setup
mise tasks
```

Setup selects the exact .NET SDK from global.json, checks Git and the Windows Desktop Runtime and restores the plugin, regression runner, build tool, API probe, README renderer and release tool. No shell activation or Fish Audio key is required. For SDK problems, compare `mise exec -- dotnet --version` and `mise exec -- dotnet --list-sdks` with global.json and check DOTNET_ROOT. Run `mise install` if automatic installation is disabled. For download or restore failures, check Microsoft and NuGet connectivity.

### Build and verify

| When | Command | What to expect |
|---|---|---|
| Build the plugin | `mise run build` | Inspect the new Debug package. Use `mise run build:release` for Release. |
| Iterate on a change | `mise run test:quick` | Prioritize new and unfinished cases, then fast checks. The first untargeted run establishes timings with a full serial run. |
| Reproduce one problem | `mise run test:quick -- --case <id>` | Prioritize that case. With no usable history, run the target and its prerequisites. |
| Check uncommitted work | `mise run check` | Build and inspect Release, then check affected cases including local edits. |
| Verify everything | `mise run test` | Run the full serial Release catalog and clean intermediates even after failure. |
| Send a signed branch | `git push` | In a [configured checkout](../docs/specs/build-and-release.md#configure-one-checkout), verify the exact proposed update before sending it. |

Before committing, choose the feedback you need. A quick pass can omit affected cases. A push always needs a fresh verification of the signed update. Confirm [the verifier is configured](../docs/specs/build-and-release.md#configure-one-checkout) before your first push. If it is unavailable, keep the branch local. The PR checks run independently.

### Other tasks and diagnostics

| Task | Purpose |
|---|---|
| `mise run test:list` | List stable case IDs without executing fixtures. |
| `mise run clean` | Remove plugin and regression intermediates without building the plugin. |
| `mise run clean:all` | Also clean the maintained tools' bin and obj directories. |
| `mise run verify:package` | Inspect the existing root package. Add `-- --package <file> --against-output <directory>` to compare a specific package against build output. Either option works alone. |
| `mise run tools:readme` | Regenerate the seven localized screenshot sets offline. See the [renderer guide](../tools/FishAudioReadme/README.md) and [README maintenance policy](../docs/policies/documentation.md#maintaining-the-project-overviews). |
| `mise run test:probe` and `mise run test:release` | Run the separate offline tool checks. |

Ordinary builds clean first. Both cleanup modes preserve the root `STranslate.Plugin.Tts.FishAudio.spkg` and the default reports. A retained package only proves a previous package exists. Build-time verification compares the new package to this build before replacing the root file. Keep custom reports and their generation directories outside cleanable outputs.

```text
mise run build -- --clean --test
mise run build:release -- --clean
mise run check -- --base HEAD~3
mise run test -- --group popup --group repository
mise run test -- --partition native-input --results .scratch/selected.json
mise run test -- --rerun-failed .scratch/selected.json
```

The affected scope includes committed changes since the merge-base with `origin/main`, working-tree edits and untracked files. Shared and unknown inputs expand coverage conservatively. An empty selection fails unless an affected-only check proves that all edits are [exempt documentation changes](../docs/specs/build-and-release.md#local-document-selection). That check still verifies the Release package and writes a separate decision instead of a test report. Review selection reasons and include groups affected by subsequent repairs. Every new PR and main validation commit still runs complete CI.

See [feedback history and troubleshooting](../docs/specs/build-and-release.md#local-quick-feedback) and [optional local parallel execution](../docs/specs/build-and-release.md#local-parallel-evaluation) for advanced use.

### Command migration

The former build script has been removed. Pass additional arguments after `--`. Test selectors on a build require `--test`. The baseline option requires `--affected`, which `check` supplies automatically.

| Former switch | Replacement |
|---|---|
| `-Release` | `build:release` or `build -- --release` |
| `-Clean` | `--clean` for deferred cleanup |
| `-CleanOnly` | `mise run clean` |
| `-Test` | `--test` |
| `-TestGroup` / `-TestCase` | Repeat `--group <name>` / `--case <id>` as needed |
| `-TestPartition` / `-TestResults` | `--partition <name>` / `--results <path>` |
| `-Affected` / `-TestBase` | `--affected` / `--base <ref>` |
| `-RerunFailed` | `--rerun-failed <report>` |

Only run [flag generation](../STranslate.Plugin.Tts.FishAudio/Assets/Flags/README.md) or [evidence tools](../tools/FishAudioProbe/README.md) explicitly. The optional `tools:flags` and `tools:analyze` tasks use their existing Node.js and Python dependencies. `tools:probe` makes live requests and requires an explicit output directory and group. Follow the [evidence policy](../docs/policies/api-evidence.md) before using it.

The regression project uses an explicit [catalog](../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/RegressionCatalog.cs), not framework test discovery. Register meaningful new scenarios there with a stable logical group/case ID and an execution partition. Use `mise run test:list` to inspect metadata without constructing fixtures. Keep same-owner lifecycle sequences intact. Normal tests use fakes and local fixtures and should remain deterministic and offline. For probe changes, run its documented offline self-tests. See the verification policies for device/host acceptance, final-state reruns and package runtime checks.

## Make a focused change

Keep changes scoped to the behavior being addressed, preserving established public bindings and host contracts unless replacement is explicit. Add regression coverage for the changed failure or compatibility boundary; do not add source-text assertions that simply restate an implementation. Keep private runtime dependencies in the actual plugin package without copying a second host SDK or UI framework.

Update the relevant current specification in the same change. Record a new ADR when a lasting tradeoff or ownership choice needs rationale, using the next unused permanent number; amend or supersede older decisions precisely. New settings need complete migration, conversion, normalization, copy/rollback, UI and round-trip handling. Follow the C# policy for those contracts.

Maintain all seven host UI locales (Simplified Chinese, Traditional Chinese, English, Japanese, Korean, Russian and Turkish) for persistent UI text. The [documentation policy](../docs/policies/documentation.md) covers the seven project overviews, five user guides and localized images. Write other maintenance documents in English. Record new user-visible net changes in Chinese under `CHANGELOG.md` Unreleased with applicable English categories. Verify the latest published stable baseline under the release policy before editing it. Published release sections retain their historical content. Check relative links and assets after moving documentation.

## Community and reporting

Follow the [code of conduct](CODE_OF_CONDUCT.md). Use [SUPPORT.md](SUPPORT.md) for questions and ordinary bug reports; report suspected vulnerabilities privately under [SECURITY.md](SECURITY.md).

## Report an issue

Search [existing issues](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/issues) first. A useful report includes plugin and STranslate versions, Windows version, concrete reproduction steps, expected/actual behavior and whether the problem involves search, preview or formal speech. Include the model, audio format, relevant system-network conditions and output device. Formal speech always uses the system default proxy; there is no plugin proxy mode/address UI. The plugin ignores obsolete proxy fields and removes them when it rewrites a writable profile.

Sanitize diagnostics before posting. Do not include API Keys, Authorization headers, proxy passwords, full signed URLs, private voice text or account identifiers. A successful search does not prove the streaming route works; a network audio event does not establish audible output. State what you observed and how.

## Submit a pull request

Open a focused PR against main using the [PR template](PULL_REQUEST_TEMPLATE.md) and link the issue when one exists. Explain the concrete problem, resulting behavior, compatibility implications and relevant validation. Include commands/results, what file state they cover, and any skipped host/device/live checks. Keep the PR's own number out of its title; the final squash subject retains `(#PR-number)`, including when explicitly supplied through a CLI. Screenshots are useful for a rendered UI change when they show the changed behavior and contain no secrets; they are not required for unrelated code changes.

Run affected checks after the final code, resource, documentation and changelog edits. Keep generated packages, build intermediates, credentials and local runtime artifacts out of the commit. Respond to review with evidence; update the PR description if its final scope changes. The standard PR/main validation workflow verifies builds and tests; tagged release publication is a separate maintainer action.

Contributions are under the repository's [MIT license](../LICENSE).
