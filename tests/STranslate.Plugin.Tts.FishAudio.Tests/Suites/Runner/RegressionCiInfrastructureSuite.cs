using FishAudioBuild;
using System.Text.Json;
using static TestAssertions;

internal static class RegressionCiInfrastructureSuite
{
    internal static async Task RunAsync()
    {
        CaptureUsesOnlyTheExplicitProducerEnvironment();
        await RunnerAndChildForwardTheSameImmutableOwnerAsync();
        CollectorPreservesCommittedBytes();
        await JobHistoryPreservesCompletePaginationAsync();
    }

    private static void CaptureUsesOnlyTheExplicitProducerEnvironment()
    {
        var environment = new Dictionary<string, string?>
        {
            ["REGRESSION_PARTITION"] = "core", ["GITHUB_REPOSITORY"] = "owner/repository",
            ["GITHUB_RUN_ID"] = "431", ["GITHUB_RUN_ATTEMPT"] = "2", ["GITHUB_JOB"] = "regression"
        };
        string? Read(string name) => environment.GetValueOrDefault(name);
        var captured = RegressionCiIdentity.Capture(Read)!;
        Require(captured.Repository == "owner/repository" && captured.WorkflowRunId == 431 && captured.Attempt == 2 &&
            captured.Job == "regression" && captured.Partition == "core", "Capture retains the explicit CI producer identity.");
        foreach (var (name, invalid) in new[]
        {
            ("GITHUB_REPOSITORY", "owner/../repository"), ("GITHUB_RUN_ID", "0"),
            ("GITHUB_RUN_ATTEMPT", "-1"), ("GITHUB_JOB", "build-test-package"), ("REGRESSION_PARTITION", "unknown")
        })
        {
            var prior = environment[name];
            environment[name] = invalid;
            Reject(() => RegressionCiIdentity.Capture(Read), "Invalid producer environment cannot create CI evidence.");
            environment[name] = prior;
        }
        environment.Remove("REGRESSION_PARTITION");
        environment["GITHUB_RUN_ID"] = "invalid";
        Require(RegressionCiIdentity.Capture(Read) is null && new RegressionReport().Ci is null,
            "Unmarked and internal fake runs never borrow ambient GitHub identity.");
    }

    private static async Task RunnerAndChildForwardTheSameImmutableOwnerAsync()
    {
        using var fixture = new Fixture();
        var ci = new RegressionCiIdentity { Repository = "owner/repository", WorkflowRunId = 431, Attempt = 2, Job = "regression", Partition = "core" };
        var path = Path.Combine(fixture.Root, "forwarded.json");
        var executed = 0;
        var result = await RegressionRunner.RunAsync(["--all", "--partition", "core", "--results", path],
            [new("ci.infrastructure/fake", "core", () => throw new InvalidOperationException("The executor owns this fake boundary."))],
            (selected, report, reportPath) =>
            {
                Require(RegressionCiIdentity.Same(report.Ci, ci), "The actual runner receives its explicitly supplied CI identity.");
                var request = RegressionProcessHost.CreateRequest(report, "core", selected.Select(item => item.Id).ToArray(), reportPath);
                RegressionProcessProtocol.ValidateRequest(request);
                var requestPath = Path.Combine(fixture.Root, "request.json");
                RegressionProcessProtocol.WriteNew(requestPath, request);
                var received = RegressionProcessProtocol.Read<RegressionChildRequest>(requestPath);
                var manifest = RegressionChildManifest.Create(received);
                Require(RegressionCiIdentity.Same(request.Ci, ci) && RegressionCiIdentity.Same(received.Ci, ci) && RegressionCiIdentity.Same(manifest.Ci, ci),
                    "Parent creation, serialized child request and manifest creation forward the same producer owner.");
                RegressionProcessProtocol.ValidateManifest(manifest, request);
                manifest.Ci!.Attempt++;
                Reject(() => RegressionProcessProtocol.ValidateManifest(manifest, request), "A child cannot change the parent CI attempt.");
                report.Cases[0].Outcome = "passed";
                executed++;
                return Task.CompletedTask;
            }, ci);
        Require(result == 0 && executed == 1 && RegressionCiIdentity.Same(RegressionReport.Read(path).Ci, ci),
            "One fake execution persists the explicitly forwarded CI owner without invoking a native case.");

        var owned = new RegressionReport { Ci = ci, Cases = [new() { Id = "ci.infrastructure/immutable", Partition = "core" }] };
        var ownedPath = Path.Combine(fixture.Root, "immutable.json");
        owned.Create(ownedPath);
        owned.Ci!.Attempt++;
        Reject(() => owned.Write(ownedPath), "Immutable report generations cannot change their CI owner.");
        Require(RegressionReport.Read(ownedPath).Ci!.Attempt == 2, "Rejected owner mutation leaves the original generation unchanged.");
    }

