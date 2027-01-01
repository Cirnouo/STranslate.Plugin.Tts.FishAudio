namespace FishAudioBuild;

internal static class RegressionCommands
{
    internal static async Task<int> RunAsync(string command, RepositoryLayout repo, IProcessRunner processes, CancellationToken cancellation)
    {
        var temp = Environment.GetEnvironmentVariable("RUNNER_TEMP");
        if (string.IsNullOrWhiteSpace(temp) || !Path.IsPathFullyQualified(temp))
            throw new InvalidDataException("Missing CI temporary directory.");
        var history = Path.Combine(temp, "regression-job-attempts.json");
        if (command == "ci:job-attempts")
        {
            await RegressionJobAttempts.CaptureAsync(history, cancellation);
            return 0;
        }

        var collectCoverage = CoverageCommand.CollectOnPush();
        var instrument = command == "ci:regression" && collectCoverage;
        string? reportDirectory = null;
        string? evidenceDirectory = null;
        string[] arguments;
        if (command == "ci:verify-reports")
        {
            arguments = ["--verify-reports", Path.Combine(temp, "regression-reports"), "--job-attempts", history];
            if (collectCoverage) arguments = [.. arguments, "--coverage-output", Path.Combine(temp, "verified-coverage")];
        }
        else
        {
            var partition = Environment.GetEnvironmentVariable("REGRESSION_PARTITION");
            if (partition is not ("core" or "native-settings" or "native-input" or "native-popups" or "native-cards"))
                throw new InvalidDataException("Unknown regression partition.");
            reportDirectory = Path.Combine(temp, "reports", partition);
            evidenceDirectory = Path.Combine(temp, "regression-evidence", partition);
            var report = Path.Combine(reportDirectory, "report.json");
            arguments = command == "ci:collect-evidence"
                ? ["--collect-evidence", report, evidenceDirectory]
                : ["--all", "--partition", partition, "--results", report];
        }

        var project = RepositoryLayout.Projects[1];
        if (command != "ci:collect-evidence")
        {
            var sdk = await SetupCommand.VerifySdkAsync(repo, processes);
            if (sdk != 0) return sdk;
            string[] properties = instrument ? CoverageCommand.BuildProperties : [];
            var build = await processes.RunAsync("dotnet", ["build", project, "-c", "Release", "--no-incremental", .. properties]);
            if (build.ExitCode != 0) return build.ExitCode;
        }
        if (instrument)
            return await CoverageCommand.RunPartitionAsync(repo, processes, project, arguments, reportDirectory!);

        var result = await processes.RunAsync("dotnet", ["run", "--project", project, "-c", "Release", "--no-build", "--", .. arguments]);
        if (result.ExitCode == 0 && command == "ci:collect-evidence" && collectCoverage)
        {
            var coverage = Path.Combine(reportDirectory!, CoverageCommand.ReportName);
            if (File.Exists(coverage)) File.Copy(coverage, Path.Combine(evidenceDirectory!, CoverageCommand.ReportName));
        }
        return result.ExitCode;
    }
}
