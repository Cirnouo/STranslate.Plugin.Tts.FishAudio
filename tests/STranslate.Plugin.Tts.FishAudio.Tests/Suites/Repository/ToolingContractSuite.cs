using System.Text.RegularExpressions;
using FishAudioBuild;
using static TestAssertions;

internal static class ToolingContractSuite
{
    internal static void ArtifactIdentity()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        var output = fixture.Repo.At("step-output");
        File.WriteAllText(output, "existing=value\n");
        var sha = new string('a', 40);
        var env = new Dictionary<string, string>
        {
            ["GITHUB_EVENT_NAME"] = "push", ["GITHUB_REF_TYPE"] = "tag", ["GITHUB_SHA"] = sha,
            ["GITHUB_RUN_ID"] = "123", ["GITHUB_RUN_ATTEMPT"] = "2", ["GITHUB_OUTPUT"] = output
        };
        string? Read(string name) => env.GetValueOrDefault(name);
        PackageArtifact.Write(Read);
        var expected = $"existing=value\nname=verified-package-{sha}-123-2\n";
        AssertEqual(expected, File.ReadAllText(output), "Publish exactly the successful validation attempt name");
        foreach (var (key, value) in new[] { ("GITHUB_EVENT_NAME", "pull_request"), ("GITHUB_REF_TYPE", "branch"),
            ("GITHUB_SHA", sha + "\nname=bad"), ("GITHUB_RUN_ID", "0"), ("GITHUB_RUN_ATTEMPT", "-1"), ("GITHUB_OUTPUT", "") })
        {
            try { PackageArtifact.Write(name => name == key ? value : Read(name)); }
            catch (InvalidDataException)
            {
                AssertEqual(expected, File.ReadAllText(output), "An invalid context cannot change the previous output");
                continue;
            }
            throw new InvalidOperationException("Unexpected validation identity accepted.");
        }
    }

    // A new file can replace an earlier listing between capture and dispatch.
    // Verify the file actually opened before inspecting any of its text.
    private static StreamReader CheckedReader(string path)
    {
        var file = new FileInfo(path);
        var input = file.OpenRead();
        try
        {
            RegressionFile.VerifyHandle(file, input);
            return new StreamReader(input);
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    private static IEnumerable<string> CheckedLines(string path)
    {
        using var reader = CheckedReader(path);
        while (reader.ReadLine() is { } line) yield return line;
    }

    internal static async Task EntrypointsAsync()
    {
        var repo = new RepositoryLayout(RegressionSource.FindSourceRoot()!);
        var listing = await new ProcessRunner(repo, CancellationToken.None).RunAsync("git",
            ["ls-files", "--cached", "--others", "--exclude-standard", "-z"], true);
        AssertEqual(0, listing.ExitCode, "Enumerate maintained sources");
        var paths = listing.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(path => !path.StartsWith("docs/evidences/", StringComparison.Ordinal) && File.Exists(repo.At(path))).ToArray();
        var forbidden = new Regex(@"\b(pwsh|powershell)(\.exe)?\b|\.(ps1|psm1|psd1)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var path in paths)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            AssertEqual(false, extension is ".ps1" or ".psm1" or ".psd1", "Use a maintained task entry point");
            if (path.StartsWith(".github/workflows/", StringComparison.Ordinal) && extension is ".yml" or ".yaml")
            {
                foreach (var line in CheckedLines(repo.At(path)))
                {
                    var step = line.TrimStart().TrimStart('-').TrimStart();
                    AssertEqual(false, step.StartsWith("shell:", StringComparison.Ordinal), "Use the runner's default shell");
                    if (!step.StartsWith("run:", StringComparison.Ordinal)) continue;
                    var command = step[4..].Trim();
                    AssertEqual(true, command == "exit 1" || Regex.IsMatch(command, @"\Amise run [a-z0-9:-]+\z"),
                        "Workflow commands use fixed task names or the pre-checkout failure guard");
                }
            }
            if (path == "mise.toml" || extension is ".csproj" or ".props" or ".targets" ||
                (extension == ".cs" && (path.StartsWith("tools/", StringComparison.Ordinal) || path.StartsWith("tests/", StringComparison.Ordinal))))
            {
                if (path.EndsWith("/ToolingContractSuite.cs", StringComparison.Ordinal)) continue;
                foreach (var line in CheckedLines(repo.At(path)))
                {
                    if (extension == ".cs" && (!line.Contains('"') || line.TrimStart().StartsWith("//", StringComparison.Ordinal))) continue;
                    if (path.EndsWith("/RepositoryContractSuite.cs", StringComparison.Ordinal) &&
                        line.Trim() == "@\".\\build.ps1 -Release -Clean -Test\",") continue;
                    AssertEqual(false, forbidden.IsMatch(line), $"Unexpected script dependency in {path}");
                }
            }
        }

        using var input = CheckedReader(repo.At("mise.toml"));
        var tasks = input.ReadToEnd();
        foreach (var name in new[] { "setup", "build", "build:release", "check", "check:push", "test", "clean", "clean:all", "verify:package",
            "test:quick", "test:list", "test:probe", "test:release", "tools:flags", "tools:analyze", "tools:probe", "tools:readme",
            "ci:prepare", "ci:audit", "ci:commits", "ci:regression", "ci:collect-evidence", "ci:job-attempts",
            "ci:verify-reports", "ci:codeql-build", "ci:codeql-verify", "ci:canonicalize-package", "ci:package-artifact",
            "ci:verify-release", "ci:prepare-release", "ci:publish" })
            AssertEqual(true, tasks.Contains($"[tasks.\"{name}\"]", StringComparison.Ordinal), $"Required command {name}");
    }
}
