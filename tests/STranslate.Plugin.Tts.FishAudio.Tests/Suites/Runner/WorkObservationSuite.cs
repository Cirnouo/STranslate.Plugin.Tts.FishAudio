using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static TestAssertions;

internal static class WorkObservationSuite
{
    private static readonly string Head = new('a', 40);
    private static readonly string Tree = new('b', 40);
    private static readonly string Other = new('c', 64);

    private static void Invalid(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Expected unavailable working evidence");
    }

    internal static void Index()
    {
        var valid = $"H 100644 {Head} 0\tA/测试 file\0";
        var entries = WorkObservation.Index(Encoding.UTF8.GetBytes(valid), 40);
        AssertEqual(Head, entries["A/测试 file"].ObjectId, "Preserve a repository-relative Unicode name");
        foreach (var row in new[]
        {
            valid + valid.Replace("A/测试 file", "a/other"), valid + valid.Replace("A/测试 file", "a"),
            valid[..^1], valid + valid, valid + valid.Replace("A/", "a/"), "h" + valid[1..],
            "S" + valid[1..], valid.Replace(" 0\t", " 2\t"), valid.Replace("100644", "120000"),
            valid.Replace("100644", "160000"), valid.Replace("A/", "../"), valid.Replace("A/", ".git/"),
            valid.Replace("A/", "A./"), valid.Replace(Head, Other), valid.Replace(Head, new string('0', 40))
        }) Invalid(() => WorkObservation.Index(Encoding.UTF8.GetBytes(row), 40));

        var endings = "i/lf w/crlf attr/-text\traw\0i/lf w/crlf attr/                  \tdoc\0"u8.ToArray();
        AssertEqual("doc", WorkObservation.CrLfPaths(endings, ["raw", "doc"], true).Single(), "Respect -text");
        AssertEqual(0, WorkObservation.CrLfPaths(endings, ["raw", "doc"], false).Count, "Require a checkout policy");
        Invalid(() => WorkObservation.CrLfPaths(endings, ["raw", "doc", "missing"], true));
        Invalid(() => WorkObservation.CrLfPaths("i/ w/lf attr/\tmissing\0"u8.ToArray(), ["missing"], true));

        var change = WorkObservation.Change("new", null, new("100644", Tree), null);
        WorkObservation.RequireStaged("A\0new\0"u8.ToArray(), [change]);
        Invalid(() => WorkObservation.RequireStaged([], [change]));
        Invalid(() => WorkObservation.RequireStaged("D\0new\0"u8.ToArray(), [change]));
        Invalid(() => WorkObservation.RequireStaged("A\0new\0A\0new\0"u8.ToArray(), [change]));
    }

    internal static void Renamed()
    {
        var tree = RegressionTree.Parse(Head, Tree, Encoding.UTF8.GetBytes(
            $"100644 blob {Head} 2\told\0" + $"100644 blob {Tree} 2\ttool\0"));
        var index = WorkObservation.Index(Encoding.UTF8.GetBytes(
            $"H 100755 {Tree} 0\ttool\0" + $"H 100644 {Head} 0\tnew\0"), 40);
        var staged = tree.CompareEntries(index)
            .Select(item => WorkObservation.Change(item.Path, item.Before, item.After, null)).ToArray();
        WorkObservation.RequireStaged("M\0tool\0D\0old\0A\0new\0"u8.ToArray(), staged);
        AssertEqual("new/added,old/deleted,tool/modified", string.Join(",", staged.Select(item => item.Path + "/" + item.Status)),
            "Rename and mode-only changes remain in ordinal path order");
        AssertEqual("100755", staged[2].After?.Mode, "Record the staged executable bit");
        AssertEqual(0, staged[2].Readers.Length, "An unchanged blob is not a content read");
    }

