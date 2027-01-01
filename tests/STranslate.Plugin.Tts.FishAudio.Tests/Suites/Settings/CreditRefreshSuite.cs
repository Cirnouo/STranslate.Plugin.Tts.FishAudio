using STranslate.Plugin;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Model;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using static AccountRequestFixture;
using static AsyncTestWait;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class CreditRefreshSuite
{
    internal static async Task ManualCreditRefreshUsesPreflightAndLocksApiKeyInputAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (httpService, http) = TestHttpServiceProxy.Create();
        var settings = new Settings { ApiKey = AppliedKey };
        var viewModel = new SettingsViewModel(
            CreateContext(snackbar, settings, httpService, logger: logger),
            settings);

        await viewModel.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(
            "STranslate_Plugin_Tts_FishAudio_Network_Unavailable",
            snackbar.LastError,
            "Manual credit refresh should use the shared offline preflight");
        AssertEqual(0, http.GetCallCount, "Manual credit refresh should not call the API when offline");
        AssertEqual(true, logger.Contains(LogLevel.Warning, "Network unavailable"), "Offline manual refresh should be logged");

        network.Set(true);
        snackbar.Clear();
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRequest = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) =>
        {
            requestStarted.SetResult();
            return releaseRequest.Task;
        };

        var commandTask = viewModel.RefreshCreditCommand.ExecuteAsync(null);
        await requestStarted.Task.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(false, viewModel.IsValidatingApiKey, "Balance requests do not show validation progress");
        AssertEqual(true, viewModel.IsApiKeyInputLocked, "Manual credit refresh should lock API Key input while the request is running");
        AssertEqual(false, viewModel.PasteApiKeyCommand.CanExecute(null), "Paste API Key should be disabled while API Key input is locked");

        releaseRequest.SetResult("{\"credit\":\"4.56\"}");
        await commandTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(false, viewModel.IsApiKeyInputLocked, "Manual credit refresh should unlock API Key input after the request completes");
        AssertEqual(true, viewModel.PasteApiKeyCommand.CanExecute(null), "Paste API Key should be enabled after API Key input unlocks");
    }

    internal static async Task ManualCreditRefreshSuccessShowsBalanceAndSuccessAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = "{\"credit\":\"7.89\"}";
        var viewModel = new SettingsViewModel(CreateContext(settings: settings, httpService: httpService), settings);

        await viewModel.RefreshCreditCommand.ExecuteAsync(null);

        AssertEqual("7.89", viewModel.UserCredit, "Manual credit refresh should update credit balance");
        AssertEqual(false, viewModel.ShowValidationSuccess || viewModel.IsApiKeyVerified, "A wallet response cannot act as verification");
        AssertEqual(WalletUrl, http.GetUrls.Single(), "Manual balance uses only the wallet");
        AssertEqual(TimeSpan.FromSeconds(15), http.LastGetOptions?.Timeout, "Credit refresh should set an explicit request timeout");
    }

    internal static async Task ManualCreditRefreshTimeoutShowsLocalizedErrorAndLogsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetException = new TimeoutException("request timed out");
        var viewModel = new SettingsViewModel(
            CreateContext(snackbar, settings, httpService, logger: logger),
            settings);

        await viewModel.RefreshCreditCommand.ExecuteAsync(null);

        AssertEqual(
            "STranslate_Plugin_Tts_FishAudio_Credit_Timeout",
            snackbar.LastError,
            "Manual credit refresh timeout should show a localized timeout error");
        AssertEqual(false, viewModel.ShowValidationSuccess, "Manual credit refresh timeout should clear success feedback");
        AssertEqual(false, viewModel.IsApiKeyInputLocked, "Manual credit refresh timeout should unlock API Key input");
        AssertEqual(true, logger.Contains(LogLevel.Error, "Credit failed"), "Manual credit refresh timeout should be logged");
    }

    internal static async Task SilentCreditRefreshPreflightAndTimeoutOnlyLogAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = new Settings { ApiKey = AppliedKey };
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (httpService, http) = TestHttpServiceProxy.Create();
        var viewModel = new SettingsViewModel(
            CreateContext(snackbar, settings, httpService, logger: logger),
            settings);

        network.Set(true);
        http.GetResponseJson = ScopedWithBilling;
        await viewModel.ValidateApiKeyCommand.ExecuteAsync(null);
        network.Set(false);
        await viewModel.RefreshCreditSilentlyAsync();

        AssertEqual(null, snackbar.LastError, "Silent credit refresh preflight failure should not show a snackbar");
        AssertEqual(SelfUrl, http.GetUrls.Single(), "Silent credit refresh should not call the API when offline");
        AssertEqual(true, logger.Contains(LogLevel.Warning, "Network unavailable"), "Silent offline refresh should be logged");

        network.Set(true);
        http.GetException = new TimeoutException("request timed out");
        await viewModel.RefreshCreditSilentlyAsync();

        AssertEqual(null, snackbar.LastError, "Silent credit refresh timeout should not show a snackbar");
        AssertEqual(true, logger.Contains(LogLevel.Error, "Credit failed"), "Silent credit refresh timeout should be logged");
    }

    internal static async Task AutomaticChecksRespectCredentialAndTimeAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings();
        var clock = new ManualStreamingTimeProvider();
        var (service, http) = TestHttpServiceProxy.Create();
        var snackbar = new TestSnackbar();
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings, null, null,
            creditTimeProvider: clock);
        http.GetResponseJson = TtsOnly;
        vm.ApiKey = "bad";
        clock.Advance(TimeSpan.FromSeconds(2));
        await vm.CheckOnOpenAsync();
        vm.ApiKey = AppliedKey;
        clock.Advance(TimeSpan.FromMilliseconds(900));
        vm.ApiKey = DraftKey;
        await vm.CheckOnOpenAsync();
        clock.Advance(TimeSpan.FromMilliseconds(999));
        AssertEqual(0, http.GetCallCount, "Invalid keys and interrupted edits do not start requests");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        AssertEqual(true, vm.ShowValidationSuccess && vm.NeedsBillingPermission, "A settled edit verifies once");
        AssertEqual("Bearer " + DraftKey, http.LastGetOptions!.Headers!["Authorization"], "Check the saved replacement");
        clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromTicks(1));
        await vm.CheckOnOpenAsync();
        AssertEqual(1, http.GetCallCount, "The positive result is valid for 24 hours");
        clock.Advance(TimeSpan.FromTicks(1));
        AssertEqual(1, http.GetCallCount, "No periodic refresh");
        http.GetResponseJson = "{}";
        await vm.CheckOnOpenAsync();
        clock.Advance(TimeSpan.FromSeconds(59));
        await vm.CheckOnOpenAsync();
        AssertEqual(2, http.GetCallCount, "A failed refresh backs off without discarding restrictions");
        AssertEqual(true, vm.NeedsBillingPermission && snackbar.ErrorCount == 0, "Page checks are silent");
        clock.Advance(TimeSpan.FromSeconds(1));
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => pending.Task;
        var check = vm.CheckOnOpenAsync();
        await vm.CheckOnOpenAsync();
        AssertEqual(3, http.GetCallCount, "Concurrent visibility notifications coalesce");
        http.GetAsyncHandler = null;
        http.GetResponseJson = ScopedWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        pending.SetResult(BillingWithoutTts);
        await check.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, vm.ShowValidationSuccess && !vm.HasMissingPermissions, "Late page result loses to explicit verification");

        vm.ApiKey = AppliedKey;
        http.GetResponseJson = BillingWithoutTts;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        clock.Advance(TimeSpan.FromMinutes(2));
        await vm.CheckOnOpenAsync();
        AssertEqual(true, vm.IsSpeechRestricted && vm.IsValidationRejected, "Definitive refusal is cached too");
        vm.ApiKey = DraftKey;
        vm.Dispose();
        clock.Advance(TimeSpan.FromSeconds(1));
        AssertEnumerableEqual(Enumerable.Repeat(SelfUrl, 5), http.GetUrls, "Manual checks cancel debounce and disposal stops it");
    }

    internal static async Task DeferredPageCheckCannotCancelManualFeedbackAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var clock = new ManualStreamingTimeProvider();
        var (service, http) = TestHttpServiceProxy.Create();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings, null, null,
            creditTimeProvider: clock);
        var queued = new List<Action>();
        var previous = SettingsViewModel.UiThreadInvokerOverride;
        try
        {
            SettingsViewModel.UiThreadInvokerOverride = queued.Add;
            http.GetResponseJson = BillingWithoutTts;
            await vm.CheckOnOpenAsync();
        }
        finally { SettingsViewModel.UiThreadInvokerOverride = previous; }

        var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => response.Task;
        var manual = vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, queued.Count > 0 && vm.IsValidatingApiKey, "Page result waits behind a newer explicit request");
        foreach (var publish in queued) publish();
        AssertEqual(true, vm.IsValidatingApiKey, "The pending explicit check owns its feedback");
        response.SetResult(ScopedWithBilling);
        await manual.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, vm.ShowValidationSuccess && !vm.HasMissingPermissions, "Manual grant wins after the delayed callback");
    }

    internal static async Task ValidationFeedbackTracksCurrentRequestAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var clock = new ManualStreamingTimeProvider();
        var (service, http) = TestHttpServiceProxy.Create();
        var snackbar = new TestSnackbar();
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings, null, null,
            creditTimeProvider: clock);
        http.GetResponseJson = ScopedWithoutBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(SelfUrl, http.GetUrls.Single(), "Verification makes one scope-independent request");
        AssertEqual(true, vm.IsApiKeyVerified && vm.IsBillingRestricted, "A key without Billing is valid");
        AssertEqual(true, vm.ShowValidationSuccess, "A successful manual check shows feedback");
        clock.Advance(TimeSpan.FromMilliseconds(3999));
        AssertEqual(true, vm.ShowValidationSuccess, "Feedback stays visible until four seconds");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        AssertEqual(false, vm.ShowValidationSuccess, "Success disappears after four seconds");
        AssertEqual("", vm.UserCredit, "Verification never populates a balance");
        AssertEqual(true, vm.IsApiKeyVerified, "Hiding feedback preserves the gate");

        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        var queued = new List<Action>();
        var previous = SettingsViewModel.UiThreadInvokerOverride;
        try
        {
            SettingsViewModel.UiThreadInvokerOverride = queued.Add;
            clock.Advance(TimeSpan.FromSeconds(4));
        }
        finally { SettingsViewModel.UiThreadInvokerOverride = previous; }
        AssertEqual(1, queued.Count, "One expiry owns the success message");
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        queued.Single()();
        AssertEqual(true, vm.ShowValidationSuccess, "An old queued callback cannot hide a newer validation");

        foreach (var previousResponse in new[] { ScopedWithBilling, "not-json" })
        {
            queued.Clear();
            snackbar.Clear();
            http.GetAsyncHandler = (_, _, _) => Task.FromResult(previousResponse);
            try
            {
                SettingsViewModel.UiThreadInvokerOverride = queued.Add;
                await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            }
            finally { SettingsViewModel.UiThreadInvokerOverride = previous; }

            var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (_, _, _) => release.Task;
            var retry = vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(true, queued.Count > 0 && !retry.IsCompleted, "An earlier response is waiting on the UI during the retry");
            foreach (var publish in queued) publish();
            AssertEqual(true, vm.IsValidatingApiKey && !vm.IsApiKeyVerified && !vm.HasValidationError,
                "The same key's previous response cannot replace the pending indicator");
            AssertEqual(null, snackbar.LastError, "A queued failure cannot toast during the next check");
            release.SetResult(ScopedWithoutBilling);
            await retry.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(true, vm.ShowValidationSuccess && !vm.IsValidatingApiKey, "Only the latest response finishes verification");
        }

        foreach (var response in new[] { "null", "{}", "[]",
            """{"key_type":"scoped","scopes":["billing:read"]}""",
            """{"key_type":"scoped","effective_scopes":["billing:read",null]}""",
            """{"key_type":"classic","effective_scopes":"billing:read"}""", "{\"credit\":\" \"}", "not-json" })
        {
            snackbar.Clear();
            http.GetAsyncHandler = (_, _, _) => Task.FromResult(response);
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(false, vm.IsApiKeyVerified, "Malformed replies cannot verify the account");
            AssertEqual(false, vm.ShowValidationSuccess, "A failed retry must remove the earlier feedback");
            AssertEqual("STranslate_Plugin_Tts_FishAudio_Validation_Failed", snackbar.LastError, "Use a safe localized error");
        }
    }

    internal static async Task EffectivePermissionsGateWalletAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (service, http) = TestHttpServiceProxy.Create();
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service, logger: logger), settings);
        await vm.RefreshCreditSilentlyAsync();
        AssertEqual(0, http.GetCallCount, "Unknown grants do not imply billing access");
        (string Json, KeyPermissions Expected)[] cases =
        [
            (ScopedWithoutBilling, new(true, true, false)),
            (TtsOnly, new(true, false, false)),
            (BillingWithoutTts, new(false, true, true)),
            ("""{"key_type":"classic","effective_scopes":[]}""", new(false, false, false)),
            ("""{"key_type":"scoped","scopes":["tts:write","billing:read"],"effective_scopes":["stt:write","TTS:write","models:read-extra","billing:read-extra"]}""",
                new(false, false, false)),
        ];
        foreach (var (json, expected) in cases)
        {
            snackbar.Clear();
            http.GetResponseJson = json;
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(expected, settings.CredentialIdentity.Permissions, "Read only exact, effective capability names");
            AssertEqual(expected.CanSynthesize, vm.IsApiKeyVerified, "Verification requires effective synthesis permission");
            AssertEqual(!expected.CanSynthesize, vm.IsSpeechRestricted, "Only show a missing speech grant");
            AssertEqual(!expected.CanReadBilling, vm.NeedsBillingPermission, "Only show a missing billing grant");
            AssertEqual(!expected.CanReadModels, vm.NeedsVoicePermission, "Voice model access is optional");
            AssertEqual(!expected.CanSynthesize || !expected.CanReadBilling || !expected.CanReadModels, vm.HasMissingPermissions,
                "All missing grants receive guidance");
            AssertEqual(!expected.CanSynthesize, vm.IsValidationRejected, "Missing speech access is a definitive rejection");
            AssertEqual(!expected.CanReadBilling, vm.IsBillingRestricted, "Display wallet permission separately from synthesis");
            AssertEqual(expected.CanReadModels ? AppliedKey : "", settings.VoiceApiKey, "Only authorized model lookups use the real credential");
            AssertEqual(expected.CanSynthesize ? null : "STranslate_Plugin_Tts_FishAudio_Validation_TtsRequired",
                snackbar.LastError, "Missing speech permission has a specific localized remedy");
            AssertEqual(TimeSpan.FromSeconds(15), http.LastGetOptions?.Timeout, "Bound the self request");
            AssertEqual($"Bearer {AppliedKey}", http.LastGetOptions?.Headers?["Authorization"], "Authenticate self");
            await vm.RefreshCreditSilentlyAsync();
            await vm.RefreshCreditCommand.ExecuteAsync(null);
        }
        AssertEnumerableEqual(Enumerable.Repeat(SelfUrl, cases.Length), http.GetUrls,
            "Rejected keys and missing billing access suppress both automatic and manual wallet reads");
        http.GetException = new TimeoutException("offline timeout");
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, vm.HasMissingPermissions, "An inconclusive retry retains known restrictions for the same key");
        AssertEqual(true, vm.IsValidationUnverified && vm.IsSpeechRestricted && vm.IsBillingRestricted,
            "An inconclusive retry cannot erase confirmed restrictions");
        AssertEqual("", settings.VoiceApiKey, "A failed retry cannot reauthorize authenticated model requests");
        http.GetException = null;
        http.GetResponseJson = ScopedWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(false, vm.IsBillingRestricted, "A fresh check picks up newly granted Billing");
        AssertEqual(cases.Length + 2, http.GetCallCount, "Successful verification does not start a wallet request");
        AssertEqual(new KeyPermissions(true, true, true), settings.CredentialIdentity.Permissions, "A new grant replaces the prior report");
        AssertEqual(AppliedKey, settings.VoiceApiKey, "Restoring model access resumes authenticated routing");
        var serialized = JsonSerializer.Serialize(settings);
        AssertEqual(false, serialized.Contains("Permissions", StringComparison.Ordinal)
            || serialized.Contains("VoiceApiKey", StringComparison.Ordinal), "Permission state and derived credentials are runtime only");
        var restored = JsonSerializer.Deserialize<Settings>(serialized)!;
        AssertEqual(null, restored.CredentialIdentity.Permissions, "A deserialized service has no inherited permissions");
        http.GetResponseJson = """{"credit":"0"}""";
        await vm.RefreshCreditSilentlyAsync();
        AssertEqual("0", vm.UserCredit, "An actual zero is displayed");
        http.GetException = new System.Net.Http.HttpRequestException(WalletScopeDenial, null, HttpStatusCode.Forbidden);
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Credit_Forbidden", snackbar.LastError, "The denied wallet operation has its own remedy");
        AssertEqual(true, vm.IsApiKeyVerified && vm.IsBillingRestricted && !vm.HasValidationError, "A revoked grant cannot invalidate the key");
        await vm.RefreshCreditSilentlyAsync();
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(cases.Length + 4, http.GetCallCount, "Revocation suppresses subsequent wallet attempts until a fresh check");
        AssertEqual(new KeyPermissions(true, true, false), settings.CredentialIdentity.Permissions,
            "Wallet denial revokes only billing in the shared permission snapshot");
        AssertEqual("0", vm.UserCredit, "Wallet failure preserves the last known balance");
        AssertEqual(false, logger.Contains(AppliedKey), "No credentials or error payloads logged");
    }

    internal static async Task RejectionAndUnverifiedRemainDistinctAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (service, http) = TestHttpServiceProxy.Create();
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service, logger: logger), settings);
        http.GetResponseJson = "{\"credit\":\"4.50\"}";
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        foreach (var (code, expected) in new[] { (401, "ApiKey_Rejected"), (403, "Validation_Forbidden"), (429, "Request_Limited") })
        {
            snackbar.Clear();
            http.GetException = new System.Net.Http.HttpRequestException(AppliedKey, null, (HttpStatusCode)code);
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(code == 401, vm.IsValidationRejected, "Only credential rejection gets the red status");
            AssertEqual(code != 401, vm.IsValidationUnverified, "Permission or service failures remain inconclusive");
            AssertEqual(1, snackbar.ErrorCount, "One event, one diagnosis");
            AssertEqual("STranslate_Plugin_Tts_FishAudio_" + expected, snackbar.LastError, "Give a status-specific remedy");
            AssertEqual("4.50", vm.UserCredit, "A failed check preserves the last known balance for this credential");
            AssertEqual(false, logger.Contains(AppliedKey), "No key in the host log or exception channel");
        }
        vm.ApiKey = "";
        AssertEqual(false, vm.HasValidationError, "Editing the key clears both persistent outcomes");
        AssertEqual("", vm.UserCredit, "A new credential cannot inherit the last balance");

        vm.ApiKey = AppliedKey;
        snackbar.Clear();
        http.GetException = new System.Net.Http.HttpRequestException("Unauthorized", null, HttpStatusCode.Unauthorized);
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual("STranslate_Plugin_Tts_FishAudio_ApiKey_Rejected", snackbar.LastError, "Identify wallet authentication failure");
        AssertEqual(false, vm.NeedsBillingPermission, "A wallet 401 does not confirm a missing grant");
        AssertEqual(true, vm.IsBillingRestricted && !vm.HasMissingPermissions && !vm.IsKeyRejected,
            "A wallet 401 suspends balance refresh without making a scope or speech decision");
        AssertEqual(false, vm.RefreshCreditCommand.CanExecute(null), "Wait for revalidation instead of retrying the wallet");
        http.GetException = null;
        http.GetResponseJson = TtsOnly;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsApiKeyVerified && vm.NeedsBillingPermission && vm.HasMissingPermissions,
            "Introspection can confirm the missing optional permission after a wallet 401");
        http.GetResponseJson = ScopedWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, !vm.HasMissingPermissions && vm.RefreshCreditCommand.CanExecute(null),
            "A confirmed grant clears the restriction and restores refresh");
    }

    internal static async Task ChangedCredentialRejectsLateValidationAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings);
        AssertEqual(false, vm.ValidateApiKeyCommand.CanExecute(null), "An empty field cannot start validation");
        vm.ApiKey = AppliedKey;
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captured = default;
        http.GetAsyncHandler = (_, _, token) =>
        {
            captured = token;
            return release.Task;
        };
        var pending = vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsValidatingApiKey && !vm.HasValidationError, "Only a live manual check owns progress");
        AssertEqual(false, vm.ValidateApiKeyCommand.CanExecute(null), "No duplicate submit while pending");
        await vm.ValidateApiKeyCommand.ExecuteAsync(null).WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, http.GetCallCount, "A direct duplicate submit must not start a second request");
        AssertEqual(true, vm.IsValidatingApiKey, "A duplicate command cannot end the first check");
        vm.ApiKey = DraftKey;
        AssertEqual(false, vm.IsValidatingApiKey, "Editing retires progress before the old response arrives");
        vm.ApiKey = AppliedKey;
        AssertEqual(true, captured.IsCancellationRequested, "Retire the old credential even if the text returns");
        release.SetResult(ScopedWithBilling);
        await pending.WaitAsync(RegressionExecution.Timeout);
        AssertEqual("", vm.UserCredit, "Ignore stale balances");
        AssertEqual(false, vm.IsApiKeyVerified, "Late success must not verify a replacement key");
        AssertEqual(null, settings.CredentialIdentity.Permissions, "The late response cannot install permissions on a replacement key");
        AssertEqual(false, vm.IsValidatingApiKey || vm.ShowValidationSuccess, "Late success must not show feedback");

        http.GetAsyncHandler = (_, _, _) => Task.FromResult("{\"credit\":\"1\"}");
        await vm.RefreshCreditSilentlyAsync();
        AssertEqual(1, http.GetCallCount, "A superseded grant must not cause a wallet request");
        AssertEqual("", vm.UserCredit, "No automatic refresh on unknown permissions");
        AssertEqual(false, vm.ShowValidationSuccess, "Silent refresh must not show feedback");
        AssertEqual(false, vm.IsApiKeyVerified, "Silent post-playback refresh cannot pass the manual gate");
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url == SelfUrl ? ScopedWithBilling : """{"credit":"1"}""");
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        await vm.RefreshCreditSilentlyAsync();
        AssertEqual("1", vm.UserCredit, "A confirmed grant allows the next automatic refresh");
        AssertEqual(true, vm.IsApiKeyVerified, "Manual validation verifies the current account");
        vm.ClearApiKeyCommand.Execute(null);
        AssertEqual("", vm.UserCredit, "Clear resets account information");
        AssertEqual(false, vm.IsApiKeyVerified, "Clear revokes verification");
        AssertEqual(null, settings.CredentialIdentity.Permissions, "Clearing the key removes the last permission report");
        AssertEqual(false, vm.ShowValidationSuccess, "Clear removes feedback immediately");

        vm.ApiKey = DraftKey;
        var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => delayed.Task;
        var last = vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsValidatingApiKey, "The replacement starts its own check");
        vm.Dispose();
        AssertEqual(false, vm.IsValidatingApiKey, "Disposal immediately retires the pending indicator");
        delayed.SetResult(ScopedWithBilling);
        await last.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(false, vm.IsValidatingApiKey || vm.ShowValidationSuccess || vm.HasValidationError,
            "The disposed check cannot publish any feedback");
    }

    internal static async Task OverlappingChecksPreserveLatestSuccessfulBalanceAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var silentSucceeds in new[] { true, false })
        {
            var settings = new Settings { ApiKey = AppliedKey };
            var (service, http) = TestHttpServiceProxy.Create();
            var clock = new ManualStreamingTimeProvider();
            using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service),
                settings, null, null, creditTimeProvider: clock);
            http.GetResponseJson = ClassicWithBilling;
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            clock.Advance(TimeSpan.FromSeconds(4));
            var manual = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var silent = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (_, _, _) => http.GetCallCount == 2 ? manual.Task : silent.Task;
            var first = vm.RefreshCreditCommand.ExecuteAsync(null);
            var second = vm.RefreshCreditSilentlyAsync();
            if (silentSucceeds) silent.SetResult("{\"credit\":\"2\"}");
            else silent.SetException(new TimeoutException());
            await second.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(true, vm.IsApiKeyInputLocked, "The pending manual request owns a lock");
            AssertEqual(true, vm.IsApiKeyVerified, "The previous self check remains valid");
            AssertEqual(false, vm.ShowValidationSuccess, "A silent result does not display feedback");
            manual.SetResult("{\"credit\":\"3\"}");
            await first.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(silentSucceeds ? "2" : "3", vm.UserCredit, "Keep the newest successful balance");
            AssertEqual(true, vm.IsApiKeyVerified, "A balance response leaves verification unchanged");
            AssertEqual(false, vm.ShowValidationSuccess, "Neither balance response displays verification feedback");
            AssertEqual(false, vm.IsApiKeyInputLocked, "The final response releases the lock");
        }
    }
}
