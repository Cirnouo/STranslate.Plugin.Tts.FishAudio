using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using System.Net;
using static AsyncTestWait;
using static HttpStreamingSuite;
using static TestAssertions;

internal static class StreamingDiagnosticsSuite
{
    internal static async Task TraceSamplingAsync()
    {
        var logger = new TestLogger { MinimumLevel = LogLevel.Information };
        var http = new SynthesisHttpDouble();
        using var client = http.CreateClient();
        var clock = new ManualStreamingTimeProvider();
        var player = new SessionPlayerDouble();
        using var session = new HttpStreamingTtsSession(client, () => player, clock, new StreamingLog(logger));
        using var guard = new CancellationTokenSource(RegressionExecution.Timeout);
        var operation = session.PlayAsync(Request(), "private Preview sentence", guard.Token);
        http.Body.Send([1, 2]);
        await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
        AssertEqual((2, 0, 0), (logger.Count(LogLevel.Information), logger.Count(LogLevel.Debug), logger.Count(LogLevel.Trace)),
            "At Information, show start and software output without configuration or per-read telemetry");

        logger.MinimumLevel = LogLevel.Trace;
        async Task SendAsync(byte n)
        {
            http.Body.Send([n, n]);
            await WaitUntilAsync(() => Interlocked.Read(ref player.Bytes) == n * 2L, "Transfer the complete next read");
        }
        await SendAsync(2);
        AssertEqual(true, logger.Contains(LogLevel.Trace, "reads 2, received 4"), "Enabling trace takes effect on the next read");
        clock.Advance(TimeSpan.FromMilliseconds(999));
        await SendAsync(3);
        AssertEqual(1, logger.Count(LogLevel.Trace), "Trace is sampled by time, not every read");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await SendAsync(4);
        AssertEqual(2, logger.Count(LogLevel.Trace), "A complete second permits a new sample");
        await SendAsync(5);
        http.Body.Finish();
        await operation.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(3, logger.Count(LogLevel.Trace), "Drain forces a final sample inside the throttle window");
        AssertEqual(true, logger.Contains(LogLevel.Trace, "reads 5, received 10"), "The final sample includes the last two bytes");
        AssertEqual(3, logger.Count(LogLevel.Information), "Drain completes one software playback");
        AssertEqual(1, http.Calls, "Changing log levels does not restart synthesis");
        var first = RequestId(logger);
        AssertEqual(false, logger.Contains(AppliedKey) || logger.Contains("private Preview"), "No text or credentials at any level");

        var other = new TestLogger();
        var log = new StreamingLog(other);
        var settings = CreateTtsSettings("private model");
        settings.AudioFormat = "private codec";
        settings.Latency = "private latency";
        log.Start(new SynthesisRequest(settings));
        AssertEqual(true, other.Contains(LogLevel.Debug, "model unknown, format unknown, latency unknown"),
            "Invalid saved strings never become free-form configuration fields");
        AssertEqual(false, other.Contains("private") || other.Contains(settings.VoiceId) || other.Contains(AppliedKey),
            "Unknown settings and voice identifiers stay out of structured state");
        AssertEqual(false, first == RequestId(other), "An independent request has a fresh opaque identifier");
    }

    private static string RequestId(TestLogger logger)
    {
        var ids = logger.Messages.Select(message => message.Split(' ')[2]).Distinct().ToArray();
        AssertEqual(1, ids.Length, "Every diagnostic for one synthesis uses the same identifier");
        AssertEqual(true, ids[0].Length is >= 8 and <= 16 && ids[0].All(Uri.IsHexDigit), "Bounded opaque request identifier");
        return ids[0];
    }

