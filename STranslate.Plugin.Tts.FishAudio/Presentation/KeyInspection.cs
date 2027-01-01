using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using System.Net;

namespace STranslate.Plugin.Tts.FishAudio.Presentation;

internal enum InspectionTrigger { Startup, PageOpen, AfterSpeech }

internal static class KeyInspection
{
    // Inconclusive checks retain existing restrictions, but cannot authorize a wallet read.
    internal static async Task<KeyPermissions?> CheckSilentlyAsync(
        IPluginContext context, Settings settings, CredentialIdentity credential,
        long revision, TimeProvider clock, CancellationToken token, InspectionTrigger trigger)
    {
        var key = settings.ApiKey;
        var operation = trigger switch
        {
            InspectionTrigger.Startup => "Startup",
            InspectionTrigger.PageOpen => "Settings page",
            _ => "Post-playback",
        };
        bool Current() => !token.IsCancellationRequested && credential.Revision == revision
            && ReferenceEquals(settings.CredentialIdentity, credential)
            && string.Equals(settings.ApiKey, key, StringComparison.Ordinal);
        try
        {
            if (Current() && FishAudioRequestPolicy.TryPreflightApiKey(
                    context, key, trigger == InspectionTrigger.Startup ? "Startup credit refresh" : operation,
                    showError: false, out _))
            {
                var (permissions, keyType) = await FishAudioApi.ReadPermissionsAsync(context, key, token).ConfigureAwait(false);
                if (Current() && credential.CompleteCheck(revision, clock, permissions, keyType: keyType))
                {
                    HostLog.Write(context, log => log.LogDebug(
                        "Fish Audio key check [trigger:{Trigger}] speech={Speech} billing={Billing} anonymousVoices={Anonymous}",
                        trigger, permissions.CanSynthesize, permissions.CanReadBilling, !permissions.CanReadModels));
                    return permissions;
                }
            }
        }
        catch (Exception ex)
        {
            if (Current())
            {
                credential.CompleteCheck(revision, clock, null,
                    FishAudioRequestPolicy.Status(ex) == HttpStatusCode.Unauthorized);
                HostLog.Write(context, log => log.LogWarning("{Operation} key check failed: {ExceptionType}", operation, ex.GetType().Name));
            }
        }
        finally
        {
            credential.CompleteCheck(revision, clock, null);
        }
        return null;
    }
}
