using System.Security.Cryptography;
using System.Text;
using static TestAssertions;

internal static class UntrackedDocumentSuite
{
    private const string Entry = "repository.ci/managed-entrypoints";
    private const string Name = "docs/sample.unfamiliar";
    private static readonly string Head = new('a', 40);
    private static readonly string Other = new('b', 40);

    internal static async Task OrdinaryAsync(string path)
    {
        using var fixture = new Folder();
        fixture.Put(path, []);
        var bytes = Listing(path);
        var (snapshot, _) = await fixture.ReadAsync(bytes);
        var changes = new RegressionChanges(Head, RegressionChange.ParseLocal([], bytes, Head, snapshot)!);
        var registry = RegressionCatalog.Create();
        var plan = RegressionImpact.SelectChanges(registry, changes);
        AssertEqual(true, changes.HasLocalProof && changes.Files is [{ Status: '?', OldMode: "", NewMode: "" }],
            "The physical file did not acquire an object ID");
        AssertEqual(true, plan.Ids.SetEquals([Entry]) && !plan.ConservativeFallback && !plan.NoTestsSelected,
            "An untracked document needs its name checked");
        var edit = new RegressionChange("docs/glossary.md", 'M', "100644", "100644");
        var mixed = new RegressionChanges(Head, [edit, .. changes.Files]);
        AssertEqual(true, RegressionImpact.SelectChanges(registry, mixed).Ids.SetEquals([Entry]),
            "An exempt edit cannot waive a new path");
        AssertEqual(true, RegressionImpact.SelectChanges(registry, new(Head,
            [edit with { Path = "global.json" }, .. changes.Files])).ConservativeFallback, "Keep shared coverage");
        AssertEqual(true, RegressionImpact.SelectPushChanges(registry, changes).ConservativeFallback,
            "Local evidence cannot narrow a push");
    }

    internal static async Task IdentityAsync()
    {
        using var fixture = new Folder();
        fixture.Put(Name, [5]);
        var bytes = Listing(Name);
        var (snapshot, _) = await fixture.ReadAsync(bytes);
        var file = RegressionChange.ParseLocal([], bytes, Head, snapshot)!.Single();
        AssertEqual(true, RegressionChange.ParseLocal([], bytes, Other, snapshot) is null &&
            RegressionChange.ParseLocal([], Listing("docs/another.md"), Head, snapshot) is null,
            "Reject changed HEAD and untracked listing");
        var deletion = Encoding.UTF8.GetBytes($":100644 000000 {Head} {new string('0', 40)} D\0{Name}\0");
        AssertEqual(true, RegressionChange.ParseLocal(deletion, bytes, Head, snapshot) is null,
            "A recreated staged removal cannot acquire a second identity");
        var alias = Encoding.UTF8.GetBytes($":100644 000000 {Head} {new string('0', 40)} D\0docs/Sample.unfamiliar\0");
        var dirty = RegressionChange.ParseLocal(alias, bytes, Head, snapshot);
        AssertEqual(true, dirty is null && snapshot.Compare(Head, dirty, [], bytes) is null &&
            snapshot.Compare(Head, dirty, [], []) is null, "An older base or vanished replacement cannot hide an ambiguous HEAD");
        AssertEqual(true, RegressionChange.ParseLocal([], bytes, Head, null) is null,
            "Files appearing after a clean capture were never verified");
        var registry = RegressionCatalog.Create();
        foreach (var invalid in new[]
        {
            RegressionChange.Parse([], bytes)!.Single(), file with { Path = "docs/another.md" },
            file with { OldMode = "100644" }, file with { NewMode = "100644" }, file with { Status = 'A' }
        })
            AssertEqual(true, RegressionImpact.SelectChanges(registry, new(Head, [invalid])).ConservativeFallback,
                "Never infer local proof from the spelling of an untracked path");
    }

    internal static async Task FingerprintAsync()
    {
        using var fixture = new Folder();
        const string first = "docs/a.md";
        fixture.Put(Name, [1, 2]);
        fixture.Put(first, [3, 4]);
        var bytes = Listing(Name, first);
        var (snapshot, before) = await fixture.ReadAsync(bytes);
        using var original = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        original.AppendData(bytes);
        original.AppendData(SHA256.HashData(new byte[] { 3, 4 }));
        original.AppendData(SHA256.HashData(new byte[] { 1, 2 }));
        AssertEqual(Convert.ToHexStringLower(original.GetHashAndReset()), before, "Keep the established digest and name order");
        AssertEqual(false, snapshot.Matches(Head, Listing(first, Name)), "Even a reordered listing requires a new capture");
        fixture.Put(Name, [1, 3]);
        var (next, after) = await fixture.ReadAsync(bytes);
        var expected = new RegressionChanges(Head, RegressionChange.ParseLocal([], bytes, Head, snapshot)!);
        var changed = new RegressionChanges(Head, RegressionChange.ParseLocal([], bytes, Head, next)!);
        RegressionSourceIdentity Source(string digest) => new() { Available = true, Dirty = true, Commit = Head, Tree = Other, Fingerprint = digest };
        AssertEqual(true, RegressionSource.MatchesSnapshot(Source(before), expected, Source(before), changed), "Same proof and identity");
        AssertEqual(false, RegressionSource.MatchesSnapshot(Source(before), expected, Source(after), changed),
            "A same-size rewrite invalidates selection even with the same names");
    }

    internal static async Task UnsupportedAsync()
    {
        using var fixture = new Folder();
        foreach (var path in new[] { "docs/references/provider-changes-2026-12-22.md", "docs/README.en.md",
            "docs/user-guide/README.md", ".github/README.ko.md", "docs/sample.props", "docs/evidences/example.md",
            "STranslate.Plugin.Tts.FishAudio/sample.unknown" })
        {
            fixture.Put(path, []);
            var bytes = Listing(path);
            var (snapshot, _) = await fixture.ReadAsync(bytes);
            var changes = new RegressionChanges(Head, RegressionChange.ParseLocal([], bytes, Head, snapshot)!);
            AssertEqual(true, !changes.HasLocalProof && RegressionImpact.SelectChanges(RegressionCatalog.Create(), changes)
                .ConservativeFallback, "Restrict the local rule to audited name-only roles");
        }
    }

    internal static async Task RejectAsync()
    {
        using var fixture = new Folder();
        fixture.Put(Name, [7]);
        foreach (var listing in new[] { Listing("docs/../other"), Listing("DOCS/sample.unfamiliar"), Listing("docs/NUL.md"),
            Listing(Name, Name), Listing("docs/missing.md"), Listing("docs"), "docs/partial.md"u8.ToArray(), new byte[] { 255, 0 } })
        {
            try { await fixture.ReadAsync(listing); }
            catch (RegressionSelectionException error) when (error.Message == "unverified-untracked-input") { continue; }
            throw new InvalidOperationException("Expected a redacted untracked input failure");
        }
    }

    private static byte[] Listing(params string[] paths) => Encoding.UTF8.GetBytes(string.Join('\0', paths) + '\0');

    private sealed class Folder : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("fish-untracked-");

        internal void Put(string name, byte[] content)
        {
            var file = Path.Combine(_root.FullName, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, content);
        }

        internal async Task<(UntrackedCapture Snapshot, string Digest)> ReadAsync(byte[] bytes)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(bytes);
            var capture = await UntrackedCapture.ReadAsync(_root.FullName, Head, bytes, hash);
            return (capture, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }

        public void Dispose() => _root.Delete(recursive: true);
    }
}
