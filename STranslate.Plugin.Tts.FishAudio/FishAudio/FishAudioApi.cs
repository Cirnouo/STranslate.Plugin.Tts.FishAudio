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

    // Introspection works for both key types, including keys with no wallet or inference access.
    // Never retain the returned key or any account metadata.
    internal static async Task<(KeyPermissions Permissions, string Type)> ReadPermissionsAsync(
        IPluginContext context, string apiKey, CancellationToken ct)
    {
        var json = await context.HttpService.GetAsync($"{ApiBase}/apikey/self", AccountOptions(apiKey), ct);
        using var document = JsonDocument.Parse(json);
        var key = document.RootElement;
        if (key.ValueKind != JsonValueKind.Object
            || !key.TryGetProperty("key_type", out var type) || type.ValueKind != JsonValueKind.String
            || type.GetString() is not ("classic" or "scoped")
            || !key.TryGetProperty("effective_scopes", out var scopes) || scopes.ValueKind != JsonValueKind.Array)
            throw new JsonException("Invalid key introspection response.");

        var canSynthesize = false;
        var canReadModels = false;
        var canReadBilling = false;
        foreach (var scope in scopes.EnumerateArray())
        {
            if (scope.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(scope.GetString()))
                throw new JsonException("Invalid effective scope.");
            canSynthesize |= scope.ValueEquals("tts:write");
            canReadModels |= scope.ValueEquals("models:read");
            canReadBilling |= scope.ValueEquals("billing:read");
        }
        return (new KeyPermissions(canSynthesize, canReadModels, canReadBilling), type.GetString()!);
    }

    private static Options AccountOptions(string apiKey) => new()
    {
        Timeout = CreditTimeout,
        Headers = new Dictionary<string, string> { ["Authorization"] = $"Bearer {apiKey}" },
    };

    public static async Task<WalletCreditResponse> GetCreditAsync(
        IPluginContext context, string apiKey, CancellationToken ct)
    {
        string json;
        try
        {
            json = await context.HttpService.GetAsync($"{ApiBase}/wallet/self/api-credit", AccountOptions(apiKey), ct);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Forbidden)
        {
            throw PlatformAccessException.Forbidden(error, PlatformDenial.Billing);
        }
        var result = JsonSerializer.Deserialize<WalletCreditResponse>(json);
        if (string.IsNullOrWhiteSpace(result?.Credit))
            throw new JsonException("Missing account balance.");
        return result;
    }

    public static async Task<ModelListResponse?> SearchModelsAsync(
        IPluginContext context, string apiKey, VoiceSearchCriteria criteria, int pageSize, int pageNumber, CancellationToken ct)
    {
        var url = $"{ApiBase}/model?page_size={pageSize}&page_number={pageNumber}&sort_by={criteria.SortParameter}";
        if (!string.IsNullOrWhiteSpace(criteria.Query))
            url += $"&title={Uri.EscapeDataString(criteria.Query)}";
        foreach (var language in criteria.Languages)
            url += $"&language={Uri.EscapeDataString(language)}";
        if (criteria.Tag is { } tag)
            url += $"&tag={Uri.EscapeDataString(tag)}";

        var json = await ReadModelJsonAsync(context, apiKey, url, ct);
        return JsonSerializer.Deserialize<ModelListResponse>(json);
    }

    public static async Task<ModelEntity?> GetModelAsync(
        IPluginContext context, string apiKey, string modelId, CancellationToken ct)
    {
        try
        {
            var json = await ReadModelJsonAsync(context, apiKey, $"{ApiBase}/model/{modelId}", ct);
            return JsonSerializer.Deserialize<ModelEntity>(json)
                ?? throw new InvalidOperationException("Fish Audio model lookup returned an empty response.");
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private static async Task<string> ReadModelJsonAsync(
        IPluginContext context, string apiKey, string url, CancellationToken ct)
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
            return await context.HttpService.GetAsync(url, option, ct);
        }
        catch (HttpRequestException error) when (apiKey == MetadataApiKey(null)
            && error.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new PlatformAccessException(PlatformDenial.Anonymous, error.StatusCode.Value);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Forbidden)
        {
            throw PlatformAccessException.Forbidden(error, PlatformDenial.Models);
        }
    }

    public static string BuildCoverUrl(string coverImage, int width = 64)
    {
        if (string.IsNullOrEmpty(coverImage)) return "";
        return $"{CdnBase}cdn-cgi/image/width={width},format=auto/{coverImage}";
    }

}
