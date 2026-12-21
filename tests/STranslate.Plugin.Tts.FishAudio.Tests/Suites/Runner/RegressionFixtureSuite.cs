using FishAudioBuild;
using static TestAssertions;

internal static partial class RegressionProcessSuite
{
    private const string Playback = "playback.streaming/";
    private const string Truncated = Playback + "mp3-truncated-final-frame";
    private const string Backpressure = Playback + "mp3-frame-backpressure";
    private const string Variable = Playback + "mp3-split-frames-and-vbr-metadata";
    private const string InlineHeader = Playback + "mp3-oversized-id3-metadata";

    internal static Task FixtureReadersAsync()
    {
        var items = RegressionCatalog.Create();
        var declarations = PlaybackFixtureReaders.Declarations(items).ToArray();
        AssertEqual(3, declarations.Length, "Three independent consumers");
        foreach (var input in new[] { PlaybackFixture.Tone, PlaybackFixture.Variable })
        {
            string[] ids = input == PlaybackFixture.Tone ? [Truncated, Backpressure] : [Variable];
            AssertEnumerableEqual(ids, declarations.Where(binding => binding.Subject == input.SourcePath)
                .Select(binding => binding.CaseId), "Export the actual readers");
            var path = input.SourcePath;
            var oldFile = new RegressionTreeEntry("100644", new string('a', 40));
            var newFile = new RegressionTreeEntry("100644", new string('b', 40));
            foreach (var change in new RegressionTreeChange[] { new(path, oldFile, newFile),
                new(path, oldFile, null), new(path, null, newFile) })
                AssertEnumerableEqual(ids, RegressionInputObservation.Readers(change)
                    .Where(read => read.Read == PlaybackFixtureReaders.Read).Select(read => read.CaseId),
                    "Add, remove and edit track the exact consumers");
            ProjectRole output = new(RepositoryLayout.Projects[1], "net10.0-windows", "Content",
                "", "", "Fixtures/" + input.FileName, "PreserveNewest", "");
            foreach (var modified in new[] { output with { CopyToOutputDirectory = "Never" },
                output with { TargetPath = "other.mp3" } })
                AssertEnumerableEqual(ids, PlaybackFixtureReaders.For(path, false, [output], [modified])
                    .Select(reader => reader.CaseId), "Copy changes can affect unchanged inputs");
            AssertEqual(false, PlaybackFixtureReaders.For(path, false, [output], [output]).Any(), "Unchanged role");
            AssertEqual(false, PlaybackFixtureReaders.For("other/" + input.FileName, true).Any(), "Exact path only");
        }
        return Task.CompletedTask;
    }

    internal static Task FixtureBatchAsync(string scenario)
    {
        using var fixture = new ProcessFixture();
        var root = Path.GetDirectoryName(fixture.Path)!;
        var output = Path.Combine(root, "output");
        var tone = PlaybackFixture.Tone;
        var variable = PlaybackFixture.Variable;
        var items = RegressionCatalog.Create().Where(item =>
            item.Id is Truncated or Backpressure or Variable or InlineHeader).ToArray();
        byte[] Reference(PlaybackFixture input) => input == tone ? [1, 2, 3] : [4, 5, 6];
        if (scenario == "unrelated") items = items.Where(item => item.Id == InlineHeader).ToArray();
        foreach (var input in items.Select(PlaybackFixture.For).OfType<PlaybackFixture>().Distinct())
        {
            var source = Path.Combine(root, input.SourcePath);
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllBytes(source, Reference(input));
            var copied = Path.Combine(output, "Fixtures", input.FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(copied)!);
            File.Copy(source, copied);
            if (scenario == "missing" && input == tone) File.Delete(source);
            if ((scenario == "tone" && input == tone) || (scenario == "vbr" && input == variable))
            {
                var timestamp = File.GetLastWriteTimeUtc(copied);
                var bytes = File.ReadAllBytes(copied);
                bytes[^1] ^= 1;
                File.WriteAllBytes(copied, bytes);
                File.SetLastWriteTimeUtc(copied, timestamp);
            }
        }

        var report = fixture.Report(items);
        var reads = new List<string>();
        using var batch = new RegressionFixtureBatch();
        var ready = batch.Prepare(items, report, fixtureInput =>
        {
            var input = (PlaybackFixture)fixtureInput;
            reads.Add(input.Key);
            using var baseline = new MemoryStream(Reference(input));
            return input.OpenAgainst(scenario == "standalone" ? null : root, output, baseline);
        });
        report.Write(fixture.Path);
        var blocked = RegressionReport.Read(fixture.Path).Cases.Where(item => item.InputBlock is not null).ToArray();
        string[] expected = scenario switch
        {
            "missing" or "tone" => [Truncated, Backpressure],
            "vbr" => [Variable],
            _ => []
        };
        AssertEnumerableEqual(expected, blocked.Select(row => row.Id), "Only direct readers are blocked");
        AssertEqual(true, blocked.All(row => row.Outcome == "not-run" && row.ChildRequestId is null &&
            row.InputBlock!.Reason == (scenario == "missing" ? "missing" : "mismatch")), "Block before dispatch");
        AssertEnumerableEqual(items.Select(item => item.Id).Except(expected), ready.Select(item => item.Id),
            "Retain all other cases in order including the inline header");
        AssertEqual(scenario == "unrelated" ? 0 : 2, reads.Count, "Once per selected input even on failure");
        var proofs = batch.Proofs(ready);
        RegressionFixtureBatch.Bind(ready, proofs);
        if (scenario == "standalone")
        {
            var path = Path.Combine(output, "Fixtures", tone.FileName);
            AssertThrows<IOException>(() => File.WriteAllBytes(path, [1]), "Keep the input pinned until exit");
            batch.Dispose();
            File.WriteAllBytes(path, [1]);
            using var baseline = new MemoryStream(Reference(tone));
            AssertThrows<InvalidDataException>(() => tone.OpenAgainst(null, output, baseline),
                "The copied file cannot vouch for itself");
        }
        return Task.CompletedTask;
    }

