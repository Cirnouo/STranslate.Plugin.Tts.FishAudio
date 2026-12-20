using System.Text.Json;

internal sealed record RegressionInputReader(string CaseId, string Read);

// These are the path and content reads of the running test catalog. They can
// identify consumers of a removal even if the destination has no such file.
internal static class RegressionInputObservation
{
    private const string Entrypoints = "repository.ci/managed-entrypoints";
    private const string Storage = "settings.storage/production-uses-settings-store-for-context-storage";
    private const string RemovedState = "repository.architecture/api-key-validation-state-was-removed";
    private const string Product = "STranslate.Plugin.Tts.FishAudio/";

    internal static IEnumerable<RegressionInputReader> Readers(RegressionTreeChange change)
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
            if (membership) yield return new(Entrypoints, "git-path");
            if (bytes && ReadsEntrypointText(path, extension)) yield return new(Entrypoints, "file-content");
        }

        if (!path.StartsWith(Product, StringComparison.OrdinalIgnoreCase)) yield break;
        if (bytes && extension == ".cs" && Path.GetFileName(path) != "SettingsStore.cs")
            yield return new(Storage, "recursive-source-read");
        if (membership && path.Equals(Product + "Settings.cs", StringComparison.OrdinalIgnoreCase))
            yield return new(Storage, "must-be-absent");
        if (membership && path.Equals(Product + "ApiKeyValidationState.cs", StringComparison.OrdinalIgnoreCase))
            yield return new(RemovedState, "must-be-absent");
    }

    private static bool ReadsEntrypointText(string path, string extension) =>
        path == "mise.toml" || extension is ".csproj" or ".props" or ".targets" ||
        (path.StartsWith(".github/workflows/", StringComparison.Ordinal) && extension is ".yml" or ".yaml") ||
        (extension == ".cs" && (path.StartsWith("tools/", StringComparison.Ordinal) ||
            path.StartsWith("tests/", StringComparison.Ordinal)) &&
            !path.EndsWith("/ToolingContractSuite.cs", StringComparison.Ordinal));

    internal static async Task<int> RunAsync(string[] args, string? root, IReadOnlyList<RegressionCase> registry, TextWriter output)
    {
        if (root is null || args is not (["--inspect-inputs", _, _] or ["--inspect-inputs", _, _, _]))
            throw new InvalidDataException();
        var top = await RegressionSource.ReadGitObjectsAsync(root, ["rev-parse", "--show-toplevel"]);
        if (top is null || !string.Equals(Path.GetFullPath(System.Text.Encoding.UTF8.GetString(top).TrimEnd('\r', '\n')),
            Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        var baseline = await RegressionTree.ReadAsync(root, args[1]);
        var target = await RegressionTree.ReadAsync(root, args[2]);
        var previous = args.Length == 4 ? await RegressionTree.ReadAsync(root, args[3]) : null;
        // A failed read must never leave a successful partial document.
        await output.WriteLineAsync(Describe(baseline, target, previous, registry));
        return 0;
    }

    internal static string Describe(RegressionTree baseline, RegressionTree target, RegressionTree? previous,
        IReadOnlyList<RegressionCase> registry)
    {
        var catalog = registry.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);

        object Explain(RegressionTreeChange change)
        {
            var special = change.Before is { Kind: not "file" } || change.After is { Kind: not "file" };
            var known = Readers(change).ToArray();
            var unresolved = special ? "non-regular-input" : known.Length == 0 ? "no-modeled-reader" :
                known.Any(reader => !catalog.Contains(reader.CaseId)) ? "missing-case" : null;
            return new
            {
                change.Path, change.Before, change.After,
                Readers = known.Select(reader => new
                {
                    reader.CaseId, reader.Read, Registered = catalog.Contains(reader.CaseId)
                }),
                Unresolved = unresolved
            };
        }

        object Compare(RegressionTree before) => new
        {
            before.Commit, before.Tree, before.Count,
            Changes = before.Compare(target).Select(Explain)
        };

        string[] replay = previous is null
            ? ["--inspect-inputs", baseline.Commit, target.Commit]
            : ["--inspect-inputs", baseline.Commit, target.Commit, previous.Commit];
        return JsonSerializer.Serialize(new
        {
            Observation = "committed-path-readers-v1",
            Scope = "partial",
            Replay = replay,
            NotEvaluated = new[] { "worktree", "project-items", "generated-inputs", "other-readers", "execution" },
            Target = new { target.Commit, target.Tree, target.Count },
            Baseline = Compare(baseline),
            Previous = previous is null ? null : Compare(previous)
        });
    }
}
