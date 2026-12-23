using System.IO.Compression;
using FishAudioBuild;
using static TestAssertions;

internal static class ValidationCommandSuite
{
    internal static async Task SubmittedRangeAsync()
    {
        var sha = new string('a', 40);
        var before = new string('b', 40);
        var head = new string('c', 40);
        var environment = new Dictionary<string, string>
        {
            ["COMMIT_SHA"] = sha, ["EVENT_NAME"] = "pull_request", ["PR_TITLE"] = "feat(ui)!: title & data",
            ["PR_BASE"] = before, ["PR_HEAD"] = head
        };
        var processes = new RecordingRunner { Result = new(0, "test: first\0fix(ui): second\0") };
        Task<int> Run() => ValidationCommands.CommitsAsync(processes, key => environment.GetValueOrDefault(key));
        AssertEqual(0, await Run(), "Valid PR subjects and title");
        AssertEqual(true, processes.Calls.Single().SequenceEqual(["git", "log", "-z", "--format=%s", $"{before}..{head}", "--"]),
            "Only validated Git identities enter the command");
        environment["PR_TITLE"] = "nonconforming";
        await Reject(Run);
        environment["PR_TITLE"] = "ci: valid";
        environment["PR_HEAD"] = "--bad";
        await Reject(Run);
        environment["EVENT_NAME"] = "push";
        environment["PUSH_BEFORE"] = before;
        AssertEqual(0, await Run(), "Push range");
        AssertEqual($"{before}..{sha}", processes.Calls[^1][4], "Submitted push commits");
        environment["PUSH_BEFORE"] = new string('0', 40);
        AssertEqual(0, await Run(), "New reference");
        AssertEqual($"{sha}^!", processes.Calls[^1][4], "Only the submitted tip");
        foreach (var output in new[] { "", "test: ok\0\0", "test: ok\0bad\0" })
        {
            processes.Result = new(0, output);
            await Reject(Run);
        }
        processes.Result = new(19);
        AssertEqual(19, await Run(), "Git failures are retained");

        static async Task Reject(Func<Task<int>> run)
        {
            try { await run(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Accepted an invalid submission.");
        }
    }

    internal static async Task MaintainedProjectsAsync()
    {
        foreach (var audit in new[] { true, false })
        {
            var processes = new RecordingRunner();
            AssertEqual(0, await ValidationCommands.ProjectsAsync(processes, audit), "Maintained projects succeeded");
            AssertEqual(6, processes.Calls.Count, "All six project graphs checked");
            AssertEqual(6, processes.Calls.Select(args => args[2]).Distinct().Count(), "Unique project paths");
            foreach (var command in processes.Calls)
            {
                AssertEqual(true, File.Exists(TestAssertions.FindRepoFile(command[2])), "Project exists");
                AssertEqual(true, audit
                    ? command.Contains("-p:NuGetAudit=true") && command.Contains("-p:NuGetAuditMode=all") &&
                      command.Contains("-p:NuGetAuditLevel=low") && command.Contains("-p:WarningsAsErrors=NU1900%3BNU1901%3BNU1902%3BNU1903%3BNU1904%3BNU1905")
                    : command.Contains("--no-incremental") && command.Contains("-p:EnableAutoPackage=false"), "Check-specific build flags");
            }
            var failure = new RecordingRunner { Result = new(17) };
            AssertEqual(17, await ValidationCommands.ProjectsAsync(failure, audit), "Retain child failure");
            AssertEqual(1, failure.Calls.Count, "Stop at the first failed project");
        }
    }

    internal static void Extraction()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        var db = fixture.Repo.Root;
        var archive = Path.Combine(Directory.CreateDirectory(Path.Combine(db, "csharp")).FullName, "src.zip");
        foreach (var copies in new[] { 0, 1, 2 })
        {
            File.Delete(archive);
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                zip.CreateEntry("repo/STranslate.Plugin.Tts.FishAudio/Main.cs");
                zip.CreateEntry("repo/tests/STranslate.Plugin.Tts.FishAudio.Tests/Program.cs");
                zip.CreateEntry("repo/tools/FishAudioProbe/Program.cs");
                zip.CreateEntry("repo/tools/FishAudioReadme/Program.cs");
                zip.CreateEntry("repo/tools/FishAudioRelease/Publisher.cs");
                for (var i = 0; i < copies; i++) zip.CreateEntry($"repo{i}/tools/FishAudioBuild/Program.cs");
            }
            try { ValidationCommands.VerifyExtraction(db); }
            catch (InvalidDataException) when (copies != 1) { continue; }
            AssertEqual(1, copies, "Exactly one extracted file is required");
        }
    }

    private sealed class RecordingRunner : IProcessRunner
    {
        internal CommandResult Result { get; set; } = new(0);
        internal List<string[]> Calls { get; } = [];
        public Task<CommandResult> RunAsync(string executable, string[] arguments, bool capture = false)
        {
            Calls.Add([executable, .. arguments]);
            return Task.FromResult(Result);
        }
    }
}
