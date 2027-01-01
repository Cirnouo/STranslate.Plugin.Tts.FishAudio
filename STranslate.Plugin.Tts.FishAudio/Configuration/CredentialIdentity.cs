namespace STranslate.Plugin.Tts.FishAudio.Configuration;

// Only the key type and capabilities used by the plugin outlive introspection.
internal sealed record KeyPermissions(bool CanSynthesize, bool CanReadModels, bool CanReadBilling);

internal sealed class CredentialIdentity
{
    private enum WalletDenial { None, Authentication, Permission }

    private sealed record Access(KeyPermissions? Permissions, bool Rejected, WalletDenial Wallet = WalletDenial.None,
        string? KeyType = null, bool ModelsDenied = false)
    {
        internal bool Anonymous => Rejected || ModelsDenied || Permissions is { CanReadModels: false };
    }

    private volatile Access _access = new(null, false);

    // Never infer the key type from its prefix, the available scopes or a settings file.
    internal bool IsClassic => _access.KeyType == "classic";
    internal KeyPermissions? Permissions => _access.Permissions;
    internal bool IsRejected => _access.Rejected;
    internal bool IsBillingRestricted => _access is { Wallet: not WalletDenial.None } or { Permissions.CanReadBilling: false };
    internal bool WalletAuthenticationFailed => _access.Wallet == WalletDenial.Authentication;

    private readonly object _gate = new();
    private long _revision;
    private long _accessRevision;
    private long _voiceRoute;
    private bool _checking;
    private bool _interactive;
    private DateTimeOffset _nextCheck;

    // Starting a check cannot invalidate an earlier wallet response or UI publication.
    internal long AccessRevision { get { lock (_gate) return _accessRevision; } }
    internal long Revision { get { lock (_gate) return _revision; } }

    internal bool UsesAnonymousVoices => _access.Anonymous;
    internal bool IsModelAccessDenied => _access is { Rejected: false, Anonymous: true };

    internal (bool Anonymous, long Route, long Revision) CaptureVoiceAccess()
    {
        lock (_gate) return (_access.Anonymous, _voiceRoute, _accessRevision);
    }

    // Concurrent lookups may all receive denials. Only an actual self result
    // supersedes them. A 401 takes precedence over a narrower models denial.
    internal bool TryDenyVoiceAccess(long revision, bool unauthorized, out long route, out bool changed)
    {
        lock (_gate)
        {
            route = _voiceRoute;
            changed = false;
            if (_accessRevision != revision) return false;
            if (_access.Rejected || !unauthorized && _access.Anonymous) return true;
            if (!_access.Anonymous) route = ++_voiceRoute;
            _access = unauthorized ? new(null, true) : _access with
            {
                ModelsDenied = true,
                Permissions = _access.Permissions is { } known ? known with { CanReadModels = false } : null,
            };
            changed = true;
            return true;
        }
    }

    // Only page-open checks use the cache. A background request must never
    // replace interactive validation while the user is waiting for feedback.
    internal long BeginCheck(TimeProvider clock, bool onOpen = false, bool interactive = false)
    {
        lock (_gate)
        {
            if (!interactive && (IsClassic || _checking && _interactive)) return 0;
            if (onOpen && (_checking || clock.GetUtcNow() < _nextCheck)) return 0;
            _checking = true;
            _interactive = interactive;
            return ++_revision;
        }
    }

    internal bool CompleteCheck(long revision, TimeProvider clock, KeyPermissions? permissions, bool rejected = false,
        string? keyType = null)
    {
        lock (_gate)
        {
            if (revision != _revision || !_checking) return false;
            _checking = false;
            _nextCheck = clock.GetUtcNow() + (permissions is not null || rejected
                ? TimeSpan.FromHours(24) : TimeSpan.FromMinutes(1));
            var anonymous = _access.Anonymous;
            if (permissions is not null || rejected) _accessRevision = revision;
            if (permissions is not null) _access = new(permissions, false, KeyType: keyType);
            else if (rejected) _access = new(null, true);
            if (anonymous != _access.Anonymous) _voiceRoute++;
            return true;
        }
    }

    internal bool RevokeBilling(long revision, bool authenticationFailed)
    {
        lock (_gate)
        {
            if (_access.Rejected || _accessRevision > revision) return false;
            var previous = _access;
            _access = previous with
            {
                Wallet = authenticationFailed ? WalletDenial.Authentication : WalletDenial.Permission,
                Permissions = previous.Permissions is { } permissions ? permissions with { CanReadBilling = false } : null,
            };
            return true;
        }
    }
}
