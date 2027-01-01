using System.Text.Json;
using System.Xml.Linq;

namespace FishAudioBuild;

internal static class CoverageCommand
{
    internal const string ReportName = "coverage.cobertura.xml";
    internal static readonly string[] BuildProperties = ["-p:DebugType=portable", "-p:DebugSymbols=true", "-p:EnableAutoPackage=false"];

    internal static bool CollectOnPush() =>
        Environment.GetEnvironmentVariable("GITHUB_REF") is ("refs/heads/main" or "refs/heads/dev") &&
        Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME") == "push";

    internal static async Task<int> RunAsync(RepositoryLayout repo, IProcessRunner processes)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Coverage requires Windows.");
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("REGRESSION_PARTITION")))
            throw new InvalidOperationException("Clear REGRESSION_PARTITION to collect coverage for the complete catalog.");

        var sdkStatus = await SetupCommand.VerifySdkAsync(repo, processes);
        if (sdkStatus != 0) return sdkStatus;
        using var sdkConfig = JsonDocument.Parse(File.ReadAllBytes(repo.At("global.json")));
        var sdk = sdkConfig.RootElement.GetProperty("sdk").GetProperty("version").GetString();
        var head = await processes.RunAsync("git", ["rev-parse", "HEAD"], capture: true);
        if (head.ExitCode != 0) return head.ExitCode;
        var commit = head.Output.Trim();

        var relative = $".scratch/coverage/{Guid.NewGuid():N}";
        var output = repo.OwnedPath(relative);
        var binaries = Path.Combine(output, "bin");
        var results = Path.Combine(output, "regression.json");
        var rawReport = Path.Combine(output, "raw.cobertura.xml");

        var build = await processes.RunAsync("dotnet", ["build", RepositoryLayout.Projects[1], "-c", "Release", "--no-incremental",
            "--artifacts-path", Path.Combine(output, "build"), "--output", binaries,
            .. BuildProperties]);
        if (build.ExitCode != 0) return build.ExitCode;
        var runner = Path.Combine(binaries, RepositoryLayout.Runner + ".exe");
        var listing = await processes.RunAsync(runner, ["--all", "--list"], capture: true);
        if (listing.ExitCode != 0) return listing.ExitCode;
        var catalog = listing.Output.Split('\n', StringSplitOptions.TrimEntries).Where(line => line.Contains('\t')).ToArray();
        if (catalog.Length == 0) throw new InvalidDataException("No regression cases were listed for coverage.");

        var collected = await CollectAsync(repo, processes, runner, ["--all", "--results", results], rawReport);
        if (collected != 0) return collected;
        VerifyReport(results, catalog, commit, sdk);
        var report = relative + "/" + ReportName;
        var normalized = await NormalizeAsync(repo, processes, rawReport, repo.At(report));
        if (normalized == 0) Console.WriteLine($"Coverage report: {report}");
        return normalized;
    }

    internal static async Task<int> RunPartitionAsync(RepositoryLayout repo, IProcessRunner processes,
        string project, string[] arguments, string reportDirectory)
    {
        var runner = Path.Combine(Path.GetDirectoryName(repo.At(project))!,
            "bin", "Release", "net10.0-windows", RepositoryLayout.Runner + ".exe");
        var rawReport = Path.Combine(reportDirectory, "raw.cobertura.xml");
        var report = Path.Combine(reportDirectory, ReportName);
        if (File.Exists(rawReport) || File.Exists(report))
            throw new InvalidDataException("Coverage output already exists for this regression attempt.");
        var collected = await CollectAsync(repo, processes, runner, arguments, rawReport);
        return collected != 0 ? collected : await NormalizeAsync(repo, processes, rawReport, report);
    }

    private static async Task<int> CollectAsync(RepositoryLayout repo, IProcessRunner processes,
        string runner, string[] arguments, string rawReport)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rawReport)!);
        // Keep the native profiler DLL path independent of the checkout depth.
        var tools = Directory.CreateTempSubdirectory("fish-cov-");
        try
        {
            var install = await processes.RunAsync("dotnet", ["tool", "install", "dotnet-coverage", "--version", "18.12.0", "--tool-path", tools.FullName]);
            if (install.ExitCode != 0) return install.ExitCode;
            Environment.SetEnvironmentVariable("DOTNET_COVERAGE_TELEMETRY_OPTOUT", "1");
            return (await processes.RunAsync(Path.Combine(tools.FullName, "dotnet-coverage.exe"),
                ["collect", "--settings", repo.At("tools/coverage-settings.xml"), "--output", rawReport,
                    "--output-format", "cobertura", runner, .. arguments])).ExitCode;
        }
        finally
        {
            try { tools.Delete(recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("Could not clean up the temporary coverage tool.");
            }
        }
    }

    private static async Task<int> NormalizeAsync(RepositoryLayout repo, IProcessRunner processes, string rawReport, string report)
    {
        var tracked = await processes.RunAsync("git", ["ls-files", "-z", "--", $"{RepositoryLayout.Plugin}/*.cs"], capture: true);
        if (tracked.ExitCode != 0) return tracked.ExitCode;
        ExportReport(rawReport, report, repo.Root, tracked.Output);
        return 0;
    }

    private static void VerifyReport(string path, string[] catalog, string commit, string? sdk)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var report = document.RootElement;
        var source = report.GetProperty("source");
        var invocation = report.GetProperty("invocation").EnumerateArray().Select(argument => argument.GetString());
        if (report.GetProperty("schemaVersion").GetInt32() != 1 || report.GetProperty("configuration").GetString() != "Release" ||
            report.GetProperty("sdk").GetString() != sdk || !source.GetProperty("available").GetBoolean() ||
            source.GetProperty("commit").GetString() != commit ||
            !report.GetProperty("complete").GetBoolean() || !report.GetProperty("finishedUtc").TryGetDateTimeOffset(out _) ||
            !invocation.SequenceEqual(["--all", "--results", "<results>"]))
            throw new InvalidDataException("Coverage requires a complete Release report for the selected checkout and SDK.");

        var cases = report.GetProperty("cases");
        if (cases.GetArrayLength() != catalog.Length)
            throw new InvalidDataException("The regression report does not contain the complete catalog.");
        for (var index = 0; index < catalog.Length; index++)
        {
            var item = cases[index];
            var identity = item.GetProperty("id").GetString() + "\t" + item.GetProperty("partition").GetString();
            if (identity != catalog[index] || item.GetProperty("outcome").GetString() != "passed")
                throw new InvalidDataException("The regression report contains an unexpected or unsuccessful case.");
        }
    }

    private static void ExportReport(string input, string output, string repository, string trackedFiles)
    {
        var document = XDocument.Load(input);
        var coverage = document.Element("coverage");
        if (coverage is null || (long?)coverage.Attribute("lines-covered") is not > 0)
            throw new InvalidDataException("Coverage did not record any executed plugin lines.");
        var classes = coverage.Elements("packages").Elements("package").Elements("classes").Elements("class").ToArray();
        if (classes.Length == 0) throw new InvalidDataException("Coverage did not identify plugin sources.");
        var tracked = trackedFiles.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(path => path, StringComparer.OrdinalIgnoreCase);
        var roots = coverage.Elements("sources").Elements("source")
            .Select(source => Path.GetFullPath(source.Value, repository)).Prepend(repository).ToArray();

        foreach (var type in classes)
        {
            var filename = (string?)type.Attribute("filename");
            if (string.IsNullOrEmpty(filename)) throw new InvalidDataException("Coverage contains a class without a source file.");
            var paths = roots.Select(root => Path.GetRelativePath(repository, Path.GetFullPath(filename, root)).Replace('\\', '/'))
                .Where(tracked.ContainsKey).Select(path => tracked[path]).Distinct(StringComparer.Ordinal).ToArray();
            if (paths.Length != 1) throw new InvalidDataException("Coverage contains an unmapped or ambiguous plugin source file.");
            type.SetAttributeValue("filename", paths[0]);
        }
        coverage.Elements("sources").Remove();
        coverage.AddFirst(new XElement("sources", new XElement("source", ".")));
        document.Save(output);
    }
}
