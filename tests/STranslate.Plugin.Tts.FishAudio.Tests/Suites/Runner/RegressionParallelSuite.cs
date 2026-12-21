using FishAudioBuild;
using static TestAssertions;

internal static partial class RegressionProcessSuite
{
    internal static Task ParallelScopeAsync()
    {
        var options = RegressionSelection.Parse(BuildOptions.Parse("test",
            ["--all", "--parallel", "--results", "private.json"]).Selection);
        AssertEqual(true, options.Parallel && options.All, "Explicit full run");
        AssertEnumerableEqual(new[] { "--all", "--parallel", "--results", "<results>" },
            options.SafeInvocation, "Keep the result path private");
        foreach (var extra in new string[][] { [], ["--all", "--parallel"], ["--all", "--list"],
            ["--all", "--partition", "core"], ["--case", "selected"], ["--affected"], ["--quick", "history"],
            ["--all", "--rerun-failed", "failed"] })
            AssertThrows<RegressionSelectionException>(() => RegressionSelection.Parse(["--parallel", .. extra]),
                "Only a separate local full run can use parallel execution");
        AssertThrows<RegressionSelectionException>(() => RegressionPlan.Create(SmokeSelection(), options, null, [], false,
            isCi: true), "No CI override");
        AssertThrows<RegressionSelectionException>(() => RegressionPush.Parse(["--check-push", "--parallel"]), "No push override");
        AssertThrows<ArgumentException>(() => BuildOptions.Parse("check", ["--parallel"]), "No affected override");
        AssertThrows<ArgumentException>(() => BuildOptions.Parse("test", ["--parallel"]), "Require --all");
        AssertThrows<ArgumentException>(() => BuildOptions.Parse("test", ["--all", "--parallel", "--partition", "core"]),
            "No partition override");
        return Task.CompletedTask;
    }

