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

    internal static IEnumerable<ReaderBinding> Declarations() => [Paths, Text, Sources, Settings, State];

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
        var split = Array.IndexOf(args, "--projects");
        var count = split < 0 ? args.Length : split;
        if (root is null || count is not (3 or 4) || args[0] != "--inspect-inputs" ||
            (split >= 0 && args.Length != count * 2)) throw new InvalidDataException();
        var top = await RegressionSource.ReadGitObjectsAsync(root, ["rev-parse", "--show-toplevel"]);
        if (top is null || !string.Equals(Path.GetFullPath(System.Text.Encoding.UTF8.GetString(top).TrimEnd('\r', '\n')),
            Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        var baseline = await RegressionTree.ReadAsync(root, args[1]);
        var target = await RegressionTree.ReadAsync(root, args[2]);
        var previous = count == 4 ? await RegressionTree.ReadAsync(root, args[3]) : null;
        var location = new RepositoryLayout(root);
        ProjectInputEvidence? Load(int index, RegressionTree endpoint) =>
            split < 0 ? null : ProjectInputEvidence.Load(location, args[split + index], endpoint);
        // Complete all reads before emitting the document. Missing evidence stays local to its endpoint.
        await output.WriteLineAsync(Describe(baseline, target, previous, registry, Load(1, baseline), Load(2, target),
            previous is null ? null : Load(3, previous)));
        return 0;
    }

    internal static string Describe(RegressionTree baseline, RegressionTree target, RegressionTree? previous,
        IReadOnlyList<RegressionCase> registry, ProjectInputEvidence? baselineEvidence = null,
        ProjectInputEvidence? targetEvidence = null, ProjectInputEvidence? previousEvidence = null)
    {
        var catalog = registry.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);

        object Explain(RegressionTreeChange change, ProjectInputEvidence? evidence)
        {
            var special = change.Before is { Kind: not "file" } || change.After is { Kind: not "file" };
            var beforeItems = change.Before?.Kind == "file" ? evidence?.For(change.Path) : null;
            var afterItems = change.After?.Kind == "file" ? targetEvidence?.For(change.Path) : null;
            var known = Readers(change, FlagInputs.EmbeddingChanged(change.Path, beforeItems, afterItems)).ToArray();
            var unresolved = special ? "non-regular-input" : known.Length == 0 ? "no-modeled-reader" :
                known.Any(reader => !catalog.Contains(reader.CaseId)) ? "missing-case" : null;
            return new
            {
                change.Path, change.Before, change.After,
                BeforeItems = beforeItems, AfterItems = afterItems, Generation = FlagInputs.Generator(change),
                Readers = known.Select(reader => new
                {
                    reader.CaseId, reader.Read, Registered = catalog.Contains(reader.CaseId)
                }),
                Unresolved = unresolved
            };
        }

        object Compare(RegressionTree before, ProjectInputEvidence? evidence)
        {
            var changes = before.Compare(target).ToArray();
            var paths = changes.Select(change => change.Path).ToHashSet(StringComparer.Ordinal);
            return new
            {
                before.Commit, before.Tree, before.Count,
                Evidence = evidence?.Summary(),
                Changes = changes.Select(change => Explain(change, evidence)),
                // An edit to project rules can change roles of unchanged files.
                OtherItemChanges = evidence?.Manifest is null || targetEvidence?.Manifest is null ? null :
                    evidence.ChangedRoles(targetEvidence).Where(path => !paths.Contains(path))
                        .Select(path => new
                        {
                            Path = path, BeforeItems = evidence.For(path), AfterItems = targetEvidence.For(path),
                            Readers = FlagInputs.RoleReaders(path, evidence.For(path)!, targetEvidence.For(path)!)
                                .Select(reader => new { reader.CaseId, reader.Read, Registered = catalog.Contains(reader.CaseId) })
                        })
            };
        }

        string[] replay = previous is null
            ? ["--inspect-inputs", baseline.Commit, target.Commit]
            : ["--inspect-inputs", baseline.Commit, target.Commit, previous.Commit];
        if (targetEvidence is not null)
        {
            replay = [.. replay, "--projects", baselineEvidence!.Digest, targetEvidence.Digest];
            if (previous is not null) replay = [.. replay, previousEvidence!.Digest];
        }
        return JsonSerializer.Serialize(new
        {
            Observation = "committed-path-readers-v2",
            Scope = "partial", ReaderScope = "running-catalog",
            Replay = replay,
            ProjectScope = targetEvidence is null ? "not-requested" : "recorded-evaluation-only",
            NotEvaluated = new[] { "worktree", "complete-import-closure", "regeneration", "historical-case-bindings", "other-readers", "execution" },
            Target = new { target.Commit, target.Tree, target.Count, Evidence = targetEvidence?.Summary() },
            Baseline = Compare(baseline, baselineEvidence),
            Previous = previous is null ? null : Compare(previous, previousEvidence)
        });
    }
}
