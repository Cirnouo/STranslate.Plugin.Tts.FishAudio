namespace FishAudioBuild;

internal sealed class BuildPipeline(RepositoryLayout repo, IProcessRunner processes, Action? cleanup = null)
{
    private readonly Action _clean = cleanup ?? (() => ArtifactCleaner.Clean(repo, false));

    internal async Task<int> RunAsync(BuildOptions options)
    {
        ArtifactCleaner.GuardReports(repo, options.Selection);
        if (!options.Clean) _clean();
        var result = -1;
        try
        {
            result = await BuildAndTestAsync(options);
            return result;
        }
        finally
        {
            if (options.Clean)
            {
                try { _clean(); }
                catch (Exception ex) when (result != 0)
                {
                    ReportCleanupFailure(ex);
                }
            }
        }
    }

    private static void ReportCleanupFailure(Exception failure)
    {
        try { Console.Error.WriteLine($"Secondary cleanup failure ({failure.GetType().Name})."); }
        catch (IOException) { /* A closed diagnostic stream must not replace the primary failure. */ }
    }

    private async Task<int> BuildAndTestAsync(BuildOptions options)
    {
        var project = RepositoryLayout.Projects[0];
        var configuration = options.Configuration;
        var folder = $".artifacts/{configuration}";
        var candidate = repo.OwnedPath($"{folder}/plugins/{RepositoryLayout.Package}");
        if (File.Exists(candidate)) File.Delete(candidate);
        var build = await processes.RunAsync("dotnet", ["build", project, "-c", configuration]);
        if (build.ExitCode != 0) return build.ExitCode;
        if (configuration == "Debug")
        {
            var pack = await processes.RunAsync("dotnet", ["build", project, "-c", configuration, "-t:PackageAsSpkg"]);
            if (pack.ExitCode != 0) return pack.ExitCode;
        }

        var resolved = await processes.RunAsync("dotnet", ["msbuild", project, "-getProperty:OutputPath",
            $"-p:Configuration={configuration}"], capture: true);
        if (resolved.ExitCode != 0) return resolved.ExitCode;
        var output = repo.OwnedPath(folder);
        var actual = Path.TrimEndingDirectorySeparator(Path.GetFullPath(resolved.Output.Trim(), repo.At(RepositoryLayout.Plugin)));
        if (!actual.Equals(output, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected MSBuild output directory.");
        var packages = repo.OwnedPath($"{folder}/plugins");
        candidate = repo.OwnedPath($"{folder}/plugins/{RepositoryLayout.Package}");
        if (!File.Exists(candidate) || Directory.GetFiles(packages, "*.spkg").Length != 1)
            throw new InvalidDataException("Expected exactly one freshly built plugin package.");
        var destination = repo.OwnedPath(RepositoryLayout.Package);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(candidate, temporary);
            PackageVerifier.Verify(temporary, output, repo.At(RepositoryLayout.Plugin));
            if (!File.ReadAllBytes(repo.At($"{RepositoryLayout.Plugin}/plugin.json")).AsSpan()
                .SequenceEqual(File.ReadAllBytes(Path.Combine(output, "plugin.json"))))
                throw new InvalidDataException("Built manifest differs from the checkout.");
            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception ex) { ReportCleanupFailure(ex); }
            throw;
        }

        Console.WriteLine($"Verified {configuration} package against this build: {RepositoryLayout.Package}");
        if (!options.Test) return 0;
        return (await processes.RunAsync("dotnet", ["run", "--project", RepositoryLayout.Projects[1],
            "-c", configuration, "--", .. options.Selection])).ExitCode;
    }
}
