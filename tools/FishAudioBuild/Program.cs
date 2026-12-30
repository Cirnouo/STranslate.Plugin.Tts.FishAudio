using FishAudioBuild;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    var repo = RepositoryLayout.Current();
    var processes = new ProcessRunner(repo, cancellation.Token);
    switch (args)
    {
        case ["ci:regression" or "ci:collect-evidence" or "ci:job-attempts" or "ci:verify-reports"]:
            return await RegressionCommands.RunAsync(args[0], repo, processes, cancellation.Token);
        case ["test:coverage" or "ci:coverage"]:
            return await CoverageCommand.RunAsync(repo, processes, ci: args[0] == "ci:coverage");
        case ["ci:audit" or "ci:codeql-build"]:
            return await ValidationCommands.ProjectsAsync(processes, audit: args[0] == "ci:audit");
        case ["ci:package-artifact"]:
            PackageArtifact.Write(Environment.GetEnvironmentVariable);
            return 0;
        case ["ci:commits"]:
            return await ValidationCommands.CommitsAsync(processes, Environment.GetEnvironmentVariable);
        case ["ci:codeql-verify"]:
            ValidationCommands.VerifyExtraction(Environment.GetEnvironmentVariable("CODEQL_DATABASE_ROOT"));
            return 0;
        case ["setup"]:
            return await SetupCommand.RunAsync(repo, processes);
        case ["clean" or "clean:all"]:
            ArtifactCleaner.Clean(repo, args[0] == "clean:all");
            return 0;
        case ["build" or "build:release" or "test" or "check", ..]:
            return await new BuildPipeline(repo, processes).RunAsync(BuildOptions.Parse(args[0], args[1..]));
        case ["test:list"]:
            return (await processes.RunAsync("dotnet", ["run", "--project", RepositoryLayout.Projects[1], "-c", "Release", "--", "--list"])).ExitCode;
        case ["verify:package", ..]:
            string? package = null, output = null;
            for (var i = 1; i < args.Length; i++)
            {
                if (args[i] == "--package" && package is null) package = BuildOptions.Value(args, ref i);
                else if (args[i] == "--against-output" && output is null) output = BuildOptions.Value(args, ref i);
                else throw new ArgumentException("Invalid or duplicate package option.");
            }
            PackageVerifier.Verify(package ?? RepositoryLayout.Package, output);
            Console.WriteLine(output is null ? "Verified package contents only. No build output compared."
                : "Verified package contents against the supplied output.");
            return 0;
        default: throw new ArgumentException("Unknown command or unexpected arguments.");
    }
}
catch (OperationCanceledException) { return 130; }
catch (Exception ex)
{
    Console.Error.WriteLine(ex is ArgumentException or InvalidDataException or InvalidOperationException or PlatformNotSupportedException
        ? ex.Message : $"Build task failed ({ex.GetType().Name}).");
    return 1;
}
