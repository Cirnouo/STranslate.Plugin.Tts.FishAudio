internal static class AccountRequestFixture
{
    internal const string SelfUrl = "https://api.fish.audio/apikey/self";
    internal const string WalletUrl = "https://api.fish.audio/wallet/self/api-credit";

    internal const string ScopedWithBilling =
        """{"key_type":"scoped","effective_scopes":["tts:write","models:read","billing:read"]}""";
    internal const string ScopedWithoutBilling =
        """{"key_type":"scoped","effective_scopes":["tts:write","models:read"]}""";
    internal const string ClassicWithBilling =
        """{"key_type":"classic","effective_scopes":["tts:write","models:read","billing:read"]}""";
}