    private static string Blob(byte[] bytes, bool modern)
    {
        var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {bytes.Length}\0"));
        var framed = header.Concat(bytes).ToArray();
        return Convert.ToHexStringLower(modern ? SHA256.HashData(framed) : SHA1.HashData(framed));
    }

    internal static async Task BytesAsync()
    {
        static async Task<WorkFileIdentity> Read(byte[] body, string? id, bool allow)
        {
            using var input = new MemoryStream(body);
            return await WorkFileIdentity.ReadAsync(input, id, allow, CancellationToken.None);
        }

        var prefix = new string('x', 65535);
        var raw = Encoding.UTF8.GetBytes(prefix + "\r\nlast\r");
        var normalized = Encoding.UTF8.GetBytes(prefix + "\nlast\r");
        foreach (var modern in new[] { false, true })
        {
            var lf = Blob(normalized, modern);
            var value = await Read(raw, lf, true);
            AssertEqual("crlf", value.Comparison, "CRLF conversion spans a buffer boundary and retains a final CR");
            AssertEqual(Convert.ToHexStringLower(SHA256.HashData(raw)), value.Sha256, "Hash physical bytes");
            AssertEqual("different", (await Read(raw, lf, false)).Comparison, "Preserve raw evidence with -text");
            AssertEqual("equal", (await Read(raw, Blob(raw, modern), false)).Comparison, "Exact Git object match");
            AssertEqual("different", (await Read([0, 13, 10], Blob([0, 10], modern), true)).Comparison, "Never fold binary bytes");
        }
        AssertEqual("untracked", (await Read([], null, true)).Comparison, "An empty new file still has an identity");
    }

    internal static async Task MixedAsync()
    {
        const string path = "script.cjs";
        var flags = "i/lf w/mixed attr/\tscript.cjs\0"u8.ToArray();
        var eligible = WorkObservation.CrLfPaths(flags, [path], true);
        AssertEqual(0, WorkObservation.CrLfPaths(flags, [path], false).Count, "Require text conversion");
        AssertEqual(0, WorkObservation.CrLfPaths("i/lf w/mixed attr/-text\tscript.cjs\0"u8.ToArray(), [path], true).Count,
            "Do not convert raw mixed endings");
        var root = Directory.CreateTempSubdirectory("fish-mixed-");
        try
        {
            var file = new FileInfo(Path.Combine(root.FullName, path));
            var entry = new RegressionTreeEntry("100644", Blob("old\nnew\n"u8.ToArray(), false));
            var staged = WorkObservation.Change(path, new("100644", Head), entry, null);
            Task<WorkObservation> Read(string text)
            {
                File.WriteAllText(file.FullName, text);
                return WorkObservation.InspectAsync(Head, Tree, [staged], new() { [path] = entry }, [],
                    new() { [path] = file }, eligible, default);
            }
            var first = await Read("old\r\nnew\n");
            var second = await Read("old\nnew\r\n");
            AssertEqual(path, first.Staged.Changes.Single().Path, "Keep the real staged edit");
            AssertEqual(0, first.Working.Changes.Length + second.Working.Changes.Length, "Avoid duplicate working edits");
            AssertEqual(true, first.Working.Fingerprint != second.Working.Fingerprint, "Bind raw line ending positions");
            AssertEqual(path, (await Read("old\r\nnow\n")).Working.Changes.Single().Path, "Keep additional text changes");
        }
        finally { root.Delete(true); }
    }

