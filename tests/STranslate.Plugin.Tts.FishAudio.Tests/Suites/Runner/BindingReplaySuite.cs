using System.Text.Json;
using FishAudioBuild;
using static TestAssertions;

internal static class BindingReplaySuite
{
    private static readonly string First = new('a', 40);
    private static readonly string Second = new('b', 40);
    private static readonly string Digest = new('d', 64);
    private static readonly RegisteredBinding One = new("suite/one", "core", [], []);
    private static readonly RegisteredBinding Two = new("suite/two", "core", [], []);
    private static readonly RegisteredBinding Three = new("suite/three", "core", [], []);
    private static readonly ReaderBinding Old = new("path", FlagInputs.Cover, FlagInputs.DiskRead, One.Id);
    private static readonly ReaderBinding New = Old with { CaseId = Two.Id };

    private static BindingEvidence Evidence(RegressionTree tree, RegisteredBinding[] cases, ReaderBinding[] readers)
    {
        var manifest = new BindingManifest(BindingManifest.Version, tree.Commit, tree.Tree, tree.Commit, "Release",
            "10.0.405", Digest, cases, readers);
        AssertEqual(true, manifest.Matches(tree, "10.0.405"), "Exercise valid endpoint graphs");
        return new(ProjectInputManifest.Digest(JsonSerializer.SerializeToUtf8Bytes(manifest)), "recorded", manifest);
    }

    internal static void Changes()
    {
        var tree = RegressionTree.Parse(First, Second, []);
        var before = Evidence(tree, [One, Two], [Old]);
        var after = Evidence(tree, [Two, Three, One with { After = [Two.Id] }], [New, Old]);
        var delta = BindingDelta.Compare(before, after);
        AssertEqual("compared", delta.Status, "Known pair");
        AssertEqual(Three.Id, delta.AddedCases!.Single().Id, "New registration");
        AssertEqual(0, delta.RemovedCases!.Length, "Moved registration is not removed");
        AssertEqual(true, delta.CommonOrderChanged == true, "Detect relative ordering of surviving IDs");
        AssertEqual(One.Id, delta.ChangedCases!.Single(), "Changed ordering edge");
        AssertEqual(New, delta.AddedReads!.Single(), "Exact new reader");
        AssertEqual(0, delta.RemovedReads!.Length, "Preserve the old reader");
        var inserted = Evidence(tree, [Three, One, Two], [Old]);
        AssertEqual(true, BindingDelta.Compare(before, inserted).CommonOrderChanged == false,
            "Inserting a case does not reorder existing cases");
        var hard = Evidence(tree, [Two, Three, One with { Requires = [Two.Id] }], [New, Old]);
        AssertEqual(One.Id, BindingDelta.Compare(after, hard).ChangedCases!.Single(),
            "Hard and ordering relationships differ");
    }

    internal static void UnchangedAsset()
    {
        var row = System.Text.Encoding.UTF8.GetBytes($"100644 blob {First} 12\t{FlagInputs.Cover}\0");
        var before = RegressionTree.Parse(First, First, row);
        var after = RegressionTree.Parse(Second, First, row);
        using var basic = JsonDocument.Parse(RegressionInputObservation.Describe(before, after, null, []));
        AssertEqual("committed-path-readers-v2", basic.RootElement.GetProperty("Observation").GetString(), "Unrequested format");
        AssertEqual(true, basic.RootElement.GetProperty("NotEvaluated").EnumerateArray()
            .Any(entry => entry.GetString() == "historical-case-bindings"), "Default inspection cannot prove old bindings");
        var missing = new BindingEvidence("unsupported", "unsupported");
        var a = Evidence(before, [One], [Old]);
        var b = Evidence(after, [Two], [New]);
        var same = BindingDelta.Compare(a, a);
        AssertEqual(0, same.AddedReads!.Length + same.RemovedReads!.Length, "Recorded empty delta");
        AssertEqual(false, same.CommonOrderChanged!.Value, "Stable case order");
        var json = RegressionInputObservation.Describe(before, after, before, [],
            baselineBindings: a, targetBindings: b, previousBindings: missing);
        using var doc = JsonDocument.Parse(json);
        var side = doc.RootElement.GetProperty("Baseline");
        AssertEqual(0, side.GetProperty("Changes").GetArrayLength(), "The asset did not change");
        var delta = side.GetProperty("BindingChanges");
        AssertEqual(New.CaseId, delta.GetProperty("AddedReads")[0].GetProperty("CaseId").GetString(), "New owner");
        AssertEqual(Old.CaseId, delta.GetProperty("RemovedReads")[0].GetProperty("CaseId").GetString(), "Lost owner");
        AssertEqual(One.Id, delta.GetProperty("RemovedCases")[0].GetProperty("Id").GetString(), "Old ID is traceable");
        var prior = doc.RootElement.GetProperty("Previous").GetProperty("BindingChanges");
        AssertEqual("unresolved", prior.GetProperty("Status").GetString(), "Previous side remains independent");
        AssertEqual(JsonValueKind.Null, prior.GetProperty("AddedReads").ValueKind, "Unknown does not mean empty");
        AssertEqual("recorded", doc.RootElement.GetProperty("Target").GetProperty("Bindings").GetProperty("Status").GetString(),
            "Unavailable prior evidence does not discard the target");
    }

