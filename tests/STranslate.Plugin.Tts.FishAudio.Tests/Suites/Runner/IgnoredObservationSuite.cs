using System.Text;
using System.Text.Json;
using static TestAssertions;

internal static class IgnoredObservationSuite
{
    private static readonly string Head = new('a', 40);
    private static readonly string Digest = new('b', 64);

    internal static void Names()
    {
        IgnoredScope.Validate("Languages/样本 [1].user");
        foreach (var path in new[]
        {
            "", ".", "..", "dir/../other", "dir//file", "dir\\test", "/root", "x:/input", ".git/index",
            "dir/.GIT/config", "data:stream", "dir/*.cs", "dir/?", "NUL.txt", "dir/COM1", "dir/a. ", "dir/a."
        })
        {
            try { IgnoredScope.Validate(path); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Expected a literal ordinary path");
        }
    }

    internal static async Task ScopeAsync()
    {
        var scope = new IgnoredScope("set", "directory");
        var files = new Dictionary<string, FileInfo>(StringComparer.Ordinal)
        {
            ["set/ok"] = new("ok"), ["set/other"] = new("other"), ["set/visible"] = new("visible"),
            ["set2/outside"] = new("outside")
        };
        var opened = new List<string>();
        Task<string> Read(FileInfo file, CancellationToken _)
        {
            opened.Add(file.Name);
            return Task.FromResult(Digest);
        }

        Task<IgnoredSample> Sample(string listing) => IgnoredObservation.CaptureAsync(Head, scope,
            Encoding.UTF8.GetBytes(listing), files, Read, CancellationToken.None);

        foreach (var input in new[]
        {
            "set/ok\0set2/outside\0", "set/ok\0set/missing\0", "set/ok\0set/OK\0",
            "set/ok\0set/other", "set/ok\0set/ok\0", "set/ok\0set/../outside\0", "set/ok\0\0"
        })
        {
            try { await Sample(input); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Expected scope rejection");
        }
        AssertEqual(0, opened.Count, "Validate the entire selection before opening even the first file");
        var first = await Sample("set/other\0set/ok\0");
        AssertEqual("ok,other", string.Join(",", opened), "Open only the ignored subset in path order");
        var sorted = await Sample("set/ok\0set/other\0");
        AssertEqual(first.Fingerprint, sorted.Fingerprint, "Git ordering cannot change identity");
        var one = await Sample("set/ok\0");
        AssertEqual(true, first.Fingerprint != one.Fingerprint, "A change in ignored membership expires replay");
        var fileOnly = new IgnoredScope("set/ok", "file");
        var exact = await IgnoredObservation.CaptureAsync(Head, fileOnly, "set/ok\0"u8.ToArray(), files, Read, default);
        AssertEqual(true, exact.Fingerprint != one.Fingerprint, "Bind the original authorization scope");
        var empty = await Sample("");
        AssertEqual(0, empty.Files.Length, "An existing scope can contain no ignored files");
    }

    internal static async Task FileAsync()
    {
        var root = Directory.CreateTempSubdirectory("fish-ignored-");
        try
        {
            var folder = root.CreateSubdirectory("Area");
            var file = Path.Combine(folder.FullName, "sample.user");
            const string marker = "synthetic-private-body";
            File.WriteAllText(file, marker);
            var scope = new IgnoredScope("Area", "directory");
            var entry = IgnoredScope.Resolve(root.FullName, scope.Path)!;
            AssertEqual(true, entry is DirectoryInfo, "Retain actual scope type");
            var files = scope.Inventory(entry, default);
            var listing = "Area/sample.user\0"u8.ToArray();
            Task<IgnoredSample> Read() => IgnoredObservation.CaptureAsync(Head, scope, listing, files,
                IgnoredScope.DigestAsync, default);

            var first = await Read();
            var json = JsonSerializer.Serialize(first);
            AssertEqual(false, json.Contains(marker) || json.Contains(root.Name), "Retain no body or machine path");
            File.WriteAllText(file, marker.ToUpperInvariant());
            var second = await Read();
            AssertEqual(true, first.Fingerprint != second.Fingerprint, "Bind content even for same-size edits");
            AssertEqual(true, IgnoredScope.Resolve(root.FullName, "Area/gone") is null, "Distinguish a missing target");
            try { IgnoredScope.Resolve(root.FullName, "area/sample.user"); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Do not accept a case alias");
        }
        finally { root.Delete(true); }
    }

    internal static void Nested()
    {
        var root = Directory.CreateTempSubdirectory("fish-nested-");
        try
        {
            var entry = root.CreateSubdirectory("out");
            File.WriteAllText(Path.Combine(entry.FullName, ".git"), "synthetic");
            var scope = new IgnoredScope("out", "directory");
            try { scope.Inventory(entry, default); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Do not descend into nested checkouts");
        }
        finally { root.Delete(true); }
    }
}
