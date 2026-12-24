using FishAudioBuild;
using static TestAssertions;

internal static partial class RegressionProcessSuite
{
    private static RegressionCase[] SmokeSelection()
    {
        RegressionCase[] items = [
            new("sample/slow", "core", () => Task.CompletedTask),
            new("sample/other", "native-popups", () => Task.CompletedTask),
            new("sample/smoke", "core", () => Task.CompletedTask) { Smoke = true },
            new("sample/needs-smoke", "core", () => Task.CompletedTask) { Requires = ["sample/smoke"] },
            new("sample/order", "core", () => Task.CompletedTask) { After = ["sample/smoke"] }
        ];
        RegressionCaseGraph.Validate(items);
        return items;
    }

    internal static Task SmokeOrderAsync()
    {
        var items = SmokeSelection();
        var core = items.Where(item => item.Partition == "core").ToArray();
        var positions = RegressionSchedule.Positions(items);
        AssertEnumerableEqual(new[] { 2, 5, 1, 3, 4 }, items.Select(item => positions[item.Id]),
            "Only eligible core items move before remaining work");
        AssertEnumerableEqual(core, RegressionSchedule.Order(core, false), "Default order");
        var full = RegressionSchedule.Order(core, true);
        for (var mask = 0; mask < 1 << core.Length; mask++)
        {
            var subset = core.Where((_, index) => (mask & (1 << index)) != 0).ToArray();
            AssertEnumerableEqual(full.Where(subset.Contains), RegressionSchedule.Order(subset, true),
                "Child independently reconstructs every possible filtered suffix");
        }
        var registered = RegressionCatalog.Create();
        var smoke = registered.Single(item => item.Id == "settings.streaming/missing-configuration-loads-pcm");
        AssertEqual(true, smoke.Smoke, "Default settings are an explicit smoke owner");
        var socket = RegressionImpact.Select(registered, ["STranslate.Plugin.Tts.FishAudio/Streaming/FishAudioSocket.cs"]);
        var normal = RegressionPlan.Create(registered, RegressionSelection.Parse(["--affected"]), null, [socket], false);
        var fast = RegressionPlan.Create(registered, RegressionSelection.Parse(["--affected", "--smoke-first"]),
            null, [socket], false);
        AssertEnumerableEqual(normal.Cases, fast.Cases, "The schedule never changes the affected selection");
        AssertEqual(1, RegressionSchedule.Positions(fast.Cases)[smoke.Id], "Check settings first on a socket change");
        foreach (var item in new[] { items[1], items[3], items[4], registered.Single(item => item.Id == Truncated) })
            AssertThrows<RegressionSelectionException>(() => RegressionSchedule.Order([item with { Smoke = true }], true),
                "Native owners, prerequisites, order constraints and inputs stay in place");
        return Task.CompletedTask;
    }

    internal static Task SmokeScopeAsync()
    {
        foreach (var args in new string[][] {
            ["--smoke-first"], ["--all", "--smoke-first"], ["--affected", "--smoke-first", "--smoke-first"],
            ["--affected", "--smoke-first", "--partition", "core"],
            ["--affected", "--smoke-first", "--rerun-failed", "input.json"] })
            AssertThrows<RegressionSelectionException>(() => RegressionSelection.Parse(args), "Local affected only");
        AssertThrows<RegressionSelectionException>(() => RegressionPush.Parse(["--check-push", "--smoke-first"]),
            "Push does not accept a schedule override");
        AssertThrows<ArgumentException>(() => BuildOptions.Parse("test", ["--smoke-first"]), "No full test override");
        var argsForCheck = BuildOptions.Parse("check", ["--smoke-first"]).Selection;
        var options = RegressionSelection.Parse(argsForCheck);
        AssertEqual(true, options.SmokeFirst && options.Affected, "Check forwards a local scheduling preference");
        AssertThrows<RegressionSelectionException>(() => RegressionPlan.Create(SmokeSelection(), options, null,
            [], false, isCi: true), "CI never opts into a local schedule");

        var cases = SmokeSelection().Where(item => item.Partition == "core").ToArray();
        using var fixture = new ProcessFixture();
        var report = fixture.Report(cases);
        var request = RegressionProcessHost.CreateRequest(report, "core", cases.Select(item => item.Id).ToArray(), fixture.Path);
        request.SmokeFirst = true;
        AssertEqual(false, RegressionSchedule.Matches(request, RegressionSchedule.Order(cases, true)), "Reject reordered IDs");
        request.Probe = "pipes";
        AssertThrows<InvalidDataException>(() => RegressionProcessProtocol.ValidateRequest(request), "No probe scheduling");
        return Task.CompletedTask;
    }

    internal static async Task InvalidNativeSmokeAsync()
    {
        var items = SmokeSelection();
        items[1] = items[1] with { Smoke = true };
        using var fixture = new ProcessFixture();
        var report = new RegressionReport
        {
            SmokeIds = [items[1].Id, items[2].Id], Invocation = ["--affected", "--smoke-first"],
            Cases = items.Select(item => new RegressionCaseResult { Id = item.Id, Partition = item.Partition }).ToList()
        };
        report.Create(fixture.Path);
        var launches = 0;
        using var host = new RegressionProcessHost(_ =>
        {
            launches++;
            throw new InvalidOperationException("Unexpected dispatch");
        });
        try { await host.ExecuteAsync(items, report, fixture.Path); }
        catch (RegressionSelectionException error) when (error.Message == "invalid-smoke-owner")
        {
            AssertEqual(0, launches, "Validate every partition before dispatch");
            return;
        }
        throw new InvalidOperationException("An ineligible native smoke case was accepted");
    }

