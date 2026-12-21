using System.Text;
using static TestAssertions;

internal static partial class RegressionProcessSuite
{
    private const string EntrypointCheck = "repository.ci/managed-entrypoints";

    private static RegressionCase[] DocumentCases() => RegressionCatalog.Create()
        .Where(item => item.Id is DocumentFixtureCase.Release or EntrypointCheck or DocumentFixtureCase.Translations).ToArray();

    internal static void DocumentOwners()
    {
        var cases = DocumentCases();
        AssertEqual(3, cases.Length, "Keep both contracts and the independent enumerator");
        AssertEqual(7, RegressionFixture.InputsFor(cases[0]).Count, "Release reads the overviews");
        AssertEqual(0, RegressionFixture.InputsFor(cases[1]).Count, "Enumeration needs no particular README");
        AssertEqual(12, RegressionFixture.InputsFor(cases[2]).Count, "Translation reads the overviews and guides");
        AssertEqual(19, DocumentFixtureCase.Declarations(cases).Count(), "Keep every content read");
        var keys = DocumentFixture.All.Select(input => input.Key).ToArray();
        AssertEqual(12, keys.Distinct(StringComparer.Ordinal).Count(), "Distinct document keys");
        AssertEqual(string.Join(',', keys), RegressionFixture.Keys(cases[2]), "Ordered explanation");
        AssertThrows<RegressionSelectionException>(() => RegressionSchedule.ValidateOwners([cases[0] with { Smoke = true }]),
            "A fixture owner cannot become an independent smoke check");

        var changes = new RegressionChanges(new string('c', 40), [new("docs/README.ko.md", 'M', "100644", "100644")]);
        var release = cases[0];
        var translations = cases[2];
        foreach (var wrong in new RegressionCase[][]
        {
            [release], [release, translations, release], [release, translations, release with { Id = "extra/reader" }],
            [release with { Partition = "native-input" }, translations],
            [release with { Run = translations.Run }, translations],
            [release with { Run = cases[1].Run }, translations],
            [release with { Run = cases[1].Run + release.Run }, translations]
        })
            AssertEqual(true, RegressionImpact.SelectChanges(wrong, changes).ConservativeFallback,
                "Loss, duplication, rebinding and multicast cannot hide document consumers");
    }

    internal static void DocumentBatch(string missing)
    {
        using var fixture = new ProcessFixture();
        var root = Path.GetDirectoryName(fixture.Path)!;
        var cases = DocumentCases();
        var report = fixture.Report(cases);
        var reads = new List<string>();
        var overview = missing is "overview" or "both";
        var guide = missing is "guide" or "both";
        foreach (var input in DocumentFixture.All)
        {
            if ((overview && input.Key == "overview-en") || (guide && input.Key == "guide-ko")) continue;
            var file = Path.Combine(root, input.SourcePath);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, input.Key);
        }

        using var batch = new RegressionFixtureBatch();
        var ready = batch.Prepare(cases, report, input =>
        {
            reads.Add(input.Key);
            return input.Open(root, root);
        });
        report.Write(fixture.Path);
        var rows = RegressionReport.Read(fixture.Path).Cases;
        AssertEqual(1, reads.Count(key => key == "overview-en"), "Share both successes and failures");
        AssertEqual(overview ? 1 : 12, reads.Count, "Stop at the first missing input per owner");
        AssertEqual(overview ? "overview-en" : null, rows[0].InputBlock?.Key, "Release only needs overviews");
        AssertEqual(true, rows[1].InputBlock is null && ready.Contains(cases[1]), "Always enumerate");
        AssertEqual(overview ? "overview-en" : guide ? "guide-ko" : null, rows[2].InputBlock?.Key, "First unmet prerequisite");
        AssertEqual(true, rows.Where(row => row.InputBlock is not null).All(row =>
            row.Outcome == "not-run" && row.ChildRequestId is null && row.InputBlock!.Reason == "missing"),
            "No attempt claimed for a blocked consumer");
        var proofs = batch.Proofs(ready);
        AssertEqual(overview ? 0 : guide ? 7 : 12, proofs?.Length ?? 0, "Prove exactly the dispatched inputs");
        RegressionFixtureBatch.Bind(ready, proofs);
        AssertEqual(true, batch.Proofs([cases[1]]) is null, "An independent suffix cannot borrow document proofs");
        if (overview) return;
        var fileName = Path.Combine(root, "README.md");
        AssertThrows<IOException>(() => File.WriteAllText(fileName, "change"), "Shared inputs stay pinned");
        batch.Dispose();
        File.WriteAllText(fileName, "change");
    }

    internal static void DocumentProofs()
    {
        var cases = DocumentCases();
        var proofs = DocumentFixture.All.Select(input => new RegressionFixtureProof(input.Key, new string('c', 64))).ToArray();
        foreach (var wrong in new RegressionFixtureProof[]?[] { null, [], proofs[..7], [.. proofs, proofs[0]],
            [proofs[1], proofs[0], .. proofs[2..]], [proofs[0], .. proofs[2..], proofs[0]],
            [proofs[0] with { Digest = "stale" }, .. proofs[1..]] })
            AssertThrows<InvalidDataException>(() => RegressionFixtureBatch.Bind(cases, wrong), "Require exact document evidence");
        RegressionFixtureBatch.Bind(cases, proofs);
        AssertThrows<InvalidDataException>(() => RegressionFixtureBatch.Bind(cases, proofs), "Do not rebind a consumer");
    }

    internal static void DocumentContent()
    {
        using var fixture = new ProcessFixture();
        var root = Path.GetDirectoryName(fixture.Path)!;
        var overview = DocumentFixture.Overviews.Single(item => item.Key == "overview-zh-cn");
        var path = Path.Combine(root, overview.SourcePath);
        File.WriteAllText(path, "检查", Encoding.Unicode);
        string digest;
        using (var lease = overview.Open(root, root)) digest = lease.Digest;
        AssertEqual("检查", overview.Read(root, digest), "Honor the byte order mark");
        File.WriteAllText(path, "改变", Encoding.Unicode);
        AssertThrows<InvalidDataException>(() => overview.Read(root, digest), "Same length is not the same input");
        var nested = Directory.CreateDirectory(Path.Combine(root, "nested")).FullName;
        AssertThrows<FileNotFoundException>(() => overview.Read(nested, null), "No search above the checkout");
        AssertThrows<FileNotFoundException>(() => overview.Read(null, null), "Require the source root");
    }

    internal static void DocumentAndAudioProofs()
    {
        var docs = DocumentCases();
        var audio = RegressionCatalog.Create().Single(item => item.Id == Truncated);
        RegressionCase[] cases = [docs[0], audio, docs[2]];
        var digest = new string('d', 64);
        var overviews = DocumentFixture.Overviews.Select(input => new RegressionFixtureProof(input.Key, digest));
        var guides = DocumentFixture.Guides.Select(input => new RegressionFixtureProof(input.Key, digest));
        RegressionFixtureProof mp3 = new(PlaybackFixture.Tone.Key, digest);
        AssertThrows<InvalidDataException>(() => RegressionFixtureBatch.Bind(cases, [mp3, .. overviews, .. guides]),
            "Order proofs by first actual consumer");
        RegressionFixtureBatch.Bind(cases, [.. overviews, mp3, .. guides]);
    }
}
