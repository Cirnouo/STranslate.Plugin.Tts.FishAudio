namespace FishAudioBuild;

internal static class ArtifactCleaner
{
    internal static void Clean(RepositoryLayout repo, bool all)
    {
        var projects = new List<string> { "", RepositoryLayout.Plugin + "/", $"tests/{RepositoryLayout.Runner}/" };
        if (all) projects.AddRange(RepositoryLayout.Tools.Select(name => $"tools/{name}/"));
        var paths = projects.SelectMany(prefix => new[] { prefix + "bin", prefix + "obj" })
            .Append(".artifacts").Append(RepositoryLayout.Plugin + "/.artifacts")
            .Select(repo.OwnedPath).ToArray();

        if (paths.Any(path => AppContext.BaseDirectory.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Start the build tool with --artifacts-path outside the cleanup directories.");

        foreach (var path in paths)
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }
}
