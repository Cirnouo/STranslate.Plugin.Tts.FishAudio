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
    private static readonly TimeSpan CreditTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ModelLookupTimeout = TimeSpan.FromSeconds(15);

    public static async Task<WalletCreditResponse> GetCreditAsync(
        IPluginContext context, string apiKey, CancellationToken ct)
    {
        var option = new Options
        {
            Timeout = CreditTimeout,
            Headers = new Dictionary<string, string>
            {
                ["Authorization"] = $"Bearer {apiKey}",
            },
        };

        var json = await context.HttpService.GetAsync($"{ApiBase}/wallet/self/api-credit", option, ct);
        var result = JsonSerializer.Deserialize<WalletCreditResponse>(json);
        if (string.IsNullOrWhiteSpace(result?.Credit))
            throw new JsonException("Missing account balance.");
        return result;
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
        if (criteria.Tag is { } tag)
            url += $"&tag={Uri.EscapeDataString(tag)}";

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
