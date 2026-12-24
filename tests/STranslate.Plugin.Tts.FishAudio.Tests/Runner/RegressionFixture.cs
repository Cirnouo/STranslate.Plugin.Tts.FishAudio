using System.Security.Cryptography;

internal interface IRegressionFixtureCase
{
    IReadOnlyList<RegressionFixture> Inputs { get; }
    void Bind(IReadOnlyDictionary<string, string> digests);
}

internal abstract class RegressionFixture(string key)
{
    internal string Key { get; } = key;
    internal abstract RegressionFixtureLease Open(string? sourceRoot, string outputRoot);

    internal static IReadOnlyList<RegressionFixture> InputsFor(RegressionCase item) =>
        (item.Run.Target as IRegressionFixtureCase)?.Inputs ?? [];

    internal static string? Keys(RegressionCase item) =>
        InputsFor(item) is { Count: > 0 } inputs ? string.Join(',', inputs.Select(input => input.Key)) : null;
}

internal sealed record RegressionFixtureProof(string Key, string Digest);
internal sealed record RegressionFixtureBlock(string Key, string Reason)
{
    internal bool Valid => (PlaybackFixture.Known(Key) || DocumentFixture.All.Any(input => input.Key == Key)) &&
        Reason is "missing" or "unreadable" or "mismatch";
}

// Hold files without sharing writes or deletion until all children of
// this partition have exited. Recheck the child's exact bytes at consumption.
internal sealed class RegressionFixtureLease : IDisposable
{
    private readonly List<FileStream> _streams = [];
    internal byte[] Bytes { get; private set; } = [];
    internal string Digest { get; private set; } = "";

    internal FileStream Pin(string root, string relative)
    {
        var path = root;
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("redirected-fixture");
        foreach (var part in relative.Split('/'))
        {
            path = Path.Combine(path, part);
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("redirected-fixture");
        }
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        _streams.Add(stream);
        return stream;
    }

    internal void Capture(FileStream stream, byte[]? expected = null)
    {
        if (stream.Length > Array.MaxLength) throw new InvalidDataException("oversized-fixture");
        Bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(Bytes);
        var digest = SHA256.HashData(Bytes);
        if (stream.ReadByte() != -1 || (expected is not null && !digest.SequenceEqual(expected)))
            throw new InvalidDataException("changed-output-fixture");
        Digest = Convert.ToHexStringLower(digest);
    }

    public void Dispose()
    {
        foreach (var stream in _streams) stream.Dispose();
        _streams.Clear();
    }
}
