using System.Net;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using static TestAssertions;

internal static class HttpStreamingSuite
{
    internal static async Task OriginalTextAndFrozenOptionsAsync()
    {
        using var handler = SynthesisHttp.CreateHandler();
        AssertEqual(false, handler.AllowAutoRedirect, "Never replay speech at a redirect target");
        AssertEqual(false, handler.UseCookies, "Do not share service state through cookies");
        AssertEqual(true, handler.UseProxy && ReferenceEquals(HttpClient.DefaultProxy, handler.Proxy), "Use the system proxy");
        AssertEqual(Timeout.InfiniteTimeSpan, SynthesisHttp.Client.Timeout, "There is no whole-utterance timeout");
        foreach (var (model, format) in new[] { ("s3-pro", "mp3"), ("s2.1-pro", "pcm"), ("s2-pro", "mp3"), ("drama-3", "pcm") })
        {
            var http = new SynthesisHttpDouble(format == "pcm" ? "audio/pcm" : "audio/mpeg");
            using var client = http.CreateClient();
            var player = new SessionPlayerDouble { HoldDrain = true, CaptureBytes = true };
            using var session = new HttpStreamingTtsSession(client, () => player);
            var settings = CreateTtsSettings(model);
            settings.AudioFormat = format;
            var request = new SynthesisRequest(settings);
            settings.SelectedModel = "invalid";
            settings.ApiKey = "";
            settings.Speed = 1.8;
            var input = "Preview [soft] 中文 🌐\r\n\"quoted\" \\ <emphasis>voice</emphasis> " + new string('x', 240000);
            var operation = session.PlayAsync(request, input, CancellationToken.None);
            http.Body.Send([1]);
            await player.FirstBlock.Task.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(1, http.Calls, "A long selection sends exactly one POST before the body ends");
            AssertEqual(HttpMethod.Post, http.Method, "Submit speech by POST");
            AssertEqual("https://api.fish.audio/v1/tts", http.Endpoint?.AbsoluteUri, "Ordinary synthesis endpoint");
            AssertEqual(model, http.Model, "Exact captured model");
            AssertEqual("Bearer " + AppliedKey, http.Authorization, "Request-local credential");
            AssertEqual("application/json", http.ContentType, "JSON request");
            var body = http.Json;
            AssertEqual(input, body.GetProperty("text").GetString(), "Send original input including quotes, newlines and tail");
            AssertEqual(1, body.EnumerateObject().Count(p => p.NameEquals("text")), "One text field");
            AssertEqual(request.VoiceId, body.GetProperty("reference_id").GetString(), "Voice stays frozen");
            AssertEqual(format, body.GetProperty("format").GetString(), "Exact format");
            AssertEqual(44100, body.GetProperty("sample_rate").GetInt32(), "PCM and MP3 keep 44.1 kHz");
            AssertEqual(format == "mp3", body.TryGetProperty("mp3_bitrate", out var bitrate), "MP3-only bitrate");
            if (format == "mp3") AssertEqual(128, bitrate.GetInt32(), "MP3 bitrate is in kbps");
            AssertEqual(false, body.TryGetProperty("opus_bitrate", out _), "No unrelated bitrate");
            AssertEqual("low", body.GetProperty("latency").GetString(), "Captured latency");
            AssertEqual(true, body.GetProperty("normalize").GetBoolean(), "Normalization");
            AssertEqual(false, body.GetProperty("condition_on_previous_chunks").GetBoolean(), "Conditioning");
            AssertEqual(model != "s3-pro", body.TryGetProperty("chunk_length", out var length), "Server controls S3 chunks");
            AssertEqual(model != "s3-pro", body.TryGetProperty("temperature", out var temperature), "Server controls S3 temperature");
            AssertEqual(model != "s3-pro", body.TryGetProperty("top_p", out var topP), "Server controls S3 diversity");
            if (model != "s3-pro")
            {
                AssertEqual(100, length.GetInt32(), "Server chunk size");
                AssertEqual(0.41, temperature.GetDouble(), "Captured temperature");
                AssertEqual(0.82, topP.GetDouble(), "Captured top_p");
            }
            var prosody = body.GetProperty("prosody");
            AssertEqual(1.25, prosody.GetProperty("speed").GetDouble(), "Captured speed");
            AssertEqual(-2.5, prosody.GetProperty("volume").GetDouble(), "Captured volume");
            AssertEqual(FishAudioModelPolicy.SupportsNormalizeLoudness(model),
                prosody.TryGetProperty("normalize_loudness", out var loudness), "Apply the model loudness capability");
            if (loudness.ValueKind != System.Text.Json.JsonValueKind.Undefined)
                AssertEqual(false, loudness.GetBoolean(), "Preserve explicit disabled loudness");
            http.Body.Send([2, 3, 4]);
            http.Body.Finish();
            await player.InputEnded.Task.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(false, operation.IsCompleted, "EOF alone cannot complete speech");
            player.AllowDrain.TrySetResult();
            await operation.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(true, player.Captured.SequenceEqual(new byte[] { 1, 2, 3, 4 }), "Handoff owns each read");
            AssertEqual(true, player.Disposed && http.Body.Disposed, "Session owns response and player");
            AssertEqual(1, http.Calls, "No second submission");
        }
    }

