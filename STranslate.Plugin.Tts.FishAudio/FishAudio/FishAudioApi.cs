using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Model;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace STranslate.Plugin.Tts.FishAudio.FishAudio;

internal static class FishAudioApi
{
    internal static string MetadataApiKey(string? apiKey) => string.IsNullOrWhiteSpace(apiKey) ? "dummy" : apiKey;

    private const string ApiBase = "https://api.fish.audio";
    private const string CdnBase = "https://public-platform.r2.fish.audio/";
    private static readonly TimeSpan TtsTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CreditTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ModelLookupTimeout = TimeSpan.FromSeconds(15);

    public static async Task<byte[]> PostTtsAsync(
        IPluginContext context, Settings settings, string text, CancellationToken ct)
    {
        var model = settings.SelectedModel;
        if (!FishAudioModelPolicy.IsSupported(model))
            throw new InvalidOperationException("The selected Fish Audio model is unavailable.");

        var prosody = new Dictionary<string, object>
        {
            ["speed"] = settings.Speed,
            ["volume"] = settings.Volume,
        };

        if (FishAudioModelPolicy.SupportsNormalizeLoudness(model))
            prosody["normalize_loudness"] = settings.NormalizeLoudness;

        var body = new Dictionary<string, object>
        {
            ["text"] = text,
            ["format"] = "mp3",
            ["mp3_bitrate"] = settings.Mp3Bitrate,
            ["temperature"] = settings.Temperature,
            ["top_p"] = SettingsNormalizer.NormalizeTopP(settings.TopP),
            ["normalize"] = settings.Normalize,
            ["latency"] = FishAudioModelPolicy.EffectiveLatency(model, settings.Latency),
            ["condition_on_previous_chunks"] = settings.ConditionOnPreviousChunks,
            ["prosody"] = prosody,
        };

        if (!string.IsNullOrWhiteSpace(settings.VoiceId))
            body["reference_id"] = settings.VoiceId;

        var option = new Options
        {
            Timeout = TtsTimeout,
            Headers = new Dictionary<string, string>
            {
                ["Authorization"] = $"Bearer {settings.ApiKey}",
                ["Content-Type"] = "application/json",
                ["model"] = model,
            },
        };

        return await context.HttpService.PostAsBytesAsync($"{ApiBase}/v1/tts", body, option, ct);
    }

    public static async Task<(WalletCreditResponse Result, long ElapsedMs)> GetCreditAsync(
        IPluginContext context, string apiKey, CancellationToken ct, TimeProvider? clock = null)
    {
        var option = new Options
        {
            Timeout = CreditTimeout,
            Headers = new Dictionary<string, string>
            {
                ["Authorization"] = $"Bearer {apiKey}",
            },
        };

        clock ??= TimeProvider.System;
        var started = clock.GetTimestamp();
        var json = await context.HttpService.GetAsync($"{ApiBase}/wallet/self/api-credit", option, ct);
        var elapsed = clock.GetElapsedTime(started);
        var result = JsonSerializer.Deserialize<WalletCreditResponse>(json);
        if (string.IsNullOrWhiteSpace(result?.Credit))
            throw new JsonException("Missing account balance.");
        return (result, (long)elapsed.TotalMilliseconds);
    }

    public static async Task<ModelListResponse?> SearchModelsAsync(
        IPluginContext context, string apiKey, VoiceSearchCriteria criteria, int pageSize, int pageNumber, CancellationToken ct)
    {
        var option = new Options
        {
            Timeout = ModelLookupTimeout,
            Headers = new Dictionary<string, string>
            {
                ["Authorization"] = $"Bearer {apiKey}",
            },
        };

        var url = $"{ApiBase}/model?page_size={pageSize}&page_number={pageNumber}&sort_by={criteria.SortParameter}";
        if (!string.IsNullOrWhiteSpace(criteria.Query))
            url += $"&title={Uri.EscapeDataString(criteria.Query)}";
        foreach (var language in criteria.Languages)
            url += $"&language={Uri.EscapeDataString(language)}";

        var json = await context.HttpService.GetAsync(url, option, ct);
        return JsonSerializer.Deserialize<ModelListResponse>(json);
    }

    public static async Task<ModelEntity?> GetModelAsync(
        IPluginContext context, string apiKey, string modelId, CancellationToken ct)
    {
        var option = new Options
        {
            Timeout = ModelLookupTimeout,
            Headers = new Dictionary<string, string>
            {
                ["Authorization"] = $"Bearer {apiKey}",
            },
        };

        try
        {
            var json = await context.HttpService.GetAsync($"{ApiBase}/model/{modelId}", option, ct);
            return JsonSerializer.Deserialize<ModelEntity>(json)
                ?? throw new InvalidOperationException("Fish Audio model lookup returned an empty response.");
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public static string BuildCoverUrl(string coverImage, int width = 64)
    {
        if (string.IsNullOrEmpty(coverImage)) return "";
        return $"{CdnBase}cdn-cgi/image/width={width},format=auto/{coverImage}";
    }

}
