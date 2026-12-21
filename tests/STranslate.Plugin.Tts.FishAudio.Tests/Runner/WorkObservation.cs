using System.Text;
using System.Text.Json;

internal sealed record WorkInput(string Path, string Status, RegressionTreeEntry? Before,
    RegressionTreeEntry? After, string? Sha256, RegressionInputReader[] Readers, FlagGeneration? Generation)
{
    public string? Unresolved => Readers.Length == 0 ? "no-modeled-reader" : null;
}

internal sealed record WorkLayer(string Fingerprint, WorkInput[] Changes);
internal sealed record WorkObservation(string Commit, string Tree, WorkLayer Staged, WorkLayer Working,
    WorkLayer Untracked, int CrLfCheckouts)
{
    private const string Schema = "worktree-inputs-v1";
    private static readonly UTF8Encoding Strict = new(false, true);

    internal static async Task<int> RunAsync(string[] args, string? root, TextWriter writer)
    {
        if (root is null || args is not (["--inspect-inputs", "--worktree"] or
            ["--inspect-inputs", "--worktree", _, _, _, _])) throw new InvalidDataException();
        var expected = args[2..];
        if (expected.Length > 0 && (expected[0].Length is not (40 or 64) || !expected[0].All(char.IsAsciiHexDigitLower) ||
            !expected.Skip(1).All(ProjectInputManifest.IsDigest))) throw new InvalidDataException();

        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var stage = "head";
        try
        {
            var first = await CaptureAsync(root, deadline.Token, value => stage = value);
            var last = await CaptureAsync(root, deadline.Token, value => stage = value);
            stage = "head";
            var final = await RegressionSource.ReadGitObjectsAsync(root, ["rev-parse", "--verify", "HEAD"]);
            if (final is null) throw new InvalidDataException();
            return await CompareAsync(first, last, expected, writer, Strict.GetString(final).TrimEnd('\r', '\n'));
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or
            ArgumentException or OperationCanceledException or NotSupportedException)
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(new { Observation = Schema, Status = "unresolved", Stage = stage }));
            return 1;
        }
    }

    internal static async Task<int> CompareAsync(WorkObservation first, WorkObservation last, string[] expected,
        TextWriter writer, string? finalHead = null)
    {
        string[] identity = [first.Commit, first.Staged.Fingerprint, first.Working.Fingerprint, first.Untracked.Fingerprint];
        string[] observed = [last.Commit, last.Staged.Fingerprint, last.Working.Fingerprint, last.Untracked.Fingerprint];
        if (first.Tree != last.Tree || !identity.SequenceEqual(observed) || finalHead is not null && finalHead != last.Commit)
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(new { Observation = Schema, Status = "unstable" }));
            return 1;
        }
        string[] names = ["head", "staged", "working", "untracked"];
        var changed = expected.Length == 0 ? Array.Empty<string>() :
            names.Where((_, index) => expected[index] != identity[index]).ToArray();
        string[] replay = ["--inspect-inputs", "--worktree", .. (expected.Length == 0 ? identity : expected)];
        await writer.WriteLineAsync(JsonSerializer.Serialize(new
        {
            Observation = Schema, Scope = "partial", Status = changed.Length == 0 ? "current" : "stale",
            ReaderScope = "running-catalog",
            NotEvaluated = new[] { "ignored-untracked", "project-roles", "regeneration", "other-readers", "execution" },
            ChangedLayers = changed, Replay = replay, Current = first
        }));
        return changed.Length == 0 ? 0 : 1;
    }

    internal static IEnumerable<string> Fields(byte[] raw)
    {
        var parts = Strict.GetString(raw).Split('\0');
        if (parts[^1].Length != 0 || parts.SkipLast(1).Any(part => part.Length == 0)) throw new InvalidDataException();
        return parts.SkipLast(1);
    }

    internal static Dictionary<string, RegressionTreeEntry> Index(byte[] listing, int width)
    {
        if (width is not (40 or 64)) throw new InvalidDataException();
        var entries = new Dictionary<string, RegressionTreeEntry>(StringComparer.Ordinal);
        var windows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in Fields(listing))
        {
            var tab = field.IndexOf('\t');
            if (tab < 1 || field[..tab].Split(' ') is not ["H", var mode, var id, "0"] ||
                mode is not ("100644" or "100755") || id.Length != width || !id.All(char.IsAsciiHexDigitLower) ||
                id.All(c => c == '0')) throw new InvalidDataException();
            var path = field[(tab + 1)..];
            RegressionTree.RegisterPath(path, windows);
            if (!entries.TryAdd(path, new(mode, id))) throw new InvalidDataException();
        }
        return entries;
    }

    private static async Task<WorkObservation> CaptureAsync(string root, CancellationToken token, Action<string> stage)
    {
        async Task<byte[]> Read(params string[] arguments)
        {
            token.ThrowIfCancellationRequested();
            return await RegressionSource.ReadGitObjectsAsync(root, ["-c", "core.fsmonitor=false", .. arguments]) ?? throw new InvalidDataException();
        }

        stage("head");
        var top = Strict.GetString(await Read("rev-parse", "--show-toplevel")).TrimEnd('\r', '\n');
        if (!string.Equals(Path.GetFullPath(top), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        var head = Strict.GetString(await Read("rev-parse", "--verify", "HEAD")).TrimEnd('\r', '\n');
        var tree = await RegressionTree.ReadAsync(root, head);
        stage("index");
        var index = Index(await Read("ls-files", "-v", "--stage", "-z"), head.Length);
        var staged = tree.CompareEntries(index).Select(item => Change(item.Path, item.Before, item.After, null)).ToArray();
        if (staged.Any(item => item.Before is { Kind: not "file" })) throw new InvalidDataException();
        // An intent-to-add index entry can otherwise look like a staged empty file.
        var real = await Read("diff", "--cached", "--ita-invisible-in-index", "--name-status",
            "--no-ext-diff", "--no-textconv", "--no-renames", "-z", head, "--");
        RequireStaged(real, staged);

        stage("working-paths");
        var other = Fields(await Read("ls-files", "--others", "--exclude-standard", "-z")).Order(StringComparer.Ordinal).ToArray();
        foreach (var path in other) IgnoredScope.Validate(path);
        var lookup = new WorkFileLookup(root);
        var paths = index.Keys.Order(StringComparer.Ordinal).ToArray();
        var files = paths.Concat(other).ToDictionary(path => path, lookup.Find, StringComparer.OrdinalIgnoreCase);
        stage("line-endings");
        var eolPolicy = Strict.GetString(await Read("config", "--default=false", "--get", "core.autocrlf")).Trim().ToLowerInvariant();
        var auto = eolPolicy is "true" or "input" or "yes" or "on" or "1";
        // Git reads every tracked file and its indexed blob for --eol. Bound
        // this scan by the inspection budget, including the second sample.
        token.ThrowIfCancellationRequested();
        var endings = await RegressionSource.ReadGitObjectsAsync(root,
            ["-c", "core.fsmonitor=false", "ls-files", "--eol", "-z"], token) ?? throw new InvalidDataException();
        var eligible = CrLfPaths(endings, index.Keys, auto);
        stage("working-bytes");
        return await InspectAsync(head, tree.Tree, staged, index, other, files, eligible, token);
    }

    internal static HashSet<string> CrLfPaths(byte[] listing, IEnumerable<string> index, bool auto)
    {
        var eligible = new HashSet<string>(StringComparer.Ordinal);
        var remaining = new HashSet<string>(index, StringComparer.Ordinal);
        foreach (var field in Fields(listing))
        {
            var tab = field.IndexOf('\t');
            if (tab < 0 || !remaining.Remove(field[(tab + 1)..])) throw new InvalidDataException();
            var info = field[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // Git leaves the index field blank if it could not read the blob.
            if (info.Length < 2 || info[0] is not ("i/none" or "i/-text" or "i/lf" or "i/crlf" or "i/mixed"))
                throw new InvalidDataException();
            if (info is ["i/lf", "w/crlf" or "w/mixed", var attr, ..] && attr != "attr/-text" &&
                (auto || attr is "attr/text" or "attr/text=auto" || info.Any(part => part.StartsWith("eol=", StringComparison.Ordinal))))
                eligible.Add(field[(tab + 1)..]);
        }

        if (remaining.Count != 0) throw new InvalidDataException();
        return eligible;
    }

    internal static void RequireStaged(byte[] real, WorkInput[] staged)
    {
        var statuses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in Fields(real).Chunk(2))
        {
            if (pair.Length != 2 || !statuses.TryAdd(pair[1], pair[0])) throw new InvalidDataException();
        }
        if (statuses.Count != staged.Length || staged.Any(item =>
            statuses.GetValueOrDefault(item.Path) != (item.Status switch
            {
                "added" => "A", "deleted" => "D", "modified" => "M", _ => throw new InvalidDataException()
            }))) throw new InvalidDataException();
    }

    internal static async Task<WorkObservation> InspectAsync(string head, string tree, WorkInput[] staged,
        Dictionary<string, RegressionTreeEntry> index, string[] other, Dictionary<string, FileInfo?> files,
        HashSet<string> eligible, CancellationToken token)
    {
        var paths = index.Keys.Order(StringComparer.Ordinal);
        var tracked = new List<WorkInput>();
        var untracked = new List<WorkInput>();
        var states = new List<(string Path, WorkFileIdentity? File)>();
        var crlf = 0;
        foreach (var path in paths.Concat(other))
        {
            token.ThrowIfCancellationRequested();
            var prior = index.GetValueOrDefault(path);
            var file = files[path];
            if (file is null)
            {
                if (prior is null) throw new InvalidDataException();
                states.Add((path, null));
                tracked.Add(Change(path, prior, null, null));
                continue;
            }
            await using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (prior is null) IgnoredScope.VerifyHandle(file, input);
            var value = await WorkFileIdentity.ReadAsync(input, prior?.ObjectId, eligible.Contains(path), token);
            if (prior is null)
            {
                untracked.Add(Change(path, null, null, value.Sha256));
                continue;
            }
            states.Add((path, value));
            if (value.Comparison == "crlf") crlf++;
            if (value.Comparison == "different") tracked.Add(Change(path, prior, null, value.Sha256));
        }
        // Bind even unchanged tracked bytes, including checkout line endings.
        return new(head, tree,
            new(Fingerprint(staged.Select(item => new { item.Path, item.Before, item.After })), staged),
            new(Fingerprint(states.Select(item => new { item.Path, item.File })), tracked.ToArray()),
            new(Fingerprint(untracked.Select(item => new { item.Path, item.Sha256 })), untracked.ToArray()), crlf);
    }

    private static string Fingerprint<T>(T values) =>
        ProjectInputManifest.Digest(JsonSerializer.SerializeToUtf8Bytes(new { Schema, Values = values }));

    internal static WorkInput Change(string path, RegressionTreeEntry? before, RegressionTreeEntry? after, string? bytes)
    {
        // The transient hash is not a Git object. Never present it as an index entry.
        var file = bytes is null ? after : new RegressionTreeEntry("100644", "raw:" + bytes);
        var status = before is null ? "added" : file is null ? "deleted" : "modified";
        var change = new RegressionTreeChange(path, before, file);
        return new(path, status, before, after, bytes, RegressionInputObservation.Readers(change).ToArray(),
            FlagInputs.Generator(change));
    }
}