    internal static async Task StatusAndMediaGuardsAsync()
    {
        foreach (var (status, code, expected) in new[]
        {
            (302, "unknown", SynthesisErrorCode.Unknown),
            (401, "unknown", SynthesisErrorCode.Unknown),
            (402, "insufficient_balance", SynthesisErrorCode.InsufficientBalance),
            (402, "api_key_spend_limit_exceeded", SynthesisErrorCode.SpendLimit),
            (402, "concurrency_exceeded", SynthesisErrorCode.Unknown),
            (429, "insufficient_balance", SynthesisErrorCode.Unknown),
            (429, "concurrency_exceeded", SynthesisErrorCode.Concurrency),
            (500, "private", SynthesisErrorCode.Unknown),
        })
        {
            var http = new SynthesisHttpDouble("application/json", (HttpStatusCode)status);
            http.Response.Headers.Add("x-fish-error-code", code);
            http.Response.ReasonPhrase = "private";
            http.Response.Headers.Location = new Uri("https://example.invalid/redirect");
            using var client = http.CreateClient();
            using var session = new HttpStreamingTtsSession(client);
            var failure = (SynthesisHttpException)await FailedAsync(session.PlayAsync(Request(), "Preview", default));
            AssertEqual(expected, failure.Code, "Only matching status and trusted machine code establish a cause");
            AssertEqual(false, failure.Message.Contains("private"), "No untrusted response text");
            var message = FishAudioRequestPolicy.SynthesisFailure(ContextProxy.CreateContext(), failure, false);
            var suffix = expected switch
            {
                SynthesisErrorCode.InsufficientBalance => "Streaming_Balance",
                SynthesisErrorCode.SpendLimit => "Streaming_SpendLimit",
                SynthesisErrorCode.Concurrency => "Streaming_Concurrency",
                _ when status == 402 => "Request_Payment",
                _ when status == 429 => "Request_Limited",
                _ => null
            };
            if (suffix is not null) AssertEqual("STranslate_Plugin_Tts_FishAudio_" + suffix, message, "Do not invent a billing or rate-limit cause");
            AssertEqual(0, http.Body.Reads, "An error response is never decoded or logged");
            AssertEqual(1, http.Calls, "Never retry an HTTP error");
            AssertEqual(true, http.Body.Disposed, "Dispose rejected response");
        }

        foreach (var media in new[] { "text/html", "application/octet-stream", "audio/mpeg", "audio/ogg" })
        {
            var http = new SynthesisHttpDouble(media);
            using var client = http.CreateClient();
            using var session = new HttpStreamingTtsSession(client);
            var failure = await FailedAsync(session.PlayAsync(Request(), "Preview", default));
            AssertEqual(true, failure is InvalidDataException, "Raw PCM requires explicit PCM content type");
            AssertEqual(0, http.Body.Reads, "Unknown input never reaches raw PCM playback");
        }
    }

    internal static async Task LocalRejectionAsync()
    {
        foreach (var model in new[] { "", "S2-PRO", "unknown", "s2.1-pro-free", "s2-pro" })
        {
            var http = new SynthesisHttpDouble();
            using var client = http.CreateClient();
            using var session = new HttpStreamingTtsSession(client);
            var text = model == "s2-pro" ? new string('x', 262145) : "Preview";
            var failure = await FailedAsync(session.PlayAsync(new SynthesisRequest(CreateTtsSettings(model)), text, default));
            AssertEqual(true, failure is InvalidOperationException, "Validate again at the HTTP boundary");
            AssertEqual(0, http.Calls, "Invalid models and oversized requests stay offline");
        }
    }

