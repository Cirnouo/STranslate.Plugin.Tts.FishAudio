using System.Text;
using System.Text.Json;
using FishAudioBuild;
using static TestAssertions;

internal static class MethodBindingSuite
{
    private static readonly string Commit = new('a', 40);
    private static readonly string Digest = new('b', 64);
    private static readonly RegressionTree Tree = RegressionTree.Parse(Commit, Commit,
        Encoding.UTF8.GetBytes($"100644 blob {Commit} 10\tsample.cs\0"));
    private const string Sdk = "10.0.405";

    internal static void Matrix()
    {
        const string prefix = "popup.search-adjustment/native/geometry/";
        var cases = RegressionCatalog.Create().Where(item => item.Id.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        var observed = new HashSet<MatrixInputs>();
        var hits = new List<string>();
        foreach (var item in cases)
        {
            var matrix = (IMatrixRegistration)item.Run.Target!;
            AssertEqual(true, item.Run == (Func<Task>)matrix.RunAsync, "Use the registered action");
            AssertEqual("GeometryAndFlags", matrix.Body.Name, "Preserve the implementation delegate");
            var args = matrix.Inputs;
            AssertEqual(true, observed.Add(args), "Do not combine registrations sharing an entry method");
            var scale = args.Dpi switch { 1 => "1", 1.25 => "1-25", 1.5 => "1-5", _ => throw new InvalidDataException() };
            AssertEqual($"{prefix}{args.Locale}/{(args.Dark ? "dark" : "light")}/dpi-{scale}", item.Id, "Keep legacy IDs");
            var steps = matrix.Steps.ToArray();
            AssertEnumerableEqual(new[] { 320d, 400d, 480d, 640d }, steps.Select(step => step.Width),
                "Widths are steps in one test");
            foreach (var (width, check) in steps)
            {
                AssertEqual(args.Locale == "zh-cn" && width == 640, check is not null, "Initial locale and width guard");
                if (check is null) continue;
                AssertEqual("AssertFullChineseLayout", check.Name, "Retain the actual conditional callback");
                hits.Add(item.Id);
            }
        }
        AssertEqual(42, observed.Count, "Seven locales, two themes and three scale factors");
        AssertEqual(6, hits.Distinct().Count(), "Six full-width checks");
        AssertEqual(6, hits.Count, "One full-width check per matching registration");
    }

    internal static async Task EntryPointsAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var location = new RepositoryLayout(folder.FullName);
            var registry = RegressionCatalog.Create();
            async Task<MethodMap> ReadAsync(IReadOnlyList<RegressionCase> cases)
            {
                using var image = File.OpenRead(typeof(MethodBindingSuite).Assembly.Location);
                return await MethodMap.CaptureAsync(location, Tree, image, "test.pdb", cases);
            }
            var map = await ReadAsync(registry);
            AssertEqual("missing", map.Symbols, "Missing symbols do not erase entries");
            AssertEqual(42, map.Entries.Count(item => item.Matrix is not null), "Bind actual factory registrations");
            AssertEqual(true, map.Methods.All(site => site.Source is null), "No invented locations");
            foreach (var (item, row) in registry.Zip(map.Entries))
            {
                AssertEqual(item.Id, row.Id, "Keep every ID even for shared wrappers");
                if (item.Run.Method.Module == typeof(MethodBindingSuite).Module)
                    AssertEqual(item.Run.Method.MetadataToken, row.Entry!.Value, "Use the real entry point");
            }

            var geometry = registry.First(item => item.Run.Target is IMatrixRegistration);
            var renamed = await ReadAsync([geometry with { Id = "sample/opaque" }]);
            AssertEqual(((IMatrixRegistration)geometry.Run.Target!).Inputs,
                renamed.Entries.Single().Matrix!.Inputs, "Arguments come from the action, never its ID");
            File.WriteAllText(location.OwnedPath("test.pdb"), "bad-symbols");
            var invalid = await ReadAsync([new("sample/throw", "core", () => throw new InvalidOperationException())]);
            AssertEqual("unavailable", invalid.Symbols, "Bad symbols preserve partial evidence");
            AssertEqual("sample/throw", invalid.Entries.Single().Id, "Do not invoke the callback");
        }
        finally { folder.Delete(true); }
    }

    internal static void Schemas()
    {
        var row = new RegisteredBinding("sample/a", "core", [], []);
        var v1 = new BindingManifest(BindingManifest.Version, Commit, Tree.Tree, Commit, "Release", Sdk,
            Digest, [row], [new("path", "sample.cs", "file-content", row.Id)]);
        var old = JsonSerializer.SerializeToUtf8Bytes(v1);
        AssertEqual(false, Encoding.UTF8.GetString(old).Contains("MethodBindings", StringComparison.Ordinal),
            "Keep the original v1 wire shape");
        AssertEqual(true, BindingManifest.Decode(old).Matches(Tree, Sdk), "Read v1 with no methods");
        var source = new MethodSource("sample.cs", Commit, "equal", Digest, [new(2, 4, 2, 16)]);
        var method = new MethodSite(0x06000001, "Instance", "Run", false, "mapped", source);
        var map = new MethodMap(Guid.NewGuid(), "matched", Digest, [method], [new(row.Id, method.Token, null)]);
        var v2 = v1 with { Format = BindingManifest.WithMethods, MethodBindings = map };
        AssertEqual(true, BindingManifest.Decode(JsonSerializer.SerializeToUtf8Bytes(v2)).Matches(Tree, Sdk),
            "Preserve the method table on read");
        AssertEqual(false, (v1 with { MethodBindings = map }).Matches(Tree, Sdk), "No v2 table inside a v1 envelope");
        var delta = BindingDelta.Compare(new(Digest, "recorded", v1), new(Digest, "recorded", v2));
        AssertEqual(0, delta.ChangedCases!.Length, "New symbols do not change membership or prerequisites");

        foreach (var bad in new[]
        {
            map with { Entries = [new("other/id", method.Token, null)] },
            map with { Entries = [new(row.Id, method.Token + 1, null)] },
            map with { Methods = [method, method] },
            map with { Methods = [method with { Source = source with { BlobId = Digest } }] },
            map with { Methods = [method with { Source = source with { Path = "missing.cs" } }] },
            map with { Methods = [method with { Source = source with { Points = [new(3, 1, 2, 1)] } }] },
            map with { Symbols = "missing", PdbSha256 = null },
            map with { Entries = [new(row.Id, method.Token,
                new(new("en", true, 1), method.Token, [new(640, method.Token + 1)]))] }
        })
        {
            try { (v2 with { MethodBindings = bad }).Matches(Tree, Sdk); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Invalid method evidence accepted");
        }
    }
}