    private static void CollectorPreservesCommittedBytes()
    {
        using var fixture = new Fixture();
        foreach (var scenario in new[] { "normal", "zero", "missing", "corrupt", "bad-name", "no-zero" })
        {
            var source = Directory.CreateDirectory(Path.Combine(fixture.Root, "sources", scenario)).FullName;
            var destination = Path.Combine(fixture.Root, "bundles", scenario);
            var path = Path.Combine(source, "report.json");
            var report = new RegressionReport
            {
                Source = new() { Available = true, Commit = new string('a', 40), Tree = new string('b', 40), Fingerprint = new string('c', 64) },
                Cases = [new() { Id = "ci.infrastructure/fixture", Partition = "core" }]
            };
            report.Create(path);
            report.Write(path);
            report.Write(path);
            report.Cases[0].Outcome = "passed";
            report.Complete = true;
            report.FinishedUtc = DateTimeOffset.UtcNow;
            report.Write(path);
            string Generation(long index) => RegressionReport.GenerationPath(path, report.RunId, index);
            File.Copy(Generation(scenario == "zero" ? 0 : 1), path, true);
            if (scenario == "missing") File.Delete(path);
            if (scenario == "corrupt") File.WriteAllText(Generation(3), "{corrupt-latest");
            if (scenario == "bad-name") File.WriteAllText(Path.Combine(Path.GetDirectoryName(Generation(0))!, "invalid.json"), "{}");
            if (scenario == "no-zero") File.Delete(Generation(0));
            var child = $"{report.RunId}.{Guid.NewGuid():N}.child.json";
            var partial = $"{report.RunId}.{Guid.NewGuid():N}.child.json";
            foreach (var name in new[] { child, child + ".snapshot-000001.json", child + ".snapshot-000003.json",
                partial + ".snapshot-000001.json", partial + ".snapshot-000002.json", child + ".request.json",
                child + ".unfinished.tmp", "unrelated-private.txt" })
                File.WriteAllText(Path.Combine(source, name), name);
            var before = Directory.GetFiles(source, "*", SearchOption.AllDirectories).ToDictionary(file => file, File.ReadAllBytes);

            if (scenario is "bad-name" or "no-zero")
            {
                try { RegressionEvidenceCollector.Collect(path, destination); }
                catch (Exception ex) when (ex is InvalidDataException or FileNotFoundException) { continue; }
                throw new InvalidOperationException("An invalid generation set must fail collection.");
            }
            RegressionEvidenceCollector.Collect(path, destination);
            foreach (var (file, bytes) in before)
                Require(File.ReadAllBytes(file).SequenceEqual(bytes), "Collection cannot modify source evidence.");
            var projection = Path.Combine(destination, "report.json");
            if (scenario == "corrupt")
            {
                Reject(() => RegressionReport.Read(projection), "Never fall back to an older valid generation.");
                continue;
            }
            var read = RegressionReport.Read(projection);
            Require(read.Generation == 3 && read.Complete && read.Cases.Single().Outcome == "passed" &&
                read.Source.Available == (scenario != "missing"), "Retain the latest generation and conservative source identity.");
            Require(File.Exists(projection) == (scenario != "missing"), "Do not manufacture a projection.");
            var expected = new List<string> { Generation(0), Generation(3), Path.Combine(source, child),
                Path.Combine(source, child + ".snapshot-000003.json"), Path.Combine(source, partial + ".snapshot-000002.json") };
            if (scenario != "missing") expected.Add(path);
            if (scenario == "normal") expected.Add(Generation(1));
            Require(Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Length == expected.Count,
                "Export only the owned compact bundle without requests or temporary writes.");
            foreach (var file in expected)
                Require(File.ReadAllBytes(Path.Combine(destination, Path.GetRelativePath(source, file))).SequenceEqual(before[file]),
                    "Preserve diagnostic bytes.");
            Reject(() => RegressionEvidenceCollector.Collect(path, destination), "Do not replace an existing bundle.");
            Reject(() => RegressionEvidenceCollector.Collect(path, Path.Combine(source, "nested")), "Do not copy into the source.");
        }
    }

