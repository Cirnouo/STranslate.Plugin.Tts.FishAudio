using System.Text.Json;
using FishAudioBuild;
using static TestAssertions;

internal static class BindingExportSuite
{
    private static readonly string First = new('a', 40);
    private static readonly string Second = new('b', 40);
    private static readonly string Runner = new('c', 64);
    private const string Sdk = "10.0.405";
    private static RegressionTree Tree => RegressionTree.Parse(First, Second, []);
    private static BindingManifest Sample => BindingManifest.Create(Tree, First, "Release", Sdk, Runner, RegressionCatalog.Create());

    internal static void Identity()
    {
        AssertEqual(First, BindingExport.RequireRevision("1.0.0+" + First, First), "Require the actual compiled revision");
        foreach (var version in new[] { null, "1.0.0", "1.0.0+" + Second, "1+" + First[..7], "1++" + First })
        {
            try { BindingExport.RequireRevision(version, First); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Expected stale or missing build identity");
        }

        var sample = Sample;
        AssertEqual(true, sample.Matches(Tree, Sdk), "An endpoint matches its own build");
        foreach (var value in new[]
        {
            sample with { Commit = Second }, sample with { Revision = Second }, sample with { Tree = First },
            sample with { RunnerSha256 = First }, sample with { Sdk = "1.0" }, sample with { Format = "old" },
            sample with { Configuration = "Debug" }
        }) AssertEqual(false, value.Matches(Tree, Sdk), "Do not accept incompatible evidence");
    }

    internal static void Declarations()
    {
        var cases = RegressionCatalog.Create();
        var sample = Sample;
        AssertEnumerableEqual(cases.Select(item => item.Id), sample.Cases.Select(item => item.Id),
            "Export registration order without invoking any case");
        foreach (var (item, row) in cases.Zip(sample.Cases))
        {
            AssertEqual(item.Partition, row.Partition, "Partition identity");
            AssertEnumerableEqual(item.Requires, row.Requires, "Hard edges");
            AssertEnumerableEqual(item.After, row.After, "Ordering edges");
        }

        AssertEqual(2, sample.Readers.Count(item => item.Read == "must-be-absent"), "Retain readers of absent paths");
        AssertEqual(3, sample.Readers.Count(item => item.Kind == "rule"), "Retain predicates for new paths");
        AssertEqual(3, sample.Readers.Count(item => item.Read == FlagInputs.EmbeddedRead), "Three embedded declarations");
        var expected = RegressionInputObservation.Readers(new(FlagInputs.Cover, new("100644", First), new("100644", Second)));
        AssertEnumerableEqual(expected, sample.Readers.Where(item => item.Subject == FlagInputs.Cover).Select(item => item.Reader),
            "Export precisely the current cover readers");
        AssertEqual(true, sample.Readers.All(item => sample.Cases.Any(row => row.Id == item.CaseId)),
            "Readers reference registered cases");
    }

    internal static void Integrity()
    {
        var folder = Directory.CreateTempSubdirectory("fish-bindings-");
        try
        {
            var repo = new RepositoryLayout(folder.FullName);
            Directory.CreateDirectory(repo.OwnedPath(BindingEvidence.Folder));
            BindingEvidence Store(BindingManifest manifest)
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
                var key = ProjectInputManifest.Digest(bytes);
                File.WriteAllBytes(repo.OwnedPath($"{BindingEvidence.Folder}/{key}.json"), bytes);
                return BindingEvidence.Load(repo, key, Tree, Sdk);
            }

            var value = Sample;
            var stored = Store(value);
            AssertEqual("recorded", stored.Status, "Read the canonical recorded manifest");
            AssertEqual("unsupported", BindingEvidence.Load(repo, "unsupported", Tree, Sdk).Status, "An old runner has no export");
            AssertEqual("missing", BindingEvidence.Load(repo, "-", Tree, Sdk).Status, "Missing evidence");
            AssertEqual("unresolved-sdk", BindingEvidence.Load(repo, stored.Digest, Tree, null).Status, "No SDK proof");
            AssertEqual("stale", Store(value with { Revision = Second }).Status, "Different build");
            AssertEqual("invalid", Store(value with { Readers = [.. value.Readers, value.Readers[0]] }).Status, "Duplicate edge");
            AssertEqual("invalid", Store(value with { Readers = [value.Readers[0] with { CaseId = "unknown/case" }] }).Status,
                "Reject references to missing registrations");
            AssertEqual("invalid", Store(value with { Cases = [.. value.Cases, value.Cases[0]] }).Status, "Duplicate registration");
            File.WriteAllText(repo.OwnedPath($"{BindingEvidence.Folder}/{stored.Digest}.json"), "{}");
            AssertEqual("digest-mismatch", BindingEvidence.Load(repo, stored.Digest, Tree, Sdk).Status, "Reject edited bytes");
        }
        finally { folder.Delete(true); }
    }
}
