namespace FishAudioBuild;

// This command runs in a fresh, isolated checkout. The push hook independently
// matches the receipt to Git's actual update and a new observation of main.
internal sealed class PushCheck(RepositoryLayout repo, IProcessRunner processes)
{
    internal async Task<int> RunAsync(string[] args, CancellationToken cancellation)
    {
        if (args is not [var head, var main, var previous, var attempt] ||
            head.Length is not (40 or 64) || !IsId(head) || !IsId(main) || !IsId(previous) ||
            attempt.Length != 32 || !attempt.All(char.IsAsciiHexDigitLower))
            throw new ArgumentException("Expected full head, main and previous object IDs and a fresh 32-digit hex attempt ID.");

        bool IsId(string id) => id.Length == head.Length && id.All(char.IsAsciiHexDigitLower);

        var folder = $".scratch/push/{attempt}";
        if (Path.Exists(repo.OwnedPath(folder))) throw new InvalidOperationException("Push attempt already exists.");
        Directory.CreateDirectory(repo.OwnedPath(folder));
        using var claim = new FileStream(repo.OwnedPath($"{folder}/claim"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var report = repo.OwnedPath($"{folder}/run.json");
        var input = await InspectAsync();
        var result = await new BuildPipeline(repo, processes).RunAsync(new("Release", false, true,
            ["--check-push", head, input.Tree, input.Baseline, previous, "--results", report]));
        if (result != 0) return result;
        if (!File.Exists(report) || await InspectAsync() != input)
            throw new InvalidDataException("Push input or evidence changed during verification.");

        var receipt = $"fish-push-v1 {attempt} {input.Ref} {head} {input.Tree} {main} {input.Baseline} {previous}\n";
        var pending = repo.OwnedPath($"{folder}/pending");
        await using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(receipt), cancellation);
        cancellation.ThrowIfCancellationRequested();
        File.Move(pending, repo.OwnedPath($"{folder}/verified"));
        Console.WriteLine($"Verified push input. Keep {folder}/verified with this attempt's evidence.");
        return 0;

        async Task<(string Ref, string Tree, string Baseline)> InspectAsync()
        {
            var branch = await Git("symbolic-ref", "--quiet", "HEAD");
            if (!branch.StartsWith("refs/heads/", StringComparison.Ordinal) ||
                branch.Equals("refs/heads/main", StringComparison.OrdinalIgnoreCase) ||
                branch.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('/' or '.' or '-' or '_')) ||
                await Git("rev-parse", "--is-shallow-repository") != "false" || await Git("replace", "-l") != "" ||
                await Git("rev-parse", "--verify", "HEAD") != head ||
                await Git("rev-parse", "--verify", main + "^{commit}") != main ||
                await Git("status", "--porcelain=v1", "-z", "--untracked-files=all", "--ignore-submodules=none") != "")
                throw new InvalidDataException("Expected a clean, complete checkout of the requested push branch.");
            var files = (await Git("ls-files", "-v", "-z")).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (files.Length == 0 || files.Any(file => !file.StartsWith("H ", StringComparison.Ordinal)))
                throw new InvalidDataException("Push checks do not support hidden or unresolved index entries.");
            var tree = await Git("rev-parse", "--verify", "HEAD^{tree}");
            var baseline = await Git("merge-base", "--all", head, main);
            if (!IsId(tree) || !IsId(baseline) || previous == head ||
                (previous.Any(c => c != '0') && await Git("merge-base", "--all", head, previous) != previous))
                throw new InvalidDataException("Expected a unique base and a new branch or fast-forward update.");
            return (branch, tree, baseline);
        }

        async Task<string> Git(params string[] arguments)
        {
            var command = await processes.RunAsync("git", arguments, capture: true);
            if (command.ExitCode != 0) throw new InvalidDataException("Could not verify the push checkout.");
            return command.Output.TrimEnd('\r', '\n');
        }
    }
}