    internal static async Task QuickDispatchAsync()
    {
        var items = SmokeSelection();
        using var fixture = new ProcessFixture();
        var report = new RegressionReport
        {
            Source = BoundarySource(), QuickBaselineId = "baseline", Invocation = ["--quick", "<report>"],
            QuickStages = items.ToDictionary(item => item.Id, item => item.Partition != "core" ? RegressionQuickStage.Native :
                item.Smoke ? RegressionQuickStage.Focus : RegressionQuickStage.Fast, StringComparer.Ordinal),
            Cases = items.Select(item => new RegressionCaseResult { Id = item.Id, Partition = item.Partition }).ToList()
        };
        report.Create(fixture.Path);
        var launches = new List<RegressionChildRequest>();
        using var host = new RegressionProcessHost(info =>
        {
            var request = RegressionProcessProtocol.Read<RegressionChildRequest>(info.ArgumentList[^1]);
            RegressionProcessProtocol.ValidateRequest(request);
            launches.Add(request);
            var manifest = PassedManifest(request);
            if (request.QuickStages is not null && launches.Count == 2)
            {
                manifest.Complete = false;
                manifest.AssertionModule = typeof(RegressionChildHost).Module.ModuleVersionId;
                manifest.Cases[0].Outcome = "failed";
                manifest.Cases[0].ExceptionType = typeof(InvalidOperationException).FullName;
                manifest.Cases[0].FailureStage = "case";
                foreach (var row in manifest.Cases.Skip(1)) row.Outcome = "not-run";
            }
            RegressionProcessProtocol.WriteNew(request.ManifestPath, manifest);
            return FakeChild.ForManifest(request, manifest);
        }, recapture: () => Task.FromResult(BoundarySource()));
        await host.ExecuteAsync(items, report, fixture.Path);
        AssertEqual(3, launches.Count, "One native request, one failed core request and one independent suffix");
        AssertEqual(true, launches[0].Partition == "native-popups" && launches[0].QuickStages is null,
            "Native requests retain catalog order");
        foreach (var request in launches.Skip(1))
        {
            var subset = items.Where(item => request.CaseIds.Contains(item.Id)).ToArray();
            AssertEqual(true, RegressionSchedule.Matches(request, RegressionSchedule.QuickOrder(subset, request.QuickStages!)),
                "Each request contains exactly the stages needed by that child");
        }
        AssertEnumerableEqual(new[] { "sample/slow", "sample/order" }, launches[2].CaseIds, "Only independent owners resume");
        AssertEnumerableEqual(new[] { "passed", "passed", "failed", "not-run", "passed" },
            RegressionReport.Read(fixture.Path).Cases.Select(row => row.Outcome), "Results keep catalog order and original failure");
        launches[1].SmokeFirst = true;
        AssertThrows<InvalidDataException>(() => RegressionProcessProtocol.ValidateRequest(launches[1]), "Reject mixed schedules");
        launches[0].QuickStages = [];
        AssertThrows<InvalidDataException>(() => RegressionProcessProtocol.ValidateRequest(launches[0]), "Reject native override");
    }

    internal static async Task SmokeDispatchAsync(bool fail)
    {
        var items = SmokeSelection();
        using var fixture = new ProcessFixture();
        var report = new RegressionReport
        {
            Source = BoundarySource(), SmokeIds = ["sample/smoke"], Invocation = ["--affected", "--smoke-first"],
            Cases = items.Select(item => new RegressionCaseResult { Id = item.Id, Partition = item.Partition }).ToList()
        };
        report.Create(fixture.Path);
        var launches = new List<RegressionChildRequest>();
        using var host = new RegressionProcessHost(info =>
        {
            var request = RegressionProcessProtocol.Read<RegressionChildRequest>(info.ArgumentList[^1]);
            launches.Add(request);
            var manifest = PassedManifest(request);
            if (fail && launches.Count == 1)
            {
                manifest.Complete = false;
                manifest.AssertionModule = typeof(RegressionChildHost).Module.ModuleVersionId;
                manifest.Cases[0].Outcome = "failed";
                manifest.Cases[0].ExceptionType = typeof(InvalidOperationException).FullName;
                manifest.Cases[0].FailureStage = "case";
                foreach (var item in manifest.Cases.Skip(1)) item.Outcome = "not-run";
            }
            RegressionProcessProtocol.WriteNew(request.ManifestPath, manifest);
            return FakeChild.ForManifest(request, manifest);
        }, recapture: () => Task.FromResult(BoundarySource()));
        await host.ExecuteAsync(items, report, fixture.Path);
        AssertEqual(fail ? 3 : 2, launches.Count, "Keep a single child per successful partition");
        AssertEnumerableEqual(new[] { "sample/smoke", "sample/slow", "sample/needs-smoke", "sample/order" },
            launches[0].CaseIds, "Stable dispatch");
        AssertEqual(true, launches[0].SmokeFirst == true && launches[^1].SmokeFirst is null, "Core-only schedule");
        AssertEqual("sample/other", launches[^1].CaseIds.Single(), "An independent partition continues");
        var rows = RegressionReport.Read(fixture.Path).Cases;
        AssertEnumerableEqual(items.Select(item => item.Id), rows.Select(item => item.Id), "Report keeps catalog order");
        if (fail)
        {
            AssertEnumerableEqual(new[] { "sample/slow", "sample/order" }, launches[1].CaseIds,
                "An earlier catalog owner survives a smoke failure");
            AssertEnumerableEqual(new[] { "passed", "passed", "failed", "not-run", "passed" },
                rows.Select(row => row.Outcome), "Only the hard dependent is blocked");
            AssertEqual("sample/smoke", rows[3].BlockedBy?.Single(), "Record the blocker");
        }
        else AssertEqual(true, rows.All(row => row.Outcome == "passed"), "Unchanged successful coverage");
    }
}
