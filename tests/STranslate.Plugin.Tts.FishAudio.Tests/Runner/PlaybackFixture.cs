using System.Security.Cryptography;
using FishAudioBuild;

// Both the observer and the execution planner inspect the actual bound delegate.
// Creating the registry never loads a fixture or touches the output directory.
internal sealed class PlaybackFixtureCase(PlaybackFixture input, Func<byte[], Task> run)
{
    private string? _expected;
    internal PlaybackFixture Input => input;

    internal void Bind(string digest)
    {
        if (_expected is not null || !ProjectInputManifest.IsDigest(digest))
            throw new InvalidDataException("invalid-fixture-proof");
        _expected = digest;
    }

    internal Task ExecuteAsync() => StreamingPlaybackSuite.RunOwnedAsync(() =>
    {
        // The legacy aggregate has no parent batch. It still validates each
        // selected input and gives the decoder the bytes it actually checked.
        using var lease = input.Open(RegressionSource.FindSourceRoot(), AppContext.BaseDirectory);
        if (_expected is not null && lease.Digest != _expected)
            throw new InvalidDataException("changed-fixture");
        return run(lease.Bytes);
    });
}

internal sealed record RegressionFixtureProof(string Key, string Digest);
internal sealed record RegressionFixtureBlock(string Key, string Reason)
{
    internal bool Valid => PlaybackFixture.Known(Key) && Reason is "missing" or "unreadable" or "mismatch";
}

internal sealed class PlaybackFixture
{
    internal static readonly PlaybackFixture Tone = new("mp3-tone", "tone-44100-stereo.mp3");
    internal static readonly PlaybackFixture Variable = new("mp3-vbr", "tone-vbr-44100-stereo.mp3");

    private PlaybackFixture(string key, string file)
    {
        Key = key;
        FileName = file;
    }

    internal string Key { get; }
    internal string FileName { get; }
    internal string SourcePath => $"tests/{RepositoryLayout.Runner}/Fixtures/{FileName}";
    internal static bool Known(string key) => key == Tone.Key || key == Variable.Key;
    internal static PlaybackFixture? For(RegressionCase item) => (item.Run.Target as PlaybackFixtureCase)?.Input;

    internal Lease Open(string? sourceRoot, string outputRoot)
    {
        using var baseline = typeof(PlaybackFixture).Assembly.GetManifestResourceStream("fixture/" + FileName)
            ?? throw new FileNotFoundException("missing-built-fixture");
        return OpenAgainst(sourceRoot, outputRoot, baseline);
    }

    internal Lease OpenAgainst(string? sourceRoot, string outputRoot, Stream baseline)
    {
        var lease = new Lease();
        try
        {
            var expected = SHA256.HashData(baseline);
            if (sourceRoot is not null)
            {
                var source = lease.Pin(sourceRoot, SourcePath);
                if (source.Length != baseline.Length || !SHA256.HashData(source).SequenceEqual(expected))
                    throw new InvalidDataException("changed-source-fixture");
            }
            var output = lease.Pin(outputRoot, "Fixtures/" + FileName);
            if (output.Length != baseline.Length) throw new InvalidDataException("changed-output-fixture");
            lease.Capture(output, expected);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    // Hold both files without sharing writes or deletion until all children of
    // this partition have exited. Recheck the child's exact bytes at consumption.
    internal sealed class Lease : IDisposable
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

        internal void Capture(FileStream stream, byte[] expected)
        {
            Bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(Bytes);
            if (stream.ReadByte() != -1 || !SHA256.HashData(Bytes).SequenceEqual(expected))
                throw new InvalidDataException("changed-output-fixture");
            Digest = Convert.ToHexStringLower(expected);
        }

        public void Dispose()
        {
            foreach (var stream in _streams) stream.Dispose();
            _streams.Clear();
        }
    }
}