    internal static async Task IndependentDeadlinesAsync()
    {
        foreach (var stage in new[] { SynthesisWait.ResponseHeaders, SynthesisWait.FirstPcm, SynthesisWait.ResponseBody })
        {
            var clock = new ManualStreamingTimeProvider();
            var http = new SynthesisHttpDouble();
            var player = new SessionPlayerDouble { ReportPcm = stage == SynthesisWait.ResponseBody,
                HoldStart = stage == SynthesisWait.FirstPcm };
            using var client = http.CreateClient();
            if (stage == SynthesisWait.ResponseHeaders)
                http.BeforeHeaders = token => Task.Delay(Timeout.Infinite, token);
            using var session = new HttpStreamingTtsSession(client, () => player, clock);
            http.Body.Send([1, 2]);
            var operation = session.PlayAsync(Request(), "Preview", default);
            if (stage == SynthesisWait.FirstPcm) await player.FirstBlock.Task.WaitAsync(RegressionExecution.Timeout);
            if (stage == SynthesisWait.ResponseBody) await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
            clock.Advance(TimeSpan.FromSeconds(stage == SynthesisWait.ResponseBody ? 29 : 119));
            AssertEqual(false, operation.IsCompleted, "The phase owns its full deadline");
            clock.Advance(TimeSpan.FromSeconds(1));
            var failure = (SynthesisTimeoutException)await FailedAsync(operation);
            AssertEqual(stage, failure.Stage, "Timeout must come from the intended stage");
            AssertEqual(1, http.Calls, "Timeout never retries");
        }
    }

    internal static async Task PressureAndIdleAsync()
    {
        var clock = new ManualStreamingTimeProvider();
        var http = new SynthesisHttpDouble();
        using var client = http.CreateClient();
        var player = new SessionPlayerDouble { HoldAfterStart = true, CaptureBytes = true };
        using var session = new HttpStreamingTtsSession(client, () => player, clock);
        http.Body.Send([1, 2]);
        var operation = session.PlayAsync(Request(), "Preview", default);
        await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
        var data = Enumerable.Range(0, 1024 * 1024).Select(i => (byte)i).ToArray();
        http.Body.Send(data);
        await AsyncTestWait.WaitUntilAsync(() => player.Activity!.IsBackpressured, "Held player blocks the bounded queue");
        clock.Advance(TimeSpan.FromSeconds(10));
        using (player.Activity!.EnterBackpressure(StreamingBackpressure.PcmBuffer))
            clock.Advance(TimeSpan.FromSeconds(20));
        clock.Advance(TimeSpan.FromSeconds(10));
        AssertEqual(TimeSpan.Zero, player.Activity.ActiveElapsed, "Count overlapping pressure once");
        AssertEqual(false, operation.IsCompleted, "A full local queue does not mean the network stalled");
        player.AllowContinue.TrySetResult();
        await AsyncTestWait.WaitUntilAsync(() => Interlocked.Read(ref player.Bytes) == data.Length + 2
            && !player.Activity.IsBackpressured, "Queue drains before measuring active idle time");
        clock.Advance(TimeSpan.FromSeconds(29));
        AssertEqual(false, operation.IsCompleted, "Allow 30 active seconds of idle time");
        clock.Advance(TimeSpan.FromSeconds(1));
        AssertEqual(SynthesisWait.ResponseBody, ((SynthesisTimeoutException)await FailedAsync(operation)).Stage, "Idle still expires");
        AssertEqual(true, player.MaximumBlock <= 16384 && player.Captured.Skip(2).SequenceEqual(data), "Bounded ordered blocks");
    }

    internal static SynthesisRequest Request(string format = "pcm") =>
        new(new Settings { ApiKey = AppliedKey, SelectedModel = "s2-pro", AudioFormat = format });

    internal static async Task<Exception> FailedAsync(Task task)
    {
        try { await task.WaitAsync(RegressionExecution.Timeout); }
        catch (Exception error) when (task.IsCanceled && error is OperationCanceledException
            || task.Exception?.InnerExceptions.Contains(error) == true) { return error; }
        throw new InvalidOperationException("Expected the synthesis task itself to fail.");
    }
}
