using STranslate.Plugin.Tts.FishAudio.Streaming;
using static HttpStreamingSuite;
using static TestAssertions;

internal static class HttpLifecycleSuite
{
    internal static async Task RequestAndResponseGuardsAsync()
    {
        foreach (var format in new[] { "wav", "opus" })
        {
            var http = new SynthesisHttpDouble();
            using var client = http.CreateClient();
            using var session = new HttpStreamingTtsSession(client);
            var settings = CreateTtsSettings("s3-pro");
            settings.AudioFormat = format;
            settings.OpusBitrate = 24000;
            var error = await FailedAsync(session.PlayAsync(new SynthesisRequest(settings), "Preview", default));
            AssertEqual(true, error is InvalidOperationException, "An unsupported format or bps saved as kbps stops locally");
            AssertEqual(0, http.Calls, "Local policy never sends malformed speech options");
        }

        foreach (var (format, mediaType, coding) in new[]
        {
            ("pcm", "", ""), ("pcm", "audio/pcm", "gzip"),
            ("opus", "audio/mpeg", ""), ("mp3", "audio/pcm", ""),
        })
        {
            var http = new SynthesisHttpDouble();
            var headers = http.Response.Content.Headers;
            headers.ContentType = mediaType.Length == 0 ? null : new(mediaType);
            if (coding.Length != 0) headers.ContentEncoding.Add(coding);
            using var client = http.CreateClient();
            var acquired = 0;
            using var session = new HttpStreamingTtsSession(client, () => { acquired++; return new SessionPlayerDouble(); });
            var failure = await FailedAsync(session.PlayAsync(Request(format), "Preview", default));
            AssertEqual(true, failure is InvalidDataException, "Missing, conflicting or encoded media must not reach a codec");
            AssertEqual((1, 0, 0, true), (http.Calls, http.Body.Reads, acquired, http.Body.Disposed),
                "Dispose rejected content before acquiring output or reading a byte");
        }
    }

    internal static async Task SessionOwnershipAsync()
    {
        var http = new SynthesisHttpDouble("AUDIO/PCM");
        http.Response.Content.Headers.ContentEncoding.Add("Identity");
        var player = new SessionPlayerDouble { HoldDrain = true };
        using var client = http.CreateClient();
        using var session = new HttpStreamingTtsSession(client, () => player);
        using var guard = new CancellationTokenSource(RegressionExecution.Timeout);
        http.Body.Send([7, 8]);
        http.Body.Finish();
        var original = session.PlayAsync(Request(), "Preview", guard.Token);
        await player.InputEnded.Task.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(false, http.Json.TryGetProperty("reference_id", out _), "Empty voice omits the optional provider parameter");
        var concurrent = await FailedAsync(session.PlayAsync(Request(), "second", default));
        AssertEqual(true, concurrent is InvalidOperationException, "One session never overlaps two reads");
        AssertEqual(false, original.IsCompleted || player.Disposed, "A rejected replacement does not cancel the drain");
        player.AllowDrain.TrySetResult();
        await original.WaitAsync(RegressionExecution.Timeout);
        var replay = await FailedAsync(session.PlayAsync(Request(), "third", default));
        AssertEqual(true, replay is InvalidOperationException, "A drained session cannot replay the old request");
        session.Dispose();
        session.Dispose();
        var retired = await FailedAsync(session.PlayAsync(Request(), "fourth", default));
        AssertEqual(true, retired is ObjectDisposedException, "Retirement takes precedence over the single-use guard");
        AssertEqual((1, true, true), (http.Calls, player.Disposed, http.Body.Disposed), "Exactly one request owns the response and output");
    }

    internal static async Task IncompleteOutputAsync()
    {
        foreach (var missing in new[] { "eof", "start", "pcm" })
        {
            var http = new SynthesisHttpDouble();
            using var client = http.CreateClient();
            var player = new IncompletePlayer(missing);
            using var session = new HttpStreamingTtsSession(client, () => player);
            using var guard = new CancellationTokenSource(RegressionExecution.Timeout);
            http.Body.Send([1, 2]);
            if (missing != "eof") http.Body.Finish();
            var error = await FailedAsync(session.PlayAsync(Request(), "Preview", guard.Token));
            AssertEqual(true, error is InvalidDataException, "A player returning without all success milestones cannot complete synthesis");
            AssertEqual(missing != "start", session.PlaybackStarted, "Preserve observed software start independently of the result");
            AssertEqual((1, 1, true), (http.Calls, player.Disposals, http.Body.Disposed), "Cancel pending reads and retire the only output");
        }
    }

    private sealed class IncompletePlayer(string missing) : IStreamingAudioPlayer
    {
        public int Disposals { get; private set; }

        public async Task PlayAsync(IAsyncEnumerable<ReadOnlyMemory<byte>> chunks, string format,
            Action playbackStarted, StreamingActivity activity, CancellationToken cancellationToken)
        {
            await foreach (var block in chunks.WithCancellation(cancellationToken))
            {
                if (missing != "pcm") activity.ReportFirstPlayablePcm();
                if (missing != "start") playbackStarted();
                if (missing == "eof") return;
            }
        }

        public void Dispose() => Disposals++;
    }
}
