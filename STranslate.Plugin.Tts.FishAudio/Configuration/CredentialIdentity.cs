namespace STranslate.Plugin.Tts.FishAudio.Configuration;

// Only the effective capabilities used by this plugin outlive an introspection response.
internal sealed record KeyPermissions(bool CanSynthesize, bool CanReadModels, bool CanReadBilling);

internal sealed class CredentialIdentity
{
    private enum WalletDenial { None, Authentication, Permission }

    private sealed record Access(KeyPermissions? Permissions, bool Rejected, WalletDenial Wallet = WalletDenial.None);
    private volatile Access _access = new(null, false);

    internal KeyPermissions? Permissions => _access.Permissions;
    internal bool IsRejected => _access.Rejected;
    internal bool IsBillingRestricted => _access is { Wallet: not WalletDenial.None } or { Permissions.CanReadBilling: false };
    internal bool WalletAuthenticationFailed => _access.Wallet == WalletDenial.Authentication;

    internal void Confirm(KeyPermissions permissions) => _access = new(permissions, false);

    internal void Reject() => _access = _access with { Rejected = true };

    internal void RevokeBilling(bool authenticationFailed)
    {
        var previous = _access;
        _access = previous with
        {
            Wallet = authenticationFailed ? WalletDenial.Authentication : WalletDenial.Permission,
            Permissions = previous.Permissions is { } permissions ? permissions with { CanReadBilling = false } : null,
        };
    }
}