    internal static async Task PrivateFailureAsync()
    {
        const string secret = "PRIVATE-CANARY";
        var logger = new TestLogger();
        var log = new StreamingLog(logger);
        var http = new SynthesisHttpDouble("application/json", HttpStatusCode.PaymentRequired);
        http.Response.ReasonPhrase = secret;
        http.Response.Headers.Location = new Uri("https://example.invalid/audio?signature=" + secret);
        http.Response.Headers.TryAddWithoutValidation("x-fish-error-code", new[] { "insufficient_balance", secret });
        http.Body.Send(System.Text.Encoding.UTF8.GetBytes(secret));
        using var client = http.CreateClient();
        using var session = new HttpStreamingTtsSession(client, log: log);
        var error = (SynthesisHttpException)await FailedAsync(session.PlayAsync(Request(), secret, default));
        // Mirror Main observing the failed session after the streaming worker logged it.
        log.Failed(error);
        AssertEqual(SynthesisErrorCode.Unknown, error.Code, "Duplicate headers cannot confirm a billing reason");
        AssertEqual(0, http.Body.Reads, "Error bodies are neither parsed nor passed to the player");
        AssertEqual(true, logger.Contains(LogLevel.Error, "HTTP 402, code Unknown"), "Keep numeric status and safe cause only");
        AssertEqual(1, logger.Count(LogLevel.Error), "The session and its owner report one failure together");
        AssertEqual(false, logger.Contains(secret) || logger.Contains(AppliedKey) || logger.Contains("https://") ||
            logger.Contains("insufficient_balance") || logger.Contains("playback complete"),
            "Headers, response text, key, input and unconfirmed codes cannot reach diagnostics");
        _ = RequestId(logger);
    }

    internal static async Task BrokenLoggerAsync()
    {
        foreach (var fail in new[] { false, true })
        {
            var logger = new TestLogger { ThrowOnWrite = true };
            var log = new StreamingLog(logger);
            var http = new SynthesisHttpDouble();
            using var client = http.CreateClient();
            var player = new SessionPlayerDouble { CaptureBytes = true };
            using var session = new HttpStreamingTtsSession(client, () => player, log: log);
            var operation = session.PlayAsync(Request(), "Preview", default);
            http.Body.Send([1, 2, 3, 4]);
            await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
            if (fail)
            {
                var original = new IOException("input failed");
                http.Body.Fail(original);
                AssertEqual(true, ReferenceEquals(original, await FailedAsync(operation)), "Preserve the input failure even if reporting it throws");
            }
            else
            {
                http.Body.Finish();
                await operation.WaitAsync(RegressionExecution.Timeout);
                AssertEqual(true, player.InputEnded.Task.IsCompletedSuccessfully, "Throwing diagnostics cannot interrupt the final drain");
            }
            AssertSequenceEqual([1, 2, 3, 4], player.Captured.ToArray(), "Logging cannot drop a received block");
            AssertEqual(true, player.Disposed && http.Body.Disposed, "Logging cannot suppress cleanup");
            AssertEqual(1, http.Calls, "Never resubmit when a logger fails");
        }
    }

    internal static async Task ActiveBodyIdleAsync()
    {
        var logger = new TestLogger();
        var http = new SynthesisHttpDouble();
        using var client = http.CreateClient();
        var clock = new ManualStreamingTimeProvider();
        var player = new SessionPlayerDouble();
        using var session = new HttpStreamingTtsSession(client, () => player, clock, new StreamingLog(logger));
        http.Body.Send([1, 2]);
        var operation = session.PlayAsync(Request(), "Preview", default);
        await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
        clock.Advance(TimeSpan.FromSeconds(29));
        http.Body.Send([3, 4]);
        await WaitUntilAsync(() => Interlocked.Read(ref player.Bytes) == 4, "Second read resets the idle deadline");
        clock.Advance(TimeSpan.FromSeconds(29));
        AssertEqual(false, operation.IsCompleted, "A new read resets the idle clock even if the utterance exceeds 30 seconds");
        clock.Advance(TimeSpan.FromSeconds(1));
        var failure = (SynthesisTimeoutException)await FailedAsync(operation);
        AssertEqual((SynthesisWait.ResponseBody, 30), (failure.Stage, failure.Seconds), "Report the specific phase and budget");
        AssertEqual(true, logger.Contains(LogLevel.Error, "timeout stage ResponseBody, budget 30 s, received 4"),
            "The diagnostic names the stalled stage and preserves partial transfer totals");
        var context = ContextProxy.CreateContext();
        const string stream = "STranslate_Plugin_Tts_FishAudio_Streaming_";
        AssertEqual(stream + "Timeout", FishAudioRequestPolicy.SynthesisFailure(context, failure, false),
            "A timeout before output requires the localized timeout explanation");
        AssertEqual(stream + "Timeout " + stream + "Incomplete", FishAudioRequestPolicy.SynthesisFailure(context, failure, true),
            "Explain partial playback and the timeout in the same notification");
        AssertEqual(false, session.PartialPlayback || logger.Contains("playback complete"), "A timeout neither succeeds nor permits a failure drain");
        AssertEqual(true, http.Body.Disposed && player.Disposed, "Cancel both workers on timeout");
        AssertEqual(1, http.Calls, "A timeout never resubmits the original text");
    }
}
