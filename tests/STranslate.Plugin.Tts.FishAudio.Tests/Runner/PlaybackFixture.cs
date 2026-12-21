using System.Security.Cryptography;
using FishAudioBuild;

// Both the observer and the execution planner inspect the actual bound delegate.
// Creating the registry never loads a fixture or touches the output directory.
internal sealed class PlaybackFixtureCase(PlaybackFixture input, Func<byte[], Task> run) : IRegressionFixtureCase
{
    private string? _expected;
    internal PlaybackFixture Input { get; } = input;

    IReadOnlyList<RegressionFixture> IRegressionFixtureCase.Inputs { get; } = [input];

    void IRegressionFixtureCase.Bind(IReadOnlyDictionary<string, string> digests)
    {
        var digest = digests[Input.Key];
        if (_expected is not null || !ProjectInputManifest.IsDigest(digest))
            throw new InvalidDataException("invalid-fixture-proof");
        _expected = digest;
    }

    internal Task ExecuteAsync() => StreamingPlaybackSuite.RunOwnedAsync(() =>
    {
        // The legacy aggregate has no parent batch. It still validates each
        // selected input and gives the decoder the bytes it actually checked.
        using var lease = Input.Open(RegressionSource.FindSourceRoot(), AppContext.BaseDirectory);
        if (_expected is not null && lease.Digest != _expected)
            throw new InvalidDataException("changed-fixture");
        return run(lease.Bytes);
    });
}

internal sealed class PlaybackFixture : RegressionFixture
{
    internal static readonly PlaybackFixture Tone = new("mp3-tone", "tone-44100-stereo.mp3");
    internal static readonly PlaybackFixture Variable = new("mp3-vbr", "tone-vbr-44100-stereo.mp3");

    private PlaybackFixture(string key, string file) : base(key)
    {
        FileName = file;
    }

    internal string FileName { get; }
    internal string SourcePath => $"tests/{RepositoryLayout.Runner}/Fixtures/{FileName}";
    internal static bool Known(string key) => key == Tone.Key || key == Variable.Key;
    internal static PlaybackFixture? For(RegressionCase item) => (item.Run.Target as PlaybackFixtureCase)?.Input;

    internal override RegressionFixtureLease Open(string? sourceRoot, string outputRoot)
    {
        using var baseline = typeof(PlaybackFixture).Assembly.GetManifestResourceStream("fixture/" + FileName)
            ?? throw new FileNotFoundException("missing-built-fixture");
        return OpenAgainst(sourceRoot, outputRoot, baseline);
    }

    internal RegressionFixtureLease OpenAgainst(string? sourceRoot, string outputRoot, Stream baseline)
    {
        var lease = new RegressionFixtureLease();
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
}
