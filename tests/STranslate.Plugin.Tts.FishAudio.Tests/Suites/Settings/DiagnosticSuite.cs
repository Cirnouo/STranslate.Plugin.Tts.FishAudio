using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static TestAssertions;

internal static class DiagnosticSuite
{
    internal static void ClipboardFailures()
    {
        const string secret = "private-clipboard-text";
        var logger = new TestLogger();
        var snackbar = new TestSnackbar();
        var settings = new Settings();
        var context = ContextProxy.CreateContext(settings: settings, snackbar: snackbar, logger: logger);
        string? value = null;
        using var vm = new SettingsViewModel(context, settings, null, null,
            readClipboard: () => value ?? throw new InvalidOperationException(secret));
        vm.VoiceIdInput = "1234";
        vm.PasteApiKeyCommand.Execute(null);
        vm.PasteVoiceIdCommand.Execute(null);
        AssertEqual(("", "1234"), (vm.ApiKey, vm.VoiceIdInput), "Clipboard failure preserves both inputs");
        AssertEqual(2, snackbar.ErrorCount, "Each click gets one failure");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Clipboard_ReadFailed", snackbar.LastError, "Explain what could not be read");
        AssertEqual(false, logger.Contains(secret), "Host errors never contain clipboard contents");
        value = "  key-value  ";
        vm.PasteApiKeyCommand.Execute(null);
        AssertEqual("key-value", settings.ApiKey, "A successful paste trims outer whitespace");
        value = "   ";
        vm.PasteApiKeyCommand.Execute(null);
        vm.PasteVoiceIdCommand.Execute(null);
        AssertEqual(("key-value", "1234"), (settings.ApiKey, vm.VoiceIdInput), "Blank input cannot erase an existing draft");
        value = "11111111111111111111111111111111";
        vm.PasteVoiceIdCommand.Execute(null);
        AssertEqual(value, vm.VoiceIdInput, "Valid ID paste only updates the draft");
    }

    internal static async Task PlatformPermissionsRequireMatchingEvidenceAsync()
    {
        using var network = RuntimeOverrideScopes.OverrideNetworkAvailability(true);
        var (service, http) = TestHttpServiceProxy.Create();
        var settings = new Settings { ApiKey = AppliedKey };
        var logger = new TestLogger();
        var snackbar = new TestSnackbar();
        var context = ContextProxy.CreateContext(snackbar, settings, service, logger: logger);
        using var vm = new SettingsViewModel(context, settings);
        const string prefix = "STranslate_Plugin_Tts_FishAudio_";
        const string host = "Forbidden: Forbidden, Details: ";
        const string model = """{"code":"api_key_scope_forbidden","required_scopes":["models:read"],"message":"private-response"}""";
        http.GetResponseJson = AccountRequestFixture.ScopedWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        foreach (var body in new[]
        {
            "{}", "not-json", model, model + " trailing", "private-response billing:read",
            """{"code":"other","required_scope":"billing:read"}""",
            """{"code":"api_key_scope_forbidden","required_scope":"billing:read","required_scopes":["models:read"]}""",
            """{"code":"api_key_scope_forbidden","required_scopes":["billing:read","models:read"]}""",
            """{"code":"api_key_scope_forbidden","required_scope":"billing:read","required_scope":"billing:read"}""",
            new string(' ', 4096) + AccountRequestFixture.WalletScopeDenial,
        })
        {
            http.GetException = new HttpRequestException(host + body, null, HttpStatusCode.Forbidden);
            await vm.RefreshCreditCommand.ExecuteAsync(null);
            AssertEqual(prefix + "Request_Forbidden", snackbar.LastError, "Unclear evidence stays generic");
            AssertEqual(false, vm.IsBillingRestricted || vm.HasMissingPermissions, "Do not invent a scope denial");
        }

        http.GetException = new HttpRequestException(AccountRequestFixture.WalletScopeDenial, null, HttpStatusCode.Forbidden);
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(prefix + "Validation_Forbidden", snackbar.LastError, "Self has no wallet prerequisite");
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(prefix + "Credit_Forbidden", snackbar.LastError, "The same evidence applies to the wallet");
        AssertEqual(true, vm.NeedsBillingPermission && !vm.IsSpeechRestricted, "Only wallet access is retired");
        http.GetException = null;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(false, vm.NeedsBillingPermission, "A new grant clears the previous wallet restriction");
        http.GetException = new HttpRequestException(AccountRequestFixture.WalletAccessDenied, null, HttpStatusCode.Forbidden);
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(true, vm.NeedsBillingPermission && !vm.NeedsVoicePermission && vm.IsApiKeyVerified,
            "Numeric status envelopes preserve endpoint-specific wallet guidance");
        AssertEqual(true, logger.Contains(LogLevel.Debug, "reason=Billing") && logger.Contains(LogLevel.Debug, "reason=Unspecified"),
            "A fixed reason distinguishes a confirmed denial from an ambiguous 403");

        async Task ExpectDenialAsync(Func<Task> send, string expected)
        {
            int before = http.GetCallCount;
            try
            {
                await send();
                throw new InvalidOperationException("Expected a denial");
            }
            catch (PlatformAccessException error)
            {
                AssertEqual(prefix + expected, FishAudioRequestPolicy.GetUserFacingError(context, error), "Endpoint-specific guidance");
                AssertEqual(false, error.ToString().Contains("private-response", StringComparison.Ordinal), "Do not retain raw content");
                AssertEqual(before + 1, http.GetCallCount, "The raw platform call sends exactly once");
            }
        }

        Task Search() => FishAudioApi.SearchModelsAsync(context, AppliedKey, new VoiceSearchCriteria(""), 10, 1, default);
        Task Lookup(string key) => FishAudioApi.GetModelAsync(context, key, "id", default);
        await ExpectDenialAsync(Search, "Request_Forbidden");
        http.GetException = new HttpRequestException(host + model, null, HttpStatusCode.Forbidden);
        await ExpectDenialAsync(Search, "Voice_ModelPermission");
        await ExpectDenialAsync(() => Lookup(AppliedKey), "Voice_ModelPermission");
        await ExpectDenialAsync(() => Lookup("dummy"), "Voice_AnonymousDenied");
        http.GetException = new HttpRequestException(host + model, null, HttpStatusCode.Unauthorized);
        await ExpectDenialAsync(() => Lookup("dummy"), "Voice_AnonymousDenied");
        http.GetException = new HttpRequestException(host + model, null, HttpStatusCode.Forbidden);
        vm.SearchQuery = "sample";
        var beforeRetry = http.GetCallCount;
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(beforeRetry + 2, http.GetCallCount, "Search tries anonymous access only once");
        AssertEqual(prefix + "Voice_AnonymousDenied", snackbar.LastError, "Search reports the final denial");
        AssertEqual(true, logger.Contains(LogLevel.Debug, "reason=Models"), "Search diagnostics use the known reason");
        AssertEqual(false, logger.Contains("private-response") || logger.Contains(AppliedKey), "No raw provider messages reach the plugin logger");
    }

