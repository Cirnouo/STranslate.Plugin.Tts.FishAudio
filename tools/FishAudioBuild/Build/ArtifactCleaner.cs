namespace FishAudioBuild;

internal static class ArtifactCleaner
{
    private static string[] Directories(RepositoryLayout repo, bool all)
    {
        var projects = new List<string> { "", RepositoryLayout.Plugin + "/", $"tests/{RepositoryLayout.Runner}/" };
        if (all) projects.AddRange(RepositoryLayout.Tools.Select(name => $"tools/{name}/"));
        return projects.SelectMany(prefix => new[] { prefix + "bin", prefix + "obj" })
            .Append(".artifacts").Append(RepositoryLayout.Plugin + "/.artifacts")
            .Select(repo.OwnedPath).ToArray();
    }

    internal static void GuardReports(RepositoryLayout repo, string[] selection)
    {
        var paths = Directories(repo, false);
        for (var i = 0; i < selection.Length; i++)
        {
            if (selection[i] is not ("--results" or "--rerun-failed" or "--quick" or "--quick-failed")) continue;
            var report = repo.At(selection[++i]);
            if (paths.Any(path => report.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                report.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Store regression reports outside cleanup directories.");
        }
    }

    internal static void Clean(RepositoryLayout repo, bool all)
    {
        var paths = Directories(repo, all);
        if (paths.Any(path => AppContext.BaseDirectory.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Start the build tool with --artifacts-path outside the cleanup directories.");

        foreach (var path in paths)
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }
}
