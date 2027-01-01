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
    private readonly long _revision;
    private int _isActive = 1;

    private StartupCreditRefreshCycle(IPluginContext context, Settings settings, CancellationToken token)
    {
        _credential = settings.CredentialIdentity;
        var apiKey = settings.ApiKey;
        _revision = _credential.BeginCheck(TimeProvider.System);
        var check = KeyInspection.CheckSilentlyAsync(context, settings, _credential, _revision,
            TimeProvider.System, token, InspectionTrigger.Startup);
        SelfCompletion = check;
        Completion = FetchBalanceAsync(context, settings, apiKey, check, token);
    }

    // Metadata may choose its route as soon as the permissions are known.
    internal Task SelfCompletion { get; }
    internal Task<StartupAccount?> Completion { get; }

    internal bool Owns(Settings settings) =>
        Volatile.Read(ref _isActive) != 0 && ReferenceEquals(_credential, settings.CredentialIdentity);

    internal bool IsCurrent(Settings settings) => Owns(settings) && _credential.AccessRevision <= _revision;

    internal void Invalidate() => Interlocked.Exchange(ref _isActive, 0);

    internal static StartupCreditRefreshCycle Start(
        IPluginContext context,
        Settings settings,
        CancellationToken cancellationToken) => new(context, settings, cancellationToken);

    private async Task<StartupAccount?> FetchBalanceAsync(
        IPluginContext context, Settings settings, string apiKey, Task<KeyPermissions?> check, CancellationToken token)
    {
        var permissions = await check;
        bool Current() => !token.IsCancellationRequested && IsCurrent(settings) && !_credential.IsRejected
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
            if (status == HttpStatusCode.Unauthorized || ex is PlatformAccessException { Reason: PlatformDenial.Billing })
                _credential.RevokeBilling(_revision, authenticationFailed: status == HttpStatusCode.Unauthorized);
            HostLog.Write(context, log => log.LogError(
                "Startup credit refresh failed: {ExceptionType}", ex.GetType().Name));
            return Current() && _credential.Permissions is { } current ? new StartupAccount(current, null) : null;
        }
    }
}
