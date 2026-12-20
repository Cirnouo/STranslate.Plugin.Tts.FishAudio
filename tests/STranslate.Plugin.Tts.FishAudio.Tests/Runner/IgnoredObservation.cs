using System.Text;
using System.Text.Json;

internal sealed record IgnoredFile(string Path, string Sha256);
internal sealed record IgnoredSample(string Head, IgnoredScope Scope, string Fingerprint, IgnoredFile[] Files);

internal static class IgnoredObservation
{
    private const string Version = "ignored-inputs-v1";

    internal static async Task<int> RunAsync(string[] args, string? root, TextWriter writer)
    {
        if (root is null || args is not (["--inspect-inputs", "--ignored", _] or
            ["--inspect-inputs", "--ignored", _, "file" or "directory", _, _])) throw new InvalidDataException();
        var replay = args.Length == 6;
        if (replay && (!IsHead(args[4]) || !ProjectInputManifest.IsDigest(args[5]))) throw new InvalidDataException();
        var path = args[2];
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        async Task<byte[]> Read(params string[] command)
        {
            token.ThrowIfCancellationRequested();
            return await RegressionSource.ReadGitObjectsAsync(root,
                ["-c", "core.fsmonitor=false", "--literal-pathspecs", .. command], token) ?? throw new InvalidDataException();
        }

        async Task<string> Head()
        {
            var head = Encoding.ASCII.GetString(await Read("rev-parse", "--verify", "HEAD")).TrimEnd('\r', '\n');
            return IsHead(head) ? head : throw new InvalidDataException();
        }

        async Task<int> Stop(string status)
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(new
            {
                Observation = Version, Status = status, Replay = replay && status == "stale" ? args : null
            }));
            return 1;
        }

        try
        {
            IgnoredScope.Validate(path);
            if (!OperatingSystem.IsWindows() || Environment.CurrentDirectory != root ||
                new[] { "GIT_INDEX_FILE", "GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR" }
                    .Any(key => Environment.GetEnvironmentVariable(key) is not null))
                throw new InvalidDataException();
            var top = new UTF8Encoding(false, true).GetString(await Read("rev-parse", "--show-toplevel")).TrimEnd('\r', '\n');
            if (Path.GetFullPath(top) != root) throw new InvalidDataException();

            var head = await Head();
            if (replay && head != args[4]) return await Stop("stale");
            var entry = IgnoredScope.Resolve(root, path);
            if (entry is null) return await Stop(replay ? "stale" : "unresolved");
            var scope = new IgnoredScope(path, entry is FileInfo ? "file" : "directory");
            if (replay && scope.Kind != args[3]) return await Stop("stale");

            async Task<IgnoredSample> Sample(FileSystemInfo target)
            {
                var files = scope.Inventory(target, token);
                var listing = await Read("ls-files", "--others", "--ignored", "--exclude-standard", "-z", "--", path);
                return await CaptureAsync(head, scope, listing, files, IgnoredScope.DigestAsync, token);
            }

            var first = await Sample(entry);
            var next = IgnoredScope.Resolve(root, path);
            if (next is null || next.GetType() != entry.GetType() || await Head() != head) return await Stop("unstable");
            var second = await Sample(next);
            if (second.Fingerprint != first.Fingerprint || await Head() != head) return await Stop("unstable");
            var stale = replay && first.Fingerprint != args[5];
            string[] command = replay ? args : [.. args, scope.Kind, head, first.Fingerprint];
            await writer.WriteLineAsync(JsonSerializer.Serialize(new
            {
                Observation = Version, Status = stale ? "stale" : "current", Replay = command, Current = first,
                NotEvaluated = new[] { "outside-scope", "tracked", "non-ignored", "project-roles", "execution" }
            }));
            return stale ? 1 : 0;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or
            ArgumentException or OperationCanceledException or NotSupportedException)
        {
            return await Stop("unresolved");
        }
    }

    private static bool IsHead(string id) =>
        id.Length is 40 or 64 && id.All(char.IsAsciiHexDigitLower) && id.Any(c => c != '0');

    internal static async Task<IgnoredSample> CaptureAsync(string head, IgnoredScope scope, byte[] listing,
        Dictionary<string, FileInfo> files, Func<FileInfo, CancellationToken, Task<string>> digest,
        CancellationToken token)
    {
        // Validate the whole result before opening any selected file.
        var paths = scope.Select(listing, files);
        var items = new List<IgnoredFile>();
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            items.Add(new(path, await digest(files[path], token)));
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Version, head, scope, items });
        return new(head, scope, ProjectInputManifest.Digest(bytes), items.ToArray());
    }
}
