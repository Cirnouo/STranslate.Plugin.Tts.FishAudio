using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static AccountRequestFixture;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static TestAssertions;

internal static class ApiKeyCompatibilitySuite
{
    // Synthetic fixture: eight five-character groups followed by three characters.
    private const string PrefixedKey = "sk-fish-Ab0_-Ab0_-Ab0_-Ab0_-Ab0_-Ab0_-Ab0_-Ab0_-Ab0";

    internal static void ApiKeyFormatAcceptsLegacyAndPrefixedKeys()
    {
        foreach (var key in new[]
                 {
                     AppliedKey, DraftKey, PrefixedKey, "sk-fish-" + new string('A', 43),
                     "sk-fish-" + new string('A', 49), "sk-fish-" + PrefixedKey[8..] + "Ab0_-A",
                     "sk-fish-" + new string('A', 128),
                 })
        {
            AssertEqual(true, SettingsValidation.IsValidApiKeyFormat(key),
                "Both legacy and prefixed API Key formats should be accepted");
        }
    }

    internal static void ApiKeyFormatRejectsMalformedKeys()
    {
        string[] invalidKeys =
        [
            "", " ", "\t", "\r\n", "ABC",
            AppliedKey[..31], AppliedKey + "0", AppliedKey.ToUpperInvariant(),
            "sk-fish-", "sk-fish-" + new string('A', 42), "sk-fish-" + new string('A', 129),
            "SK-fish-" + new string('A', 43), "sk-FISH-" + new string('A', 43),
            "sk-other-" + new string('A', 43),
        ];
        foreach (var key in invalidKeys)
            AssertEqual(false, SettingsValidation.IsValidApiKeyFormat(key), "Malformed API Keys should be rejected");

        AssertEqual(false, SettingsValidation.IsValidApiKeyFormat(null!), "Null API Keys should be rejected safely");

        foreach (var key in new[] { AppliedKey, PrefixedKey })
        {
            foreach (var whitespace in new[] { " ", "\t", "\r", "\n", "\r\n" })
            {
                foreach (var malformed in new[] { whitespace + key, key + whitespace, key.Insert(10, whitespace) })
                    AssertEqual(false, SettingsValidation.IsValidApiKeyFormat(malformed),
                        "API Key matching should reject leading, trailing, and embedded whitespace");
            }
        }

        foreach (var invalidCharacter in new[] { '+', '/', '=', '.', '中' })
            AssertEqual(false, SettingsValidation.IsValidApiKeyFormat(PrefixedKey[..^1] + invalidCharacter),
                "Prefixed API Keys should allow only the specified suffix characters");
    }

    internal static void VoiceIdFormatRemainsLegacyOnly()
    {
        AssertEqual(true, SettingsValidation.IsValidVoiceIdFormat(AppliedKey), "32-hex Voice IDs should remain valid");
        AssertEqual(false, SettingsValidation.IsValidVoiceIdFormat(AppliedKey.ToUpperInvariant()),
            "Voice IDs should retain their lowercase requirement");
        AssertEqual(false, SettingsValidation.IsValidVoiceIdFormat(PrefixedKey),
            "Supporting prefixed API Keys should not broaden Voice ID validation");
    }

