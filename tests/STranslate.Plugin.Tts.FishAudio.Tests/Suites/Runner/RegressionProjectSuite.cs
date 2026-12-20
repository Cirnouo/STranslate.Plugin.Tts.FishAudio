using System.Text;
using System.Text.Json;
using FishAudioBuild;
using static TestAssertions;

internal static class RegressionProjectSuite
{
    private static readonly string First = new('a', 40);
    private static readonly string Second = new('b', 40);
    private static readonly string Digest = new('c', 64);
    private const string Shared = "tools/FishAudioRelease/Protocol.cs";
    private const string Resource = "STranslate.Plugin.Tts.FishAudio/Languages/new.unknown";

    private static RegressionTree Snapshot(string id)
    {
        var paths = RepositoryLayout.Projects.Concat([Shared, Resource, "docs/readme.md"]);
        string Row(string path) => $"100644 blob {(path == RepositoryLayout.Projects[0] ? id : First)} 10\t{path}\0";
        return RegressionTree.Parse(id, id, Encoding.UTF8.GetBytes(string.Concat(paths.Select(Row))));
    }

    private static ProjectInputManifest Manifest(string id)
    {
        var projects = RepositoryLayout.Projects.Select((project, index) =>
        {
            var items = new List<ProjectInputItem> { new(Shared, "Compile", "", "", "", "", "") };
            if (index == 0) items.Add(new(Resource, "None", "", "", "", "", ""));
            if (index == 0 && id == Second)
                items.Add(new(Resource, "Content", "", "", "", "PreserveNewest", ""));
            if (index == 1) items[0] = items[0] with { Link = "Release/Protocol.cs" };
            return new ProjectInputOwner(project, "net10.0", Digest, Digest, items.ToArray());
        }).ToArray();
        return new(ProjectInputManifest.Version, id, id, "Release", RegressionReport.BuildMetadata("RegressionBuildSdk"),
            "18.0.0", "AnyCPU", projects);
    }

    internal static void Restore()
    {
        const string framework = "net10.0";
        var project = Path.GetFullPath("shared.csproj");
        using var restored = JsonDocument.Parse("""
            {
              "frameworks":{"net10.0":{"targetAlias":"net10.0","dependencies":{"Example":{"target":"Package","version":"[1.2.3, )"}}}},
              "restore":{"frameworks":{"net10.0":{"targetAlias":"net10.0","projectReferences":{"shared":{"projectPath":"shared.csproj"}}}}}
            }
            """);
        foreach (var (version, target, reference, valid) in new[]
        {
            ("1.2.3", framework, project, true), ("1.2.4", framework, project, false),
            ("1.2.3", "net10.0-windows", project, false), ("1.2.3", framework, project + ".old", false)
        })
        {
            var evaluated = JsonSerializer.SerializeToElement(new
            {
                PackageReference = new[] { new { Identity = "Example", Version = version } },
                ProjectReference = new[] { new { FullPath = reference } }
            });
            try { RegressionProjectCollector.RequireRestoredReferences(restored.RootElement, target, evaluated); }
            catch (InvalidDataException) when (!valid) { continue; }
            AssertEqual(true, valid, "Reject a stale framework, package version or project reference");
        }
    }

    internal static void Identity()
    {
        var tree = Snapshot(First);
        var value = Manifest(First);
        var expected = value.Sdk;
        AssertEqual(true, value.Matches(tree, expected), "A complete evaluation matches its endpoint");
        foreach (var mismatch in new[]
        {
            value with { Format = "retired" }, value with { Commit = Second }, value with { Tree = Second },
            value with { Sdk = "1.0" }, value with { Configuration = "Debug" }, value with { Platform = "x86" },
            value with { Projects = value.Projects[1..] },
            value with { Projects = [value.Projects[0] with { Imports = "" }, .. value.Projects[1..]] },
            value with { Projects = [value.Projects[0] with { Assets = "" }, .. value.Projects[1..]] },
            value with { Projects = [value.Projects[0] with { Items = [] }, .. value.Projects[1..]] }
        })
            AssertEqual(false, mismatch.Matches(tree, expected), "Stale or unsupported evidence stays unresolved");
    }