    private static async Task JobHistoryPreservesCompletePaginationAsync()
    {
        foreach (var fault in new[] { "", "truncated", "duplicate", "changed-total", "jobs-unavailable", "foreign-job",
            "foreign-run", "wrong-attempt", "missing", "attempt-unavailable", "missing-start", "invalid-start",
            "non-utc", "equal-start", "reversed-start", "unspecified" })
        {
            var requests = new List<string>();
            Task<JsonElement> Fetch(string endpoint)
            {
                requests.Add(endpoint);
                const string prefix = "repos/owner/repository/actions/runs/431/";
                Require(endpoint.StartsWith(prefix, StringComparison.Ordinal), "Read only the specified run.");
                var route = endpoint[prefix.Length..];
                if (route.StartsWith("jobs?", StringComparison.Ordinal))
                {
                    if (fault == "jobs-unavailable") throw new HttpRequestException();
                    var first = route == "jobs?filter=all&per_page=100&page=1";
                    Require(first || route == "jobs?filter=all&per_page=100&page=2", "Full job pages must be requested in order.");
                    var jobs = Enumerable.Range(first ? 1 : fault == "duplicate" ? 100 : 101, first ? 100 : fault == "truncated" ? 0 : 1)
                        .Select(id => new { id, run_id = !first && fault == "foreign-job" ? 999 : 431, raw = "retained" });
                    return Task.FromResult(JsonSerializer.SerializeToElement(new { total_count = !first && fault == "changed-total" ? 102 : 101, jobs }));
                }
                Require(route is "attempts/1" or "attempts/2", "Read exactly the requested attempts.");
                var firstAttempt = route == "attempts/1";
                if (!firstAttempt && fault == "attempt-unavailable") throw new HttpRequestException();
                if (!firstAttempt && fault == "missing") return Task.FromResult(JsonSerializer.SerializeToElement(new { }));
                var start = firstAttempt ? "2026-01-01T01:00:00Z" : fault switch
                {
                    "missing-start" => null, "invalid-start" => "2026-02-30T02:00:00Z",
                    "non-utc" => "2026-01-01T02:00:00+01:00", "equal-start" => "2026-01-01T01:00:00Z",
                    "reversed-start" => "2026-01-01T00:00:00Z", "unspecified" => "2026-01-01T02:00:00",
                    _ => "2026-01-01T02:00:00.0000000Z"
                };
                return Task.FromResult(JsonSerializer.SerializeToElement(new
                {
                    id = fault == "foreign-run" ? 999 : 431, run_attempt = firstAttempt || fault == "wrong-attempt" ? 1 : 2, run_started_at = start
                }));
            }

            byte[] snapshot;
            try { snapshot = await RegressionJobAttempts.FetchAsync("owner/repository", 431, 2, Fetch); }
            catch (Exception ex) when (fault.Length > 0 && ex is InvalidDataException or KeyNotFoundException or HttpRequestException) { continue; }
            Require(fault.Length == 0, "Invalid job history must fail closed.");
            var data = JsonSerializer.Deserialize<JsonElement>(snapshot);
            Require(requests.Count == 4 && data.GetProperty("jobs").GetArrayLength() == 101 &&
                data.GetProperty("jobs")[100].GetProperty("raw").GetString() == "retained" &&
                data.GetProperty("attempts")[1].GetProperty("runStartedAt").GetString() == "2026-01-01T02:00:00.0000000Z",
                "Both pages and authenticated UTC attempt boundaries remain intact.");
        }
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (Exception error) when (error is InvalidDataException or RegressionSelectionException or JsonException) { return; }
        throw new InvalidOperationException(reason);
    }
    private static void Require(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "FishAudio-CiInfrastructure-" + Guid.NewGuid().ToString("N"));
        internal Fixture() => Directory.CreateDirectory(Root);
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

}