    internal static void Arguments()
    {
        var basic = new[] { "--inspect-inputs", First, Second };
        foreach (var suffix in new string[][]
        {
            ["--bindings", "-"], ["--bindings", "-", "-", "-"], ["--bindings", "..", "-"],
            ["--projects", "unsupported", "-"], ["--bindings", "-", "-", "--bindings", "-", "-"],
            ["--bindings", "-", "-", "--projects", "-", "-"], ["--projects", "-", "--bindings", Digest, Digest],
            [First, "--bindings", Digest, Digest]
        })
        {
            try { InspectionOptions.Parse([.. basic, .. suffix]); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Invalid binding arguments accepted");
        }
        var parsed = InspectionOptions.Parse([.. basic, "--bindings", "-", Digest]);
        AssertEqual(true, parsed.Projects is null, "Project evidence remains optional");
        AssertEqual(Digest, parsed.Bindings![1], "Target identity");
    }

    internal static async Task CliAsync()
    {
        var root = RegressionSource.FindSourceRoot() ?? throw new InvalidDataException();
        var bytes = await RegressionSource.ReadGitObjectsAsync(root, ["rev-parse", "--verify", "HEAD"])
            ?? throw new InvalidDataException();
        var head = System.Text.Encoding.ASCII.GetString(bytes).TrimEnd('\r', '\n');
        var tree = await RegressionTree.ReadAsync(root, head);
        var pin = RegressionInputObservation.SdkPin;
        // An uncommitted SDK upgrade can change the current build independently of HEAD.
        var committed = await RegressionSource.ReadGitObjectsAsync(root, ["cat-file", "blob", head + ":" + pin.Subject])
            ?? throw new InvalidDataException();
        using var settings = JsonDocument.Parse(committed);
        var version = settings.RootElement.GetProperty("sdk").GetProperty("version").GetString();
        AssertEqual(version, await BindingExport.PinnedSdkAsync(root, tree), "Read the pin from the same commit");
        AssertEqual(true, RegressionCatalog.Create().Any(item => item.Id == pin.CaseId), "Register the SDK reader");
        string[] args = ["--inspect-inputs", head, head, head, "--projects", "-", "-", "-", "--bindings", "unsupported", "-", "-"];
        using var writer = new StringWriter();
        await RegressionInputObservation.RunAsync(args, root, [], writer);
        using var doc = JsonDocument.Parse(writer.ToString());
        var observation = doc.RootElement;
        AssertEnumerableEqual(args, observation.GetProperty("Replay").Deserialize<string[]>(), "Replay both evidence sections");
        AssertEqual("unsupported", observation.GetProperty("Baseline").GetProperty("Bindings").GetProperty("Status").GetString(),
            "An older revision can lack an exporter");
        AssertEqual("missing", observation.GetProperty("Target").GetProperty("Evidence").GetProperty("Status").GetString(),
            "Project evidence stays independent");
        AssertEqual("unresolved", observation.GetProperty("Previous").GetProperty("BindingChanges").GetProperty("Status").GetString(),
            "Do not synthesize historical declarations from the current runner");
    }
}