    internal static void RedactedStatusAndLevels()
    {
        const string secret = "private-input?signature=not-for-logs";
        var logger = new TestLogger { MinimumLevel = LogLevel.Information };
        var context = ContextProxy.CreateContext(logger: logger);
        foreach (var (status, suffix) in new[]
        {
            (401, "ApiKey_Rejected"), (403, "Request_Forbidden"), (402, "Request_Payment"),
            (429, "Request_Limited"), (503, "Request_Server"), (408, "Request_Timeout"),
            (504, "Request_Timeout"), (400, "Voice_LookupFailed")
        })
        {
            var error = new InvalidOperationException(secret, new HttpRequestException(secret, null, (HttpStatusCode)status));
            AssertEqual("STranslate_Plugin_Tts_FishAudio_" + suffix,
                FishAudioRequestPolicy.GetUserFacingError(context, error), "Only trustworthy HTTP status controls the diagnosis");
            var log = new OperationLog(context, AudioOperation.Lookup);
            log.Started();
            log.Failed(error);
        }
        AssertEqual(8, logger.Count(LogLevel.Error), "Each failure has one diagnostic");
        AssertEqual(0, logger.Count(LogLevel.Debug), "The host suppresses debug events");
        AssertEqual(false, logger.Contains(secret), "Arguments and exceptions must be safe too");
        logger.MinimumLevel = LogLevel.Trace;
        var first = new OperationLog(context, AudioOperation.Search);
        var second = new OperationLog(context, AudioOperation.Search);
        first.Started();
        second.Started();
        first.Cancelled();
        second.Completed();
        var ids = logger.Messages.TakeLast(4).Select(message => message.Split("[op:")[1].Split(']')[0]).ToArray();
        AssertEqual(true, ids[0] != ids[1] && ids[0] == ids[2] && ids[1] == ids[3],
            "Overlapping operations keep distinct identifiers through cancellation and completion");
        AssertEqual(1, logger.Count(LogLevel.Information), "A successful manual query has a summary");
        logger.ThrowOnWrite = true;
        first.Failed(new System.IO.IOException(secret));
        using var offline = RuntimeOverrideScopes.OverrideNetworkAvailability(false);
        AssertEqual(false, FishAudioRequestPolicy.TryPreflightApiKey(context, secret, "Validation", false, out _),
            "A throwing host sink cannot mask the offline result");
    }
}
