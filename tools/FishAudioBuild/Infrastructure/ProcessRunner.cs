using System.Diagnostics;

namespace FishAudioBuild;

internal sealed record CommandResult(int ExitCode, string Output = "");

internal interface IProcessRunner
{
    Task<CommandResult> RunAsync(string executable, string[] arguments, bool capture = false);
}

internal sealed class ProcessRunner(RepositoryLayout repo, CancellationToken cancellation) : IProcessRunner
{
    public async Task<CommandResult> RunAsync(string executable, string[] arguments, bool capture = false)
    {
        cancellation.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = repo.Root,
            UseShellExecute = false,
            RedirectStandardOutput = capture
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        foreach (var name in new[] { "GITHUB_TOKEN", "GH_TOKEN", "FISH_API_KEY" }) start.Environment.Remove(name);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Child process did not start.");
        // Uncaptured output and errors are inherited so the native runner retains its live progress.
        var output = capture ? process.StandardOutput.ReadToEndAsync() : Task.FromResult("");
        using var registration = cancellation.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* Process already exited. */ }
            catch (System.ComponentModel.Win32Exception) { /* Wait for the original child below. */ }
            catch (AggregateException) { /* Some descendants may already have exited. */ }
        });
        await process.WaitForExitAsync();
        var text = await output;
        cancellation.ThrowIfCancellationRequested();
        return new(process.ExitCode, text);
    }
}
