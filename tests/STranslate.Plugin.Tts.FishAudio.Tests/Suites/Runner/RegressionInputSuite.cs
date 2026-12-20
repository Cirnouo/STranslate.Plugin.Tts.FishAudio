using System.Text;
using System.Text.Json;
using static TestAssertions;

internal static class RegressionInputSuite
{
    private const string Product = "STranslate.Plugin.Tts.FishAudio/";
    private static readonly string First = new('a', 40);
    private static readonly string Other = new('b', 40);
    private static readonly RegressionTreeEntry Regular = new("100644", First);

    internal static void CompareTrees()
    {
        var from = Parse(Row("old/name.cs") + Row("equals") + Row("mode") + Row("content"));
        var to = Parse(Row("new/名字.cs") + Row("equals") + Row("mode", "100755") + Row("content", id: Other));
        var changes = from.Compare(to).ToArray();
        AssertEqual(true, changes.Select(item => item.Path).SequenceEqual(["content", "mode", "new/名字.cs", "old/name.cs"]),
            "Compare exact names in ordinal order and preserve both ends of a rename");
        AssertEqual(true, changes[0].Before == Regular && changes[0].After == new RegressionTreeEntry("100644", Other),
            "Keep both blob identities on an edit");
        AssertEqual(true, changes[1].Before == Regular && changes[1].After == new RegressionTreeEntry("100755", First),
            "A mode change does not have to change the blob");
        AssertEqual(true, changes[2].Before is null && changes[2].After == Regular &&
            changes[3].Before == Regular && changes[3].After is null, "Absence belongs to one endpoint");
        AssertEqual(0, to.Compare(to).Count(), "An identical tree has no changes");
    }

