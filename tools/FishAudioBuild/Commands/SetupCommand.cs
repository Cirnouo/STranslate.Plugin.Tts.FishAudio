using System.Text.Json;

namespace FishAudioBuild;

internal static class SetupCommand
{
    internal static async Task<int> RunAsync(RepositoryLayout repo, IProcessRunner processes)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows is required.");
        var git = await processes.RunAsync("git", ["--version"]);
        if (git.ExitCode != 0) return git.ExitCode;
        var verified = await VerifySdkAsync(repo, processes);
        if (verified != 0) return verified;
        var runtimes = await processes.RunAsync("dotnet", ["--list-runtimes"], true);
        if (runtimes.ExitCode != 0) return runtimes.ExitCode;
        if (!runtimes.Output.Split('\n').Any(line => line.StartsWith("Microsoft.WindowsDesktop.App 10.", StringComparison.Ordinal)))
            throw new InvalidOperationException("The .NET 10 Windows Desktop Runtime is required.");
        foreach (var project in RepositoryLayout.Projects)
        {
            var restore = await processes.RunAsync("dotnet", ["restore", project]);
            if (restore.ExitCode != 0) return restore.ExitCode;
        }
        return 0;
    }

    internal static async Task<int> VerifySdkAsync(RepositoryLayout repo, IProcessRunner processes)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(repo.At("global.json")));
        var version = json.RootElement.GetProperty("sdk").GetProperty("version").GetString();
        var sdk = await processes.RunAsync("dotnet", ["--version"], true);
        if (sdk.ExitCode != 0) return sdk.ExitCode;
        if (sdk.Output.Trim() != version) throw new InvalidOperationException("SDK differs from global.json.");
        Console.WriteLine($".NET SDK {version}");
        return 0;
    }
}
