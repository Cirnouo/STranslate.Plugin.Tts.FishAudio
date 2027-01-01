using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace STranslate.Plugin.Tts.FishAudio.FishAudio;

internal enum PlatformDenial { Billing, Models, Anonymous, Unspecified }

internal sealed class PlatformAccessException(PlatformDenial reason, HttpStatusCode status)
    : HttpRequestException("Fish Audio denied the platform request.", null, status)
{
    internal PlatformDenial Reason { get; } = reason;
    internal string MessageKey => Reason switch
    {
        PlatformDenial.Billing => "STranslate_Plugin_Tts_FishAudio_Credit_Forbidden",
        PlatformDenial.Models => "STranslate_Plugin_Tts_FishAudio_Voice_ModelPermission",
        PlatformDenial.Anonymous => "STranslate_Plugin_Tts_FishAudio_Voice_AnonymousDenied",
        _ => "STranslate_Plugin_Tts_FishAudio_Request_Forbidden",
    };

    // IHttpService exposes no response object. Accept only a complete platform
    // error in the host's Details field. Never retain the exception or echo JSON.
    internal static PlatformAccessException Forbidden(HttpRequestException error, PlatformDenial expected)
    {
        var scope = expected == PlatformDenial.Billing ? "billing:read" : "models:read";
        return new PlatformAccessException(
            HasRequiredScope(error.Message, scope) ? expected : PlatformDenial.Unspecified, HttpStatusCode.Forbidden);
    }

    private static bool HasRequiredScope(string message, string expected)
    {
        // Callers already verified the HTTP status. The host may render it
        // as "Forbidden" or "403 (Forbidden)" before the same Details field.
        const string delimiter = ", Details: ";
        if (message.Length > 4096) return false;
        var index = message.IndexOf(delimiter, StringComparison.Ordinal);
        if (index <= 0) return false;
        try
        {
            using var document = JsonDocument.Parse(message.AsMemory(index + delimiter.Length),
                new JsonDocumentOptions { MaxDepth = 8, AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("code", out var code)
                || code.ValueKind != JsonValueKind.String || !code.ValueEquals("api_key_scope_forbidden")) return false;
            var single = root.TryGetProperty("required_scope", out var scope);
            var multiple = root.TryGetProperty("required_scopes", out var scopes);
            return (single || multiple)
                && (!single || scope.ValueKind == JsonValueKind.String && scope.ValueEquals(expected))
                && (!multiple || scopes.ValueKind == JsonValueKind.Array && scopes.GetArrayLength() == 1
                    && scopes[0].ValueKind == JsonValueKind.String && scopes[0].ValueEquals(expected));
        }
        catch (JsonException) { return false; }
    }
}