    internal static void RejectMalformedTrees()
    {
        foreach (var listing in new[]
        {
            Row("first") + Row("first"), Row("first") + Row("FIRST"), Row("d/x") + Row("D/y"),
            Row("d/x") + Row("d"), Row("bad")[..^1], Row("../bad"), Row("d//x"), Row("d\\x"),
            Row("x", "120000").Replace("blob", "tree", StringComparison.Ordinal), Row("x", "160000"),
            Row("bad").Replace(" 12\t", " BAD\t", StringComparison.Ordinal),
            Row("bad", id: "invalid"), Row("bad", id: new string('0', 40)), Row("x") + "\0"
        })
        {
            try { Parse(listing); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Accepted an ambiguous or incomplete Git tree");
        }
    }

    internal static void Readers()
    {
        const string entry = "repository.ci/managed-entrypoints";
        const string storage = "settings.storage/production-uses-settings-store-for-context-storage";
        const string absent = "repository.architecture/api-key-validation-state-was-removed";
        var registered = RegressionCatalog.Create().Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        AssertEqual(true, registered.IsSupersetOf([entry, storage, absent]), "All recorded readers are current cases");
        foreach (var deletion in new[] { false, true })
        {
            AssertReaders(Product + "ApiKeyValidationState.cs", deletion, [entry, storage, absent]);
            AssertReaders(Product + "SettingsStore.cs", deletion, [entry]);
            AssertReaders("docs/guide.unfamiliar", deletion, [entry]);
            AssertReaders("docs/evidences/old.cs", deletion, []);
            AssertReaders("tools/Example.cs", deletion, [entry, entry]);
        }

        var edited = new RegressionTreeEntry("100644", Other);
        AssertEqual(false, RegressionInputObservation.Readers(new("docs/guide.unfamiliar", Regular, edited)).Any(),
            "The entry point scan sees a path and does not read this content");
        var read = RegressionInputObservation.Readers(new("tests/sample.cs", Regular, edited)).Single();
        AssertEqual(new RegressionInputReader(entry, "file-content"), read, "Test source text is read even when membership is unchanged");
        AssertEqual(false, RegressionInputObservation.Readers(new("tests/sample.cs", Regular, new("100755", First))).Any(),
            "Mode-only changes do not change scanned bytes or path membership");

        static void AssertReaders(string path, bool deletion, string[] expected)
        {
            RegressionTreeChange change = deletion ? new(path, Regular, null) : new(path, null, Regular);
            var readers = RegressionInputObservation.Readers(change);
            AssertEqual(true, readers.Select(item => item.CaseId).SequenceEqual(expected), "Check readers on each side independently");
        }
    }

    internal static void EndpointEvidence()
    {
        const string transition = Product + "ApiKeyValidationState.cs";
        var baseline = Parse(Row("docs/old") + Row("tests/sample.cs") + Row(transition));
        var previous = RegressionTree.Parse(Other, First, Encoding.UTF8.GetBytes(Row("docs/new")));
        var target = RegressionTree.Parse(new string('c', 40), new string('d', 40), Encoding.UTF8.GetBytes(
            Row("docs/new") + Row("tests/sample.cs", id: Other) + Row("link", "120000") + Row(transition, "120000") +
            $"160000 commit {Other}       -\tmodule\0" + Row("docs/evidences/raw")));
        var json = RegressionInputObservation.Describe(baseline, target, previous, []);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var first = root.GetProperty("Baseline").GetProperty("Changes").EnumerateArray()
            .ToDictionary(item => item.GetProperty("Path").GetString()!);
        var update = root.GetProperty("Previous").GetProperty("Changes").EnumerateArray()
            .ToDictionary(item => item.GetProperty("Path").GetString()!);
        AssertEqual(true, first.ContainsKey("docs/old") && first.ContainsKey("docs/new") &&
            !update.ContainsKey("docs/old") && !update.ContainsKey("docs/new"), "Independent comparisons preserve rename evidence");
        AssertEqual(1, first["tests/sample.cs"].GetProperty("Readers").GetArrayLength(), "Baseline edit only reads source text");
        AssertEqual(2, update["tests/sample.cs"].GetProperty("Readers").GetArrayLength(), "New path also affects enumeration");
        AssertEqual("missing-case", first["docs/old"].GetProperty("Unresolved").GetString(), "Report absent owners");
        AssertEqual("no-modeled-reader", first["docs/evidences/raw"].GetProperty("Unresolved").GetString(), "Unmodeled paths stay unresolved");
        AssertEqual(3, first[transition].GetProperty("Readers").GetArrayLength(), "Keep readers of the former file across a type change");
        AssertEqual(0, update[transition].GetProperty("Readers").GetArrayLength(), "A link alone has no regular file evidence");
        using var reverse = JsonDocument.Parse(RegressionInputObservation.Describe(target, baseline, null, []));
        var replacement = reverse.RootElement.GetProperty("Baseline").GetProperty("Changes").EnumerateArray()
            .Single(item => item.GetProperty("Path").GetString() == transition);
        AssertEqual(3, replacement.GetProperty("Readers").GetArrayLength(), "Keep readers of a replacement file");
        foreach (var path in new[] { "module", "link", transition })
            AssertEqual("non-regular-input", first[path].GetProperty("Unresolved").GetString(), "Keep unsupported inputs local");
        using var empty = JsonDocument.Parse(RegressionInputObservation.Describe(target, target, previous, []));
        AssertEqual(0, empty.RootElement.GetProperty("Baseline").GetProperty("Changes").GetArrayLength(), "Keep an empty baseline");
        AssertEqual(update.Count, empty.RootElement.GetProperty("Previous").GetProperty("Changes").GetArrayLength(),
            "An empty comparison never erases the other comparison");
    }

    internal static async Task CommittedObservationAsync()
    {
        var source = await RegressionSource.CaptureAsync();
        var head = source.Identity.Commit ?? throw new InvalidDataException();
        using var writer = new StringWriter();
        RegressionCase[] registry = [new("example", "core", () => throw new InvalidOperationException("Unexpected dispatch"))];
        var result = await RegressionInputObservation.RunAsync(["--inspect-inputs", head, head, head], source.Root, registry, writer);
        AssertEqual(0, result, "Read committed inputs without dispatch");
        using var document = JsonDocument.Parse(writer.ToString());
        var observation = document.RootElement;
        AssertEqual("partial", observation.GetProperty("Scope").GetString(), "An observation never certifies empty coverage");
        var replay = observation.GetProperty("Replay").EnumerateArray().Select(item => item.GetString()!).ToArray();
        using var second = new StringWriter();
        await RegressionInputObservation.RunAsync(replay, source.Root, registry, second);
        AssertEqual(writer.ToString(), second.ToString(), "The JSON carries reproducible arguments");
        foreach (var side in new[] { "Target", "Baseline", "Previous" })
        {
            var endpoint = observation.GetProperty(side);
            AssertEqual(head, endpoint.GetProperty("Commit").GetString(), "Commit identity is preserved");
            AssertEqual(source.Identity.Tree, endpoint.GetProperty("Tree").GetString(), "Tree identity is preserved");
            AssertEqual(true, endpoint.GetProperty("Count").GetInt32() > 0, "Repository inputs were enumerated");
            if (side != "Target")
                AssertEqual(0, endpoint.GetProperty("Changes").GetArrayLength(), "Identical snapshots stay distinct in the output");
        }
    }

    private static string Row(string path, string mode = "100644", string? id = null) => $"{mode} blob {id ?? First}      12\t{path}\0";
    private static RegressionTree Parse(string listing) => RegressionTree.Parse(First, Other, Encoding.UTF8.GetBytes(listing));
}
