using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Model;

namespace STranslate.Plugin.Tts.FishAudio.Presentation;

// A successful self check remains valid even when the independent wallet request fails.
internal sealed record StartupAccount(bool CanReadBilling, WalletCreditResponse? Balance);

internal sealed class StartupCreditRefreshCycle
{
    private int _isActive = 1;

    private StartupCreditRefreshCycle(string apiKeySnapshot, Task<StartupAccount?> completion)
    {
        ApiKeySnapshot = apiKeySnapshot;
        Completion = completion;
    }

    internal string ApiKeySnapshot { get; }
    internal Task<StartupAccount?> Completion { get; }
    internal bool IsActive => Volatile.Read(ref _isActive) != 0;

    internal void Invalidate() => Interlocked.Exchange(ref _isActive, 0);

    internal static StartupCreditRefreshCycle Start(
        IPluginContext context,
        Settings settings,
        CancellationToken cancellationToken)
    {
        var apiKeySnapshot = settings.ApiKey;
        return new StartupCreditRefreshCycle(
            apiKeySnapshot,
            FetchAsync(context, settings, apiKeySnapshot, cancellationToken));
    }

    private static async Task<StartupAccount?> FetchAsync(
        IPluginContext context,
        Settings settings,
        string apiKeySnapshot,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return null;

        if (!FishAudioRequestPolicy.TryPreflightApiKey(
                context,
                apiKeySnapshot,
                "Startup credit refresh",
                showError: false,
                out var apiKey))
        {
            return null;
        }

        var credential = settings.CredentialIdentity;
        bool Current() => !cancellationToken.IsCancellationRequested && ReferenceEquals(settings.CredentialIdentity, credential)
            && string.Equals(settings.ApiKey, apiKeySnapshot, StringComparison.Ordinal);
        try
        {
            var billing = await FishAudioApi.ReadBillingPermissionAsync(context, apiKey, cancellationToken);
            if (!Current()) return null;
            if (!billing) return new StartupAccount(false, null);
        }
        catch (Exception ex)
        {
            if (Current())
                HostLog.Write(context, log => log.LogWarning("Startup key check failed: {ExceptionType}", ex.GetType().Name));
            return null;
        }

        try
        {
            var balance = await FishAudioApi.GetCreditAsync(context, apiKey, cancellationToken);
            return Current() ? new StartupAccount(true, balance) : null;
        }
        catch (Exception ex)
        {
            if (!Current()) return null;
            HostLog.Write(context, log => log.LogError(
                "Startup credit refresh failed: {ExceptionType}", ex.GetType().Name));
            var status = FishAudioRequestPolicy.Status(ex);
            return new StartupAccount(status is not (System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden), null);
        }
    }
}
