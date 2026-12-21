using System.Diagnostics;
using System.Text.Json;
using static TestAssertions;

internal static partial class RegressionProcessSuite
{
    private static RegressionSourceIdentity BoundarySource()
    {
        var commit = new string('a', 40);
        var tree = new string('b', 40);
        var bytes = System.Text.Encoding.UTF8.GetBytes(commit + "\n" + tree + "\n");
        return new()
        {
            Available = true, Commit = commit, Tree = tree,
            Fingerprint = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))
        };
    }

    // Publish real child snapshots first. Rebase the transport timestamps when
    // handing the captured events to the parent, which starts its own clock.
    internal static async Task AssertionEvidenceAsync(string scenario, bool quick = false)
    {
        using var fixture = new ProcessFixture();
        RegressionCase[] cases = [
            new("sample/prior", "core", () => Task.CompletedTask),
            new("sample/failed", "core", () => Task.CompletedTask),
            new("sample/later", "core", () => Task.CompletedTask)
        ];
        var identity = scenario == "unavailable" ? new RegressionSourceIdentity() : BoundarySource();
        if (scenario == "stale-identity") identity.Tree = new string('c', 40);
        var report = fixture.Report(cases, identity);
        var request = RegressionProcessHost.CreateRequest(report, "core", cases.Select(item => item.Id).ToArray(), fixture.Path);
        if (quick) request.QuickStages = cases.ToDictionary(item => item.Id, _ => RegressionQuickStage.Focus, StringComparer.Ordinal);
        using var writer = new StringWriter();
        var calls = new List<int>();
        var code = await RegressionChildHost.RunCasesAsync(request, writer, index =>
        {
            calls.Add(index);
            if (index != 1) return Task.CompletedTask;
            if (scenario == "open-action") RegressionActionScope.QueueRoot();
            if (scenario == "disposed") throw new ObjectDisposedException("private fixture");
            if (scenario == "wrapped") throw new InvalidOperationException("private fixture", new IOException());
            if (scenario == "timeout") throw new TimeoutException("private fixture");
            if (scenario == "same-type" || (quick && scenario != "canceled")) throw new InvalidOperationException("private fixture");
            if (scenario == "canceled") throw new OperationCanceledException();
            AssertEqual(1, 2, "private fixture");
            return Task.CompletedTask;
        });
        AssertEqual(1, code, "Child exits after failure");
        AssertEnumerableEqual(new[] { 0, 1 }, calls, "No later case ran");
        var final = RegressionProcessProtocol.Read<RegressionChildManifest>(request.ManifestPath);
        var marked = !quick && scenario is not ("same-type" or "canceled");
        var ordinary = quick && scenario is not ("disposed" or "wrapped" or "canceled" or "timeout");
        AssertEqual(ordinary, final.QuickFailureModule is not null, "Only the admitted local exception carries quick evidence");
        if (ordinary)
        {
            var module = final.QuickFailureModule;
            final.AssertionModule = module;
            AssertThrows<InvalidDataException>(() => RegressionProcessProtocol.ValidateManifest(final, request),
                "Reject ambiguous evidence");
            final.AssertionModule = null;
            var stages = request.QuickStages;
            request.QuickStages = null;
            AssertThrows<InvalidDataException>(() => RegressionProcessProtocol.ValidateManifest(final, request),
                "Reject local evidence under the ordinary protocol");
            request.QuickStages = stages;
        }
        AssertEqual(marked, final.AssertionModule is not null, "Only an assertion carries a marker");
        AssertEqual(false, File.ReadAllText(request.ManifestPath).Contains("private fixture", StringComparison.Ordinal),
            "Keep the diagnostic message private");
        if (scenario is "active-suffix" or "parent-fields" or "early-fields")
        {
            var paths = scenario == "early-fields"
                ? new[] { RegressionProcessProtocol.SnapshotPath(request, 1) }
                : [RegressionProcessProtocol.SnapshotPath(request, 2), RegressionProcessProtocol.SnapshotPath(request, 4),
                    request.ManifestPath];
            foreach (var path in paths)
            {
                var snapshot = RegressionProcessProtocol.Read<RegressionChildManifest>(path);
                if (scenario == "active-suffix") snapshot.Cases[2].ElapsedMilliseconds = 7;
                else snapshot.Cases[0].ChildExitCode = 1;
                RegressionProcessProtocol.Write(path, snapshot);
            }
        }
        if (scenario is "reverted" or "changed-time" or "changed-exception")
        {
            if (scenario == "reverted")
            {
                final = PassedManifest(request);
                var third = PassedManifest(request);
                third.Final = third.Complete = false;
                RegressionProcessProtocol.WriteNew(RegressionProcessProtocol.SnapshotPath(request, 3), third);
                code = 0;
            }
            else if (scenario == "changed-time") final.Cases[1].ElapsedMilliseconds++;
            else
            {
                final.AssertionModule = null;
                final.Cases[1].ExceptionType = typeof(IOException).FullName;
            }
            RegressionProcessProtocol.Write(request.ManifestPath, final);
            RegressionProcessProtocol.Write(RegressionProcessProtocol.SnapshotPath(request, 4), final);
        }

        using var host = new RegressionProcessHost(_ =>
        {
            using var output = new StringWriter();
            var offset = 0;
            foreach (var raw in writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries))
            {
                var record = JsonSerializer.Deserialize<RegressionProcessEvent>(raw[RegressionProcessProtocol.Prefix.Length..],
                    RegressionProcessProtocol.Options)!;
                if (record.Kind == "final")
                {
                    if (scenario == "missing-final") continue;
                    if (scenario == "reverted")
                    {
                        record.Kind = "case-start";
                        record.CaseId = cases[2].Id;
                        record.Snapshot = 0;
                        Emit(record);
                        offset++;
                        record.Kind = "case-finished";
                        record.Snapshot = 3;
                        Emit(record);
                        offset++;
                        record.Kind = "final";
                        record.CaseId = "";
                        record.Snapshot = 4;
                    }
                }
                if (scenario == "missing-sequence" && record.Kind == "case-finished" && record.Snapshot == 2)
                    offset += 3;
                Emit(record);
            }
            return new FakeChild(output.ToString(), scenario == "bad-exit" ? 0 : code,
                exitRead: scenario is "late-rewrite" or "duplicate-result" or "missing-result" or "missing-final-result" ? RewriteSnapshot : null);

            void RewriteSnapshot()
            {
                var path = RegressionProcessProtocol.SnapshotPath(request, 2);
                if (scenario is "duplicate-result" or "missing-result" or "missing-final-result")
                {
                    if (scenario == "missing-result") path = request.ManifestPath;
                    if (scenario == "missing-final-result") path = RegressionProcessProtocol.SnapshotPath(request, 4);
                    const string original = "\"outcome\":\"not-run\",";
                    var text = File.ReadAllText(path);
                    var replacement = scenario == "duplicate-result" ? "\"outcome\":\"running\"," + original : "";
                    File.WriteAllText(path, text.Replace(original, replacement, StringComparison.Ordinal));
                    return;
                }
                var snapshot = RegressionProcessProtocol.Read<RegressionChildManifest>(path);
                snapshot.Cases[1].ElapsedMilliseconds++;
                RegressionProcessProtocol.Write(path, snapshot);
            }

            void Emit(RegressionProcessEvent record)
            {
                record.Timestamp = Stopwatch.GetTimestamp();
                if (record.Kind == "queued") record.QueuedTimestamp = record.Timestamp;
                var original = record.Sequence;
                record.Sequence += offset;
                output.WriteLine(RegressionProcessProtocol.Prefix +
                    JsonSerializer.Serialize(record, RegressionProcessProtocol.Options));
                record.Sequence = original;
            }
        });

        var boundary = await host.ExecutePartitionAsync(request, report, fixture.Path);
        AssertEqual(quick ? scenario == "same-type" : scenario == "assertion", boundary is not null,
            "Only a fully observed and eligible failure qualifies");
        if (scenario is "duplicate-result" or "missing-result" or "missing-final-result")
            AssertEqual(typeof(InvalidDataException).FullName, report.Cases[1].SecondaryExceptionType,
                "Record the changed child evidence without replacing the original error");
        if (boundary is not null)
        {
            AssertEqual(report.RunId, boundary.RunId, "Bind the parent run");
            AssertEqual(request.RequestId, boundary.RequestId, "Bind the finished request");
            AssertEqual("core", boundary.Partition, "Bind the partition");
            AssertEqual(cases[1].Id, boundary.FailedId, "Retain the original failure ID");
            AssertEqual(2, boundary.ConfirmedCount, "Only the confirmed prefix executed");
        }
        AssertEnumerableEqual(new[] { "passed", "failed", "not-run" }, report.Cases.Select(item => item.Outcome),
            "Never rehabilitate a failed owner");
        var expected = scenario switch
        {
            "canceled" => typeof(OperationCanceledException),
            "disposed" => typeof(ObjectDisposedException),
            "timeout" => typeof(TimeoutException),
            _ => typeof(InvalidOperationException)
        };
        AssertEqual(expected.FullName,
            report.Cases[1].ExceptionType, "Keep the original failure type");
    }
}
