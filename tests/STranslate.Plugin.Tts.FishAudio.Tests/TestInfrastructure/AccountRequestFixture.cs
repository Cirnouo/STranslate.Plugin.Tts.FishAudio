internal static class AccountRequestFixture
{
    internal const string SelfUrl = "https://api.fish.audio/apikey/self";
    internal const string WalletUrl = "https://api.fish.audio/wallet/self/api-credit";

    // Synthetic payloads in the status envelope used by STranslate 2.0.12.
    internal const string ModelAccessDenied =
        """Forbidden: 403 (Forbidden), Details: {"code":"api_key_scope_forbidden","required_scope":"models:read","required_scopes":["models:read"],"message":"private-response"}""";
    internal const string WalletAccessDenied =
        """Forbidden: 403 (Forbidden), Details: {"code":"api_key_scope_forbidden","required_scope":"billing:read","required_scopes":["billing:read"]}""";

    internal const string WalletScopeDenial =
        """Forbidden: Forbidden, Details: {"code":"api_key_scope_forbidden","required_scope":"billing:read","required_scopes":["billing:read"]}""";

    internal const string ScopedWithBilling =
        """{"key_type":"scoped","effective_scopes":["tts:write","models:read","billing:read"]}""";
    internal const string ScopedWithoutBilling =
        """{"key_type":"scoped","effective_scopes":["tts:write","models:read"]}""";
    internal const string TtsOnly =
        """{"key_type":"scoped","effective_scopes":["tts:write"]}""";
    internal const string BillingWithoutTts =
        """{"key_type":"scoped","effective_scopes":["models:read","billing:read"]}""";
    internal const string ClassicWithBilling =
        """{"key_type":"classic","effective_scopes":["tts:write","models:read","billing:read"]}""";
}
