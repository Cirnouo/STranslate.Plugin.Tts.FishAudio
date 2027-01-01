using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace STranslate.Plugin.Tts.FishAudio.FishAudio;

internal static class SynthesisHttp
{
    // One connection pool per loaded plugin. No credentials, cookies or other
    // request state on the shared client, even when services run concurrently.
    internal static readonly HttpClient Client = new(CreateHandler()) { Timeout = Timeout.InfiniteTimeSpan };

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = true,
        Proxy = HttpClient.DefaultProxy,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    };

    internal static HttpRequestMessage CreateRequest(SynthesisRequest request, string text)
    {
        if (!FishAudioModelPolicy.IsSupported(request.Model))
            throw new InvalidOperationException("The selected Fish Audio model is unavailable.");
        if (request.AudioFormat is not ("pcm" or "mp3" or "opus"))
            throw new InvalidOperationException("Unsupported synthesis format.");
        if (SynthesisRequest.TextBytes(text) > SynthesisRequest.MaximumTextBytes)
            throw new InvalidOperationException("Text exceeds the synthesis limit.");

        var prosody = new Dictionary<string, object>
        {
            ["speed"] = request.Speed,
            ["volume"] = request.Volume,
        };
        if (FishAudioModelPolicy.SupportsNormalizeLoudness(request.Model))
            prosody["normalize_loudness"] = request.NormalizeLoudness;

        var body = new Dictionary<string, object>
        {
            ["text"] = text,
            ["format"] = request.AudioFormat,
            ["sample_rate"] = request.AudioFormat == "opus" ? 48000 : 44100,
            ["latency"] = request.Latency,
            ["normalize"] = request.Normalize,
            ["condition_on_previous_chunks"] = request.ConditionOnPreviousChunks,
            ["prosody"] = prosody,
        };
        if (FishAudioModelPolicy.SupportsSamplingControls(request.Model))
        {
            body["temperature"] = request.Temperature;
            body["top_p"] = request.TopP;
        }
        if (request.Model != FishAudioModelPolicy.S3ProModel) body["chunk_length"] = 100;
        if (request.AudioFormat == "mp3") body["mp3_bitrate"] = request.Mp3Bitrate;
        if (request.AudioFormat == "opus")
        {
            if (!SettingsNormalizer.OpusBitrates.Contains(request.OpusBitrate))
                throw new InvalidOperationException("Unsupported Opus bitrate.");
            body["opus_bitrate"] = request.OpusBitrate == Settings.DefaultOpusBitrate
                ? Settings.DefaultOpusBitrate : request.OpusBitrate * 1000;
        }
        if (!string.IsNullOrWhiteSpace(request.VoiceId)) body["reference_id"] = request.VoiceId;

        var credential = new AuthenticationHeaderValue("Bearer", request.ApiKey);
        var json = JsonSerializer.SerializeToUtf8Bytes(body);
        var message = new HttpRequestMessage(HttpMethod.Post, "https://api.fish.audio/v1/tts")
        {
            Content = new ByteArrayContent(json),
        };
        message.Headers.Authorization = credential;
        message.Headers.Add("model", request.Model);
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return message;
    }

    internal static void ValidateResponse(HttpResponseMessage response, string format)
    {
        if (response.StatusCode != HttpStatusCode.OK)
        {
            // Inference exposes machine codes on this header. Never read an
            // error body, reason phrase or arbitrary header into diagnostics.
            var code = response.Headers.TryGetValues("x-fish-error-code", out var values)
                && values.ToArray() is [var value] ? value : null;
            throw new SynthesisHttpException(response.StatusCode, (response.StatusCode, code) switch
            {
                (HttpStatusCode.Forbidden, "insufficient_scope")
                    when response.Headers.TryGetValues("x-fish-required-scope", out var scopes)
                        && scopes.ToArray() is ["tts:write"] => SynthesisErrorCode.MissingSpeech,
                (HttpStatusCode.PaymentRequired, "insufficient_balance") => SynthesisErrorCode.InsufficientBalance,
                (HttpStatusCode.PaymentRequired, "api_key_spend_limit_exceeded") => SynthesisErrorCode.SpendLimit,
                (HttpStatusCode.TooManyRequests, "concurrency_exceeded") => SynthesisErrorCode.Concurrency,
                _ => SynthesisErrorCode.Unknown,
            });
        }

        var headers = response.Content.Headers;
        var valid = (format, headers.ContentType?.MediaType?.ToLowerInvariant()) switch
        {
            ("pcm", "audio/pcm") => true,
            ("opus", "audio/opus" or "audio/ogg" or "application/ogg" or "application/octet-stream") => true,
            ("mp3", "audio/mpeg" or "audio/mp3" or "application/octet-stream") => true,
            _ => false,
        };
        if (!valid || headers.ContentEncoding.Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Unexpected synthesis response format.");
    }
}

internal enum SynthesisErrorCode { Unknown, MissingSpeech, InsufficientBalance, SpendLimit, Concurrency }

internal sealed class SynthesisHttpException(HttpStatusCode status, SynthesisErrorCode code)
    : HttpRequestException("Fish Audio rejected the synthesis request.", null, status)
{
    internal SynthesisErrorCode Code { get; } = code;
}
