using FishAudioBuild;

internal sealed record FlagGeneration(string Status, string[] PotentialOutputs);

// These are declarations of the running suites, not a reconstructed
// historical catalog or a claim that every indirect UI consumer is known.
internal static class FlagInputs
{
    internal const string Script = "tools/generate-language-flags.cjs";
    private const string Folder = RepositoryLayout.Plugin + "/Assets/Flags/";
    internal const string Cover = Folder + "language.png";
    internal const string DiskRead = "disk-cover-path";
    internal const string EmbeddedRead = "embedded-flag-assertion";
    private static readonly string[] Outputs = [Folder + "countries.json", Folder + "countries.png", Cover];
    private static readonly Lazy<RegressionInputReader[]> CurrentReaders = new(Collect);

    private static RegressionInputReader[] Collect()
    {
        var readers = new List<RegressionInputReader>();
        VoiceLanguageTagsSuite.CreateCases(observe: readers.Add);
        VoiceCardLayoutSuite.CreateCases(observe: readers.Add);
        return readers.ToArray();
    }

    internal static IEnumerable<ReaderBinding> Declarations()
    {
        foreach (var path in Outputs)
        foreach (var reader in CurrentReaders.Value)
            if (reader.Read == EmbeddedRead || path == Cover && reader.Read == DiskRead)
                yield return new("path", path, reader.Read, reader.CaseId);
    }

    internal static FlagGeneration? Generator(RegressionTreeChange change) =>
        change.Path == Script && DifferentFile(change) ? new("regeneration-unverified", [.. Outputs]) : null;

    internal static IEnumerable<RegressionInputReader> Readers(RegressionTreeChange change, bool embeddingChanged)
    {
        if (!Outputs.Contains(change.Path, StringComparer.Ordinal)) yield break;
        var fileChanged = DifferentFile(change);
        if (!fileChanged && !embeddingChanged) yield break;
        foreach (var reader in CurrentReaders.Value)
        {
            if (reader.Read == EmbeddedRead || fileChanged && change.Path == Cover && reader.Read == DiskRead)
                yield return reader;
        }
    }

    // A mode-only change to an ordinary file leaves all of these reads alone.
    private static bool DifferentFile(RegressionTreeChange change) =>
        (change.Before?.Kind == "file" ? change.Before.ObjectId : null) !=
        (change.After?.Kind == "file" ? change.After.ObjectId : null);

    internal static bool EmbeddingChanged(string path, ProjectRole[]? before, ProjectRole[]? after)
    {
        if (before is null || after is null || !Outputs.Contains(path, StringComparer.Ordinal)) return false;

        static IEnumerable<string> Names(ProjectRole[] items) => items.Where(item =>
            item.Project == RepositoryLayout.Projects[0] && item.Kind == "EmbeddedResource")
            .Select(item => item.LogicalName).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

        return !Names(before).SequenceEqual(Names(after), StringComparer.Ordinal);
    }

    internal static IEnumerable<RegressionInputReader> RoleReaders(string path, ProjectRole[] before, ProjectRole[] after) =>
        Readers(new(path, null, null), EmbeddingChanged(path, before, after));
}
