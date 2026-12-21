using System.Text.Json;
using FishAudioBuild;

internal sealed record RegressionInputReader(string CaseId, string Read);

// These are the path and content reads of the running test catalog. They can
// identify consumers of a removal even if the destination has no such file.
internal static class RegressionInputObservation
{
    private const string Entrypoints = "repository.ci/managed-entrypoints";
    private const string Storage = "settings.storage/production-uses-settings-store-for-context-storage";
    private const string RemovedState = "repository.architecture/api-key-validation-state-was-removed";
    private const string Product = "STranslate.Plugin.Tts.FishAudio/";

    // These predicates represent open sets of future paths. Version their
    // subjects when changing the membership or content checks below.
    private static readonly ReaderBinding Paths = new("rule", "managed-membership-v1", "git-path", Entrypoints);
    private static readonly ReaderBinding Text = new("rule", "managed-text-v1", "file-content", Entrypoints);
    private static readonly ReaderBinding Sources = new("rule", "storage-sources-v1", "recursive-source-read", Storage);
    private static readonly ReaderBinding Settings = new("path", Product + "Settings.cs", "must-be-absent", Storage);
    private static readonly ReaderBinding State = new("path", Product + "ApiKeyValidationState.cs", "must-be-absent", RemovedState);

    internal static readonly ReaderBinding SdkPin = new("path", "global.json", "committed-sdk-pin", "runner.contracts/binding-cli");

    internal const string DocumentRead = "readme-content";
    private static readonly ReaderBinding[] Readmes = ReadmeBindings().ToArray();

    // Follow the lists used by the assertions. Historical locations belong
    // only to the rules for removals, not to the running catalog.
    private static IEnumerable<ReaderBinding> ReadmeBindings()
    {
        const string translations = "repository.presentation/translated-readmes-match-current-source-and-control-names";
        foreach (var path in RepositoryContractSuite.ProjectReadmePaths)
        {
            yield return new("path", path, DocumentRead, "repository.contract/release-build-uses-single-release-switch");
            yield return new("path", path, DocumentRead, translations);
        }
        foreach (var name in PresentationContractSuite.GuideLocales.Keys)
            yield return new("path", "docs/user-guide/" + name, DocumentRead, translations);
    }

    internal static IEnumerable<ReaderBinding> Declarations() => [Paths, Text, Sources, Settings, State, SdkPin, .. Readmes];

    internal static IEnumerable<RegressionInputReader> Readers(RegressionTreeChange change, bool embeddingChanged = false)
    {
        var path = change.Path;
        // A type transition keeps the known readers on the ordinary side.
        var before = change.Before?.Kind == "file" ? change.Before : null;
        var after = change.After?.Kind == "file" ? change.After : null;
        if (before is null && after is null) yield break;
        var membership = before is null || after is null;
        var bytes = before?.ObjectId != after?.ObjectId;
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (!path.StartsWith("docs/evidences/", StringComparison.Ordinal))
        {
            if (membership) yield return Paths.Reader;
            if (bytes && ReadsEntrypointText(path, extension)) yield return Text.Reader;
        }

        foreach (var reader in FlagInputs.Readers(change, embeddingChanged)) yield return reader;
        if (bytes)
        {
            foreach (var reader in PlaybackFixtureReaders.For(path, contentChanged: true)) yield return reader;
            foreach (var readme in Readmes)
                if (readme.Subject == path) yield return readme.Reader;
        }
        if (!path.StartsWith(Product, StringComparison.OrdinalIgnoreCase)) yield break;
        if (bytes && extension == ".cs" && Path.GetFileName(path) != "SettingsStore.cs")
            yield return Sources.Reader;
        if (membership && path.Equals(Settings.Subject, StringComparison.OrdinalIgnoreCase))
            yield return Settings.Reader;
        if (membership && path.Equals(State.Subject, StringComparison.OrdinalIgnoreCase))
            yield return State.Reader;
    }

    private static bool ReadsEntrypointText(string path, string extension) =>
        path == "mise.toml" || extension is ".csproj" or ".props" or ".targets" ||
        (path.StartsWith(".github/workflows/", StringComparison.Ordinal) && extension is ".yml" or ".yaml") ||
        (extension == ".cs" && (path.StartsWith("tools/", StringComparison.Ordinal) ||
            path.StartsWith("tests/", StringComparison.Ordinal)) &&
            !path.EndsWith("/ToolingContractSuite.cs", StringComparison.Ordinal));

