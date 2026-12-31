namespace STranslate.Plugin.Tts.FishAudio.Configuration;

// Only the effective capabilities used by this plugin outlive an introspection response.
internal sealed record KeyPermissions(bool CanSynthesize, bool CanReadModels, bool CanReadBilling);

internal sealed class CredentialIdentity
{
    private sealed record Access(KeyPermissions? Permissions, bool Rejected, bool WalletDenied);
    private volatile Access _access = new(null, false, false);

    internal KeyPermissions? Permissions => _access.Permissions;
    internal bool IsRejected => _access.Rejected;
    internal bool IsBillingRestricted => _access is { WalletDenied: true } or { Permissions.CanReadBilling: false };

    internal void Confirm(KeyPermissions permissions) => _access = new(permissions, false, false);

    internal void Reject() => _access = _access with { Rejected = true };

    internal void RevokeBilling()
    {
        var previous = _access;
        _access = previous with
        {
            WalletDenied = true,
            Permissions = previous.Permissions is { } permissions ? permissions with { CanReadBilling = false } : null,
        };
    }
}
