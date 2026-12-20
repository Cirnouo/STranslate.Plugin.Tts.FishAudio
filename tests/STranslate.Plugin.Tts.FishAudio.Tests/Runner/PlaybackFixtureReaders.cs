using FishAudioBuild;

internal static class PlaybackFixtureReaders
{
    internal const string Read = "verified-audio-fixture";
    private static readonly ReaderBinding[] Current = Declarations(StreamingPlaybackSuite.CreateCases()
        .Select(item => new RegressionCase(item.Id, "core", item.Run))).ToArray();

    internal static IEnumerable<ReaderBinding> Declarations(IEnumerable<RegressionCase> registry)
    {
        foreach (var item in registry)
            if (PlaybackFixture.For(item) is { } input)
                yield return new("path", input.SourcePath, Read, item.Id);
    }

    internal static IEnumerable<RegressionInputReader> For(string path, bool contentChanged,
        ProjectRole[]? before = null, ProjectRole[]? after = null)
    {
        var owners = Current.Where(owner => owner.Subject == path);
        if (!contentChanged && (before is null || after is null || Roles(before).SetEquals(Roles(after)))) yield break;
        foreach (var owner in owners) yield return owner.Reader;

        static HashSet<ProjectRole> Roles(ProjectRole[] roles) => roles.Where(role =>
            role.Project == RepositoryLayout.Projects[1] && role.Kind is "Content" or "EmbeddedResource").ToHashSet();
    }
}
