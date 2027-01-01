using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using System.Net;

namespace STranslate.Plugin.Tts.FishAudio.Presentation;

internal static class KeyInspection
{
    // Inconclusive checks retain existing restrictions, but cannot authorize a wallet read.
    internal static async Task<KeyPermissions?> CheckSilentlyAsync(
        IPluginContext context, Settings settings, CredentialIdentity credential,
        long revision, TimeProvider clock, CancellationToken token)
    {
        var key = settings.ApiKey;
        bool Current() => !token.IsCancellationRequested && credential.Revision == revision
            && ReferenceEquals(settings.CredentialIdentity, credential)
            && string.Equals(settings.ApiKey, key, StringComparison.Ordinal);
        try
        {
            if (Current() && FishAudioRequestPolicy.TryPreflightApiKey(
                    context, key, "Key check", showError: false, out _))
            {
                var permissions = await FishAudioApi.ReadPermissionsAsync(context, key, token).ConfigureAwait(false);
                if (Current() && credential.CompleteCheck(revision, clock, permissions)) return permissions;
            }
        }
        catch (Exception ex)
        {
            if (Current())
            {
                credential.CompleteCheck(revision, clock, null,
                    FishAudioRequestPolicy.Status(ex) == HttpStatusCode.Unauthorized);
                HostLog.Write(context, log => log.LogWarning("Key check failed: {ExceptionType}", ex.GetType().Name));
            }
        }
        finally
        {
            credential.CompleteCheck(revision, clock, null);
        }
        return null;
    }
}
