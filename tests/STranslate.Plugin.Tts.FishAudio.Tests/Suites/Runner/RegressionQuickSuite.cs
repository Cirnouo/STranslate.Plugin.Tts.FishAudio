using System.Text.Json;
using System.Text.Json.Nodes;
using FishAudioBuild;
using static TestAssertions;

internal static class RegressionQuickSuite
{
    private static RegressionCase Case(string id, string partition = "core") =>
        new(id, partition, () => throw new InvalidOperationException("Planning executed a case"));

    private static RegressionCaseResult Passed(string id, long ms, string partition = "core") =>
        new() { Id = id, Partition = partition, Outcome = "passed", ElapsedMilliseconds = ms };

    private static RegressionReport Baseline(params RegressionCaseResult[] rows) => new()
    {
        Complete = true, FinishedUtc = DateTimeOffset.UtcNow, Configuration = "Release",
        Invocation = ["--all", "--results", "<results>"], SelectionReasons = ["default-all"], Cases = [.. rows]
    };

    private static RegressionPlan Plan(RegressionCase[] registry, RegressionReport baseline, params string[] extra) =>
        RegressionPlan.Create(registry, RegressionSelection.Parse(["--quick", "prior.json", .. extra]), null,
            [], false, quick: baseline);

    internal static void Coverage()
    {
        var old = Baseline(Passed("required", 500), Passed("ordered", 500), Passed("fast", 249), Passed("limit", 250),
            Passed("native", 1, "native-input"), Passed("moved", 500), Passed("deleted", 10));
        RegressionCase[] items = [Case("required"), Case("ordered"), Case("fast"), Case("limit"),
            Case("native", "native-input"), Case("moved", "native-input"), Case("fresh", "native-input"),
            Case("added") with { Requires = ["required"], After = ["ordered"] }];
        var list = Plan(items, old, "--list", "--explain", "--case", "fast");
        var run = Plan(items, old, "--case", "fast");
        AssertEqual(true, run.Cases.SequenceEqual(list.Cases) &&
            run.Cases.Select(x => x.Id).SequenceEqual(["required", "fast", "moved", "fresh", "added"]),
            "An old native duration is not a speed hint. New native cases and hard prerequisites still run");
        AssertEqual(true, run.Steps[0].RequiredBy.SequenceEqual(["added"]) && run.Steps[4].After.Length == 0 &&
            run.Steps[1].Reasons.SequenceEqual(["explicit-selection", "quick-fast"]) &&
            run.Steps[2].Reasons.SequenceEqual(["quick-moved"]) && run.Steps[3].Reasons.SequenceEqual(["quick-new"]),
            "Explain each reason once without selecting order-only predecessors");
        AssertEqual(true, Plan(items, old, "--group", "limit").Cases.Contains(items[3]), "Explicit slow owner");
        Reject(() => Plan([Case("limit")], old));
    }

    internal static void History()
    {
        const string prior = "playback.streaming/mp3-truncation-and-oversized-metadata";
        var old = Baseline(Passed(prior, 600));
        RegressionCase[] split = [Case("playback.streaming/mp3-truncated-final-frame"),
            Case("playback.streaming/mp3-oversized-id3-metadata")];
        old.Invocation = ["--affected", "--base", "<ref>", "--results", "<results>"];
        old.ConservativeAffectedFallback = true;
        old.RecommendedGroups = ["all"];
        old.SelectionReasons = ["shared-input"];
        AssertEqual(true, Plan(split, old).Steps.All(s => s.Reasons.SequenceEqual(["quick-new"])) &&
            Plan(split, old, "--case", prior).Cases.SequenceEqual(split), "A historical aggregate cannot hide new leaves");
        old.ConservativeAffectedFallback = false;
        Reject(() => Plan(split, old));
        old.ConservativeAffectedFallback = true;
        old.Invocation = ["--affected", "--partition", "core"];
        Reject(() => Plan(split, old));
        foreach (var change in new Action<RegressionReport>[] {
            r => r.Complete = false, r => r.FinishedUtc = null, r => r.Configuration = "Debug", r => r.Sdk = "other",
            r => r.Cases[0].ElapsedMilliseconds = -1, r => r.Cases[0].Outcome = "failed", r => r.Cases.Clear(),
            r => r.Invocation = ["--group", "core"], r => r.Invocation = ["--case", "slow"],
            r => r.Parallel = true, r => r.QuickBaselineId = "earlier", r => r.PreviousRunId = "earlier", r => r.Ci = new() })
        {
            var invalid = Baseline(Passed("slow", 500));
            change(invalid);
            Reject(() => Plan(split, invalid));
        }
    }

