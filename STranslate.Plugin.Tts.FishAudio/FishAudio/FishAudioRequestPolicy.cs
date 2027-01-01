using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;

namespace STranslate.Plugin.Tts.FishAudio.FishAudio;

internal static class FishAudioRequestPolicy
{
    internal const string NetworkUnavailableKey = "STranslate_Plugin_Tts_FishAudio_Network_Unavailable";
    internal const string ApiKeyEmptyKey = "STranslate_Plugin_Tts_FishAudio_ApiKey_Empty";
    internal const string ApiKeyInvalidFormatKey = "STranslate_Plugin_Tts_FishAudio_ApiKey_InvalidFormat";
    internal const string RequestTimeoutKey = "STranslate_Plugin_Tts_FishAudio_Request_Timeout";
    internal static Func<bool>? NetworkAvailableOverride { get; set; }

    internal static bool IsNetworkAvailable() =>
        NetworkAvailableOverride?.Invoke() ?? NetworkInterface.GetIsNetworkAvailable();

    internal static bool TryPreflightApiKey(
        IPluginContext context,
        string apiKey,
        string operation,
        bool showError,
        out string validApiKey)
    {
        validApiKey = "";

        if (!IsNetworkAvailable())
        {
            LogPreflightWarning(context, operation, "Network unavailable");
            ShowTranslatedError(context, showError, NetworkUnavailableKey);
            return false;
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            LogPreflightWarning(context, operation, "API Key is empty");
            ShowTranslatedError(context, showError, ApiKeyEmptyKey);
            return false;
        }

        if (!SettingsValidation.IsValidApiKeyFormat(apiKey))
        {
            LogPreflightWarning(context, operation, "API Key format is invalid");
            ShowTranslatedError(context, showError, ApiKeyInvalidFormatKey);
            return false;
        }

        validApiKey = apiKey;
        return true;
    }

    private const string Prefix = "STranslate_Plugin_Tts_FishAudio_";
    internal const string TtsRequiredKey = Prefix + "Validation_TtsRequired";
    internal const string RejectedKey = Prefix + "ApiKey_Rejected";

    // An uninspected key still uses the ordinary request-time preflight.
    internal static bool AllowsSynthesis(IPluginContext context, CredentialIdentity credential)
    {
        var failure = credential.IsRejected ? RejectedKey
            : credential.Permissions is { CanSynthesize: false } ? TtsRequiredKey : null;
        if (failure is null) return true;
        LogPreflightWarning(context, "TTS", "The key does not authorize synthesis");
        context.Snackbar.ShowError(context.GetTranslation(failure));
        return false;
    }

    internal static HttpStatusCode? Status(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is HttpRequestException { StatusCode: { } status }) return status;
        return null;
    }

    internal static string GetUserFacingError(IPluginContext context, Exception exception,
        string fallbackKey = Prefix + "Voice_LookupFailed")
    {
        if (exception is PlatformAccessException denial) return context.GetTranslation(denial.MessageKey);
        var key = Status(exception) switch
        {
            HttpStatusCode.Unauthorized => RejectedKey,
            HttpStatusCode.Forbidden => Prefix + "Request_Forbidden",
            HttpStatusCode.PaymentRequired => Prefix + "Request_Payment",
            HttpStatusCode.TooManyRequests => Prefix + "Request_Limited",
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => RequestTimeoutKey,
            >= HttpStatusCode.InternalServerError => Prefix + "Request_Server",
            _ when IsTimeout(exception) => RequestTimeoutKey,
            _ when exception is HttpRequestException { StatusCode: null } => Prefix + "Request_Connection",
            _ => fallbackKey,
        };
        return context.GetTranslation(key);
    }

    internal static string SynthesisFailure(IPluginContext context, Exception exception, bool incomplete)
    {
        const string stream = Prefix + "Streaming_";
        if (exception is SynthesisTimeoutException timeout)
        {
            var stage = context.GetTranslation(stream + timeout.Stage);
            var message = string.Format(context.GetTranslation(stream + "Timeout"), stage, timeout.Seconds);
            return incomplete ? message + " " + context.GetTranslation(stream + "Incomplete") : message;
        }
        if (incomplete) return context.GetTranslation(stream + "Incomplete");
        if (exception is SynthesisHttpException { Code: SynthesisErrorCode.MissingSpeech })
            return context.GetTranslation(TtsRequiredKey);
        var key = exception switch
        {
            SynthesisHttpException { Code: SynthesisErrorCode.InsufficientBalance } => "Balance",
            SynthesisHttpException { Code: SynthesisErrorCode.SpendLimit } => "SpendLimit",
            SynthesisHttpException { Code: SynthesisErrorCode.Concurrency } => "Concurrency",
            InvalidDataException => "InvalidAudio",
            _ => null,
        };
        return key is null ? GetUserFacingError(context, exception, stream + "Failed")
            : context.GetTranslation(stream + key);
    }

    internal static bool IsTimeout(Exception exception) =>
        exception is TimeoutException or OperationCanceledException
        || exception.InnerException is not null && IsTimeout(exception.InnerException);

    private static void LogPreflightWarning(IPluginContext context, string operation, string reason)
    {
        HostLog.Write(context, log => log.LogWarning("{Operation} preflight failed: {Reason}", operation, reason));
    }

    private static void ShowTranslatedError(IPluginContext context, bool showError, string key)
    {
        if (showError)
            context.Snackbar.ShowError(context.GetTranslation(key));
    }
}
