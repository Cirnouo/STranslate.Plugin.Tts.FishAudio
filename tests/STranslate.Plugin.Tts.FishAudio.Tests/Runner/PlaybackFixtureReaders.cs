internal static class PlaybackFixtureReaders
{
    // A content edit can affect only the decoder delegates bound to this
    // fixture. Keep a separate reviewed boundary so a lost or new registration
    // cannot silently authorize a smaller scope.
    internal static RegressionDependency[]? ForContentEdits(IReadOnlyList<RegressionCase> registry, RegressionChange[] files)
    {
        if (files.Length == 0) return null;
        var tone = PlaybackFixture.Tone;
        var variable = PlaybackFixture.Variable;
        if (!files.All(file => file.IsRegularEdit && (file.Path == tone.SourcePath || file.Path == variable.SourcePath)))
            return null;

        const string prefix = "playback.streaming/";
        var approved = new Dictionary<string, PlaybackFixture>(StringComparer.Ordinal)
        {
            [prefix + "mp3-truncated-final-frame"] = tone,
            [prefix + "mp3-frame-backpressure"] = tone,
            [prefix + "mp3-split-frames-and-vbr-metadata"] = variable
        };
        var remaining = new HashSet<string>(approved.Keys, StringComparer.Ordinal);
        foreach (var item in registry)
        {
            // Delegate.Target only describes the final invocation in a multicast delegate.
            if (item.Run.GetInvocationList().Length != 1) return Unresolved();
            var actual = PlaybackFixture.For(item);
            if (!approved.TryGetValue(item.Id, out var expected) && actual is null) continue;
            if (actual != expected || item.Partition != "core" || !remaining.Remove(item.Id)) return Unresolved();
        }
        if (remaining.Count != 0) return Unresolved();

        var readers = Declarations(registry).ToArray();
        return files.Select(file => file.Path).Distinct(StringComparer.Ordinal).Select(path =>
            new RegressionDependency(path == tone.SourcePath ? "mp3-tone-content" : "mp3-vbr-content", [],
                readers.Where(reader => reader.Subject == path).Select(reader => reader.CaseId).ToArray())).ToArray();

        static RegressionDependency[] Unresolved() => [new("unverified-fixture-readers", [], [])];
    }

    internal static IEnumerable<(string Subject, string CaseId)> Declarations(IEnumerable<RegressionCase> registry)
    {
        foreach (var item in registry)
            if (PlaybackFixture.For(item) is { } input)
                yield return (input.SourcePath, item.Id);
    }
}
