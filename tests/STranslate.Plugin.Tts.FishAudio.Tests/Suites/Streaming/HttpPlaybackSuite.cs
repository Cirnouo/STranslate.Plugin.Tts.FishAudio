using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Playback;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using static AsyncTestWait;
using static HttpStreamingSuite;
using static StreamingSessionSuite;
using static TestAssertions;

internal static class HttpPlaybackSuite
{
    internal static async Task RealSampleTailAndMeasurementsAsync()
    {
        var http = new SynthesisHttpDouble();
        using var client = http.CreateClient();
        var output = new StreamingAudioOutputDouble();
        var logger = new TestLogger();
        var clock = new ManualStreamingTimeProvider();
        var pcm = Enumerable.Range(0, 44_100).Select(i => (byte)(i % 251)).ToArray();
        using var session = new HttpStreamingTtsSession(client,
            () => new StreamingAudioPlayer(() => output), clock, new StreamingLog(logger));
        using var guard = new CancellationTokenSource(RegressionExecution.Timeout);
        var operation = session.PlayAsync(Request(), "private Preview sentence", guard.Token);
        http.Body.Send(pcm[..1]);
        http.Body.Send(pcm[1..]);
        await WaitUntilAsync(() => output.PlayedQueryCount > 0 && output.BufferedBytes == pcm.Length, "First aligned PCM");
        AssertEqual(true, output.Read(pcm.Length).SequenceEqual(pcm), "All real samples across odd and large HTTP reads");
        output.SetPlayed(pcm.Length);
        AssertEqual(true, output.Read(200).All(b => b == 0), "Supply silence during a transient underrun");
        clock.Advance(TimeSpan.FromMilliseconds(1500));
        http.Body.Send([5]);
        http.Body.Send([6, 7, 8]);
        http.Body.Finish();
        await WaitUntilAsync(() => output.BufferedBytes == 4, "Last samples arrive after the gap");
        AssertEqual(true, output.Read(6).SequenceEqual(new byte[] { 5, 6, 7, 8, 0, 0 }), "Final partial device read keeps the tail");
        output.SetPlayed(pcm.Length + 202);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        AssertEqual(false, operation.IsCompleted, "Device position must reach the last real sample past inserted silence");
        output.SetPlayed(pcm.Length + 204);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        await operation.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, http.Calls, "A gap does not trigger synthesis");
        AssertEqual(1, output.DisposeCount, "Dispose local output once");
        AssertEqual(true, logger.Contains(LogLevel.Debug, "HTTP 200") && logger.Contains(LogLevel.Debug, "FirstAudio") &&
            logger.Contains(LogLevel.Debug, "FirstPcm") && logger.Contains(LogLevel.Debug, "LastRealSample"), "Separate software milestones");
        AssertEqual(true, logger.Contains(LogLevel.Information, "software playback") &&
            logger.Contains(LogLevel.Information, "playback complete"), "Software output and completion are distinct");
        AssertEqual(true, logger.Contains(LogLevel.Warning, "underruns 1"), "Count only gaps inside audio");
        AssertEqual(true, logger.Contains(LogLevel.Trace, "received 44104 bytes, decoded 44104 PCM bytes") &&
            logger.Contains(LogLevel.Trace, "queued 44104, consumed 44104, buffered 0, inserted silence 202"), "Reconcile all byte counters");
        AssertEqual(false, logger.Contains(AppliedKey) || logger.Contains("private Preview"), "Even trace telemetry excludes text and credentials");
    }

    internal static async Task IncompleteAudioAsync()
    {
        foreach (var mode in new[] { "empty", "half", "mp3", "length" })
        {
            var mp3 = mode == "mp3";
            var http = new SynthesisHttpDouble(mp3 ? "audio/mpeg" : "audio/pcm");
            using var client = http.CreateClient();
            var output = new StreamingAudioOutputDouble();
            using var session = new HttpStreamingTtsSession(client, () => new StreamingAudioPlayer(() => output));
            if (mode == "half") http.Body.Send([1, 2, 3]);
            if (mode == "length")
            {
                http.Response.Content.Headers.ContentLength = 8;
                http.Body.Send([1, 2]);
            }
            if (mp3)
            {
                var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tone-44100-stereo.mp3"));
                using var stream = new MemoryStream(bytes);
                var frame = NAudio.Wave.Mp3Frame.LoadFromStream(stream)!;
                http.Body.Send(frame.RawData[..2]);
                http.Body.Send(frame.RawData[2..^1]);
            }
            http.Body.Finish();
            var failure = await FailedAsync(session.PlayAsync(Request(mp3 ? "mp3" : "pcm"), "Preview", default));
            AssertEqual(true, failure is InvalidDataException, "Empty or incomplete audio fails even at normal EOF");
            AssertEqual(1, http.Calls, "No retry after an incomplete response");
            AssertEqual(true, http.Body.Disposed && output.DisposeCount == 1, "Malformed body releases transport and player");
        }
    }

    internal static async Task BufferedPcmAsync(bool deviceFailure)
    {
        var http = new SynthesisHttpDouble();
        using var client = http.CreateClient();
        var output = new StreamingAudioOutputDouble();
        var clock = new ManualStreamingTimeProvider();
        var logger = new TestLogger();
        using var session = new HttpStreamingTtsSession(client, () => new StreamingAudioPlayer(() => output),
            clock, new StreamingLog(logger));
        using var guard = new CancellationTokenSource(RegressionExecution.Timeout);
        var operation = session.PlayAsync(Request(), "Preview", guard.Token);
        var pcm = Enumerable.Range(0, 44_100).Select(i => (byte)(i % 251)).ToArray();
        http.Body.Send(pcm);
        await WaitUntilAsync(() => output.PlayedQueryCount > 0 && output.BufferedBytes == pcm.Length, "PCM before failure");
        output.Read(17_640);
        output.SetPlayed(17_640);
        var primary = new IOException("private failure " + AppliedKey);
        http.Body.Fail(primary);
        await WaitUntilAsync(() => session.PartialPlayback, "Aligned failure can drain");
        AssertEqual(false, operation.IsCompleted, "The failed stream still owns output");
        if (deviceFailure) output.Fail();
        else
        {
            output.Read(pcm.Length - 17_640);
            AssertEqual(true, output.DeviceBytes.SequenceEqual(pcm), "Every accepted PCM byte is retained in order");
            output.SetPlayed(pcm.Length);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }
        AssertEqual(true, ReferenceEquals(primary, await FailedAsync(operation)), "Preserve the first receive failure");
        AssertEqual(1, output.StopCount, "Stop once");
        AssertEqual(1, http.Calls, "Never retry a partial response");
        AssertEqual(true, logger.Contains(LogLevel.Error, "IOException"), "Safe failure category");
        AssertEqual(false, logger.Contains(AppliedKey) || logger.Contains("private failure") ||
            logger.Contains("playback complete"), "No raw exception or false success");
    }

    internal static async Task FailureDrainAsync(string mode)
    {
        var http = new SynthesisHttpDouble(mode == "mp3" ? "audio/mpeg" : "audio/pcm");
        using var client = http.CreateClient();
        var clock = new ManualStreamingTimeProvider();
        using var cancel = new CancellationTokenSource();
        var player = new SessionPlayerDouble { HoldDrain = true };
        using var session = new HttpStreamingTtsSession(client, () => player, clock);
        var operation = session.PlayAsync(Request(mode == "mp3" ? "mp3" : "pcm"), "Preview", cancel.Token);
        http.Body.Send(mode == "odd" ? [1, 2, 3] : [1, 2]);
        await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
        var primary = new IOException("body failure");
        http.Body.Fail(primary);
        if (mode is "mp3" or "odd")
        {
            AssertEqual(true, ReferenceEquals(primary, await FailedAsync(operation)), "Never drain unsafe data");
            AssertEqual(false, session.PartialPlayback, "Only complete PCM samples permit a failure drain");
            return;
        }
        await player.InputEnded.Task.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(false, operation.IsCompleted, "Wait for accepted PCM after failure");
        if (mode == "deadline")
        {
            clock.Advance(TimeSpan.FromMilliseconds(11_999));
            AssertEqual(false, operation.IsCompleted, "The drain limit must not expire early");
            clock.Advance(TimeSpan.FromMilliseconds(1));
            AssertEqual(true, ReferenceEquals(primary, await FailedAsync(operation)), "Drain timeout keeps original cause");
        }
        else
        {
            if (mode == "dispose") session.Dispose();
            else cancel.Cancel();
            AssertEqual(true, await FailedAsync(operation) is OperationCanceledException, "Cancellation interrupts failure drain");
        }
        AssertEqual(true, player.Disposed && http.Body.Disposed, "Retire all workers and resources");
    }

    internal static async Task CancellationAndCleanupAsync()
    {
        foreach (var phase in new[] { "headers", "read", "queue", "drain", "decoder", "cleanup" })
        {
            var http = new SynthesisHttpDouble();
            using var client = http.CreateClient();
            using var caller = new CancellationTokenSource();
            var player = new SessionPlayerDouble { HoldAfterStart = phase == "queue", HoldDrain = phase == "drain" };
            var primary = new InvalidDataException("primary");
            var cleanup = new IOException("cleanup");
            if (phase == "headers") http.BeforeHeaders = token => Task.Delay(Timeout.Infinite, token);
            if (phase == "decoder")
            {
                player.Failure = primary;
                player.CancellationCallbackFailure = new Exception("cancellation callback");
            }
            if (phase is "decoder" or "cleanup") http.Body.DisposeFailure = cleanup;
            using var session = new HttpStreamingTtsSession(client, () => player);
            var operation = session.PlayAsync(Request(), "Preview", caller.Token);
            if (phase != "headers") http.Body.Send([1, 2]);
            if (phase == "queue")
            {
                await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
                http.Body.Send(new byte[1024 * 1024]);
                await WaitUntilAsync(() => player.Activity!.IsBackpressured, "Held player blocks receive");
            }
            if (phase == "read") await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
            if (phase is "drain" or "cleanup") http.Body.Finish();
            if (phase == "drain") await player.InputEnded.Task.WaitAsync(RegressionExecution.Timeout);
            if (phase is not ("decoder" or "cleanup")) caller.Cancel();
            var error = await FailedAsync(operation);
            if (phase == "decoder")
            {
                AssertEqual(true, ReferenceEquals(primary, error), "Do not replace a decoder failure during cancellation or cleanup");
                AssertEqual(1, player.CancellationCallbackCount, "Exercise the throwing callback");
            }
            else if (phase == "cleanup") AssertEqual(true, ReferenceEquals(cleanup, error), "Surface cleanup-only failure");
            else AssertEqual(true, error is OperationCanceledException, "Cancellation stays quiet in every phase");
            if (phase != "headers") AssertEqual(true, player.Disposed && http.Body.Disposed, "Always release both owners");
        }
    }
}