    internal static void Evidence()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        var path = fixture.Repo.At("original.json");
        Reject(() => RegressionQuick.Read(path));
        var baseline = Baseline(Passed("slow", 900));
        var original = JsonSerializer.Serialize(baseline, RegressionReport.JsonOptions);
        File.WriteAllText(path, original);
        AssertEqual(baseline.RunId, RegressionQuick.Read(path).RunId, "Keep the supplied timing identity");
        foreach (var field in new[] { "runId", "sdk", "configuration", "invocation", "schemaVersion", "elapsedMilliseconds" })
        {
            var copy = JsonNode.Parse(original)!;
            var owner = field == "elapsedMilliseconds" ? copy["cases"]![0]! : copy;
            AssertEqual(true, owner.AsObject().Remove(field), "Remove a real property");
            File.WriteAllText(path, copy.ToJsonString());
            Reject(() => RegressionQuick.Read(path));
        }
        var invalid = JsonNode.Parse(original)!;
        invalid["cases"]![0]!["id"] = null;
        File.WriteAllText(path, invalid.ToJsonString());
        Reject(() => RegressionQuick.Read(path));
        File.WriteAllText(path, original.Insert(1, "\"runId\":\"other\","));
        Reject(() => RegressionQuick.Read(path));
        File.WriteAllText(path, original.Replace("\"elapsedMilliseconds\": 900",
            "\"elapsedMilliseconds\": 900, \"elapsedMilliseconds\": 1", StringComparison.Ordinal));
        Reject(() => RegressionQuick.Read(path));