    // Hold the core process until the last native child has closed. No timer
    // determines whether the two supervisors overlap or who completes first.
    internal static async Task ParallelDispatchAsync(string scenario)
    {
        using var fixture = new ProcessFixture();
        using var cancellation = new CancellationTokenSource();
        var partitions = RegressionProcessProtocol.Partitions;
        var cases = partitions.Select(name => new RegressionCase("sample/" + name, name, () => Task.CompletedTask)).ToArray();
        if (scenario == "duplicate") cases[1] = cases[1] with { Id = cases[0].Id };
        var report = new RegressionReport
        {
            Source = BoundarySource(), Parallel = true, Invocation = ["--all", "--parallel"],
            Cases = cases.Select(item => new RegressionCaseResult { Id = item.Id, Partition = item.Partition }).ToList()
        };
        var invalid = scenario is "duplicate" or "inventory";
        if (scenario == "inventory") report.Cases.RemoveAt(0);
        if (!invalid) report.Create(fixture.Path);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = new List<string>();
        var finished = new List<string>();
        var killed = new List<string>();
        var peak = 0;
        var stop = scenario is "cancel" or "storage";
        using var host = new RegressionProcessHost(info =>
        {
            var request = RegressionProcessProtocol.Read<RegressionChildRequest>(info.ArgumentList[^1]);
            var partition = request.Partition;
            starts.Add(partition);
            peak = Math.Max(peak, starts.Count - finished.Count);
            var manifest = PassedManifest(request);
            if (scenario == "both" && partition is "core" or "native-settings" ||
                scenario == "failure" && partition == "native-settings")
            {
                manifest.Complete = false;
                manifest.Cases[0].Outcome = "failed";
                manifest.Cases[0].ExceptionType = typeof(InvalidOperationException).FullName;
                manifest.Cases[0].FailureStage = "case";
            }
            RegressionProcessProtocol.WriteNew(request.ManifestPath, manifest);
            var child = FakeChild.ForManifest(request, manifest);
            if (partition == "native-settings")
            {
                if (scenario == "cancel") cancellation.Cancel();
                if (scenario == "storage")
                {
                    // Reserve the next generation to force a real durable write failure.
                    var path = RegressionReport.GenerationPath(fixture.Path, report.RunId, report.Generation + 1);
                    File.WriteAllText(path, "occupied");
                }
                if (scenario == "missing") File.Delete(request.ManifestPath);
                if (scenario == "foreign")
                {
                    manifest.RequestId = Guid.NewGuid().ToString("N");
                    RegressionProcessProtocol.Write(request.ManifestPath, manifest);
                }
            }
            return new ParallelChild(child, partition == "core" || stop ? release.Task : Task.CompletedTask,
                () => killed.Add(partition), () =>
                {
                    finished.Add(partition);
                    if (partition == partitions[^1]) release.TrySetResult();
                });
        }, recapture: () =>
        {
            if (scenario == "late-cancel") cancellation.Cancel();
            var identity = BoundarySource();
            if (scenario == "drift") identity.Tree = new string('c', 40);
            return Task.FromResult(identity);
        }, cancellation: cancellation.Token);

        try { await host.ExecuteAsync(cases, report, fixture.Path); }
        catch (RegressionSelectionException) when (invalid)
        {
            AssertEqual(0, starts.Count, "Reject invalid ownership before launch");
            return;
        }
        catch (Exception error) when (scenario == "late-cancel" && error is OperationCanceledException ||
            scenario == "drift" && error is RegressionSelectionException)
        {
            AssertEqual(partitions.Length, finished.Count, "Recheck after both lanes have closed");
            AssertEqual(false, RegressionReport.Read(fixture.Path).Complete, "No success after cancellation or drift");
            return;
        }
        catch (Exception error) when (scenario == "cancel" && error is OperationCanceledException ||
            scenario == "storage" && error is IOException)
        {
            AssertEqual(2, starts.Count, "Start no further work after a common failure");
            AssertEqual(2, finished.Count, "Dispose both children");
            if (scenario == "cancel")
                AssertEqual(false, report.Cases.Any(row => row.Outcome == "failed"), "No invented test failure on cancellation");
            AssertEqual(true, killed.Count >= 1 && !report.Complete, "Terminate active work without claiming success");
            return;
        }
        AssertEqual(false, stop || invalid || scenario is "late-cancel" or "drift", "Propagate a shared stop or invalid selection");
        AssertEqual(2, peak, "Exactly two active partition children");
        AssertEnumerableEqual(partitions.Skip(1), starts.Where(name => name != "core"), "Native order");
        AssertEnumerableEqual(partitions.Skip(1).Append("core"), finished, "Serial native cleanup while core runs");
        var latest = RegressionReport.Read(fixture.Path);
        AssertEqual(true, latest.Parallel == true && latest.Generation == report.Generation && latest.RunId == report.RunId,
            "One durable report covers both lanes");
        AssertEnumerableEqual(cases.Select(item => item.Id), latest.Cases.Select(row => row.Id), "One row per catalog ID");
        AssertEqual(cases.Length, latest.Cases.Select(row => row.ChildRequestId).Distinct().Count(), "Separate request owners");
        AssertEqual(scenario == "both" ? "failed" : "passed", latest.Cases[0].Outcome, "Preserve the core outcome");
        AssertEqual(scenario is "healthy" or "projection" ? "passed" : "failed", latest.Cases[1].Outcome, "Retain a local failure");
        AssertEqual(true, latest.Cases.Skip(2).All(row => row.Outcome == "passed"), "Independent native partitions continue");
        if (scenario == "projection")
        {
            report.FinishedUtc = DateTimeOffset.UtcNow;
            report.Complete = true;
            using (File.Open(fixture.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                AssertThrows<RegressionSelectionException>(() => RegressionRunner.WriteFinal(report, fixture.Path),
                    "An unavailable projection prevents completion");
            var restored = RegressionReport.Read(fixture.Path);
            AssertEqual(true, !restored.Complete && restored.ProjectionExceptionType is not null &&
                restored.Cases.All(row => row.Outcome == "passed"), "Durable evidence agrees with the command");
        }
    }

    private sealed class ParallelChild(FakeChild child, Task exit, Action killed, Action closed) : IRegressionChildProcess
    {
        private readonly TaskCompletionSource _killed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TextReader Output => child.Output;
        public TextReader Error => child.Error;
        private Task? _exit;
        public Task Exit => _exit ??= Task.WhenAny(exit, _killed.Task);
        public int ExitCode => child.ExitCode;
        public void KillTree()
        {
            killed();
            _killed.TrySetResult();
        }
        public void Dispose()
        {
            child.Dispose();
            closed();
        }
    }
}
