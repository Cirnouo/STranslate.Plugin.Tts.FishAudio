using System.Globalization;
using System.Text;

// A committed tree has no working-directory overlay. Neither comparison is a
// run request, an impact exemption or the input to a push receipt.
internal sealed record RegressionTreeEntry(string Mode, string ObjectId)
{
    public string Kind => Mode switch
    {
        "100644" or "100755" => "file",
        "120000" => "symlink",
        "160000" => "gitlink",
        _ => throw new InvalidDataException()
    };
}
internal sealed record RegressionTreeChange(string Path, RegressionTreeEntry? Before, RegressionTreeEntry? After);

internal sealed class RegressionTree
{
    private readonly Dictionary<string, RegressionTreeEntry> entries = new(StringComparer.Ordinal);

    private readonly Dictionary<string, long> sizes = new(StringComparer.Ordinal);
    internal long BlobSize(string path) => sizes[path];

    internal string Commit { get; }
    internal string Tree { get; }
    internal int Count => entries.Count;
    internal string? BlobId(string path) =>
        entries.TryGetValue(path, out var entry) && entry.Kind == "file" ? entry.ObjectId : null;
    internal bool ContainsFile(string path) => BlobId(path) is not null;

    private RegressionTree(string commit, string tree) => (Commit, Tree) = (commit, tree);

    internal static async Task<RegressionTree> ReadAsync(string root, string commit)
    {
        RequireId(commit, commit.Length);
        var identity = await ReadObjectAsync(root, ["rev-parse", "--verify", "--end-of-options", commit + "^{commit}"]);
        if (Encoding.ASCII.GetString(identity).TrimEnd('\r', '\n') != commit)
            throw new InvalidDataException();
        var tree = Encoding.ASCII.GetString(await ReadObjectAsync(root,
            ["rev-parse", "--verify", "--end-of-options", commit + "^{tree}"])).TrimEnd('\r', '\n');
        RequireId(tree, commit.Length);
        var listing = await ReadObjectAsync(root, ["ls-tree", "-r", "-l", "-z", "--full-tree", tree]);
        return Parse(commit, tree, listing);
    }

    private static async Task<byte[]> ReadObjectAsync(string root, string[] arguments) =>
        await RegressionSource.ReadGitObjectsAsync(root, arguments) ?? throw new InvalidDataException();

    // Request sizes so Git must locate the blob even in a partial checkout.
    // Treat paths only as identities. Never open a listed path or follow links.
    internal static RegressionTree Parse(string commit, string tree, byte[] listing)
    {
        RequireId(commit, commit.Length);
        RequireId(tree, commit.Length);
        var result = new RegressionTree(commit, tree);
        var windows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var encoding = new UTF8Encoding(false, true);
        var start = 0;
        while (start < listing.Length)
        {
            var end = Array.IndexOf(listing, (byte)0, start);
            if (end <= start) throw new InvalidDataException();
            var line = encoding.GetString(listing, start, end - start);
            start = end + 1;
            var tab = line.IndexOf('\t');
            if (tab < 1 || line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries) is not
                [var mode, var type, var id, var size]) throw new InvalidDataException();
            var valid = (mode, type) switch
            {
                ("100644" or "100755" or "120000", "blob") =>
                    long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out _),
                ("160000", "commit") => size == "-",
                _ => false
            };
            if (!valid) throw new InvalidDataException();
            RequireId(id, commit.Length);
            var path = line[(tab + 1)..];
            RegisterPath(path, windows);
            if (!result.entries.TryAdd(path, new(mode, id))) throw new InvalidDataException();
            if (type == "blob") result.sizes.Add(path, long.Parse(size, CultureInfo.InvariantCulture));
        }
        return result;
    }

    internal static void RegisterPath(string path, Dictionary<string, string> windows)
    {
        if (path.Contains('\\') || path.Contains(':') || path.Any(char.IsControl))
            throw new InvalidDataException();
        var offset = 0;
        foreach (var part in path.Split('/'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Equals(".git", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            offset += part.Length;
            var prefix = path[..offset];
            var key = offset == path.Length ? prefix : prefix + "/";
            if (!windows.TryAdd(prefix, key) && windows[prefix] != key) throw new InvalidDataException();
            offset++;
        }
    }

    private static void RequireId(string value, int length)
    {
        if (length is not (40 or 64) || value.Length != length ||
            !value.All(char.IsAsciiHexDigitLower) || value.All(c => c == '0'))
            throw new InvalidDataException();
    }

    internal IEnumerable<RegressionTreeChange> Compare(RegressionTree target)
    {
        if (Commit.Length != target.Commit.Length) throw new InvalidDataException();
        return CompareEntries(target.entries);
    }

    internal IEnumerable<RegressionTreeChange> CompareEntries(IReadOnlyDictionary<string, RegressionTreeEntry> target)
    {
        foreach (var path in entries.Keys.Union(target.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var before = entries.GetValueOrDefault(path);
            var after = target.GetValueOrDefault(path);
            if (before != after) yield return new(path, before, after);
        }
    }
}