    internal static async Task LayersAsync()
    {
        var root = Directory.CreateTempSubdirectory("fish-work-");
        try
        {
            const string path = "edits.cs";
            const string other = "rebuilt.md";
            const string body = "sensitive-marker";
            File.WriteAllText(Path.Combine(root.FullName, path), body);
            File.WriteAllText(Path.Combine(root.FullName, other), body);
            var lookup = new WorkFileLookup(root.FullName);
            Invalid(() => lookup.Find("Edits.cs"));
            var original = new RegressionTreeEntry("100644", Blob(Encoding.UTF8.GetBytes(body), false));
            var changed = new RegressionTreeEntry("100644", Tree);
            WorkInput[] staged =
            [
                WorkObservation.Change(path, original, changed, null),
                WorkObservation.Change(other, original, null, null)
            ];
            var index = new Dictionary<string, RegressionTreeEntry> { [path] = changed, ["gone"] = original };
            var files = index.Keys.Append(other).ToDictionary(name => name, lookup.Find, StringComparer.Ordinal);
            Task<WorkObservation> Capture() => WorkObservation.InspectAsync(Head, Tree, staged, index,
                [other], files, [], CancellationToken.None);

            var current = await Capture();
            AssertEqual(2, current.Staged.Changes.Length, "Preserve both staged edits");
            AssertEqual(path, current.Working.Changes[0].Path, "Compare a reverted working file against the index");
            AssertEqual("deleted", current.Working.Changes[1].Status, "A missing tracked file is a working deletion");
            AssertEqual(other, current.Untracked.Changes.Single().Path, "Recreation after a staged deletion is a separate input");
            var json = JsonSerializer.Serialize(current);
            AssertEqual(false, json.Contains(body) || json.Contains(root.Name), "Keep contents and temporary locations private");
            File.WriteAllText(Path.Combine(root.FullName, other), "sensitive-change");
            var next = await Capture();
            AssertEqual(true, current.Untracked.Fingerprint != next.Untracked.Fingerprint, "Detect same-size untracked edits");
            AssertEqual(current.Working.Fingerprint, next.Working.Fingerprint, "Untracked edits leave working evidence alone");
            AssertEqual(current.Staged.Fingerprint, next.Staged.Fingerprint, "Untracked edits leave staged evidence alone");
        }
        finally { root.Delete(true); }
    }

    internal static async Task ReplayAsync()
    {
        var layer = new WorkLayer(Other, []);
        var snapshot = new WorkObservation(Head, Tree, layer, layer, layer, 0);
        using var writer = new StringWriter();
        AssertEqual(0, await WorkObservation.CompareAsync(snapshot, snapshot, [], writer), "Stable observation");
        using var moved = new StringWriter();
        AssertEqual(1, await WorkObservation.CompareAsync(snapshot, snapshot, [], moved, Tree), "Check HEAD again after reading files");
        var initial = JsonSerializer.Deserialize<JsonElement>(writer.ToString());
        var replay = initial.GetProperty("Replay").Deserialize<string[]>()!;
        var changed = layer with { Fingerprint = new string('d', 64) };
        foreach (var (name, value) in new[]
        {
            ("head", snapshot with { Commit = Tree }), ("staged", snapshot with { Staged = changed }),
            ("working", snapshot with { Working = changed }), ("untracked", snapshot with { Untracked = changed })
        })
        {
            using var stale = new StringWriter();
            AssertEqual(1, await WorkObservation.CompareAsync(value, value, replay[2..], stale), "Changed replay fails");
            var result = JsonSerializer.Deserialize<JsonElement>(stale.ToString());
            AssertEqual("stale", result.GetProperty("Status").GetString(), "Do not replace the expected observation");
            AssertEqual(name, result.GetProperty("ChangedLayers").EnumerateArray().Single().GetString(), "Identify changed layer");
            AssertEqual(initial.GetProperty("Replay").GetRawText(), result.GetProperty("Replay").GetRawText(), "Preserve replay");
            using var unstable = new StringWriter();
            AssertEqual(1, await WorkObservation.CompareAsync(snapshot, value, [], unstable), "A mixed capture is unusable");
            var drift = JsonSerializer.Deserialize<JsonElement>(unstable.ToString());
            AssertEqual("unstable", drift.GetProperty("Status").GetString(), "Distinguish drift during inspection");
            AssertEqual(false, drift.TryGetProperty("Current", out _), "Do not publish a mixed snapshot");
        }
    }
}
