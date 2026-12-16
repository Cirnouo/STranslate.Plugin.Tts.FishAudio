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

        string[] arguments;
        if (command == "ci:verify-reports")
            arguments = ["--verify-reports", Path.Combine(temp, "regression-reports"), "--job-attempts", history];
        else
        {
            var partition = Environment.GetEnvironmentVariable("REGRESSION_PARTITION");
            if (partition is not ("core" or "native-settings" or "native-input" or "native-popups" or "native-cards"))
                throw new InvalidDataException("Unknown regression partition.");
            var report = Path.Combine(temp, "reports", partition, "report.json");
            arguments = command == "ci:collect-evidence"
                ? ["--collect-evidence", report, Path.Combine(temp, "regression-evidence", partition)]
                : ["--all", "--partition", partition, "--results", report];
        }

        var project = RepositoryLayout.Projects[1];
        if (command != "ci:collect-evidence")
        {
            var sdk = await SetupCommand.VerifySdkAsync(repo, processes);
            if (sdk != 0) return sdk;
            var build = await processes.RunAsync("dotnet", ["build", project, "-c", "Release", "--no-incremental"]);
            if (build.ExitCode != 0) return build.ExitCode;
        }
        return (await processes.RunAsync("dotnet", ["run", "--project", project, "-c", "Release", "--no-build", "--", .. arguments])).ExitCode;
    }
}