    internal static Task FixtureGraphAsync()
    {
        using var fixture = new ProcessFixture();
        var sample = RegressionCatalog.Create().Single(item => item.Id == Truncated);
        RegressionCase[] items = [
            sample,
            new("sample/needs-input", "core", () => Task.CompletedTask) { Requires = [Truncated] },
            new("sample/needs-consumer", "core", () => Task.CompletedTask) { Requires = ["sample/needs-input"] },
            new("sample/ordered", "core", () => Task.CompletedTask) { After = [Truncated] }
        ];
        RegressionCaseGraph.Validate(items);
        var report = fixture.Report(items);
        using var batch = new RegressionFixtureBatch();
        var ready = batch.Prepare(items, report, _ => throw new IOException());
        report.Write(fixture.Path);
        var rows = RegressionReport.Read(fixture.Path).Cases;
        AssertEqual("sample/ordered", ready.Single().Id, "Order alone does not require this input");
        AssertEqual("unreadable", rows[0].InputBlock?.Reason, "A controlled I/O failure stops only its readers");
        AssertEqual(Truncated, rows[1].BlockedBy?.Single(), "Immediate hard prerequisite");
        AssertEqual("sample/needs-input", rows[2].BlockedBy?.Single(), "Transitive dependency");
        AssertEqual(true, batch.Proofs(ready) is null, "No fixture evidence for an independent child");
        return Task.CompletedTask;
    }

    internal static async Task FixtureAndFailureAsync()
    {
        using var fixture = new ProcessFixture();
        var sample = RegressionCatalog.Create().Single(item => item.Id == Truncated);
        RegressionCase[] items = [
            sample,
            new("sample/fails", "core", () => Task.CompletedTask),
            new("sample/shared", "core", () => Task.CompletedTask) { Requires = [Truncated, "sample/fails"] }
        ];
        RegressionCaseGraph.Validate(items);
        var report = fixture.Report(items, BoundarySource());
        var started = new List<string>();
        using var host = new RegressionProcessHost(info =>
        {
            var request = RegressionProcessProtocol.Read<RegressionChildRequest>(info.ArgumentList[^1]);
            started.AddRange(request.CaseIds);
            var manifest = RegressionChildManifest.Create(request);
            manifest.Final = true;
            manifest.AssertionModule = typeof(RegressionChildHost).Module.ModuleVersionId;
            manifest.Cases[0].Outcome = "failed";
            manifest.Cases[0].ExceptionType = typeof(InvalidOperationException).FullName;
            manifest.Cases[0].FailureStage = "case";
            RegressionProcessProtocol.WriteNew(request.ManifestPath, manifest);
            return FakeChild.ForManifest(request, manifest);
        }, openFixture: _ => throw new FileNotFoundException());
        await host.ExecuteAsync(items, report, fixture.Path);
        var rows = RegressionReport.Read(fixture.Path).Cases;
        AssertEnumerableEqual(new[] { "sample/fails" }, started, "Run only the independent owner");
        AssertEnumerableEqual(new[] { Truncated, "sample/fails" }, rows[2].BlockedBy,
            "Keep both direct blockers after a terminal failure without a suffix");
        AssertEqual("failed", rows[1].Outcome, "Keep the original failure");
        AssertEqual("not-run", rows[2].Outcome, "No dispatch without positive evidence");
    }

    internal static Task FixtureProofAsync()
    {
        var sample = RegressionCatalog.Create().Single(item => item.Id == Truncated);
        AssertThrows<InvalidDataException>(() => RegressionFixtureBatch.Bind([sample], null), "Missing proof");
        var digest = new string('a', 64);
        AssertThrows<InvalidDataException>(() => RegressionFixtureBatch.Bind([sample],
            [new(PlaybackFixture.Variable.Key, digest)]), "Wrong input key");
        AssertThrows<InvalidDataException>(() => RegressionFixtureBatch.Bind([sample],
            [new(PlaybackFixture.Tone.Key, "malformed")]), "Malformed proof");
        RegressionFixtureBatch.Bind([sample], [new(PlaybackFixture.Tone.Key, digest)]);
        AssertThrows<InvalidDataException>(() => RegressionFixtureBatch.Bind([sample],
            [new(PlaybackFixture.Tone.Key, digest)]), "One binding per child");
        return Task.CompletedTask;
    }
}