    internal static async Task ClassicChecksAreBoundToOneInitializationAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var (service, http) = TestHttpServiceProxy.Create();
        var settings = new Settings { ApiKey = PrefixedKey };
        var context = CreateContext(settings: settings, httpService: service);
        var report = ClassicWithBilling;
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url == SelfUrl ? report : """{"credit":"5"}""");
        using var plugin = StreamingEntrySuite.CreatePlugin(() => new StreamingSessionDouble());
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        await plugin.PlayAudioAsync("first");
        await plugin.PlayAudioAsync("second");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl, WalletUrl, WalletUrl }, http.GetUrls,
            "A confirmed Classic key skips automatic permission probes while keeping balance reads");
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(SelfUrl, http.GetUrls.Last(), "Explicit validation always asks the provider");

        vm.ApiKey = DraftKey;
        vm.ApiKey = PrefixedKey;
        report = ScopedWithoutBilling;
        await plugin.PlayAudioAsync("after rotation");
        AssertEqual(true, vm.NeedsBillingPermission, "A return to the same key cannot reuse a retired type");
        AssertEqual(6, http.GetCallCount, "The new generation is inspected without using the earlier billing grant");
        report = ScopedWithBilling;
        await plugin.PlayAudioAsync("restored");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, http.GetUrls.TakeLast(2), "Scoped permission changes are still detected");

        report = ClassicWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        var before = http.GetCallCount;
        var persisted = System.Text.Json.JsonSerializer.Serialize(settings);
        AssertEqual(false, persisted.Contains("ApiKeyType", StringComparison.Ordinal)
            || persisted.Contains("classic", StringComparison.Ordinal), "The bound type stays in memory");
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, http.GetUrls.Skip(before),
            "Even Classic is checked again on every initialization");
    }

    internal static async Task ClassicManualChecksAndWalletDenialAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var (service, http) = TestHttpServiceProxy.Create();
        var settings = new Settings { ApiKey = AppliedKey };
        var clock = new ManualStreamingTimeProvider();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service),
            settings, null, null, creditTimeProvider: clock);
        http.GetResponseJson = ClassicWithBilling;
        await vm.CheckOnOpenAsync();
        clock.Advance(TimeSpan.FromDays(2));
        await vm.CheckOnOpenAsync();
        AssertEqual(SelfUrl, http.GetUrls.Single(), "A confirmed Classic key skips age-based renewal");
        network.Set(false);
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsValidationUnverified, "Offline validation remains inconclusive");
        network.Set(true);
        http.GetResponseJson = """{"credit":"4.75"}""";
        await vm.RefreshCreditSilentlyAsync();
        AssertEqual("4.75", vm.UserCredit, "Connectivity loss does not retire a confirmed Classic wallet grant");
        http.GetException = new HttpRequestException(WalletScopeDenial, null, System.Net.HttpStatusCode.Forbidden);
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        await vm.RefreshCreditSilentlyAsync();
        AssertEqual(true, vm.NeedsBillingPermission, "A live denial still overrides the known key type");
        AssertEqual(3, http.GetCallCount, "Do not retry a denied wallet");
        http.GetException = new HttpRequestException("Denied", null, System.Net.HttpStatusCode.Unauthorized);
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsKeyRejected, "A key type cannot override explicit authentication rejection");
        http.GetException = null;
        http.GetResponseJson = ScopedWithBilling;
        clock.Advance(TimeSpan.FromDays(2));
        await vm.CheckOnOpenAsync();
        AssertEqual(true, vm.IsApiKeyVerified && !vm.IsKeyRejected, "A definitive rejection invalidates the shortcut");
        AssertEqual(5, http.GetCallCount, "Unknown credentials may be inspected again when due");
    }

    internal static async Task RequestPathsPreservePreflightAndBearerAsync()
    {
        (string Key, bool Online, string? Error)[] cases =
        [
            (AppliedKey, true, null),
            (PrefixedKey, true, null),
            (AppliedKey, false, FishAudioRequestPolicy.NetworkUnavailableKey),
            (PrefixedKey, false, FishAudioRequestPolicy.NetworkUnavailableKey),
            ("", false, FishAudioRequestPolicy.NetworkUnavailableKey),
            ("", true, FishAudioRequestPolicy.ApiKeyEmptyKey),
            (" \t", true, FishAudioRequestPolicy.ApiKeyEmptyKey),
            ("invalid-key-fixture", true, FishAudioRequestPolicy.ApiKeyInvalidFormatKey),
            (PrefixedKey[..^1], true, FishAudioRequestPolicy.ApiKeyInvalidFormatKey),
            (PrefixedKey + "\n", true, FishAudioRequestPolicy.ApiKeyInvalidFormatKey),
        ];

        foreach (var path in Enum.GetValues<RequestPath>())
        {
            foreach (var testCase in cases)
                await VerifyRequestPathAsync(path, testCase.Key, testCase.Online, testCase.Error);
        }
    }

    private static async Task VerifyRequestPathAsync(RequestPath path, string apiKey, bool online, string? expectedError)
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = CreateTtsSettings("s2-pro");
        settings.ApiKey = apiKey;
        settings.VoiceId = ""; // Isolate account requests from the optional selected-voice lookup.
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var audio = new TestAudioPlayer();
        var (httpService, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(snackbar, settings, httpService, audio, logger);
        var requestsBeforeSpeechCompleted = -1;
        var session = new StreamingSessionDouble
        {
            Handler = (_, _, _) =>
            {
                requestsBeforeSpeechCompleted = http.GetCallCount;
                return Task.CompletedTask;
            },
        };
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        SettingsViewModel? viewModel = null;
        var lockedAtRequest = new List<bool>();
        http.GetAsyncHandler = (url, _, _) =>
        {
            if (viewModel is not null)
            {
                var silentRecheck = path == RequestPath.Tts && url == SelfUrl;
                lockedAtRequest.Add(viewModel.IsApiKeyInputLocked && (silentRecheck || viewModel.IsLoadingCredit));
            }
            return Task.FromResult(url switch
            {
                SelfUrl => apiKey == AppliedKey ? ClassicWithBilling : ScopedWithBilling,
                WalletUrl => """{"credit":"1.00"}""",
                _ => throw new InvalidOperationException("Unexpected account request"),
            });
        };
        try
        {
            if (path == RequestPath.Tts)
            {
                plugin.Init(context);
                await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
                _ = plugin.GetOrCreateSettingsViewModel();
            }
            else if (path != RequestPath.StartupCredit)
                viewModel = new SettingsViewModel(context, settings);

            network.Set(online);
            switch (path)
            {
                case RequestPath.Tts:
                    await plugin.PlayAudioAsync("hello");
                    break;
                case RequestPath.ManualValidation:
                    await viewModel!.ValidateApiKeyCommand.ExecuteAsync(null);
                    break;
                case RequestPath.ManualCredit:
                    await viewModel!.RefreshCreditCommand.ExecuteAsync(null);
                    break;
                case RequestPath.SilentCredit:
                    await viewModel!.RefreshCreditSilentlyAsync();
                    AssertEqual(0, http.GetCallCount, "A standalone ViewModel has no permission for automatic balance requests");
                    if (expectedError is null)
                    {
                        await viewModel.ValidateApiKeyCommand.ExecuteAsync(null);
                        AssertEnumerableEqual(new[] { SelfUrl }, http.GetUrls, "Checking a key never also fetches a balance");
                        await viewModel.RefreshCreditSilentlyAsync();
                    }
                    break;
                case RequestPath.StartupCredit:
                    plugin.Init(context);
                    await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
                    break;
            }

            var shouldRequest = expectedError is null;
            if (path == RequestPath.Tts)
            {
                AssertEqual(shouldRequest ? 1 : 0, session.Calls,
                    "TTS should start a HTTP streaming session only after preflight passes");
                AssertEqual(0, http.PostAsBytesCallCount, "TTS should not download whole-buffer HTTP audio");
                AssertEqual(0, audio.PlayBytesCallCount, "TTS should not use host byte-array playback");
                AssertEqual(shouldRequest ? 0 : -1, requestsBeforeSpeechCompleted,
                    "Speech never waits for or probes the account before completing the session");
                if (shouldRequest)
                    AssertEqual(apiKey, session.Request!.ApiKey,
                        "TTS should forward the complete API Key unchanged");
            }

            string[] routes = !shouldRequest ? [] : path switch
            {
                RequestPath.ManualValidation => [SelfUrl],
                RequestPath.ManualCredit => [WalletUrl],
                _ => [SelfUrl, WalletUrl],
            };
            AssertEnumerableEqual(routes, http.GetUrls, $"{path} must use only the permitted account routes");
            foreach (var (_, options) in http.GetOptionsByUrl)
            {
                AssertEqual(TimeSpan.FromSeconds(15), options?.Timeout, $"{path} must bound the account request");
                AssertEqual($"Bearer {apiKey}", AssertHeaders(options, "Account headers required")["Authorization"],
                    $"{path} should forward the complete API Key unchanged");
            }
            if (viewModel is not null)
            {
                AssertEnumerableEqual(Enumerable.Repeat(true, routes.Length), lockedAtRequest, "Lock key input before every account GET");
                AssertEqual(routes.Contains(WalletUrl) ? "1.00" : "", viewModel.UserCredit, "Only a wallet result supplies credit");
                AssertEqual(routes.Contains(SelfUrl), viewModel.IsApiKeyVerified, "Only self verifies the key");
                AssertEqual(false, viewModel.IsApiKeyInputLocked || viewModel.IsLoadingCredit, "Account completion releases both locks");
            }

            var interactive = path is RequestPath.Tts or RequestPath.ManualValidation or RequestPath.ManualCredit;
            AssertEqual(interactive ? expectedError : null, snackbar.LastError,
                $"{path} should preserve its interactive or silent error policy");
            if (!shouldRequest && path != RequestPath.SilentCredit)
                AssertEqual(true, logger.Count(LogLevel.Warning) > 0, "Preflight failures should remain logged");
            if (!string.IsNullOrWhiteSpace(apiKey))
                AssertEqual(false, logger.Contains(apiKey), "Preflight logs should not disclose the API Key");
            AssertEqual(apiKey, settings.ApiKey, "Preflight should not modify the configured API Key");
        }
        finally
        {
            viewModel?.Dispose();
        }
    }

    private enum RequestPath
    {
        Tts,
        ManualValidation,
        ManualCredit,
        SilentCredit,
        StartupCredit,
    }
}
