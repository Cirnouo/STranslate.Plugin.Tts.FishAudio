using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Model;
using System.Net;

namespace STranslate.Plugin.Tts.FishAudio.Presentation;

// A successful self check remains valid even when the independent wallet request fails.
internal sealed record StartupAccount(KeyPermissions Permissions, WalletCreditResponse? Balance);

internal sealed class StartupCreditRefreshCycle
{
    private readonly CredentialIdentity _credential;
    private int _isActive = 1;

    private StartupCreditRefreshCycle(IPluginContext context, Settings settings, CancellationToken token)
    {
        _credential = settings.CredentialIdentity;
        var apiKey = settings.ApiKey;
        var check = CheckKeyAsync(context, settings, apiKey, token);
        SelfCompletion = check;
        Completion = FetchBalanceAsync(context, settings, apiKey, check, token);
    }

    // Metadata may choose its route as soon as the permissions are known.
    internal Task SelfCompletion { get; }
    internal Task<StartupAccount?> Completion { get; }

    internal bool IsCurrent(Settings settings) =>
        Volatile.Read(ref _isActive) != 0 && ReferenceEquals(_credential, settings.CredentialIdentity);

    internal void Invalidate() => Interlocked.Exchange(ref _isActive, 0);

    internal static StartupCreditRefreshCycle Start(
        IPluginContext context,
        Settings settings,
        CancellationToken cancellationToken) => new(context, settings, cancellationToken);

    private async Task<KeyPermissions?> CheckKeyAsync(
        IPluginContext context, Settings settings, string apiKey, CancellationToken token)
    {
        if (token.IsCancellationRequested || !FishAudioRequestPolicy.TryPreflightApiKey(
                context, apiKey, "Startup credit refresh", showError: false, out _))
            return null;

        bool Current() => !token.IsCancellationRequested && IsCurrent(settings)
            && string.Equals(settings.ApiKey, apiKey, StringComparison.Ordinal);
        try
        {
            var permissions = await FishAudioApi.ReadPermissionsAsync(context, apiKey, token);
            if (!Current()) return null;
            // Formal playback may run without ever opening a settings view.
            _credential.Confirm(permissions);
            return permissions;
        }
        catch (Exception ex)
        {
            if (!Current()) return null;
            if (FishAudioRequestPolicy.Status(ex) == HttpStatusCode.Unauthorized)
                _credential.Reject();
            HostLog.Write(context, log => log.LogWarning("Startup key check failed: {ExceptionType}", ex.GetType().Name));
            return null;
        }
    }

    private async Task<StartupAccount?> FetchBalanceAsync(
        IPluginContext context, Settings settings, string apiKey, Task<KeyPermissions?> check, CancellationToken token)
    {
        var permissions = await check;
        bool Current() => !token.IsCancellationRequested && IsCurrent(settings)
            && string.Equals(settings.ApiKey, apiKey, StringComparison.Ordinal);
        if (permissions is null || !Current()) return null;
        if (!permissions.CanSynthesize || !permissions.CanReadBilling)
            return new StartupAccount(permissions, null);

        try
        {
            var balance = await FishAudioApi.GetCreditAsync(context, apiKey, token);
            return Current() ? new StartupAccount(permissions, balance) : null;
        }
        catch (Exception ex)
        {
            if (!Current()) return null;
            var status = FishAudioRequestPolicy.Status(ex);
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                _credential.RevokeBilling(authenticationFailed: status == HttpStatusCode.Unauthorized);
            HostLog.Write(context, log => log.LogError(
                "Startup credit refresh failed: {ExceptionType}", ex.GetType().Name));
            return new StartupAccount(_credential.Permissions!, null);
        }
    }
}
