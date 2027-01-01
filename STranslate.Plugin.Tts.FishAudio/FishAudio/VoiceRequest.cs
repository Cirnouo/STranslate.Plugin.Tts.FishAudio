using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using System.Net;
using System.Net.Http;

namespace STranslate.Plugin.Tts.FishAudio.FishAudio;

// One logical model GET. Publish only in the scope that supplied its response.
// The raw platform client, synthesis and media downloads stay single-attempt.
internal sealed class VoiceRequest
{
    private readonly Settings _settings;
    private readonly Action<CredentialIdentity> _notify;
    private readonly long _revision;
    private long _route;
    private bool _superseded;

    internal VoiceRequest(Settings settings, Action<CredentialIdentity> notify)
    {
        _settings = settings;
        _notify = notify;
        lock (settings)
        {
            Identity = settings.CredentialIdentity;
            var access = Identity.CaptureVoiceAccess();
            _revision = access.Revision;
            _route = access.Route;
            ApiKey = access.Anonymous ? "" : settings.ApiKey;
        }
    }

    internal CredentialIdentity Identity { get; }
    internal string ApiKey { get; private set; }
    internal string Scope => VoiceMetadataCache.CredentialScope(ApiKey);
    internal bool IsCurrent
    {
        get
        {
            lock (_settings)
                return !_superseded && ReferenceEquals(Identity, _settings.CredentialIdentity)
                    && Identity.CaptureVoiceAccess().Route == _route && _settings.VoiceApiKey == ApiKey;
        }
    }

    internal async Task<T> ExecuteAsync<T>(Func<string, Task<T>> send, OperationLog log, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsCurrent) throw new OperationCanceledException(token);
        var key = FishAudioApi.MetadataApiKey(ApiKey);
        try
        {
            return await send(key);
        }
        catch (HttpRequestException error) when (key != FishAudioApi.MetadataApiKey(null)
            && (error.StatusCode == HttpStatusCode.Unauthorized
                || error is PlatformAccessException { StatusCode: HttpStatusCode.Forbidden, Reason: PlatformDenial.Models }))
        {
            bool changed;
            lock (_settings)
            {
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(Identity, _settings.CredentialIdentity) || _settings.ApiKey != ApiKey
                    || !Identity.TryDenyVoiceAccess(_revision, error.StatusCode == HttpStatusCode.Unauthorized, out var route, out changed))
                {
                    _superseded = true;
                    throw;
                }
                _route = route;
                ApiKey = "";
            }
            if (changed) _notify(Identity);
            token.ThrowIfCancellationRequested();
            if (!IsCurrent) throw;
            log.RetryingAnonymously(error);
        }

        token.ThrowIfCancellationRequested();
        return await send(FishAudioApi.MetadataApiKey(null));
    }
}
