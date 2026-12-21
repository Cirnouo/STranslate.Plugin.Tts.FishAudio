# Build, package and release behavior

Status: current implementation. The plugin targets .NET 10 Windows/WPF and references STranslate.Plugin 1.0.16. The distributable version is owned by `STranslate.Plugin.Tts.FishAudio/plugin.json`, independently of the SDK version and settings schema. The host compatibility baseline is STranslate v2.0.10.

When run from the repository root or a subdirectory, the .NET CLI uses [global.json](../../global.json) to select the exact SDK (`rollForward` is `disable`). [mise.toml](../../mise.toml) enables [mise's .NET version file support](https://mise.jdx.dev/lang/dotnet.html#version-files) to read the same version. The project tasks use this SDK for every managed entry point.

The [contributor setup task](../../.github/CONTRIBUTING.md#prepare-and-build) checks the SDK and Windows Desktop Runtime and restores all five maintained projects. The build, check and test tasks invoke FishAudioBuild directly. Validation, CodeQL C# extraction and release publication use the same SDK selection. The workflows pin mise and its setup action independently of the SDK.

The regression jobs and gate build the CI host into an isolated ignored directory. It requires the SDK from `global.json` and rebuilds the runner in Release. The runner collects local evidence and verifies reports. The build host alone reads GitHub job history using a step-scoped read token. The managed audit forces restore for each maintained project and treats NU1900 through NU1905 as errors. Commit validation reads submitted identities from the event environment, passes only a verified SHA range to Git, and checks the PR title as data.

Preview and formal streaming audio depend on NAudio.Core and NAudio.WinMM 2.3.0. Streaming MessagePack 3.1.12 also requires MessagePack.dll, MessagePack.Annotations.dll and Microsoft.NET.StringTools.dll. Package verification includes these private runtime assemblies alongside the plugin, all seven UI XAML dictionaries and their seven localized metadata JSON files (en, zh-cn, zh-tw, ja, ko, ru and tr), the plugin icon, and the Octicons and flag-icons license notices without bundling the host SDK/UI framework. The manifest must name `icon.png` as its icon. Before replacing the retained package, the build compares the icon, both license notices and all 14 language payloads byte for byte with the output directory and the source checkout. The language flag atlas, trusted country index and generic globe are embedded in the plugin assembly; compiled regressions require all three resources. The [asset provenance and reproduction instructions](../../STranslate.Plugin.Tts.FishAudio/Assets/Flags/README.md) pin the upstream archive and atlas hash. Normal regression tests inject outputs and do not require a physical audio device.

The managed [build tool](../../tools/FishAudioBuild/) owns the build sequence under [DD-072](../adr/current/DD-072.md). It locates exactly one fresh SDK package under the selected output's plugins directory, validates its 24 required files, rejects unsafe and duplicate entries and shared host assemblies, and matches the packaged assembly and manifest to that output before replacing the root package. Standalone verification checks contents only unless supplied a comparison directory. Extended cleaning includes the three maintained tools and keeps root packages and regression evidence. The host runs in a checkout-specific temporary output directory so cleaning cannot delete its running files.

`mise run build` defaults to Debug and invokes the SDK's PackageAsSpkg target explicitly. `mise run build:release` and `mise run build -- --release` use automatic Release packaging. Both isolate output by configuration. Add `--test` to run regressions after successful package verification.

Ordinary builds clean the root, plugin and runner intermediates first. The `--clean` flag defers cleanup until the build and tests have finished, including on failure. `mise run clean` performs only the ordinary cleanup. `mise run clean:all` also removes bin and obj in the maintained .NET tools. Keep report inputs and outputs outside these directories. Use `mise run verify:package` for a read-only inspection of the retained root package, with optional `--package <file>` and `--against-output <directory>`. An explicit output comparison verifies the manifest, plugin assembly, icon, both license notices and all 14 language files against that directory.

Run `mise run test` for combined Release verification and deferred cleanup. [Program.cs](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Program.cs) dispatches the explicit [regression catalog](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/RegressionCatalog.cs); metadata listing does not construct fixtures. Normal tests are offline and require no Fish Audio credential or synthesis request.

Source capture allows one 15-second budget for `git diff --binary HEAD --` on a cold checkout. The command and both output streams share that deadline. Other default Git probes keep their five-second limit. A failed capture still prevents a push receipt and forces conservative local selection.

Use `mise run check` for working-tree feedback. It builds and verifies Release before running affected regressions using the merge-base with origin/main, committed changes and working-tree edits. The [impact analyzer](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/RegressionDependency.cs) maps reviewed paths to groups and required cases, including cross-suite consumers and source readers. Shared or unknown inputs and missing dependencies expand selection to the full catalog. The [planner](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/RegressionPlan.cs) combines affected, explicit and unfinished cases in catalog order before partition filtering. Recovery expands old dirty scopes when the selection rules are incompatible. Build options are passed after `--`. When invoking build directly, selection requires `--test`. The baseline option requires `--affected`, which check supplies implicitly.

Preview refresh and playback controllers are shared inputs. Even a settings view that never plays audio constructs and releases both owners, and cleanup publishes card state. The downloader and native player retain focused selections. The URL policy additionally selects favorite cache contracts because public snapshots retain the availability of a sample across restarts. Recovery expands dirty scopes captured before these dependencies were recorded.

Settings initialization uses both caches and creates the default search options before any request. The plugin supplies the metadata cache, with a fallback for callers that omit it. Their source files are shared inputs. Reviewed view and converter changes retain all four native partitions, the two release scenarios and the core case that rebinds the same settings view. The API helper also reaches native views and restored settings through cover URL construction. Account feedback hosts exercise credit parsing and request policy. Request policy changes also select both S3 settings layout cases. These hosts initialize the plugin offline and reach startup preflight before a credit request can be sent. Playback changes keep the runner process guard that verifies device cleanup after a stall.

The [repository suite map](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/RepositorySuiteImpact.cs) accepts regular Git edits to three contract suites under `Suites/Repository`. Architecture, presentation and repository contract changes retain the complete `repository` and `runner` groups, including the managed entrypoint scan, catalog checks and native link test. Missing required registrations force full selection. Check this map whenever changing registrations, adding shared fixtures or introducing callers outside those groups. New scenarios still require explicit registration. Other changes retain their own obligations.

### Verifying a branch update

Use `mise run check:push -- <head> <main> <previous> <attempt>` for one exact push. The [build command](../../tools/FishAudioBuild/Commands/PushCheck.cs) expects a clean, complete, isolated checkout of the signed branch. Run setup there first. Use an ordinary ASCII topic branch with the same local and remote name. Supply the full lowercase commit IDs of the proposed head, current remote main and previous remote branch tip. Use an all-zero ID of the same length for a new branch. Generate a new 32-character lowercase hexadecimal attempt ID for each invocation. The checkout must contain all referenced objects, including main if it has advanced. Restrict access to the checkout and its build inputs throughout the check.

The command checks the branch, tree, index, working directory, unique merge base and update ancestry before and after the Release build, package verification and regression run. It rejects hidden index entries, shallow history, replacement refs, non-fast-forwards and selection overrides. The runner compares committed blobs at both endpoints. It combines changes since the merge base with changes since the previous remote tip. This covers reverted code even if the branch now contains only documentation. Empty comparisons expand to all cases. An exemption requires every edit on both comparisons to qualify. A passing run requires durable completion for the selected IDs and partitions. No failed or partial result issues a receipt. Resolve outstanding coverage under the [verification policy](../policies/verification.md) before a new attempt.

Keep the report or distinct exemption and any generation sidecar under `.scratch/push/<attempt>/`. The final `verified` file in that directory binds the attempt, ref, head, tree, main, base and prior tip. When checking on another machine, copy only the verified receipt back into a new directory at that same relative path in the pushing checkout. Verify the transfer and preserve the full evidence separately. Receipts rely on trusted local files and a trusted verifier.

Enable the [pre-push hook](../../.githooks/pre-push) only after checking that it is present, executable and reviewed at the proposed head. Inspect active hook configuration first. Preserve any existing hooks and compose the checks explicitly when needed. With no existing hooks, set `FISHAUDIO_PUSH_ATTEMPT` to the same ID for the command and use `git -c core.hooksPath=.githooks push origin refs/heads/<branch>:refs/heads/<branch>`. The hook checks the actual update list and the current main on the push endpoint. It requires a single non-main update to origin and atomically consumes the receipt once. A network failure after consumption requires a fresh attempt.

Setup does not change Git configuration. The hook enforces the check only for pushes using it. It cannot prevent manual bypass, forged local evidence or a change on the server after the final query. Keep server validation and main protection in place. No pre-commit hook is required.

### Local document selection

Affected checks use the [document consumer map](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/DocumentImpact.cs) for same-mode modifications of tracked regular files. Reviewed decision records, release history, project overviews and guides select their reading contracts. Other document edits retain repository coverage.

An addition must have an absent old object, a nonzero new object and modes `000000` to `100644`. A deletion requires the reverse evidence. A move retains the obligations of both paths. When either push comparison contains such a change, conflicting case spellings of a path prevent narrowing. Identical spellings keep the effects of both comparisons.

| Verified document change | Required cases |
| --- | --- |
| Add a dated `docs/references/provider-changes-YYYY-MM-DD.md` with a valid date | Managed entrypoint check |
| Add or remove an ordinary file directly under `docs/`, the shared `docs/assets/icon.svg` or an ordinary PNG or SVG under a supported screenshot locale | Managed entrypoint check |
| Add or remove a translated project overview in `docs/` or remove one of the four previous translations under `.github/` | Managed entrypoint, release build command and translation checks |
| Add or remove one of the five user guide READMEs | Managed entrypoint and translation checks |

An ordinary name here has one ASCII alphanumeric extension and an ASCII stem starting with a letter or digit and containing only letters, digits, hyphens and underscores. The map excludes Windows devices and reserved build, source and configuration names. A new suffix such as `docs/intro.note` still participates in the entrypoint scan. The maintained projects do not include these document directories. Revisit the boundary if a project or a test starts consuming them. Other additions and deletions and changes of mode or type select all cases.

For a local affected run, an untracked ordinary file directly under `docs/`, a qualifying screenshot or the shared icon can select the managed entrypoint check. This requires an exact match to the captured HEAD and untracked Git listing, a regular file at the recorded spelling and a verified file handle. It remains untracked and cannot qualify for an exemption or a push. Other untracked roles retain full coverage. A staged deletion with a replacement at the same path cannot justify narrowing.

The runner rechecks the source fingerprint and comparison before using this local proof. Recovery compares the original report commit directly and preserves previously recorded obligations. Reports keep the aggregate fingerprint and case IDs without adding untracked paths or individual file digests. Unsafe or unreadable untracked entries stop capture with a generic error before dispatch. The separate worktree inspector still reports repository-relative names for valid entries.

Content edits to the contributor guide, root contributor instructions, C# policy, settings and model policy specification, glossary or the exact provider reference paths in the map can produce `NoTestsSelected`. Keep the map aligned with tests that read those files. The [documentation checks](../policies/documentation.md) still apply, including links and instruction references. A positive exemption requires a nonempty diff and a second check of the base, source fingerprint and changed files. Other affected, explicit and unfinished cases remain required. A local affected-only run still builds and inspects the Release package. Its result path receives a `regression-exemption-v1` decision without case outcomes. It cannot serve as a replay input or CI regression report. An unchanged tree or empty partition still fails.

When a run executes cases with only reviewed prose edits in its working tree, the parent report can record those repository paths after a second comparison with HEAD. On replay, the projection and its committed generations must agree on the run identity. The current selector must recognize the prior rule version and every recorded path, and reconstruct exactly the same document rules with no required cases. Editing or reverting that prose then adds no unrelated coverage. Unfinished and explicit cases and the effects of the current repair still apply. Empty replays fail. An empty dirty scope in an older or standalone report without this evidence still expands recovery to all cases.

### Manifest selection

A regular edit to the [plugin manifest](../../STranslate.Plugin.Tts.FishAudio/plugin.json) can select `repository.contract/manifest-version` alone when both versions have the eight known string fields and only the value of `Version` changes. This contract checks the working copy against the [publisher's version rules](../policies/releases.md#version-ownership-and-host-compatibility). The build still verifies the current package, plugin identity and manifest bytes. Other changed files retain their own checks. Editing the changelog alongside the version adds three historical release contracts. Missing content evidence, ambiguous fields or other manifest edits require full coverage. Source drift during classification rejects the decision.

### Local language selection

A regular edit to a registered locale’s JSON metadata selects the [resource and metadata contract](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Repository/RepositoryContractSuite.cs). The build verifies language files even when the regression scope is small.

For a registered XAML dictionary, the [language analyzer](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/LanguageImpact.cs) recognizes a change confined to the plain text of `Engine_Description`. Both values must be single lines of at most 128 UTF-16 code units. The comparison checks XML structure and requires identical surrounding source after CRLF normalization. Each changed dictionary needs independent evidence. Other keys, ambiguous XML, file identity changes and missing evidence keep full coverage.

The model notice can affect line wrapping, scrolling and whole-page text searches. Its selection retains the native settings and input cases, the language-tag text lookup, and the repository, streaming and guide readers. Explicit and unfinished cases remain additive.

### Inspecting committed inputs

Use the direct runner's read-only `--inspect-inputs <baseline> <target> [<previous>]` mode to compare committed files without running any cases. Supply full lowercase commit IDs present in the local checkout. For example, after building the Release runner, compare the last two commits from PowerShell.

```powershell
$baseline = git rev-parse HEAD~1
$target = git rev-parse HEAD
mise exec -- dotnet run --project tests/STranslate.Plugin.Tts.FishAudio.Tests -c Release --no-build -- --inspect-inputs $baseline $target
```

The single JSON document includes a version, the exact `Replay` argument array and the commit and tree IDs. Pass the array to the same built runner to repeat the observation. `Baseline.Changes` and optional `Previous.Changes` each compare their own endpoint to the target, even if one comparison is empty. Each entry has a repository-relative path, before and after Git modes and object IDs, and any modeled readers in the running catalog. A rename appears as a removal and an addition. Keep the output private if the paths are sensitive.

The initial reader model covers the managed entry point scan, production settings storage scan and two checks for absent source files. A symlink or gitlink stays unresolved without following it. Invalid identities, missing objects, ambiguous paths and unreadable trees fail inspection. No historical project code runs. The output is partial. Empty reader lists do not excuse any tests. Inspection does not examine uncommitted files, run MSBuild, dispatch cases, write run reports or authorize a push. Use `--list --explain` for the actual execution plan.

### Comparing selection on a frozen catalog

Append `--compare-selection` to the two-commit inspection, after optional project and binding digests. Build the reviewed runner once. Keep the same binary and catalog for each pair. For example, reuse the full IDs from the preceding section.

```powershell
$runner = 'tests/STranslate.Plugin.Tts.FishAudio.Tests/bin/Release/net10.0-windows/STranslate.Plugin.Tts.FishAudio.Tests.dll'
mise exec -- dotnet $runner --inspect-inputs $baseline $target --compare-selection
```

Use the outer `Replay` array to repeat the comparison. `Inputs` retains the complete two-endpoint inspection including paths, unresolved reads, missing evidence and its own inspection-only arguments. `Comparison` identifies the running module, configuration, SDK, ordered catalog digest and rule version. The digest covers case IDs, partitions, hard and ordering edges, smoke markers and fixture keys.

- `RuleSelection` uses the running affected rules and prerequisite graph on the direct tree difference. It preserves Git modes, additions, removals and bounded content proofs for the plugin version and model notice. `Status` distinguishes selection, full fallback, an explicit exemption and an empty comparison. No merge base, previous tip, build recovery or working directory overlay is inferred.
- `Observed` combines current path and role readers, positive method evidence, changed registrations and changed reader declarations. It includes hard prerequisites from the running graph. Ordering edges never add a case. `BaselinePathReads` and `TargetPathReads` preserve known byte and existence declarations for changed paths, even if both historical versions kept the same reader. Historical predicates, unknown read kinds and order changes alone do not establish a direct match. Inspect `Inputs` to distinguish direct evidence from missing or partial coverage. Historical IDs absent from this catalog remain under `OutsideCatalog`.
- `RuleOnly` and `ObservedOnly` are leads for investigation. Either side can lack evidence. Compare the IDs with an independent trace or fault before drawing conclusions about coverage. A matching ID across versions alone cannot establish identical behavior.

The comparison is read-only. It cannot authorize fewer tests, alter a push receipt or predict execution of a historical binary. Third endpoints, working files and ignored scopes remain separate inspection modes.

### Collecting project items on demand

Project evaluation can load build logic. Review each requested revision and its imports first. Use a separate disposable Windows checkout for each endpoint, with the pinned SDK and `mise run setup` completed there. Start the same reviewed Release runner DLL from outside both clean checkouts. Set `$runner` to its absolute path. In each checkout, pass the full reviewed commit ID as `$reviewedCommit`.

```powershell
mise exec -- dotnet $runner --collect-project-inputs $reviewedCommit
```

The collector checks the current directory's Git identity before and after evaluating the five maintained projects in Release. It reads restored NuGet assets and generated imports. It queries project items and properties without specifying a build target. The collector prints the SHA-256 digest of a JSON manifest placed in the runner checkout's `.scratch/input-evidence` directory. Keep this evidence private. A digest binds the supplied bytes to a replay and cannot establish who produced them.

Use the digests in the same order as the endpoints. To inspect with a different copy of the same runner, transfer each named JSON file unchanged to that checkout's evidence directory.

```powershell
mise exec -- dotnet $runner --inspect-inputs $baseline $target --projects $baselineDigest $targetDigest
```

For a previous tip, add its commit after the target and its digest after the target digest. Use `-` for an unavailable manifest. Only explicitly requested evidence is read. Each side reports its own status. An unavailable, damaged or incompatible manifest leaves that side unresolved and preserves the other side and the static readers. A recorded manifest describes that checkout at capture time. The SDK, manifest version, configuration, project set, source identities and digests bind replay. Recapture after changes to the restore or import environment.

`BeforeItems` and `AfterItems` keep each project, item kind, link, logical name, target path and copy policy. A present file with an empty array had no queried roles. Null means evidence was unavailable or that side lacks an ordinary file. `OtherItemChanges` reports role differences for files whose Git entries stayed the same. The import fingerprint covers the list reported by MSBuild and separately recorded restore files. It cannot prove the whole import closure, generated WPF output, generator dependencies or target-time package additions. Collection is independent of push validation and CI.

### Exporting a version's case bindings

Review both revisions first. In each revision that supports `--export-bindings`, start from a separate fresh Windows checkout at the approved commit. Run `mise run setup` there. If collecting project items too, finish that collection before building the test project. Use the runner built in that specific checkout. Set `$reviewedCommit` to the reviewed full lowercase commit ID.

```powershell
$project = 'tests/STranslate.Plugin.Tts.FishAudio.Tests'
mise exec -- dotnet build $project -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Runner build failed' }
mise exec -- dotnet "$project/bin/Release/net10.0-windows/STranslate.Plugin.Tts.FishAudio.Tests.dll" --export-bindings $reviewedCommit
```

The export verifies the checkout, HEAD, tree, pinned SDK and the Release assembly's compiled revision. It records the runner digest, registered cases in order, partitions, hard and ordering edges, and the modeled direct reads. Named predicates describe open sets of future paths. Negative checks remain recorded even when those paths are absent. Export does not dispatch cases, collect runtime coverage or run a generator.

The printed SHA-256 identifies a private `.scratch/input-evidence/bindings/<digest>.json` file. Transfer its exact bytes from each trusted build. A digest detects changes to those bytes. It does not prove the build was clean or authenticate the author. A DLL built from edited sources at the same commit can carry the same revision. Always rebuild in a fresh checkout. If the older source lacks this command, mark that endpoint unsupported without invoking an unknown option or substituting another revision's runner.

### Registration methods and matrix parameters

The `registered-readers-v2` export adds a `MethodBindings` table to the same runner evidence. Join each `Entries` row to the case by ID. Look up the `Entry` token in this table's `Methods` to see the actual delegate entry point. A null entry means that a single method in the runner module could not be established. Many IDs can share a wrapper. Method tokens and module IDs are local to the exported DLL. Do not compare token values across builds.

For source locations the exporter checks the runner module identity, the adjacent portable PDB's CodeView identity and the SHA-256 of a tracked source document. The physical bytes must also match the commit blob, either directly or after converting CRLF to LF. The blob ID and physical digest remain separate. `Source.Points` are visible sequence points for that method. Hidden points, multiple documents, unmatched sources and unavailable symbols do not produce inferred spans. A wrapper's source does not establish which code its delegate invokes. This step does not expand async state machines, resolve product methods or use absolute paths from debug records as input file locations.

The popup geometry factory supplies the initial locale, theme and DPI through the same typed registration used for execution. `Matrix.Body` identifies the scenario method. Each ordered step describes one width within that case. Its optional `Check` identifies the conditional full-width assertion. A null check says nothing about other assertions during that step. No fixture, diagnostic delegate, proof directory or arbitrary captured fields are exported. These entries describe possible calls. A failure earlier in a scenario can still prevent the assertion from running.

Inspect `Bindings.MethodStatus` and `MethodCoverage` separately from reader changes. A v1 export retains its original registrations and reads, with methods marked `not-recorded`. The comparison does not expand or shrink the formal selection.

### Comparing recorded bindings

Copy each trusted export into the inspecting runner checkout's `.scratch/input-evidence/bindings` directory, keeping the SHA-256 file name and bytes. Use the same endpoint order as the commit arguments. Supply `unsupported` when the reviewed version lacks the export command, or `-` when the evidence was not collected.

```powershell
mise exec -- dotnet $runner --inspect-inputs $baseline $target --bindings $oldBindings $newBindings
mise exec -- dotnet $runner --inspect-inputs $baseline $target $previous --projects $oldProject $newProject - --bindings $oldBindings $newBindings unsupported
```

The optional `--projects` section precedes `--bindings`. Each section needs one entry per endpoint. The inspector reads the named files and committed SDK pins. It never starts an endpoint runner or evaluates a project. Check each side's `Bindings.Status` before interpreting `BindingChanges`. Without two recorded manifests, that comparison is unresolved and its lists are null. The other comparison and project evidence remain independent.

A valid comparison reports added and removed cases, changes to partitions and dependencies, and the relative order of common IDs. `AddedReads` and `RemovedReads` compare the declared path or rule, read type and case ID even if the file bytes are unchanged. Ordinary `Changes[].Readers` continue to describe the running catalog. The `readme-content` declarations use the same seven overview paths and five guide paths as the assertions. A retired path can retain a removal obligation in the rules even when no current assertion reads it. Declarations do not prove actual execution, complete reader coverage or permission to skip tests.

### Changed lines and registered methods

When bindings are requested, each comparison also has a `MethodChanges` section for C# paths. It reads committed blob IDs with a known source location on at least one side. No build, worktree read or execution is needed. A deletion keeps the old IDs. A new file can use the target's own evidence. The two comparisons have separate limits.

For each changed file, inspect both sets of one-based line numbers. A repeated line may have multiple optimal alignments. The inspector keeps the union of all possible edits and marks the ambiguity. It includes every visible method point on a changed line. End columns are exclusive. A point ending at column one stops before that line. `entry` identifies the registered delegate, `body` the declared implementation and `conditional-check` an optional callback at a particular width.

`CandidateIds` combines direct matches on the two sides. Retired IDs can be present. A null list, an unmatched line or a missing source location cannot justify skipping a test. The inspector reports unavailable symbols, unsupported text, input limits and unmapped changes separately. It does not propagate indirect calls, analyze changed branch conditions or prove that a case actually reached a statement. Read the independent repository and resource reader evidence too. These observations do not alter `--list --explain` or the push check.

### Flag generation and direct readers

Committed and worktree comparisons distinguish the development generator from its outputs. A change to `tools/generate-language-flags.cjs` reports `Generation.PotentialOutputs` and `regeneration-unverified`. The inspector never runs `tools:flags`, reads external SVGs or assumes that regeneration occurred. A change to the script alone does not add readers of the three assets. A path addition or removal can still affect repository enumeration.

An actual change to a flag output lists direct reader hints from the running catalog. The language label check asserts the presence of three embedded resources. Only the disk cover fixtures look up `language.png` as a repository file. These declarations come from the individual registrations. The cold construction case does not perform that lookup. Pure executable-bit changes leave the flag reads unchanged.

Two recorded project manifests can also show a changed product `EmbeddedResource` role or declared logical name. Such changes can affect the embedding assertion even when file bytes are unchanged. They do not add disk cover readers. Missing evidence leaves the role comparison unresolved. A current reader declaration cannot establish a historical registration, a completed read or the full set of indirect WPF consumers. These hints do not alter execution.

### Inspecting uncommitted inputs

After building the Release runner, use the DLL in the checkout you want to inspect. Keep the result in memory or outside that checkout. Saving it as a new untracked file inside the checkout changes the next observation.

```powershell
$runner = 'tests/STranslate.Plugin.Tts.FishAudio.Tests/bin/Release/net10.0-windows/STranslate.Plugin.Tts.FishAudio.Tests.dll'
$sample = mise exec -- dotnet $runner --inspect-inputs --worktree | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw $sample.Status }
$replay = @($sample.Replay)
mise exec -- dotnet $runner @replay
```

`Current.Staged` compares HEAD to the index. `Current.Working` compares tracked working files to the index. `Current.Untracked` includes new files visible under Git's standard ignore rules. A file staged and edited again appears in both comparisons. A staged deletion and an untracked replacement at the same path remain separate. Renames keep the removed and added paths. Project manifests for committed trees do not describe this snapshot.

The runner streams working files twice to check stability. It records relative paths, modes and Git IDs where available, raw SHA-256 digests and partial reader hints. It does not save file bodies or patches. Paths and digests can still be sensitive. The working fingerprint includes all tracked working bytes, even recognized CRLF and mixed LF/CRLF checkouts of LF blobs. Only a complete match to the indexed blob after allowed conversion suppresses a working difference. The comparison respects `-text` and keeps unrecognized transformations visible as differences. Ignored untracked files are outside this observation.

Replay with the same runner verifies HEAD and all three fingerprints. A successful match reports `current`. A mismatch reports `stale`, lists `ChangedLayers` and preserves the original replay arguments. Changes observed during capture report `unstable`. Unavailable evidence, including a conflicted or hidden index entry, intent to add, a link or an ambiguous name, reports `unresolved`. The unresolved result names the failed stage without printing Git diagnostics or file data. These failure states exit with code 1. The two reads cannot provide an atomic filesystem snapshot. This optional inspection does not alter test selection or produce push receipts.

### Inspecting ignored files on request

Run this separate command at the root of the checkout that contains the built Release runner. Supply one literal repository-relative file or directory using forward slashes. An ignored file can still be a build input. For instance, a file under `Languages` may be copied to the output even if Git ignores its extension.

```powershell
$runner = 'tests/STranslate.Plugin.Tts.FishAudio.Tests/bin/Release/net10.0-windows/STranslate.Plugin.Tts.FishAudio.Tests.dll'
$sample = mise exec -- dotnet $runner --inspect-inputs --ignored $relativePath | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw $sample.Status }
$replay = @($sample.Replay)
mise exec -- dotnet $runner @replay
```

Choose a narrow scope you are willing to inspect. A directory includes descendants. The runner checks names and directory metadata, asks Git for ignored untracked members and hashes only the matching ordinary files. Keep the JSON private. It records the requested scope, relative names and fingerprints. The output excludes bodies, tracked files and non-ignored files. Paths outside the chosen scope remain unchecked. An empty list describes only the requested scope. No project evaluation runs.

Replay binds the original file or directory kind, HEAD, membership and raw bytes. A file replaced by a directory expires the replay before the runner inspects any descendants. An unsafe path, link, nested checkout or inaccessible file leaves the result unresolved. Use a local Windows checkout with ordinary paths and an unredirected Git index. Whole-repository requests and wildcard patterns are rejected. This command does not change default inspection, test selection, packaging or push requirements.

### Local quick feedback

For a short development pass, create a local full Release report once with the pinned SDK. Use an unused report path outside build outputs. Keep its generation directory when present. Pass the report explicitly on later runs. The runner never searches for private history.

```text
mise run test -- --all --results .scratch/full.json
mise run test -- --quick .scratch/full.json
mise run test -- --quick .scratch/full.json --case popup.keyboard-state/run --results .scratch/attempt.json
mise run test -- --quick .scratch/full.json --quick-failed .scratch/attempt.json
mise exec -- dotnet run --project tests/STranslate.Plugin.Tts.FishAudio.Tests -c Release -- --quick .scratch/full.json --list --explain
```

The baseline must be a successful local full run with recorded case times. An unfiltered conservative affected run covering the full catalog also qualifies. Use only reports from the same project. Filtered, incomplete, replay, CI and quick reports are ineligible. If history is missing or unusable, supply a fresh full report or run a specific case without quick selection.

The runner includes every new ID, every ID that moved partitions, and unchanged core IDs previously below 250 milliseconds. A historical aggregate does not provide timings for its new leaves. Explicit cases and groups add targets. The ordinary dependency rules add required cases and retain order among selected cases. Listing uses the same plan without executing it. An empty plan fails. The report stores the baseline run ID without its path.

If the previous attempt had unfinished cases, the optional `--quick-failed` report contributes failures, timeouts, blocked and interrupted cases. A renamed or split case follows its registered aliases. An unmapped unfinished ID or an entirely successful report produces a selection error. Both input paths stay private. No previous pass counts toward a current result.

Selected native partitions run first in their usual order, preserving their internal first-use constraints. Within core, explicit targets, failures and timeouts run first. New, moved and other unfinished cases follow, then the remaining fast cases. Selected predecessors move forward as needed. Use `--list --explain` to see the planned stage and dispatch position in catalog order. Input blocks or a child failure can prevent later cases from running. The report keeps catalog order and records the actual outcomes.

Timings only guide local feedback. Slow or unchanged cases can still be affected by edits. Do not combine quick selection with partitions, affected selection, all cases, smoke scheduling or failure recovery. A quick pass never authorizes a push or replaces a CI partition. Use `--rerun-failed` separately for recovery with source and build change checks. Keep the normal verification commands for push and CI.

### Local parallel evaluation

Use `mise run test -- --all --parallel --results .scratch/parallel.json` from a source checkout for an experimental full Release run. Use a fresh report path under `.scratch`. Omit `--parallel` to use the standard serial schedule.

After one build and package verification, one supervisor starts core alongside the native partitions. The native partitions keep their usual sequence. At most two partition children are active. Tests that exercise process isolation can still create descendants. The supervisor writes one report in catalog order, including separate child request IDs and a shared elapsed time. A local case failure permits the other partition to continue. Cancellation and shared report failures stop dispatch and trigger bounded child cleanup. After an interruption, inspect the latest durable outcomes. An incomplete run never passes.

Do not combine this option with selection filters, quick feedback, recovery or CI. Parallel reports cannot authorize a push, serve as timing history or satisfy a CI partition. Normal verification is still required. The [2026-12-21 evaluation](../evidences/runner-2026-12-21/README.md) records elapsed times, memory samples and failure controls on one VM.

### Runner selection and recovery

Use `--list --explain` on the direct runner to inspect the plan without executing a case. For example, from the repository root after setup, run the following command.

```text
mise exec -- dotnet run --project tests/STranslate.Plugin.Tts.FishAudio.Tests -c Release -- --list --explain --case popup.keyboard-state/run --case popup.search-adjustment/native/overlay-ownership
```

When an unresolved input already requires every case, the analyzer reports the first cause of that expansion. It may stop before evaluating other paths. The explanation therefore describes the selection decision rather than an exhaustive list of all file readers.

Plain `--list` retains the two columns for ID and partition. `--explain` requires `--list` and appends four tab-separated fields with comma-separated values. A case with required fixtures also appends `input` with its ordered, comma-separated keys. Listing opens no fixture.

| Field | Meaning |
| --- | --- |
| `because` | Direct reasons such as explicit selection, an impact rule, recovery of an incomplete case or expansion to full coverage |
| `requires` | Owners that must run before this case and are included transitively |
| `required-by` | Selected consumers that directly require this owner, including when that owner was also selected independently |
| `after` | Already selected owners that must precede this case without pulling additional cases into the plan |

The [case graph](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/RegressionCaseGraph.cs) accepts only distinct predecessors earlier in the same partition. The graph rejects missing owners, cycles and cross-partition dependencies before execution. The default child order follows the catalog. The optional local smoke order preserves every declared edge. The example places the selected Search case before keyboard first use. Selecting keyboard alone leaves its `after` field empty. The ink, glyph, compact numeric and native clear checks likewise retain first-use order when co-selected. These order constraints do not require an earlier assertion to pass. A child still stops at its first failure. If the parent can verify a failure boundary as described below, it removes the confirmed prefix and records every direct failed or blocked prerequisite in `blockedBy` on the affected `not-run` rows. Only `Requires` propagates a block. An earlier prerequisite in the same pending batch runs before its consumer. An `After` edge never requires another case to pass.

For a local affected run, `mise run check -- --smoke-first` gives explicit smoke owners priority. To preview the same selection, pass `--affected --smoke-first --list --explain` to the runner. The list and report retain catalog order. The explanation adds `stage` and a one-based planned `dispatch` position. The report records the selected `smokeIds`. Input checks precede the first dispatch. Blocked cases remain in the report without being executed.

The first eligible check loads missing streaming configuration in memory. It runs early only when already selected. Only explicitly marked core cases without an input, hard prerequisite or order constraint can move. Both sides of the process boundary independently compute the same stable order. The remaining core cases and all native partitions retain their original relative order. Each successful partition still uses one child. Failure handling follows the same verified boundary and hard prerequisites as an ordinary run. Explicit partition and recovery modes, legacy selectors, push verification and CI do not accept this local option.

The direct runner supports `--list`, `--all`, `--group`, `--case`, `--partition`, `--results`, `--affected`, `--base` and `--rerun-failed`. Unknown selectors and unexplained empty selections fail. The former version-specific SDK case ID resolves to `repository.contract/plugin-sdk-version` for selectors and report recovery. Explicit compatibility aliases expand former aggregate IDs to their current registered leaves for case/group selection and unfinished-report recovery, preserving catalog order and deduplication. Aliases are not additional default cases and do not synthesize leaf passes from a previous aggregate pass. Legacy focused entry points for active scenarios retain their existing proof-output argument meanings. Run reports record source/configuration, selection reasons, per-case outcomes and monotonic durations; interrupted or unexecuted coverage cannot be reported as passed. Reports stay in ignored local workflow state by default. CI continues to execute the full regression catalog for each validation commit.

Native matrix descriptors expose existing independently dispatched owners as stable cases, retaining their original catalog slots and order. The Like aggregate alias excludes its earlier standalone template invocation; input and Search aliases exclude separate core diagnostic cases. A legacy focused wrapper traverses the same callbacks and parameters. The [card contract](voice-browsing-and-preview.md#creation-dates-and-card-rows) owns static-versus-behavior coverage; metadata creation never constructs a view, starts a Dispatcher or changes resources.

For the [read-only slider labels](settings-and-model-policy.md#numeric-sliders), `--numeric-display-tests` covers geometry and interactions. The compact geometry alias remains active. `--settings-input-tests wheel` checks that sliders and labels leave wheel input available to the page, and `--settings-input-tests tooltip` covers native drag feedback. [DD-071](../adr/current/DD-071.md) retires the inline editor, hover gate and unit alignment scenarios, including the `numeric.bottom/run` alias. Retired selectors and report IDs cannot stand in for the current coverage.

## Regression process isolation

One freshly built runner supervises the selected `core`, `native-settings`, `native-input`, `native-popups` and `native-cards` children serially. Logical groups remain finer than these process boundaries. Each child independently verifies the requested order and uses its own shared STA when needed. It never rebuilds. Voice-card ink remains before numeric DPI geometry in `native-settings`, and Search remains before native keyboard state in `native-popups`. Each new process has its own cold first use. A legacy selector runs its unchanged delegate and optional group/proof argument in one supervised child, retaining its original mixed-scenario order.

The [document inputs](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/DocumentFixture.cs) are shared by the release command and translation checks. Both need the seven project overviews. Only the translation check needs the five user guides. Each document resolves under the runner's own repository root. A same-named file higher up cannot satisfy it. The legacy locale selector reads from this same root and retains its aggregate result.

Before dispatch the parent opens each required document once per partition, validates the file handle and holds it against writes and deletion. Each child receives only the ordered, distinct input keys and digests for its current cases. It checks the bytes against those digests before decoding the text. A missing overview blocks both selected readers. A missing guide blocks only translation. Each consumer reports the first unavailable input in declaration order. Independent work such as the managed entrypoint check can still run. Restore the inputs before retrying unfinished work. A readable document with incorrect text still runs its original assertions.

An affected comparison containing only regular `100644` content edits to the two registered MP3 samples selects the corresponding decoder cases and any hard prerequisites. The ordinary tone selects two cases and the variable-bit-rate tone selects one. Multiple edits to the same path across two push comparisons share a reason. Use `--affected --list --explain` to inspect `mp3-tone-content` or `mp3-vbr-content`.

The [fixture reader map](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/PlaybackFixtureReaders.cs) checks the actual delegate bindings against the reviewed owners. Missing, additional, duplicated or rebound owners invalidate narrowing. Update this boundary whenever introducing a reader or changing fixture delivery. A mixture with other paths, file creation, removal, alias or mode changes retains the existing conservative rules. Earlier dirty scopes require fresh coverage. Release build, fixture validation, push identity and CI requirements still apply.

The truncated-frame check first decodes the complete sample with a fake decompressor and requires at least two frames. Cutting the last three bytes must leave a decodable prefix and remove exactly one frame before the expected finish error can count. The backpressure check requires a frame header and a complete first frame. An exceptionally short sample that agrees with the build can therefore fail each assertion independently. Unexpected decoder exceptions still follow the existing process boundary. Changes to the MP3 decoder or its streaming audio contracts retain five synthetic framing controls. These controls do not read the MP3 files.

The two MP3 samples are explicit execution inputs. The truncated-frame and backpressure checks read the ordinary tone. The split-frame check reads the variable-bit-rate tone. The oversized ID3 case uses an inline header and remains independent. Use `--list --explain` to see the input key. Listing and binding export inspect the same registrations without opening the copied files.

Before dispatch the supervisor verifies only selected MP3 fixtures. It compares each copied output with the build reference embedded in the test runner and with the checkout source when present. This works without Git. Only the test assembly contains the reference copies. The parent holds read leases across attempts and sends each child only the required keys and digests. The child checks the bytes it actually supplies to the decoder. The legacy `--streaming-output-tests` selector performs this check inside its original per-method action guard. It still reports a single aggregate failure and stops at the first error. Only catalog executions report per-case input blocks.

A missing, unreadable or mismatched fixture leaves its consumers `not-run` with an `inputBlock` reason. The parent continues independent work, returns failure and retains the blocked cases for explicit recovery. A mismatch means the input is unsuitable for verification. It does not establish a defect in the decoder.

An independently owned root action receives a monotonic timestamp before Dispatcher queueing or invocation of a non-STA owner. The child installs its context in the actual callback and keeps it across awaits, off-STA continuations, nested dispatch and cleanup. Completion is published only from that callback's final unwind. The parent warns at twenty seconds and continues waiting; at 120 seconds it permanently records a hard timeout. Entry, nested calls, phases and cleanup cannot renew that deadline. Process startup and initial Dispatcher startup each have their own 120-second guard. Independent non-STA playback methods use the same root ownership when invoked directly or through the legacy aggregate. Non-STA work and gaps between roots are bounded without applying a single deadline to a long multi-action suite. Functional timing assertions remain independent.

Failure diagnostics have at most ten seconds in total for scheduling, observing the same task, draining output and reporting. Output cannot renew the allowance; a blocked writer can remain incomplete, and subsequent writes retire. The parent monitors outside the STA, drains stdout and stderr independently, and terminates the failed child process tree within the bounded failure handling. No action is retried or replaced. Other selected process groups continue, with confirmed passes retained and remaining coverage explicitly not-run.

The parent owns the merged versioned report. A completion event names a uniquely indexed immutable snapshot containing the matching request/run, exact selected IDs and partition, source/build identity and consistent completed prefix. The parent reads those snapshots while the child runs. The child publishes its canonical manifest once, without overwriting an existing path, after its final immutable snapshot; it never replaces a live manifest. The parent reads that canonical manifest only after confirmed exit, when it must agree with the final immutable snapshot. This avoids Windows sharing conflicts from repeated file replacements. EOF, an old file, exit zero, missing completion or mismatched evidence cannot pass. Hard expiry remains the primary timeout even when late completion, a late owned fault or a pipe fault also arrives; later cases cannot become reusable passes from the polluted group. Protocol records use fixed safe stages, case IDs and monotonic timestamps through a writer captured before tests can redirect the global console; private proof arguments and arbitrary exception messages are excluded. Rationale: [DD-066](../adr/current/DD-066.md).

An observed terminal failure is immutable even when a later snapshot claims success. The child keeps the original exception type. Under normal execution it only marks an exception directly created by a shared assertion helper. Event numbers count attempted writes, so a missing group of action events cannot certify a failure boundary. This internal boundary requires the matching runner module, request, available source identity, completed action and case events, unchanged failure snapshot, final snapshot and canonical results, normal pipe closure and exit code 1. Recovery from partial evidence cannot grant it. Timeouts, cancellation and missing evidence always prevent continuation. Outside local quick core execution, an unrelated exception of the same type also stays ineligible. Before dispatching the remaining independent cases, the supervisor checks that report projection succeeded and recaptures the original source identity. Each subsequent child verifies the runner module and source again. It starts with fresh process and STA state. A cold run does not establish that the original warm state was preserved. Previously started cases retain their request IDs and never run again in this invocation. Repeated verified failures shrink the remaining set each time. Without the required evidence, the rest of that partition stays unfinished. Other partitions keep their original order.

Local `--quick` core cases also allow a separately marked, exact `InvalidOperationException` without an inner exception to end a failed child. Only the child that caught the exception can supply this marker. The parent requires the same evidence described above before starting an independent suffix. This confirms where the callback ended. It does not identify the cause of the failure. Derived or wrapped exceptions do not qualify. A continued run with any failure still exits unsuccessfully. The extension does not apply to native partitions, affected checks, ordinary recovery, CI or push verification.

The parent preserves each failure and exits unsuccessfully even if later cases pass. An explicit `--rerun-failed` includes failed and unfinished cases and selects their hard prerequisites as usual. A blocked row is never a pass. A successful CI partition still needs a single complete child request and manifest.

Parent report updates also flush a new immutable generation before updating the requested JSON path. The requested path remains a readable best-effort projection; a sharing/access failure of that projection cannot fail a test or discard its durable outcome. The report reader validates the projection against its same-run generation and resolves the latest committed generation, rejecting tampering, identity mismatches and malformed latest data. If projection identity cannot be validated because it is unreadable, recovery expands conservatively instead of authorizing selective reuse. Schema-1 standalone reports remain readable with their original conservative source-recovery rules. Preserve the JSON and generation sidecar together when retaining interrupted-run evidence; a copied standalone JSON cannot establish newer unprojected coverage. Console output supplies concise live progress independently of report readers. The final summary includes every failed/timed-out case with its safe exception type, fixed stage and action ordinal, plus explicit failed and not-run counts.

## Validation and publication

[Validation](../../.github/workflows/validation.yml) runs on pull requests, including title edits, pushes to main and reusable workflow calls. Independent read-only jobs audit maintained NuGet dependency graphs and validate actual submitted commit subjects plus the PR title. Every new validation commit also runs the complete five-partition regression matrix: `core`, `native-settings`, `native-input`, `native-popups` and `native-cards`. Each Windows job checks out the exact validation SHA and freshly builds the runner with the fixed SDK. The matrix allows all five partitions to run concurrently. With fail-fast disabled, a failed partition leaves the other jobs running so they can collect their evidence. CI does not use affected selection, prior-commit results or downloaded binaries to skip regression work.

The original `build-test-package` check remains an always-scheduled aggregate. It requires successful audit, commit and matrix results, then checks all five complete partition reports against a freshly built current catalog and source/build identity. Missing, duplicate, extra, reordered or wrongly partitioned cases, failed/cancelled/skipped jobs, incomplete outcomes and incoherent parent/child evidence cannot pass. Verification reads metadata and evidence only; it does not execute case delegates. After the gate passes, a new Release build inspects the actual package and runs the unchanged offline API probe, release-tool self-tests and package canonicalization. These behavioral checks require neither a Fish Audio key nor a physical sound card; dependency restoration/auditing has its separate NuGet boundary.

A producer explicitly records its GitHub repository, workflow run, attempt, job key and partition in the parent report and child records. The schema-1 field is optional for existing local reports, and internal fake runner calls do not borrow ambient CI identity. CI requires the stamp and physically present identity/result fields, the initial/canonical-referenced/latest parent generations, and matching final child canonical/snapshot records. A valid stale canonical projection may resolve to its authenticated latest complete generation. Runtime observations remain recorded; the gate binds source, configuration and SDK rather than inventing cross-attempt runtime equality.

Each attempt uploads a separate byte-preserving evidence bundle named with the validation SHA, workflow run, attempt and partition, retained for thirty days without overwrite. The collector copies the requested JSON, initial/referenced/highest committed generations and child canonical/highest snapshots after process exit. Intermediate generation gaps are supported. It never replaces source files, manufactures a missing projection, chooses the newest parseable older record, or includes private request arguments and temporary writes. A malformed highest record or generation name remains a failure, rather than being cleaned into apparent success.

For a rerun of the same commit and workflow run, the aggregate uses the latest actual job/artifact attempt **for each partition**, not only the gate's attempt and not the latest successful result. Completed siblings can retain earlier reports; missing, corrupt or failed newest evidence cannot fall back to an older success, and failed prefixes are never combined into casewise success. A complete paginated jobs snapshot with `filter=all` and authenticated UTC start fences for every workflow attempt establishes execution ownership. Actions can expose cached siblings with new job IDs and advertised attempts: reuse requires the complete successful execution to finish strictly before that attempt and exactly match a unique earlier execution's controlled name, head, runner, timestamps and ordered steps. A new failed/unfinished execution, altered metadata or ambiguous history cannot alias old success. Artifact attempts remain unchanged and participate in the latest-attempt check. Artifact download addresses the exact workflow run and keeps attempt directories separate. A gate-only rerun may reuse the five latest complete partition reports. A new commit starts all five partitions again. The reusable release caller grants the gate's read-only Actions capability; publication retains its separate contents-write boundary. Rationale: [DD-068](../adr/current/DD-068.md).

The separate [CodeQL workflow](../../.github/workflows/codeql.yml) analyzes C# and Actions for PR/main and scheduled runs. C# extraction builds the plugin, executable regressions, build tool, API probe and release tool with .NET 10 on Windows, then verifies representative source entries in its database archive. Actions analysis needs no build. These are declared workflow contracts; successful actual runs and initial scan findings must be reviewed before their emitted contexts become required under [repository governance](../policies/repository-governance.md).

[Release](../../.github/workflows/dotnet.yml) admits only new, nondeleted, nonforced annotated canonical stable `vM.m.p` pushes, without prerelease/build/fourth-component aliases. The [release tool](../../tools/FishAudioRelease/README.md) verifies Int32 component bounds, original pushed and remote tag objects, peeled commit, event/checkout identity, main ancestry and exact source/packaged manifest versions. STranslate 2.0.10's upgrade parser and marketplace URL construction motivate stable-only admission. The workflow reuses complete Validation at the tagged commit. The aggregate exports the unique `ci:package-artifact` name for that SHA, run and attempt. Only the tag workflow's publish job may use `ci:publish`. It checks the workflow reference and job identity, compiles the release tool before the token-bearing step, and consumes the verified artifact without rebuilding the plugin. Ordinary PR/main runs do not publish.

For a release validation, the freshly built SPKG is canonicalized by sorting its entries, fixing ZIP timestamps/attributes and using no compression, preserving every entry name and uncompressed byte. This makes container metadata independent of build time/order; it does not normalize or rebuild the payload. Unsafe, duplicate and case-colliding names fail. The canonical package is verified before artifact upload. Its unique name includes the verified SHA, run ID and validation attempt and flows through reusable workflow outputs; publication-only reruns consume the original successful validation output instead of guessing the current attempt's name. Uncompressed containers can be larger than SDK-produced compressed packages.

For a push payload that supplies only the peeled commit, the validation and publication processes use the annotation SHA recorded for that exact tag before the push. An event carrying the annotation SHA supplies it directly. The local annotation and its peeled commit must agree with the resulting identities. The publisher rechecks the remote annotation at the release write boundaries. [Tag admission policy](../policies/releases.md#tag-triggered-publication)

The publisher downloads that exact artifact and does not rebuild or transform it. It generates English `What's Changed` scaffolding around the unique matching dated Changelog body, optionally retains generated contributor bullets and links the latest published stable comparison. Fenced fake headings, duplicate/invalid dates and empty changes fail. It creates or resumes a matching draft, verifies uploaded package bytes while draft, rechecks remote tag identity and only then publishes stable with the exact tag title. Already-published matching reruns verify classification, package bytes and tag identity before skipping unchanged. Failures never delete releases or tags. Only publication has contents-write permission and uses the built-in token; same-tag runs queue.

The [API probe](../../tools/FishAudioProbe/README.md) self-tests exercise free-model/deadline guards, redaction and bounded evidence capture through local fixtures. The release helper self-tests use fake Git/GitHub/HTTP boundaries for notes, event admission, transaction order, package identity/canonicalization, reruns and token redirect isolation. See [DD-063](../adr/current/DD-063.md#v120-publication-record) for the actual v1.2.0 publication.

The [release policy](../policies/releases.md) owns changelog editing and publication procedures: Unreleased contains cumulative net changes from the latest verified published stable release, under canonical English category headings with Chinese prose; published historical sections remain intact. No automatic version bump or release date is inferred. Checks cover the final intended state under the [verification policy](../policies/verification.md).

Verification: [build command suite](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Repository/BuildCommandSuite.cs), [repository contract suite](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Repository/RepositoryContractSuite.cs), [release-tool tests](../../tools/FishAudioRelease/SelfTest.cs). Rationale: [DD-023](../adr/current/DD-023.md), [historical DD-028](../adr/history/DD-028.md), [DD-042](../adr/current/DD-042.md), [DD-043](../adr/current/DD-043.md), [DD-063](../adr/current/DD-063.md) and [DD-064](../adr/current/DD-064.md).
