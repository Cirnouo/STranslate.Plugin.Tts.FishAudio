using System.Text;
using System.Text.Json;
using FishAudioBuild;
using static TestAssertions;

internal static class FlagInputSuite
{
    private static readonly string First = new('a', 40);
    private static readonly string Second = new('b', 40);
    private static readonly RegressionTreeEntry Old = new("100644", First);
    private static readonly RegressionTreeEntry New = new("100644", Second);
    private const string Folder = "STranslate.Plugin.Tts.FishAudio/Assets/Flags/";
    private const string Labels = "popup.language-tags/labels-explicit-culture-trusted-flags";

    internal static void Generation()
    {
        var script = new RegressionTreeChange(FlagInputs.Script, Old, New);
        var generation = FlagInputs.Generator(script)!;
        AssertEqual("regeneration-unverified", generation.Status, "No regeneration claim");
        AssertEnumerableEqual(new[] { Folder + "countries.json", Folder + "countries.png", Folder + "language.png" },
            generation.PotentialOutputs, "Do not include the separately copied license");
        AssertEqual(false, RegressionInputObservation.Readers(script).Any(), "A script edit alone has no flag reader");
        foreach (var change in new[] { script with { Before = null }, script with { After = null } })
        {
            AssertEqual(3, FlagInputs.Generator(change)!.PotentialOutputs.Length, "Membership affects the generation relation");
            AssertEqual("git-path", RegressionInputObservation.Readers(change).Single().Read, "Retain actual repository enumeration");
        }
        AssertEqual(true, FlagInputs.Generator(script with { After = Old with { Mode = "100755" } }) is null,
            "No generator inference for a mode-only change");
        var working = WorkObservation.Change(FlagInputs.Script, Old, null, new string('e', 64));
        AssertEqual(3, working.Generation!.PotentialOutputs.Length, "Retain potential outputs for working edits");
        AssertEqual(0, working.Readers.Length, "Keep potential outputs separate from working readers");
    }

    internal static void Readers()
    {
        var catalog = RegressionCatalog.Create();
        var expected = catalog.Select(item => item.Id).Where(id =>
            id.StartsWith("popup.language-tags/cards/", StringComparison.Ordinal) ||
            id.StartsWith("cards.layout/", StringComparison.Ordinal) && id != "cards.layout/cold-construction" ||
            id.StartsWith("cards.layout.", StringComparison.Ordinal)).ToArray();
        var cover = new RegressionTreeChange(FlagInputs.Cover, Old, New);
        var readers = RegressionInputObservation.Readers(cover).ToArray();
        AssertEnumerableEqual(expected, readers.Where(item => item.Read == FlagInputs.DiskRead)
            .Select(item => item.CaseId).ToArray(), "Bind the actual cover fixture registrations in catalog order");
        AssertEqual(Labels, readers.Single(item => item.Read == FlagInputs.EmbeddedRead).CaseId,
            "The embedded assertion is distinct from the disk cover fixtures");
        foreach (var name in new[] { "countries.png", "countries.json" })
        {
            var path = Folder + name;
            var read = RegressionInputObservation.Readers(cover with { Path = path }).Single();
            AssertEqual(Labels, read.CaseId, "Atlas files are not disk covers");
            AssertEqual(FlagInputs.EmbeddedRead, read.Read, "The suite checks embedded resource names");
        }
        foreach (var change in new[]
        {
            cover with { Path = Folder + "README.md" }, cover with { Path = "docs/language.png" },
            cover with { After = Old with { Mode = "100755" } }
        }) AssertEqual(false, RegressionInputObservation.Readers(change).Any(), "Avoid name and mode-only false matches");
        var deletion = WorkObservation.Change(FlagInputs.Cover, Old, null, null);
        AssertEqual(expected.Length, deletion.Readers.Count(item => item.Read == FlagInputs.DiskRead),
            "Removing a file preserves its old path readers");
    }

    internal static void Embedding()
    {
        var role = new ProjectRole(RepositoryLayout.Projects[0], "net10.0-windows", "EmbeddedResource", "", "", "", "", "");
        foreach (var after in new ProjectRole[][]
        {
            [], [role with { LogicalName = "changed" }], [role with { Kind = "None" }],
            [role with { Project = RepositoryLayout.Projects[1] }]
        })
        {
            var reader = FlagInputs.RoleReaders(FlagInputs.Cover, [role], after).Single();
            AssertEqual(Labels, reader.CaseId, "Embedding changes alone do not affect disk lookup");
            AssertEqual(Labels, FlagInputs.RoleReaders(FlagInputs.Cover, after, [role]).Single().CaseId,
                "Keep either side of a change");
        }
        AssertEqual(false, FlagInputs.EmbeddingChanged(FlagInputs.Cover, null, [role]), "Missing evidence remains unknown");
        AssertEqual(false, FlagInputs.EmbeddingChanged(FlagInputs.Cover, [role],
            [role with { CopyToOutputDirectory = "Always" }, role with { Kind = "None" }]), "Ignore unrelated project roles");
    }

    internal static void Endpoints()
    {
        RegressionTree Tree(string head, string script, string output)
        {
            var rows = $"100644 blob {script} 12\t{FlagInputs.Script}\0" +
                $"100644 blob {output} 10\t{Folder}countries.json\0";
            return RegressionTree.Parse(head, head, Encoding.UTF8.GetBytes(rows));
        }
        var json = RegressionInputObservation.Describe(Tree(First, First, Second), Tree(Second, Second, Second),
            Tree(new string('c', 40), Second, First), RegressionCatalog.Create());
        using var parsed = JsonDocument.Parse(json);
        var root = parsed.RootElement;
        AssertEqual("running-catalog", root.GetProperty("ReaderScope").GetString(), "Do not claim historical case bindings");
        var script = root.GetProperty("Baseline").GetProperty("Changes").EnumerateArray().Single();
        var asset = root.GetProperty("Previous").GetProperty("Changes").EnumerateArray().Single();
        AssertEqual(3, script.GetProperty("Generation").GetProperty("PotentialOutputs").GetArrayLength(), "Script-only comparison");
        AssertEqual(0, script.GetProperty("Readers").GetArrayLength(), "No candidate leakage from the previous tip");
        var reader = asset.GetProperty("Readers").EnumerateArray().Single();
        AssertEqual(Labels, reader.GetProperty("CaseId").GetString(), "An independent asset comparison has an assertion");
        AssertEqual(true, reader.GetProperty("Registered").GetBoolean(), "The assertion is still registered");
    }
}
