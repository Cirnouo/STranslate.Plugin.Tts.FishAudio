using static TestAssertions;

internal static partial class RegressionProcessSuite
{
    internal static async Task ContinueIndependentAsync(string scenario, bool quick = false)
    {
        using var fixture = new ProcessFixture();
        var partition = quick ? "core" : "native-popups";
        RegressionCase Case(string name) => new("sample/" + name, partition, () => Task.CompletedTask);
        var first = Case("first");
        var blocked = Case("blocked") with { Requires = [first.Id] };
        var indirect = Case("indirect") with { Requires = [blocked.Id] };
        var ordered = Case("ordered") with { After = [first.Id] };
        var consumer = Case("consumer") with { Requires = [ordered.Id] };
        var separate = Case("separate");
        var both = Case("both") with { Requires = [first.Id, indirect.Id] };
        var shared = Case("shared") with { Requires = [first.Id, ordered.Id] };
        RegressionCase[] cases = scenario switch
        {
            "all-blocked" => [first, blocked, indirect, both],
            "two-blockers" => [first, blocked, indirect, ordered, shared, separate],
            "last-blocker" => [first, blocked, indirect, ordered, shared],
            _ => [first, blocked, indirect, ordered, consumer, separate]
        };
        RegressionCaseGraph.Validate(cases);
        var report = quick ? new RegressionReport
        {
            Source = BoundarySource(), QuickBaselineId = "baseline", Invocation = ["--quick", "<report>"],
            QuickStages = cases.ToDictionary(item => item.Id, _ => RegressionQuickStage.Focus, StringComparer.Ordinal),
            Cases = cases.Select(item => new RegressionCaseResult { Id = item.Id, Partition = item.Partition }).ToList()
        } : fixture.Report(cases, BoundarySource());
        if (quick) report.Create(fixture.Path);
        var requests = new List<RegressionChildRequest>();
        var checks = 0;
        Task<RegressionSourceIdentity> Recapture()
        {
            checks++;
            var current = BoundarySource();
            if (scenario == "drift") current.Tree = new string('c', 40);
            return Task.FromResult(current);
        }
        using var host = new RegressionProcessHost(info =>
        {
            var request = RegressionProcessProtocol.Read<RegressionChildRequest>(info.ArgumentList[^1]);
            requests.Add(request);
            var manifest = PassedManifest(request);
            if (requests.Count == 1 || (requests.Count == 2 &&
                scenario is "multiple" or "two-blockers" or "last-blocker"))
            {
                manifest.Complete = false;
                manifest.Cases[0].Outcome = "failed";
                manifest.Cases[0].FailureStage = "case";
                manifest.Cases[0].ExceptionType = typeof(InvalidOperationException).FullName;
                if (quick) manifest.QuickFailureModule = typeof(RegressionChildHost).Module.ModuleVersionId;
                else if (scenario != "unmarked") manifest.AssertionModule = typeof(RegressionChildHost).Module.ModuleVersionId;
                foreach (var rest in manifest.Cases.Skip(1)) rest.Outcome = "not-run";
            }
            RegressionProcessProtocol.WriteNew(request.ManifestPath, manifest);
            return FakeChild.ForManifest(request, manifest);
        }, recapture: Recapture);

        await host.ExecuteAsync(cases, report, fixture.Path);
        var rows = RegressionReport.Read(fixture.Path).Cases;
        var launches = scenario switch
        {
            "multiple" or "two-blockers" => 3,
            "independent" or "last-blocker" => 2,
            _ => 1
        };
        AssertEqual(launches, requests.Count, "Start only the eligible suffix");
        AssertEqual(scenario == "drift" ? 1 : launches - 1, checks, "Recheck the source before each fresh child");
        AssertEqual(launches, requests.Select(item => item.RequestId).Distinct().Count(), "Fresh requests");
        AssertEqual(launches, requests.Select(item => item.ManifestPath).Distinct().Count(), "Separate manifests");
        AssertEnumerableEqual(cases.Select(item => item.Id), requests[0].CaseIds, "Original selection");
        AssertEqual("failed", rows[0].Outcome, "Keep the primary failure");
        AssertEqual(requests[0].RequestId, rows[0].ChildRequestId, "Keep the first child");
        AssertEqual(typeof(InvalidOperationException).FullName, rows[0].ExceptionType, "Keep the failure type");
        AssertEqual(false, report.Complete, "No partial run completes the report");
        AssertEqual(scenario == "unmarked" ? null : first.Id, rows[1].BlockedBy?.Single(), "Direct prerequisite");
        AssertEqual(scenario == "unmarked" ? null : blocked.Id, rows[2].BlockedBy?.Single(), "Transitive prerequisite");
        AssertEqual(true, rows.Skip(1).Take(2).All(item => item.Outcome == "not-run"), "Blocked cases stay unfinished");
        if (scenario == "all-blocked")
        {
            AssertEnumerableEqual(new[] { first.Id, indirect.Id }, rows[^1].BlockedBy, "All direct blockers");
            report.Cases[^1].BlockedBy = [first.Id, first.Id];
            AssertThrows<RegressionSelectionException>(() => report.Write(fixture.Path), "Reject duplicate blockers");
        }
        if (launches == 1)
        {
            AssertEqual(true, rows.Skip(1).All(item => item.Outcome == "not-run"), "No speculative passes");
            return;
        }

        if (scenario is "two-blockers" or "last-blocker")
        {
            AssertEnumerableEqual(new[] { first.Id, ordered.Id }, rows[4].BlockedBy, "Include later direct failures");
            AssertEqual(requests[0].RequestId, rows[4].ChildRequestId, "Never resubmit the blocked owner");
            AssertEqual("not-run", rows[4].Outcome, "No coverage for the shared consumer");
            AssertEqual("failed", rows[3].Outcome, "Confirm the second failure");
            AssertEqual(scenario == "two-blockers" ? "passed" : "not-run", rows[^1].Outcome,
                "Only an independent tail can pass");
            return;
        }

        AssertEnumerableEqual(new[] { ordered.Id, consumer.Id, separate.Id }, requests[1].CaseIds,
            "After does not block and a pending prerequisite precedes its consumer");
        AssertEqual(true, requests.Skip(1).All(item => item.ExpectedModule == typeof(RegressionChildHost).Module.ModuleVersionId &&
            item.RunId == report.RunId && item.Partition == partition), "Same module, parent and partition");
        AssertEqual(requests[1].RequestId, rows[3].ChildRequestId, "Order-only edge crosses children");
        AssertEqual(requests[^1].RequestId, rows[^1].ChildRequestId, "The independent case ran in the last child");
        AssertEqual("passed", rows[^1].Outcome, "The independent case can pass");
        if (scenario == "multiple")
        {
            AssertEnumerableEqual(new[] { separate.Id }, requests[2].CaseIds, "Strictly shrinking suffix");
            AssertEqual("failed", rows[3].Outcome, "Keep the next failure");
            AssertEqual("not-run", rows[4].Outcome, "Block the second failure's dependent");
            AssertEqual(ordered.Id, rows[4].BlockedBy?.Single(), "Name its direct prerequisite");
        }
        else AssertEqual(true, rows.Skip(3).All(item => item.Outcome == "passed"), "Execute surviving hard chain");

        requests[1].ExpectedModule = Guid.Empty;
        AssertThrows<InvalidDataException>(() => RegressionProcessProtocol.ValidateRequest(requests[1]), "Foreign module");
        var bad = PassedManifest(requests[0]);
        bad.Cases[1].BlockedBy = [first.Id];
        AssertThrows<InvalidDataException>(() => RegressionProcessProtocol.ValidateManifest(bad, requests[0]),
            "A child cannot declare a dependency block");
    }
}