        var live = fixture.Repo.At("run.json");
        baseline.Create(live);
        var projection = File.ReadAllBytes(live);
        baseline.Cases[0].ElapsedMilliseconds = 1;
        baseline.Write(live);
        File.WriteAllBytes(live, projection);
        AssertEqual(1L, RegressionReport.Read(live).Cases[0].ElapsedMilliseconds, "Recovery follows the durable report");
        Reject(() => RegressionQuick.Read(live));
    }

    internal static void ManagedHistory()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        var history = new RegressionLocalHistory(fixture.Repo);
        RegressionCase[] cases = [Case("fast"), Case("slow"), Case("new")];
        var cold = history.Select([], cases);
        AssertEqual(true, cold.Options.All && cold.Baseline is null, "A new checkout runs a full serial baseline");
        var initialTarget = history.Select(["--case", "slow"], cases);
        AssertEqual(true, !initialTarget.Options.All && initialTarget.Options.Cases.SequenceEqual(["slow"]),
            "A cold target can reproduce a failure without waiting for the whole catalog");
        Reject(() => history.Select(["--case", "missing"], cases));
        Reject(() => history.Select(["--parallel"], cases));

        var baseline = Baseline(Passed("fast", 20), Passed("slow", 800));
        var full = Publish(baseline, true);
        using (var held = File.OpenRead(fixture.Repo.At(".scratch/test-runs/last-attempt")))
        {
            var locked = false;
            try { history.Remember(Guid.NewGuid(), false); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { locked = true; }
            Span<byte> original = stackalloc byte[16];
            held.ReadExactly(original);
            AssertEqual(baseline.RunId, new Guid(original).ToString("N"), "Do not replace an in-use attempt");
            AssertEqual(true, locked, "An unavailable attempt pointer must fail registration");
        }
        var warm = history.Select([], cases);
        AssertEqual(baseline.RunId, warm.Baseline?.RunId, "The original timing report is still readable");
        var plan = RegressionPlan.Create(cases, warm.Options, null, [], false, quick: warm.Baseline);
        AssertEnumerableEqual(new[] { "fast", "new" }, plan.Cases.Select(item => item.Id),
            "New cases need no path mapping and slow cases stay outside the default pass");
        var target = history.Select(["--case", "slow"], cases);
        AssertEqual(true, target.Options.Cases.Contains("slow"), "Explicit targets survive history lookup");

        var prior = Baseline(Passed("slow", 700));
        prior.Complete = false;
        prior.Cases[0].Outcome = "failed";
        var failedPath = Publish(prior, false);
        var failedProjection = File.ReadAllBytes(failedPath);
        var retry = history.Select([], cases);
        AssertEqual(true, retry.Baseline?.RunId == baseline.RunId && retry.Failed?.RunId == prior.RunId,
            "Failure and timing history have separate owners");
        var retryPlan = RegressionPlan.Create(cases, retry.Options, null, [], false, quick: retry.Baseline, quickFailed: retry.Failed);
        AssertEqual(RegressionQuickStage.Focus, RegressionSchedule.QuickStages(retryPlan)["slow"],
            "An unfinished slow case takes priority");
        prior.Cases[0].Outcome = "passed";
        prior.Complete = true;
        prior.Write(failedPath);
        File.WriteAllBytes(failedPath, failedProjection);
        AssertEqual(true, history.Select([], cases).Failed is null, "Immutable generations override a stale attempt projection");

        File.WriteAllText(full, "{}");
        AssertEqual(true, history.Select([], cases).Options.All, "Damaged timing projections cannot narrow a run");
        var old = Baseline(Passed("fast", 20));
        old.StartedUtc = DateTimeOffset.UtcNow.AddDays(-31);
        Publish(old, true);
        AssertEqual(true, history.Select([], cases).Options.All, "An expired baseline is refreshed");
        var partial = Baseline(Passed("fast", 20));
        partial.Invocation = ["--case", "fast"];
        Publish(partial, true);
        AssertEqual(true, history.Select([], cases).Options.All, "A focused run cannot seed timings");
        var parallel = Baseline(Passed("fast", 20));
        parallel.Parallel = true;
        Publish(parallel, true);
        AssertEqual(true, history.Select([], cases).Options.All, "Parallel results stay separate");
        File.WriteAllText(fixture.Repo.At(".scratch/test-runs/last-full"), "../not-a-report");
        AssertEqual(true, history.Select([], cases).Options.All, "A pointer cannot supply a path");

        string Publish(RegressionReport report, bool fullRun)
        {
            var id = Guid.ParseExact(report.RunId, "N");
            var path = history.NewReportPath(id);
            report.Create(path);
            history.Remember(id, false);
            if (fullRun) history.Remember(id, true);
            return path;
        }
    }

    internal static void ManagedCommand()
    {
        var options = BuildOptions.Parse("test:quick", ["--case", "target", "--group", "popup"]);
        AssertEqual(true, options is { Test: true, Clean: true, Configuration: "Release" } &&
            options.Selection is ["--quick-auto", "--case", "target", "--group", "popup"],
            "The task only supplies targets to a local Release run");
        foreach (var option in new[] { "--all", "--results", "--parallel", "--quick", "--check-push", "--affected" })
            RejectBuild(() => BuildOptions.Parse("test:quick", [option]));
        RejectBuild(() => BuildOptions.Parse("test:quick", ["--case"]));
        AssertEqual(true, RegressionLocalHistory.IsLocal("root", false, false, null, "Release") &&
            !RegressionLocalHistory.IsLocal("root", true, false, null, "Release") &&
            !RegressionLocalHistory.IsLocal("root", false, true, null, "Release") &&
            !RegressionLocalHistory.IsLocal("root", false, false, "true", "Release") &&
            !RegressionLocalHistory.IsLocal("root", false, false, null, "Debug"),
            "Only the local Release entry point can update feedback history");
    }

    internal static void Scope()
    {
        foreach (var extra in new string[][] { ["--all"], ["--partition", "core"], ["--rerun-failed", "another"],
            ["--quick", "another"], ["--affected"], ["--base", "HEAD"], ["--smoke-first"] })
            Reject(() => RegressionSelection.Parse(["--quick", "history.json", .. extra]));
        var options = RegressionSelection.Parse(BuildOptions.Parse("test",
            ["--quick", "private path.json", "--case", "target"]).Selection);
        AssertEqual(true, options.SafeInvocation.SequenceEqual(["--quick", "<report>", "--case", "target"]),
            "Do not echo the baseline path in the report");
        Reject(() => RegressionPlan.Create([Case("target")], options, null, [], false, isCi: true,
            quick: Baseline(Passed("target", 1))));
        using var fixture = new ManagedBuildSuite.Fixture();
        RejectBuild(() => BuildOptions.Parse("check", ["--quick", "history.json"]));
        RejectBuild(() => ArtifactCleaner.GuardReports(fixture.Repo, ["--quick", ".artifacts/old.json"]));
        RejectBuild(() => BuildOptions.Parse("test", ["--quick", "history.json", "--partition", "core"]));
    }

    internal static void Unfinished()
    {
        var options = RegressionSelection.Parse(BuildOptions.Parse("test",
            ["--quick", "first.json", "--quick-failed", "second.json"]).Selection);
        AssertEnumerableEqual(new[] { "--quick", "<report>", "--quick-failed", "<report>" },
            options.SafeInvocation, "Redact both input paths");
        Reject(() => RegressionSelection.Parse(["--quick-failed", "second.json"]));
        Reject(() => RegressionSelection.Parse(["--quick", "one", "--quick-failed", "two", "--quick-failed", "three"]));
        RejectBuild(() => BuildOptions.Parse("test", ["--quick-failed", "second.json"]));
        RejectBuild(() => BuildOptions.Parse("check", ["--quick-failed", "second.json"]));
        using var fixture = new ManagedBuildSuite.Fixture();
        RejectBuild(() => ArtifactCleaner.GuardReports(fixture.Repo, ["--quick-failed", ".artifacts/old.json"]));

        const string prior = "playback.streaming/mp3-truncation-and-oversized-metadata";
        RegressionCase[] registry = [Case("passed"), Case("running"), Case("timeout"), Case("blocked"),
            Case("playback.streaming/mp3-truncated-final-frame"), Case("playback.streaming/mp3-oversized-id3-metadata")];
        var old = Baseline(registry.Select(item => Passed(item.Id, 500)).ToArray());
        var failure = new RegressionReport
        {
            Cases = [Passed("passed", 1), new() { Id = "running", Outcome = "running" },
                new() { Id = "timeout", Outcome = "timed-out" },
                new() { Id = "blocked", Outcome = "not-run", BlockedBy = ["timeout"] },
                new() { Id = prior, Outcome = "failed" }, new() { Id = registry[4].Id, Outcome = "not-run" }]
        };
        RegressionPlan Select(RegressionReport report) =>
            RegressionPlan.Create(registry, options, null, [], false, quick: old, quickFailed: report);
        var plan = Select(failure);
        AssertEnumerableEqual(registry.Skip(1), plan.Cases, "Expand aliases once without replaying slow passes");
        var stages = RegressionSchedule.QuickStages(plan);
        AssertEnumerableEqual(new[] { registry[2], registry[4], registry[5], registry[1], registry[3] },
            RegressionSchedule.QuickOrder(plan.Cases, stages), "Failures and timeouts precede interrupted cases");
        Reject(() => Select(old));
        failure.Cases.Add(new() { Id = "removed", Outcome = "failed" });
        Reject(() => Select(failure));
    }

    internal static void FailureHistory()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        var path = fixture.Repo.At("prior.json");
        var prior = new RegressionReport { Cases = [new() { Id = "one", Outcome = "failed" },
            new() { Id = "two", Outcome = "timed-out" }] };
        var bytes = JsonSerializer.Serialize(prior, RegressionReport.JsonOptions);
        foreach (var field in new[] { "schemaVersion", "runId", "id", "outcome" })
        {
            var copy = JsonNode.Parse(bytes)!;
            var owner = field is "id" or "outcome" ? copy["cases"]![0]! : copy;
            AssertEqual(true, owner.AsObject().Remove(field), "Remove evidence");
            File.WriteAllText(path, copy.ToJsonString());
            Reject(() => RegressionQuick.Read(path, RegressionHistory.Unfinished));
        }
        var ambiguous = bytes.Replace("\"outcome\": \"failed\"",
            "\"outcome\": \"failed\", \"outcome\": \"passed\"", StringComparison.Ordinal);
        File.WriteAllText(path, ambiguous);
        Reject(() => RegressionQuick.Read(path, RegressionHistory.Unfinished));

        var live = fixture.Repo.At("live.json");
        var run = new RegressionReport { Cases = [new() { Id = "one" }, new() { Id = "two" }] };
        run.Create(live);
        var initial = File.ReadAllBytes(live);
        run.Cases[0].Outcome = "failed";
        run.Write(live);
        File.WriteAllBytes(live, initial);
        AssertEqual("failed", RegressionQuick.Read(live, RegressionHistory.Unfinished).Cases[0].Outcome,
            "Read beyond a lagging projection");
        var latest = RegressionReport.GenerationPath(live, run.RunId, run.Generation);
        File.WriteAllText(latest, File.ReadAllText(latest).Replace("\"outcome\": \"failed\"",
            "\"outcome\": \"failed\", \"outcome\": \"passed\"", StringComparison.Ordinal));
        Reject(() => RegressionQuick.Read(live, RegressionHistory.Unfinished));
    }

    internal static void Priority()
    {
        RegressionCase[] items = [Case("fast"), Case("first", "native-popups"), Case("ordered"),
            Case("required") with { After = ["ordered"] }, Case("fresh"), Case("another", "native-settings"),
            Case("target") with { Requires = ["required"] }, Case("second", "native-popups")];
        var old = Baseline(Passed("fast", 1), Passed("ordered", 2), Passed("required", 505), Passed("target", 999));
        var plan = Plan(items, old, "--case", "target");
        var stages = RegressionSchedule.QuickStages(plan);
        var order = RegressionSchedule.QuickOrder(plan.Cases, stages);
        AssertEnumerableEqual(new[] { "another", "first", "second", "ordered", "required", "target", "fresh", "fast" },
            order.Select(item => item.Id), "Preserve native first use and promote selected predecessors transitively");
        var core = items.Where(item => item.Partition == "core").ToArray();
        for (var mask = 0; mask < 1 << core.Length; mask++)
        {
            var subset = core.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            var ranks = subset.ToDictionary(item => item.Id, item => stages[item.Id], StringComparer.Ordinal);
            AssertEnumerableEqual(order.Where(subset.Contains), RegressionSchedule.QuickOrder(subset, ranks),
                "Reconstruct the filtered child after input blocks or confirmed failures");
        }
        void RejectSchedule(string message)
        {
            try { RegressionSchedule.QuickOrder(items, stages); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException(message);
        }
        stages["required"] = RegressionQuickStage.Fast;
        RejectSchedule("Reject hard edge inversion");
        stages["required"] = RegressionQuickStage.Focus;
        stages["ordered"] = RegressionQuickStage.Fast;
        RejectSchedule("Reject ordering inversion");
        stages.Remove("ordered");
        RejectSchedule("Reject missing stage");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (RegressionSelectionException) { return; }
        throw new InvalidOperationException("Invalid quick selection accepted");
    }

    private static void RejectBuild(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Invalid quick build accepted");
    }
}