    internal static async Task<int> RunAsync(string[] args, string? root, IReadOnlyList<RegressionCase> registry, TextWriter output)
    {
        if (root is null) throw new InvalidDataException();
        var options = InspectionOptions.Parse(args);
        var top = await RegressionSource.ReadGitObjectsAsync(root, ["rev-parse", "--show-toplevel"]);
        if (top is null || !string.Equals(Path.GetFullPath(System.Text.Encoding.UTF8.GetString(top).TrimEnd('\r', '\n')),
            Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        var baseline = await RegressionTree.ReadAsync(root, args[1]);
        var target = await RegressionTree.ReadAsync(root, args[2]);
        var previous = options.Endpoints == 3 ? await RegressionTree.ReadAsync(root, args[3]) : null;
        var location = new RepositoryLayout(root);
        ProjectInputEvidence? Load(int index, RegressionTree endpoint) =>
            options.Projects is null ? null : ProjectInputEvidence.Load(location, options.Projects[index], endpoint);
        // Complete all reads before emitting the document. Missing evidence stays local to its endpoint.
        var left = await options.LoadBindingsAsync(location, 0, baseline);
        var right = await options.LoadBindingsAsync(location, 1, target);
        var prior = previous is null ? null : await options.LoadBindingsAsync(location, 2, previous);
        var baselineMethods = left is null || right is null ? null :
            await new MethodInspection(root).CompareAsync(baseline, target, left, right);
        var previousMethods = previous is null || prior is null || right is null ? null :
            await new MethodInspection(root).CompareAsync(previous, target, prior, right);
        var selection = options.CompareSelection ? await CommittedImpact.ReadAsync(root, baseline, target) : null;
        await output.WriteLineAsync(Describe(baseline, target, previous, registry, Load(0, baseline), Load(1, target),
            previous is null ? null : Load(2, previous), left, right, prior, baselineMethods, previousMethods, selection));
        return 0;
    }

    private sealed record Reader(string CaseId, string Read, bool Registered);
    private sealed record FileInput(string Path, RegressionTreeEntry? Before, RegressionTreeEntry? After,
        ProjectRole[]? BeforeItems, ProjectRole[]? AfterItems, FlagGeneration? Generation, Reader[] Readers, string? Unresolved);
    private sealed record RoleInput(string Path, ProjectRole[] BeforeItems, ProjectRole[] AfterItems, Reader[] Readers);
    private sealed record Comparison(string Commit, string Tree, int Count, object? Evidence, object? Bindings,
        MethodImpact? MethodChanges, BindingDelta? BindingChanges, FileInput[] Changes, RoleInput[]? OtherItemChanges);

    internal static string Describe(RegressionTree baseline, RegressionTree target, RegressionTree? previous,
        IReadOnlyList<RegressionCase> registry, ProjectInputEvidence? baselineEvidence = null,
        ProjectInputEvidence? targetEvidence = null, ProjectInputEvidence? previousEvidence = null,
        BindingEvidence? baselineBindings = null, BindingEvidence? targetBindings = null, BindingEvidence? previousBindings = null,
        MethodImpact? baselineMethods = null, MethodImpact? previousMethods = null, RegressionChanges? selection = null)
    {
        var catalog = registry.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);

        Reader DescribeReader(RegressionInputReader reader) => new(reader.CaseId, reader.Read, catalog.Contains(reader.CaseId));

        FileInput Explain(RegressionTreeChange change, ProjectInputEvidence? evidence)
        {
            var special = change.Before is { Kind: not "file" } || change.After is { Kind: not "file" };
            var beforeItems = change.Before?.Kind == "file" ? evidence?.For(change.Path) : null;
            var afterItems = change.After?.Kind == "file" ? targetEvidence?.For(change.Path) : null;
            var known = Readers(change, FlagInputs.EmbeddingChanged(change.Path, beforeItems, afterItems)).ToList();
            if (change.Before?.ObjectId == change.After?.ObjectId)
                known.AddRange(PlaybackFixtureReaders.For(change.Path, false, beforeItems, afterItems));
            // This contract reads the committed SDK pin, never a working copy.
            if (change.Path == SdkPin.Subject && (change.Before?.Kind == "file" || change.After?.Kind == "file") &&
                (special || change.Before?.ObjectId != change.After?.ObjectId)) known.Add(SdkPin.Reader);
            var unresolved = special ? "non-regular-input" : known.Count == 0 ? "no-modeled-reader" :
                known.Any(reader => !catalog.Contains(reader.CaseId)) ? "missing-case" : null;
            return new(change.Path, change.Before, change.After, beforeItems, afterItems, FlagInputs.Generator(change),
                known.Select(DescribeReader).ToArray(), unresolved);
        }

        Comparison Compare(RegressionTree before, ProjectInputEvidence? evidence, BindingEvidence? bindings, MethodImpact? methods)
        {
            var changes = before.Compare(target).ToArray();
            var paths = changes.Select(change => change.Path).ToHashSet(StringComparer.Ordinal);
            // An edit to project rules can change roles of unchanged files.
            var other = evidence?.Manifest is null || targetEvidence?.Manifest is null ? null :
                evidence.ChangedRoles(targetEvidence).Where(path => !paths.Contains(path)).Select(path =>
                {
                    var old = evidence.For(path)!;
                    var next = targetEvidence.For(path)!;
                    var readers = FlagInputs.RoleReaders(path, old, next)
                        .Concat(PlaybackFixtureReaders.For(path, false, old, next));
                    return new RoleInput(path, old, next, readers.Select(DescribeReader).ToArray());
                }).ToArray();
            return new(before.Commit, before.Tree, before.Count, evidence?.Summary(), bindings?.Summary(), methods,
                bindings is null || targetBindings is null ? null : BindingDelta.Compare(bindings, targetBindings),
                changes.Select(change => Explain(change, evidence)).ToArray(), other);
        }

        string[] replay = previous is null
            ? ["--inspect-inputs", baseline.Commit, target.Commit]
            : ["--inspect-inputs", baseline.Commit, target.Commit, previous.Commit];
        if (targetEvidence is not null)
        {
            replay = [.. replay, "--projects", baselineEvidence!.Digest, targetEvidence.Digest];
            if (previous is not null) replay = [.. replay, previousEvidence!.Digest];
        }
        if (targetBindings is not null)
        {
            replay = [.. replay, "--bindings", baselineBindings!.Digest, targetBindings.Digest];
            if (previous is not null) replay = [.. replay, previousBindings!.Digest];
        }
        var first = Compare(baseline, baselineEvidence, baselineBindings, baselineMethods);
        var inputs = new
        {
            Observation = targetBindings is null ? "committed-path-readers-v2" : "committed-path-readers-v3",
            Scope = "partial", ReaderScope = "running-catalog",
            Replay = replay,
            ProjectScope = targetEvidence is null ? "not-requested" : "recorded-evaluation-only",
            BindingScope = targetBindings is null ? "not-requested" : "recorded-declarations-only",
            NotEvaluated = targetBindings is null
                ? new[] { "worktree", "complete-import-closure", "regeneration", "historical-case-bindings", "other-readers", "execution" }
                : new[] { "worktree", "complete-import-closure", "regeneration", "other-readers", "execution" },
            Target = new { target.Commit, target.Tree, target.Count, Evidence = targetEvidence?.Summary(), Bindings = targetBindings?.Summary() },
            Baseline = first,
            Previous = previous is null ? null : Compare(previous, previousEvidence, previousBindings, previousMethods)
        };
        if (selection is null) return JsonSerializer.Serialize(inputs);
        if (previous is not null || selection.BaseCommit != baseline.Commit) throw new InvalidDataException();
        var changedPaths = baseline.Compare(target).ToDictionary(change => change.Path, StringComparer.Ordinal);
        var readers = first.Changes.SelectMany(change => change.Readers)
            .Concat((first.OtherItemChanges ?? []).SelectMany(change => change.Readers));
        return JsonSerializer.Serialize(new
        {
            Observation = "frozen-selection-v1", Scope = "partial",
            Replay = replay.Append("--compare-selection"), Inputs = inputs,
            Comparison = SelectionComparison.Describe(registry, selection, readers.Select(reader => reader.CaseId),
                first.BindingChanges, first.MethodChanges, SelectionComparison.MatchPaths(baselineBindings, changedPaths),
                SelectionComparison.MatchPaths(targetBindings, changedPaths))
        });
    }
}
