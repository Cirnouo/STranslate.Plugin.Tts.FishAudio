# Development and contributions

Start with [Prepare and build](#prepare-and-build) to set up the Windows development environment for Fish Audio TTS for STranslate. For installation and configuration, use the [user overview](README.md) and [user guide](docs/user-guide/README.en.md). This project targets Windows/WPF and .NET 10, uses STranslate.Plugin 1.0.15, and maintains the public plugin identity, settings compatibility and localized UI contracts.

The root [AGENTS.md](AGENTS.md) supplies common repository boundaries and a conditional reading map. Follow the canonical owners below for the operation at hand instead of loading or copying every policy into each task.

## Start with the current contract

Read the [domain glossary](docs/glossary.md) and [current specification index](docs/specs/README.md) before changing behavior. Each specification links its code owners and regression suites:

- [Architecture and initialization lifecycle](docs/specs/architecture-and-lifecycle.md): state publication, settings write leases and operation snapshots.
- [Settings and model policy](docs/specs/settings-and-model-policy.md): schema interpretation, normalization, format migration, removal of obsolete proxy fields and time-dependent defaults.
- [Formal TTS and credit](docs/specs/tts-and-credit.md): entry preflight, replacement, cancellation and account activity.
- [Native streaming session](docs/specs/streaming-session.md), [text preparation](docs/specs/streaming-text.md) and [incremental playback](docs/specs/streaming-playback.md): protocol, ownership, resource bounds and output completion.
- [Voice browsing and preview](docs/specs/voice-browsing-and-preview.md) covers search windows, magnifier lookup versus tick Apply/cross Clear, local Likes, selected/browse-card state, metadata, sample URLs and covers. Tick/cross state synchronizes by Voice ID across the selected card, Search, By ID and Favorites. A matching cross clears selection independently of Likes. Input Paste controls sit inside the right edge without overlapping text. [DD-054](docs/adr/current/DD-054.md) records the storage and ownership decisions for ordered IDs, public display snapshots and live metadata. Regressions cover [favorite state](tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Voice/FavoriteVoicesSuite.cs), [ID storage and metadata cache](tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Voice/FavoriteStorageCacheSuite.cs), [settings integration](tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Voice/FavoriteSettingsIntegrationSuite.cs) and [settings layout](tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Settings/SettingsLayoutSuite.cs). Clearing shared covers preserves IDs and metadata.
- [Build and release](docs/specs/build-and-release.md): package content, command modes, CI and tagged publication.

Use the [ADR register](docs/adr/README.md) for rationale and current/history relationships. Historical decisions explain replaced behavior; they are not instructions to restore it.

## Maintenance policies

Apply the canonical policies rather than copying their rules into a new contributor checklist:

| Policy | Use it for |
|---|---|
| [C# maintenance](docs/policies/csharp.md) | Ownership, cancellation, concurrency, settings I/O, localization and diagnostics. |
| [Documentation](docs/policies/documentation.md) | Document roles, language, links, ADR amendments and historical releases. |
| [Verification](docs/policies/verification.md) | Meaningful tests, final-state checks and distributable dependencies. |
| [Versions and releases](docs/policies/releases.md) | Published stable baseline, net changelog categories, release notes and guarded tag publication. |
| [Repository governance](docs/policies/repository-governance.md) | Conventional subjects, PRs, squash references, real required checks and main rules. |
| [Streaming verification](docs/policies/streaming-validation.md) | Framing, decoding, backpressure, startup, drain and failure cleanup. |
| [API evidence and zero-cost testing](docs/policies/api-evidence.md) | Live-run authorization, exact free-model guards, redaction and measured boundaries. |

Provider contracts belong in [API references](docs/references/README.md); actual observations belong in the [evidence index](docs/evidences/README.md). A provider capability, passing offline scenario and physical audio measurement support different conclusions. The [probe guide](tools/FishAudioProbe/README.md) documents the evidence tool; ordinary development does not require a credential or live synthesis.

## Prepare and build

Clone the repository with Git for Windows. Use Windows PowerShell (`powershell.exe`) or PowerShell 7 to run the following commands from the repository root. Create a focused branch from current main and inspect existing changes before editing.

### Set up with mise

Install [mise](https://mise.jdx.dev/installing-mise.html) **2026.12.6 or later** with `winget install jdx.mise` or `scoop install mise`. Check `mise --version` in a new terminal. For an older version, use the same package manager to run `winget upgrade jdx.mise` or `scoop update mise`.

Review [mise.toml](mise.toml), the [PowerShell selection script](tools/Invoke-DevPowerShell.ps1), [global.json](global.json) and [mise.lock](mise.lock) before trusting the checkout. Then prepare the environment with one command.

```powershell
mise run setup
```

Setup installs the exact SDK from `global.json`, checks the Windows Desktop Runtime and restores NuGet dependencies for the plugin, regression runner, API probe and release tool. It stops before building or running tests. Allow access to Microsoft downloads and your NuGet feeds. No Fish Audio key or audio device is needed.

All four tasks use the first local `pwsh.exe` on PATH, regardless of version. If it is missing, mise downloads PowerShell from GitHub Releases using the lockfile. Keep Windows PowerShell (`powershell.exe`) available for setup and regressions.

| Command | When to use it |
|---|---|
| `mise run build` | Build and inspect a Debug package after setup. |
| `mise run check` | Check a changed branch before pushing. With no changes from `origin/main`, the runner rejects an empty selection. |
| `mise run test` | Run the full Release verification and clean intermediates. |

These tasks work without shell activation. For custom build options, use `mise run build -- -Release -Test -TestGroup repository`.

If setup or the first build fails, check the reported step.

- If mise requires explicit trust, review the checkout and run `mise trust`. If automatic installation is disabled, run `mise install` for the SDK. When `pwsh.exe` is also missing, use `mise install --include-task-tools` instead.
- For download errors, check access to the failing source and retry `mise run setup`.
- For SDK selection errors, compare `mise exec -- dotnet --list-sdks` and `mise exec -- dotnet --version` with `global.json` and check `DOTNET_ROOT`.
- If PowerShell blocks `build.ps1`, inspect `Get-ExecutionPolicy -List` in the affected shell and follow your organization's script policy.

### Build directly

For a manual setup, install the exact SDK from `global.json` and keep Git, Windows PowerShell (`powershell.exe`) and PowerShell (`pwsh`) on PATH for regressions. Run the commands below in `pwsh` with that SDK available. The distributable version is declared in [plugin.json](STranslate.Plugin.Tts.FishAudio/plugin.json). The `STranslate.Plugin` SDK dependency version is separate.

For ordinary local pre-push verification, build and inspect the current package and run affected regression groups:

```powershell
.\build.ps1 -Release -Test -Affected
```

The recommendation includes committed and working-tree changes from the merge-base with `origin/main`; unknown or shared dependencies conservatively expand coverage. Review the selected groups and reasons. Use `-TestBase` with `-Affected` for another comparison ref, `-TestGroup` or `-TestCase` for an explicit selection, and `-RerunFailed` for failed/incomplete coverage from a run report. After a fix, also include the groups affected by that fix. Full CI remains mandatory for every new PR/main validation commit.

Run full combined verification when its coverage is required:

```powershell
.\build.ps1 -Release -Clean -Test
```

It builds Release, checks the current distributable, runs the executable regression runner and cleans intermediates afterward. The copied `STranslate.Plugin.Tts.FishAudio.spkg` remains in the repository root. A package left by an earlier run is not evidence that the current command passed.

For local iteration:

```powershell
# Debug is the default
.\build.ps1

# Debug plus regression runner, with cleanup afterward
.\build.ps1 -Clean -Test

# Cleanup only
.\build.ps1 -CleanOnly
```

The regression project uses an explicit [catalog](tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/RegressionCatalog.cs), not framework test discovery. Register meaningful new scenarios there with a stable logical group/case ID and an execution partition. Use `dotnet run --project tests/STranslate.Plugin.Tts.FishAudio.Tests -c Release -- --list` to inspect metadata without constructing fixtures. Keep same-owner lifecycle sequences intact. Normal tests use fakes and local fixtures and should remain deterministic and offline. For probe changes, run its documented offline self-tests. See the verification policies for device/host acceptance, final-state reruns and package runtime checks.

## Make a focused change

Keep changes scoped to the behavior being addressed, preserving established public bindings and host contracts unless replacement is explicit. Add regression coverage for the changed failure or compatibility boundary; do not add source-text assertions that simply restate an implementation. Keep private runtime dependencies in the actual plugin package without copying a second host SDK or UI framework.

Update the relevant current specification in the same change. Record a new ADR when a lasting tradeoff or ownership choice needs rationale, using the next unused permanent number; amend or supersede older decisions precisely. New settings need complete migration, conversion, normalization, copy/rollback, UI and round-trip handling. Follow the C# policy for those contracts.

Maintain all seven host UI locales (Simplified Chinese, Traditional Chinese, English, Japanese, Korean, Russian and Turkish) for persistent UI text. README and user guides have Simplified Chinese, Traditional Chinese, English, Japanese and Korean versions; other maintenance documents are English, and new user-visible net changes go in Chinese under `CHANGELOG.md` Unreleased with applicable English categories. Verify the latest published stable baseline under the release policy before editing it. Published release sections retain their historical content. Check relative links and assets after moving documentation.

## Community and reporting

Follow the [code of conduct](CODE_OF_CONDUCT.md). Use [SUPPORT.md](SUPPORT.md) for questions and ordinary bug reports; report suspected vulnerabilities privately under [SECURITY.md](SECURITY.md).

## Report an issue

Search [existing issues](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/issues) first. A useful report includes plugin and STranslate versions, Windows version, concrete reproduction steps, expected/actual behavior and whether the problem involves search, preview or formal speech. Include the model, audio format, relevant system-network conditions and output device. Formal speech always uses the system default proxy; there is no plugin proxy mode/address UI. Obsolete stored proxy fields are ignored and canonically removed within schema 2, without another version bump.

Sanitize diagnostics before posting. Do not include API Keys, Authorization headers, proxy passwords, full signed URLs, private voice text or account identifiers. A successful search does not prove the streaming route works; a network audio event does not establish audible output. State what you observed and how.

## Submit a pull request

Open a focused PR against main using the [PR template](.github/PULL_REQUEST_TEMPLATE.md) and link the issue when one exists. Explain the concrete problem, resulting behavior, compatibility implications and relevant validation. Include commands/results, what file state they cover, and any skipped host/device/live checks. Keep the PR's own number out of its title; the final squash subject retains `(#PR-number)`, including when explicitly supplied through a CLI. Screenshots are useful for a rendered UI change when they show the changed behavior and contain no secrets; they are not required for unrelated code changes.

Run affected checks after the final code, resource, documentation and changelog edits. Keep generated packages, build intermediates, credentials and local runtime artifacts out of the commit. Respond to review with evidence; update the PR description if its final scope changes. The standard PR/main validation workflow verifies builds and tests; tagged release publication is a separate maintainer action.

Contributions are under the repository's [MIT license](LICENSE).