    internal static void EvaluatedItems()
    {
        using var fixture = new EvidenceFixture();
        var repo = fixture.Location;
        var tree = Snapshot(First);
        var values = ProjectInputManifest.Kinds.ToDictionary(kind => kind, _ => new List<object>());
        values["Compile"].Add(new { FullPath = repo.At(Shared), Link = @"Release\Protocol.cs" });
        values["None"].Add(new { FullPath = repo.At(Resource) });
        values["Content"].Add(new { FullPath = repo.At(Resource), CopyToOutputDirectory = "PreserveNewest" });
        ProjectInputItem[] Parse() => RegressionProjectCollector.ReadItems(repo, tree, JsonSerializer.SerializeToElement(values));
        var items = Parse();
        AssertEqual(3, items.Length, "Retain all project item types");
        AssertEqual("Release/Protocol.cs", items.Single(item => item.Kind == "Compile").Link, "Use portable logical names");
        AssertEqual("PreserveNewest", items.Single(item => item.Kind == "Content").CopyToOutputDirectory, "Capture copy policy");
        AssertEqual(true, items.Where(item => item.Path == Resource).Select(item => item.Kind).SequenceEqual(["Content", "None"]),
            "Role order is stable independently of evaluation order");
        values["None"].Add(new { FullPath = repo.At("../outside") });
        try { Parse(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Unexpected external input");
    }

    internal static async Task MissingSidesAsync()
    {
        var source = await RegressionSource.CaptureAsync();
        var head = source.Identity.Commit ?? throw new InvalidDataException();
        string[] args = ["--inspect-inputs", head, head, head, "--projects", "-", "-", "-"];
        using var writer = new StringWriter();
        await RegressionInputObservation.RunAsync(args, source.Root, [], writer);
        using var json = JsonDocument.Parse(writer.ToString());
        var root = json.RootElement;
        foreach (var name in new[] { "Baseline", "Target", "Previous" })
            AssertEqual("missing", root.GetProperty(name).GetProperty("Evidence").GetProperty("Status").GetString(),
                "Inspection does not collect missing manifests");
        AssertEqual(true, root.GetProperty("Replay").EnumerateArray().Select(item => item.GetString()).SequenceEqual(args),
            "Replay includes the third requested side and explicit missing evidence");
    }

    internal static void Roles()
    {
        using var fixture = new EvidenceFixture();
        var before = Snapshot(First);
        var after = Snapshot(Second);
        var initial = fixture.Store(Manifest(First));
        var update = fixture.Store(Manifest(Second));
        var old = ProjectInputEvidence.Load(fixture.Location, initial, before);
        var current = ProjectInputEvidence.Load(fixture.Location, update, after);
        AssertEqual("recorded", old.Status, "The old evidence binds independently");
        AssertEqual(5, current.For(Shared)!.Length, "Preserve all project owners");
        AssertEqual("Release/Protocol.cs", current.For(Shared)![1].Link, "Preserve metadata per owner");
        AssertEqual(0, current.For("docs/readme.md")!.Length, "A queried file can have no item");
        AssertEqual(2, current.For(Resource)!.Length, "An unfamiliar suffix can have both None and Content roles");
        var json = RegressionInputObservation.Describe(before, after, null, [], old, current);
        using var parsed = JsonDocument.Parse(json);
        var root = parsed.RootElement;
        var role = root.GetProperty("Baseline").GetProperty("OtherItemChanges").EnumerateArray().Single();
        AssertEqual(Resource, role.GetProperty("Path").GetString(), "A project-only edit can change an unchanged file");
        AssertEqual(1, role.GetProperty("BeforeItems").GetArrayLength(), "Keep original roles");
        AssertEqual("PreserveNewest", role.GetProperty("AfterItems")[1].GetProperty("CopyToOutputDirectory").GetString(),
            "Keep the copy behavior for the new role");
        AssertEqual(true, root.GetProperty("Replay").EnumerateArray().Select(item => item.GetString())
            .SequenceEqual(["--inspect-inputs", First, Second, "--projects", initial, update]), "Bind replay to both evidence digests");
    }

    internal static void InvalidEvidence()
    {
        using var fixture = new EvidenceFixture();
        var before = Snapshot(First);
        var after = Snapshot(Second);
        var digest = fixture.Store(Manifest(First));
        var old = ProjectInputEvidence.Load(fixture.Location, digest, before);
        var stale = ProjectInputEvidence.Load(fixture.Location, digest, after);
        AssertEqual("stale", stale.Status, "Do not attach the old manifest to a different endpoint");
        AssertEqual("missing", ProjectInputEvidence.Load(fixture.Location, "-", after).Status, "Allow a missing side");
        AssertEqual("missing", ProjectInputEvidence.Load(fixture.Location, Digest, after).Status, "Do not search for substitute evidence");
        File.WriteAllText(fixture.PathFor(digest), "{}");
        AssertEqual("digest-mismatch", ProjectInputEvidence.Load(fixture.Location, digest, before).Status, "Changed evidence stays invalid");
        using var document = JsonDocument.Parse(RegressionInputObservation.Describe(before, after, null, [], old, stale));
        var observation = document.RootElement;
        AssertEqual("stale", observation.GetProperty("Target").GetProperty("Evidence").GetProperty("Status").GetString(), "Report staleness");
        var comparison = observation.GetProperty("Baseline");
        AssertEqual(JsonValueKind.Null, comparison.GetProperty("OtherItemChanges").ValueKind, "An unknown side cannot imply no role changes");
        var change = comparison.GetProperty("Changes").EnumerateArray().Single();
        AssertEqual(JsonValueKind.Array, change.GetProperty("BeforeItems").ValueKind, "Keep available evidence");
        AssertEqual(JsonValueKind.Null, change.GetProperty("AfterItems").ValueKind, "Unknown items differ from a known empty set");
        AssertEqual(1, change.GetProperty("Readers").GetArrayLength(), "Existing source readers survive unavailable project evidence");
    }

    private sealed class EvidenceFixture : IDisposable
    {
        internal RepositoryLayout Location { get; } = new(Directory.CreateTempSubdirectory("fish-roles-").FullName);
        internal string PathFor(string digest) => Location.OwnedPath($".scratch/input-evidence/{digest}.json");

        internal string Store(ProjectInputManifest manifest)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
            var digest = ProjectInputManifest.Digest(bytes);
            Directory.CreateDirectory(Location.OwnedPath(".scratch/input-evidence"));
            File.WriteAllBytes(PathFor(digest), bytes);
            return digest;
        }

        public void Dispose() => Directory.Delete(Location.Root, recursive: true);
    }
}
