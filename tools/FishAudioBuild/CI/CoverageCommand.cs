using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FishAudioBuild;

internal static class CoverageCommand
{
    internal static async Task<int> RunAsync(RepositoryLayout repo, IProcessRunner processes, bool ci)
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

        string? githubOutput = null;
        string? artifact = null;
        if (ci)
        {
            githubOutput = Environment.GetEnvironmentVariable("GITHUB_OUTPUT");
            if (Environment.GetEnvironmentVariable("GITHUB_REF") != "refs/heads/main" ||
                Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME") is not ("push" or "workflow_dispatch") ||
                Environment.GetEnvironmentVariable("GITHUB_SHA") != commit ||
                !Regex.IsMatch(commit, @"\A[a-f0-9]{40}\z") ||
                string.IsNullOrWhiteSpace(githubOutput) || !Path.IsPathFullyQualified(githubOutput) ||
                !long.TryParse(Environment.GetEnvironmentVariable("GITHUB_RUN_ID"), NumberStyles.None, CultureInfo.InvariantCulture, out var runId) || runId <= 0 ||
                !int.TryParse(Environment.GetEnvironmentVariable("GITHUB_RUN_ATTEMPT"), NumberStyles.None, CultureInfo.InvariantCulture, out var attempt) || attempt <= 0)
                throw new InvalidDataException("Invalid coverage workflow identity.");
            artifact = $"coverage-{commit}-{runId}-{attempt}";
        }

        var relative = $".scratch/coverage/{Guid.NewGuid():N}";
        var output = repo.OwnedPath(relative);
        var binaries = Path.Combine(output, "bin");
        var results = Path.Combine(output, "regression.json");
        var rawReport = Path.Combine(output, "raw.cobertura.xml");

        var build = await processes.RunAsync("dotnet", ["build", RepositoryLayout.Projects[1], "-c", "Release", "--no-incremental",
            "--artifacts-path", Path.Combine(output, "build"), "--output", binaries,
            "-p:DebugType=portable", "-p:DebugSymbols=true", "-p:EnableAutoPackage=false"]);
        if (build.ExitCode != 0) return build.ExitCode;
        var runner = Path.Combine(binaries, RepositoryLayout.Runner + ".exe");
        var listing = await processes.RunAsync(runner, ["--all", "--list"], capture: true);
        if (listing.ExitCode != 0) return listing.ExitCode;
        var catalog = listing.Output.Split('\n', StringSplitOptions.TrimEntries).Where(line => line.Contains('\t')).ToArray();
        if (catalog.Length == 0) throw new InvalidDataException("No regression cases were listed for coverage.");

        // Keep the native profiler DLL path independent of the checkout depth.
        var tools = Directory.CreateTempSubdirectory("fish-cov-");
        try
        {
            var install = await processes.RunAsync("dotnet", ["tool", "install", "dotnet-coverage", "--version", "18.12.0", "--tool-path", tools.FullName]);
            if (install.ExitCode != 0) return install.ExitCode;
            Environment.SetEnvironmentVariable("DOTNET_COVERAGE_TELEMETRY_OPTOUT", "1");
            var collect = await processes.RunAsync(Path.Combine(tools.FullName, "dotnet-coverage.exe"),
                ["collect", "--settings", repo.At("tools/coverage-settings.xml"), "--output", rawReport,
                    "--output-format", "cobertura", runner, "--all", "--results", results]);
            if (collect.ExitCode != 0) return collect.ExitCode;
        }
        finally
        {
            try { tools.Delete(recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("Could not clean up the temporary coverage tool.");
            }
        }

        VerifyReport(results, catalog, commit, sdk, ci);
        var tracked = await processes.RunAsync("git", ["ls-files", "-z", "--", $"{RepositoryLayout.Plugin}/*.cs"], capture: true);
        if (tracked.ExitCode != 0) return tracked.ExitCode;
        var report = relative + "/coverage.cobertura.xml";
        ExportReport(rawReport, repo.At(report), repo.Root, tracked.Output);
        Console.WriteLine($"Coverage report: {report}");
        if (githubOutput is not null) File.AppendAllText(githubOutput, $"report={report}\nartifact={artifact}\n");
        return 0;
    }

    private static void VerifyReport(string path, string[] catalog, string commit, string? sdk, bool ci)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var report = document.RootElement;
        var source = report.GetProperty("source");
        var invocation = report.GetProperty("invocation").EnumerateArray().Select(argument => argument.GetString());
        if (report.GetProperty("schemaVersion").GetInt32() != 1 || report.GetProperty("configuration").GetString() != "Release" ||
            report.GetProperty("sdk").GetString() != sdk || !source.GetProperty("available").GetBoolean() ||
            source.GetProperty("commit").GetString() != commit || (ci && source.GetProperty("dirty").GetBoolean()) ||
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
