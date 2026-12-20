using System.Text;
using System.Text.Json;
using static TestAssertions;

internal static class SelectionComparisonSuite
{
    private static readonly string First = new('a', 40);
    private static readonly string Second = new('b', 40);
    private const string Compare = "--compare-selection";

    private static RegressionCase Owner(string id) => new(id, "core", () => throw new InvalidOperationException("Unexpected dispatch"));

    private static string[] Ids(JsonElement value, string key) =>
        value.GetProperty(key).EnumerateArray().Select(item => item.GetProperty("Id").GetString()!).ToArray();

    private static RegressionTree Tree(string commit, string path) =>
        RegressionTree.Parse(commit, commit, Encoding.UTF8.GetBytes($"100644 blob {commit} 12\t{path}\0"));

    private static RegressionChanges Edit(string path) => new(First, [new(path, 'M', "100644", "100644")]);

    internal static void Options()
    {
        string[] basic = ["--inspect-inputs", First, Second];
        AssertEqual(false, InspectionOptions.Parse(basic).CompareSelection, "Keep inspection opt-in");
        AssertEqual(true, InspectionOptions.Parse([.. basic, "--projects", "-", "-", "--bindings", "-", "unsupported", Compare])
            .CompareSelection, "Read both evidence sections first");
        foreach (var suffix in new string[][] { [Compare, Compare], [First, Compare], [Compare, "--bindings", "-", "-"],
            [Compare, "--list"], [Compare, "--results", "unused"] })
        {
            try { InspectionOptions.Parse([.. basic, .. suffix]); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Accepted invalid comparison");
        }
        try { RegressionSelection.Parse(["--affected", Compare]); }
        catch (RegressionSelectionException error) when (error.Message == "unknown-option") { return; }
        throw new InvalidOperationException("Accepted comparison for execution");
    }

    internal static void Graph()
    {
        const string path = "docs/policies/csharp.md";
        RegressionCase[] registry =
        [
            Owner("suite/setup"), Owner("suite/earlier"), Owner("suite/consumer") with
            {
                Requires = ["suite/setup"], After = ["suite/earlier"]
            }
        ];
        var methods = new MethodImpact("direct-sequence-points-only",
            [new("tests/Example.cs", "partial", false, null, null, ["suite/consumer", "old/gone"])]);
        var delta = new BindingDelta("compared", [], [], [], false, [],
            [new("path", path, "read", "suite/consumer")]);
        var result = JsonSerializer.SerializeToElement(SelectionComparison.Describe(registry, Edit(path), [], delta, methods));
        AssertEqual("exempt", result.GetProperty("Status").GetString(), "Current prose exemption");
        AssertEqual(0, Ids(result, "RuleSelection").Length, "Evidence cannot change the rule");
        string[] expected = ["suite/setup", "suite/consumer"];
        AssertEnumerableEqual(expected, Ids(result, "Observed"), "Include hard prerequisites only");
        AssertEnumerableEqual(expected, result.GetProperty("ObservedOnly").Deserialize<string[]>(), "Keep catalog order");
        AssertEqual("old/gone", Ids(result, "OutsideCatalog").Single(), "Do not dispatch historical owners");
        var observed = result.GetProperty("Observed");
        AssertEqual("suite/consumer", observed[0].GetProperty("RequiredBy")[0].GetString(), "Explain closure");
        AssertEnumerableEqual(new[] { "direct-method", "removed-reader" },
            observed[1].GetProperty("Reasons").Deserialize<string[]>(), "Keep both reasons for one owner");
        var changed = JsonSerializer.SerializeToElement(SelectionComparison.Describe(
            [registry[0], registry[1], Owner("suite/consumer")], Edit(path), [], delta, methods));
        AssertEqual(false, result.GetProperty("CatalogDigest").GetString() == changed.GetProperty("CatalogDigest").GetString(),
            "The digest covers edges even when all IDs are unchanged");
    }

    internal static void Tone() => Fixture(PlaybackFixture.Tone, 2);
    internal static void Vbr() => Fixture(PlaybackFixture.Variable, 1);

    private static void Fixture(PlaybackFixture fixture, int count)
    {
        var registry = RegressionCatalog.Create();
        var path = fixture.SourcePath;
        var before = Tree(First, path);
        var after = Tree(Second, path);
        var json = RegressionInputObservation.Describe(before, after, null, registry, selection: Edit(path));
        using var doc = JsonDocument.Parse(json);
        var result = doc.RootElement.GetProperty("Comparison");
        var owners = registry.Where(item => PlaybackFixture.For(item) == fixture).Select(item => item.Id).ToArray();
        AssertEqual(count, owners.Length, "Independent decoder owners");
        AssertEnumerableEqual(owners, Ids(result, "Observed"), "Include only this file's readers");
        var selected = RegressionPlan.Create(registry, RegressionSelection.Parse(["--affected"]), null,
            [RegressionImpact.SelectChanges(registry, Edit(path))], false);
        AssertEnumerableEqual(selected.Cases.Select(item => item.Id), Ids(result, "RuleSelection"), "Use the current rule plan");
        AssertEqual(0, result.GetProperty("ObservedOnly").GetArrayLength(), "All observed owners are included");
        AssertEnumerableEqual(selected.Cases.Select(item => item.Id).Except(owners),
            result.GetProperty("RuleOnly").Deserialize<string[]>(), "The difference is separate from evidence");
    }

    internal static void Addition()
    {
        const string path = "STranslate.Plugin.Tts.FishAudio/ApiKeyValidationState.cs";
        var before = RegressionTree.Parse(First, First, []);
        var after = Tree(Second, path);
        var raw = Encoding.UTF8.GetBytes($":000000 100644 {new string('0', 40)} {Second} A\0{path}\0");
        var files = RegressionChange.Parse(raw, []) ?? throw new InvalidDataException();
        var registry = RegressionCatalog.Create();
        var json = RegressionInputObservation.Describe(before, after, null, registry, selection: new(First, files));
        using var doc = JsonDocument.Parse(json);
        var result = doc.RootElement.GetProperty("Comparison");
        AssertEqual("full-fallback", result.GetProperty("Status").GetString(), "New code keeps its fallback");
        AssertEqual(registry.Count, Ids(result, "RuleSelection").Length, "Fallback includes every ID");
        var readers = Ids(result, "Observed");
        AssertEqual(true, readers.ToHashSet(StringComparer.Ordinal).SetEquals([
            "repository.architecture/api-key-validation-state-was-removed", "repository.ci/managed-entrypoints",
            "settings.storage/production-uses-settings-store-for-context-storage"]), "Absence, enumeration and source reads");
    }

    internal static void HistoricalReaders()
    {
        var path = PlaybackFixture.Tone.SourcePath;
        var before = Tree(First, path);
        var after = Tree(Second, path);
        var owner = new RegisteredBinding("old/decoder", "core", [], []);
        var read = new ReaderBinding("path", path, PlaybackFixtureReaders.Read, owner.Id);
        BindingEvidence Evidence(RegressionTree tree)
        {
            var manifest = new BindingManifest(BindingManifest.Version, tree.Commit, tree.Tree, tree.Commit,
                "Release", "10.0.405", new string('c', 64), [owner], [read]);
            AssertEqual(true, manifest.Matches(tree, "10.0.405"), "Valid historical registration");
            return new(ProjectInputManifest.Digest(JsonSerializer.SerializeToUtf8Bytes(manifest)), "recorded", manifest);
        }
        var left = Evidence(before);
        var right = Evidence(after);
        var json = RegressionInputObservation.Describe(before, after, null, [Owner("new/decoder")],
            baselineBindings: left, targetBindings: right, selection: Edit(path));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        AssertEqual(0, root.GetProperty("Inputs").GetProperty("Baseline").GetProperty("BindingChanges")
            .GetProperty("AddedReads").GetArrayLength(), "The binding itself did not change");
        var comparison = root.GetProperty("Comparison");
        var retired = comparison.GetProperty("OutsideCatalog").EnumerateArray()
            .Single(row => row.GetProperty("Id").GetString() == owner.Id);
        AssertEnumerableEqual(new[] { "baseline-path-reader", "target-path-reader" },
            retired.GetProperty("Reasons").Deserialize<string[]>(), "Keep both endpoint proofs for a retired owner");
        AssertEqual(0, Ids(comparison, "Observed").Length, "Never substitute a new owner for a retired ID");
        var modeOnly = new RegressionTreeChange(path, new("100644", First), new("100755", First));
        AssertEqual(0, SelectionComparison.MatchPaths(left, new Dictionary<string, RegressionTreeChange>
            { [path] = modeOnly }).Length, "Mode alone does not alter bytes");
    }

    internal static void HistoricalAbsence()
    {
        const string path = "STranslate.Plugin.Tts.FishAudio/ApiKeyValidationState.cs";
        const string alternate = "STranslate.Plugin.Tts.FishAudio/apikeyvalidationstate.cs";
        var tree = Tree(First, alternate);
        var empty = RegressionTree.Parse(Second, Second, []);
        var normal = Tree(Second, path);
        var owner = new RegisteredBinding("old/absence", "core", [], []);
        var read = new ReaderBinding("path", path, "must-be-absent", owner.Id);
        var manifest = new BindingManifest(BindingManifest.Version, tree.Commit, tree.Tree, tree.Commit,
            "Release", "10.0.405", new string('c', 64), [owner],
            [read, read with { Read = PlaybackFixtureReaders.Read }, read with { Read = "unknown" }]);
        var evidence = new BindingEvidence(ProjectInputManifest.Digest(JsonSerializer.SerializeToUtf8Bytes(manifest)),
            "recorded", manifest);
        ReaderBinding[] Matches(RegressionTree before, RegressionTree after) =>
            SelectionComparison.MatchPaths(evidence, before.Compare(after).ToDictionary(item => item.Path, StringComparer.Ordinal));

        AssertEqual(read, Matches(empty, tree).Single(), "Windows absence check sees lowercase addition");
        AssertEqual(read, Matches(tree, empty).Single(), "Windows absence check sees lowercase removal");
        AssertEqual(PlaybackFixtureReaders.Read, Matches(tree, normal).Single().Read,
            "A case-only rename preserves membership and keeps exact byte declarations separate");
        AssertEqual(0, Matches(tree, Tree(Second, alternate)).Length, "Editing bytes does not change existence");
    }

    internal static async Task ReplayAsync()
    {
        var root = RegressionSource.FindSourceRoot() ?? throw new InvalidDataException();
        var head = Encoding.ASCII.GetString(await RegressionSource.ReadGitObjectsAsync(root, ["rev-parse", "--verify", "HEAD"])
            ?? throw new InvalidDataException()).TrimEnd('\r', '\n');
        string[] args = ["--inspect-inputs", head, head, "--bindings", "unsupported", "-", Compare];
        using var writer = new StringWriter();
        await RegressionInputObservation.RunAsync(args, root, [Owner("sample/one")], writer);
        using var doc = JsonDocument.Parse(writer.ToString());
        var top = doc.RootElement;
        AssertEqual("frozen-selection-v1", top.GetProperty("Observation").GetString(), "Comparison format");
        AssertEnumerableEqual(args, top.GetProperty("Replay").Deserialize<string[]>(), "Retain comparison in replay");
        AssertEqual("unsupported", top.GetProperty("Inputs").GetProperty("Baseline").GetProperty("Bindings")
            .GetProperty("Status").GetString(), "Retain missing evidence");
        AssertEqual("empty-comparison", top.GetProperty("Comparison").GetProperty("Status").GetString(),
            "Equal trees cannot prove a policy exemption");
    }
}
