using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using Microsoft.Extensions.Logging;
using static AsyncTestWait;
using static AccountRequestFixture;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static TestAssertions;

internal static class TtsSuite
{
    internal static async Task PlayAudioUsesOldInitializationWhileReinitLoadIsBlockedAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var oldSettings = new Settings { ApiKey = AppliedKey, SelectedModel = FishAudioModelPolicy.S2ProModel };
        var (oldService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ScopedWithBilling,
            WalletUrl => """{"credit":"1.00"}""",
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        });
        var session = new StreamingSessionDouble { Handler = (_, _, token) => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        plugin.Init(CreateContext(settings: oldSettings, httpService: oldService));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var oldVm = plugin.GetOrCreateSettingsViewModel();
        var newSettings = new Settings { ApiKey = DraftKey, SelectedModel = FishAudioModelPolicy.Drama3Model };
        var (newService, newHttp) = TestHttpServiceProxy.Create();
        newHttp.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ScopedWithBilling,
            WalletUrl => """{"credit":"2.00"}""",
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        });
        var loadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var newContext = CreateContext(settings: newSettings, httpService: newService);
        ((ContextProxy)(object)newContext).OnLoad = () => { loadEntered.TrySetResult(); releaseLoad.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult(); };
        var replacement = Task.Run(() => plugin.Init(newContext));
        await loadEntered.Task.WaitAsync(RegressionExecution.Timeout);
        var playback = plugin.PlayAudioAsync("load-window snapshot");
        await session.Entered.Task.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(AppliedKey, session.Request!.ApiKey, "Playback during settings load must retain the old initialization key");
        AssertEqual(FishAudioModelPolicy.S2ProModel, session.Request.Model, "Playback during settings load must retain the old model");
        AssertEqual(true, oldVm.IsApiKeyInputLocked, "Playback must lock its captured old ViewModel");
        releaseLoad.TrySetResult();
        await replacement.WaitAsync(RegressionExecution.Timeout);
        await StreamingEntrySuite.AssertCanceledAsync(playback);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, session.CancellationObserved, "Publishing replacement initialization must cancel old output");
        AssertEqual(false, oldVm.IsApiKeyInputLocked, "Retirement must release the old key operation");
        AssertEqual(false, ReferenceEquals(oldVm, plugin.GetOrCreateSettingsViewModel()), "Replacement must publish a new ViewModel");
        AssertEqual(0, oldHttp.PostAsBytesCallCount + newHttp.PostAsBytesCallCount, "Neither context should request whole-buffer HTTP audio");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, oldHttp.GetUrls, "The old generation only fetched its startup balance");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, newHttp.GetUrls, "The new generation checks its own permissions");
    }

    internal static async Task PlayAudioUsesInitializationSnapshotAcrossReinitAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var oldLogger = new TestLogger();
        var (oldService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ScopedWithBilling,
            WalletUrl => """{"credit":"1.00"}""",
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        });
        var session = new StreamingSessionDouble { Handler = (_, _, token) => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        plugin.Init(CreateContext(settings: new Settings { ApiKey = AppliedKey, SelectedModel = "s2-pro" },
            httpService: oldService, logger: oldLogger));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var oldVm = plugin.GetOrCreateSettingsViewModel();
        var oldPlayback = plugin.PlayAudioAsync("snapshot test");
        await session.Entered.Task.WaitAsync(RegressionExecution.Timeout);
        var newSettings = new Settings { ApiKey = DraftKey, SelectedModel = "s2-pro" };
        var newLogger = new TestLogger();
        var creditEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCredit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (newService, newHttp) = TestHttpServiceProxy.Create();
        var creditRequests = 0;
        newHttp.GetAsyncHandler = (url, _, _) =>
        {
            if (url == SelfUrl) return Task.FromResult(ScopedWithBilling);
            if (url != WalletUrl) throw new InvalidOperationException("Unexpected startup GET");
            ++creditRequests; creditEntered.TrySetResult(); return releaseCredit.Task;
        };
        plugin.Init(CreateContext(settings: newSettings, httpService: newService, logger: newLogger));
        var newStartup = plugin.PendingStartupTask;
        var newVm = plugin.GetOrCreateSettingsViewModel();
        await creditEntered.Task.WaitAsync(RegressionExecution.Timeout);
        await StreamingEntrySuite.AssertCanceledAsync(oldPlayback);
        AssertEqual(AppliedKey, session.Request!.ApiKey, "Retired playback must retain its captured key");
        AssertEqual(false, oldVm.IsApiKeyInputLocked, "Old cancellation must release only its own key lock");
        AssertEqual(true, newVm.IsApiKeyInputLocked, "Old completion must not decrement the new startup lock");
        AssertEqual(1, creditRequests, "Retired playback must not refresh credit on the new initialization");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, oldHttp.GetUrls, "Cancelled playback must not add account requests");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, newHttp.GetUrls, "Only startup checks the replacement key");
        AssertEqual(false, oldLogger.Contains(AppliedKey), "Old logs must not disclose the old key");
        AssertEqual(false, newLogger.Contains(DraftKey), "New logs must not disclose the new key");
        releaseCredit.TrySetResult("{\"credit\":\"2.00\"}");
        await newStartup.WaitAsync(RegressionExecution.Timeout);
        await WaitUntilAsync(() => !newVm.IsApiKeyInputLocked, "new startup credit lock release");
        AssertEqual(true, oldLogger.Contains(LogLevel.Trace, "cancelled by Retired"), "The original generation reports cancellation");
        AssertEqual(false, newLogger.Contains("cancelled by Retired") || oldLogger.Contains("snapshot test"),
            "Keep the original cancellation on its own logger and omit private speech");
    }

    internal static async Task PlayAudioPreflightStopsBeforeRequestForMissingNetworkAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var snackbar = new TestSnackbar(); var logger = new TestLogger(); var session = new StreamingSessionDouble();
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        plugin.Init(CreateContext(snackbar: snackbar, settings: CreateTtsSettings("s2-pro"), logger: logger));
        await plugin.PlayAudioAsync("hello");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Network_Unavailable", snackbar.LastError, "Offline TTS must show its localized preflight error");
        AssertEqual(0, session.Calls, "Offline preflight must prevent session creation");
        AssertEqual(true, logger.Contains(LogLevel.Warning, "Network unavailable"), "Offline preflight remains a warning");
        AssertEqual(false, logger.Contains(AppliedKey), "Preflight logs must not include keys");
    }

    internal static async Task PlayAudioPreflightStopsBeforeRequestForEmptyAndMalformedKeysAsync()
    {
        foreach (var key in new[] { "", "ABC" })
        {
            using var network = OverrideNetworkAvailability(false);
            var snackbar = new TestSnackbar(); var session = new StreamingSessionDouble();
            using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
            plugin.Init(CreateContext(snackbar: snackbar, settings: new Settings { ApiKey = key }));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout); network.Set(true);
            await plugin.PlayAudioAsync("hello");
            AssertEqual(key.Length == 0 ? "STranslate_Plugin_Tts_FishAudio_ApiKey_Empty" : "STranslate_Plugin_Tts_FishAudio_ApiKey_InvalidFormat", snackbar.LastError, "Key preflight must retain its empty/malformed distinction");
            AssertEqual(0, session.Calls, "Invalid keys must never create a session");
        }
    }

    internal static async Task PermissionChecksGateSynthesisWithoutAProbeAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var rejected in new[] { false, true })
        {
            var settings = new Settings { ApiKey = AppliedKey, SelectedModel = FishAudioModelPolicy.S3ProModel };
            var snackbar = new TestSnackbar();
            var (service, http) = TestHttpServiceProxy.Create();
            http.GetAsyncHandler = (url, _, _) => url switch
            {
                SelfUrl when rejected => Task.FromException<string>(new HttpRequestException("Rejected", null, System.Net.HttpStatusCode.Unauthorized)),
                SelfUrl => Task.FromResult(BillingWithoutTts),
                _ => throw new InvalidOperationException("No additional route for a rejected key"),
            };
            var creations = 0;
            using var plugin = StreamingEntrySuite.CreatePlugin(() => { creations++; return new StreamingSessionDouble(); });
            plugin.Init(CreateContext(snackbar, settings, service));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(0, snackbar.ErrorCount, "Startup keeps missing access silent");
            await plugin.PlayAudioAsync("before settings opens");
            AssertEqual(0, creations, "Known missing speech access stops before creating the synthesis session");
            AssertEqual(rejected ? "STranslate_Plugin_Tts_FishAudio_ApiKey_Rejected"
                : "STranslate_Plugin_Tts_FishAudio_Validation_TtsRequired", snackbar.LastError,
                "Identify the confirmed reason without another request");
            var vm = plugin.GetOrCreateSettingsViewModel();
            AssertEqual(false, vm.IsApiKeyVerified || vm.HasValidationError || vm.ShowValidationSuccess,
                "Startup did not verify the key or publish manual feedback");
            AssertEqual(!rejected, vm.HasMissingPermissions, "Only a confirmed missing scope has an authorization remedy");
            await vm.RefreshCreditCommand.ExecuteAsync(null);
            AssertEnumerableEqual(new[] { SelfUrl }, http.GetUrls, "No wallet, voice or synthesis probe for a rejected key");

            http.GetAsyncHandler = (url, _, _) => url == SelfUrl
                ? Task.FromResult(TtsOnly) : throw new InvalidOperationException("Unexpected account request");
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(true, vm.IsApiKeyVerified && vm.IsBillingRestricted, "Only TTS is required for speech");
            AssertEqual(0, creations, "Even a successful check does not synthesize");
            await plugin.PlayAudioAsync("permitted");
            AssertEqual(1, creations, "A fresh effective speech grant restores playback");
            AssertEnumerableEqual(new[] { SelfUrl, SelfUrl, SelfUrl }, http.GetUrls, "TTS-only keys never trigger wallet requests");
        }
    }

    internal static async Task PermissionChangesDuringRetirementStopPendingSynthesisAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var (service, http) = TestHttpServiceProxy.Create();
        var snackbar = new TestSnackbar();
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new StreamingSessionDouble
        {
            Handler = async (_, _, token) =>
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                finally { cleanupStarted.TrySetResult(); await release.Task; }
            },
        };
        var creations = 0;
        using var plugin = StreamingEntrySuite.CreatePlugin(() => ++creations == 1 ? first : new StreamingSessionDouble());
        var settings = new Settings { ApiKey = AppliedKey, SelectedModel = FishAudioModelPolicy.S3ProModel };
        plugin.Init(CreateContext(snackbar, settings, service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        network.Set(true);
        var playing = plugin.PlayAudioAsync("previous");
        await first.Entered.Task.WaitAsync(RegressionExecution.Timeout);
        var pending = plugin.PlayAudioAsync("queued");
        try
        {
            await cleanupStarted.Task.WaitAsync(RegressionExecution.Timeout);
            http.GetResponseJson = BillingWithoutTts;
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(true, vm.IsValidationRejected, "The key check completed while the previous session was retiring");
            snackbar.Clear();
        }
        finally { release.TrySetResult(); }
        await StreamingEntrySuite.AssertCanceledAsync(playing);
        await pending.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, creations, "The queued session rechecks the shared generation before paid synthesis");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Validation_TtsRequired", snackbar.LastError,
            "The queued reading reports the newly confirmed restriction");
        AssertEqual(false, vm.IsApiKeyInputLocked, "A blocked queued request also releases its key activity");
        AssertEnumerableEqual(new[] { SelfUrl }, http.GetUrls, "The explicit check is the only account request");
    }

    internal static async Task SuccessfulPlaybackCannotRefreshAnEditedCredentialAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey, SelectedModel = FishAudioModelPolicy.S3ProModel };
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ScopedWithBilling,
            WalletUrl => """{"credit":"1.25"}""",
            _ => throw new InvalidOperationException("Unexpected account request"),
        });
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StreamingSessionDouble { Handler = (_, _, token) => finish.Task.WaitAsync(token) };
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        plugin.Init(CreateContext(settings: settings, httpService: service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        var playback = plugin.PlayAudioAsync("previous credential");
        try
        {
            await session.Entered.Task.WaitAsync(RegressionExecution.Timeout);
            vm.ApiKey = DraftKey;
            vm.ApiKey = AppliedKey;
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(true, vm.IsApiKeyVerified && !vm.IsBillingRestricted, "The edited credential has its own grant");
        }
        finally { finish.TrySetResult(); }
        await playback.WaitAsync(RegressionExecution.Timeout);
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl, SelfUrl }, http.GetUrls,
            "A successful reading may only refresh the credential generation that submitted it");
        AssertEqual("", vm.UserCredit, "The replacement key has no balance from the earlier reading");
    }

    internal static async Task LegacyFreeModelRequiresSuccessfulMigrationBeforePlaybackAsync()
    {
        const string legacyModel = "s2.1-pro-free";
        using var network = OverrideNetworkAvailability(false);
        var settings = new Settings { ApiKey = AppliedKey, SelectedModel = legacyModel, IsReadOnly = true };
        var snackbar = new TestSnackbar();
        var (service, http) = TestHttpServiceProxy.Create();
        var session = new StreamingSessionDouble();
        var sessionCreations = 0;
        using var plugin = StreamingEntrySuite.CreatePlugin(() =>
        {
            sessionCreations++;
            return session;
        });
        var context = CreateContext(snackbar: snackbar, settings: settings, httpService: service);
        var storage = (ContextProxy)(object)context;
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        network.Set(true);

        await plugin.PlayAudioAsync("offline model selection fixture");

        AssertEqual("STranslate_Plugin_Tts_FishAudio_Model_Unavailable", snackbar.LastWarning, "Playback with an unusable read-only selection is blocked");
        AssertEqual(0, storage.SaveCount, "Read-only settings are never written");
        AssertEqual(0, sessionCreations, "Unmigrated legacy IDs must never create a synthesis session");
        AssertEqual(0, http.GetCallCount + http.PostAsBytesCallCount, "The rejected playback must not issue an API request");

        // A writable replacement may migrate only when its generation commits.
        var writable = new Settings { ApiKey = AppliedKey, SelectedModel = "s1" };
        var replacement = CreateContext(snackbar: snackbar, settings: writable, httpService: service);
        var replacementStorage = (ContextProxy)(object)replacement;
        replacementStorage.OnSave = () => throw new InvalidOperationException("Expected model migration save failure");
        network.Set(false);
        var failed = false;
        try { plugin.Init(replacement); }
        catch (InvalidOperationException error) when (error.Message == "Expected model migration save failure") { failed = true; }
        AssertEqual(true, failed, "The original initialization save failure must remain observable");
        AssertEqual("s1", writable.SelectedModel, "A failed migration rolls back host storage");
        AssertEqual(legacyModel, plugin.GetOrCreateSettingsViewModel().SelectedModel, "A failed migration cannot publish its candidate");

        network.Set(true);
        await plugin.PlayAudioAsync("offline model selection fixture");
        AssertEqual(0, sessionCreations, "A failed migration must not enable playback");

        replacementStorage.OnSave = null;
        network.Set(false);
        plugin.Init(replacement);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        network.Set(true);
        AssertEqual(0, snackbar.InfoCount, "Startup validation never announces a model change");
        network.Set(false);
        plugin.Init(replacement);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(0, snackbar.InfoCount, "Reopening is also silent");
        network.Set(true);
        await plugin.PlayAudioAsync("offline model selection fixture");

        AssertEqual("s3-pro", writable.SelectedModel, "Successful migration persists the canonical ID");
        AssertEqual(1, sessionCreations, "One explicit request reaches the migrated model");
        AssertEqual(1, session.Calls, "An accepted playback must not retry");
        AssertEqual("s3-pro", session.Request!.Model, "Playback uses the exact migrated S3 model");
    }

    internal static async Task PlayAudioWithFormattedKeyStreamsWithoutCreditValidationAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var (service, http) = TestHttpServiceProxy.Create();
        var permission = ScopedWithoutBilling;
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => permission,
            WalletUrl => """{"credit":"4.56"}""",
            _ => throw new InvalidOperationException("Unexpected request during playback"),
        });
        var sessions = new List<StreamingSessionDouble>();
        using var plugin = StreamingEntrySuite.CreatePlugin(() =>
        {
            var session = new StreamingSessionDouble();
            sessions.Add(session);
            return session;
        });
        plugin.Init(CreateContext(settings: CreateTtsSettings("s2-pro"), httpService: service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        network.Set(true);
        await plugin.PlayAudioAsync("hello");
        AssertEqual(SelfUrl, http.GetUrls.Single(), "The first account check follows playback");
        AssertEqual(AppliedKey, sessions.Single().Request!.ApiKey, "The session must receive the full key unchanged");

        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsApiKeyVerified, "A key without billing access is still verified");
        await plugin.PlayAudioAsync("hello");
        AssertEnumerableEqual(Enumerable.Repeat(SelfUrl, 3), http.GetUrls, "Playback without a billing grant omits the wallet");

        permission = ScopedWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEnumerableEqual(Enumerable.Repeat(SelfUrl, 4), http.GetUrls, "Validation alone never reads the wallet");
        await plugin.PlayAudioAsync("hello");
        await WaitUntilAsync(() => vm.UserCredit == "4.56" && !vm.IsLoadingCredit, "permitted post-playback balance");
        AssertEnumerableEqual(Enumerable.Repeat(SelfUrl, 5).Append(WalletUrl), http.GetUrls, "A permitted playback adds exactly one wallet GET");

        vm.ApiKey = DraftKey;
        permission = ScopedWithoutBilling;
        await plugin.PlayAudioAsync("hello");
        AssertEqual(DraftKey, sessions.Last().Request!.ApiKey, "The edited key reaches the next speech request");
        AssertEqual(true, vm.IsApiKeyVerified && vm.NeedsBillingPermission, "The replacement key gets its own permissions");
        AssertEqual("", vm.UserCredit, "Changing credentials clears the previous balance");
        AssertEqual(7, http.GetCallCount, "The replacement key cannot inherit the previous grant");
        AssertEqual(4, sessions.Count, "Every explicit reading acquires one session");
        AssertEqual(true, sessions.All(s => s.Calls == 1 && s.DisposeCount == 1), "Each owned session submits once and retires");
    }

    internal static async Task SpeechRechecksAccessBeforeBalanceAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var (service, http) = TestHttpServiceProxy.Create();
        var response = ScopedWithBilling;
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url == SelfUrl ? response : """{"credit":"2"}""");
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        using var plugin = StreamingEntrySuite.CreatePlugin(() => new StreamingSessionDouble());
        // An assigned voice would also fetch its metadata at startup.
        plugin.Init(CreateContext(snackbar, new Settings { ApiKey = AppliedKey }, service, logger: logger));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        response = TtsOnly;
        await plugin.PlayAudioAsync("before the page exists");
        var vm = plugin.GetOrCreateSettingsViewModel();
        AssertEqual(true, vm.NeedsBillingPermission && vm.IsApiKeyVerified, "Attach the headless recheck instead of the startup grant");
        response = ScopedWithBilling;
        await plugin.PlayAudioAsync("restored");
        AssertEqual("2", vm.UserCredit, "A new grant permits one wallet read");
        response = "{}";
        await plugin.PlayAudioAsync("unknown");
        AssertEqual("2", vm.UserCredit, "No new balance on an inconclusive check");
        response = ScopedWithoutBilling;
        await plugin.PlayAudioAsync("revoked");
        AssertEqual(true, vm.NeedsBillingPermission && vm.UserCredit == "", "Revocation hides the prior balance");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl, SelfUrl, SelfUrl, WalletUrl, SelfUrl, SelfUrl },
            http.GetUrls, "Every completed reading checks before refreshing any balance");
        AssertEqual(0, snackbar.ErrorCount, "A background account failure cannot turn successful speech into an error");
        AssertEqual(true, logger.Contains(LogLevel.Debug, "[trigger:AfterSpeech] speech=True billing=False"),
            "Show why the wallet was skipped in diagnostic mode");
        AssertEqual(false, logger.Contains(AppliedKey) || logger.Contains("effective_scopes"), "No key or raw reply in logs");
    }

    internal static async Task ForbiddenSpeechRequiresExactScopeEvidenceAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        foreach (var (code, scopes, confirmed) in new[]
        {
            ("insufficient_scope", new[] { "tts:write" }, true),
            ("insufficient_scope", new[] { "billing:read" }, false),
            ("insufficient_scope", new[] { "tts:write", "tts:write" }, false),
            ("origin_not_allowed", new[] { "tts:write" }, false),
            ("insufficient_scope", Array.Empty<string>(), false),
        })
        {
            network.Set(false);
            var (service, http) = TestHttpServiceProxy.Create();
            http.GetResponseJson = confirmed ? BillingWithoutTts : ScopedWithBilling;
            using var response = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Forbidden);
            response.Headers.TryAddWithoutValidation("x-fish-error-code", code);
            response.Headers.TryAddWithoutValidation("x-fish-required-scope", scopes);
            var session = new StreamingSessionDouble
            {
                Handler = (_, _, _) =>
                {
                    SynthesisHttp.ValidateResponse(response, "mp3");
                    return Task.CompletedTask;
                },
            };
            var snackbar = new TestSnackbar();
            using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
            plugin.Init(CreateContext(snackbar, CreateTtsSettings("s2-pro"), service));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            var vm = plugin.GetOrCreateSettingsViewModel();
            network.Set(true);
            await plugin.PlayAudioAsync("forbidden");
            AssertEqual(confirmed ? FishAudioRequestPolicy.TtsRequiredKey : "STranslate_Plugin_Tts_FishAudio_Request_Forbidden",
                snackbar.LastError, "Only matching inference headers diagnose the original failure");
            AssertEqual(confirmed, vm.IsSpeechRestricted, "Current effective scopes update the account independently");
            AssertEqual(SelfUrl, http.GetUrls.Single(), "No balance request on failure");
            AssertEqual(1, session.Calls, "No speech retry");
        }
    }

    internal static async Task PlayAudioTimeoutShowsLocalizedErrorAndLogsAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var snackbar = new TestSnackbar(); var logger = new TestLogger();
        var session = new StreamingSessionDouble { Handler = (_, _, _) => throw new TimeoutException("request timed out") };
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        plugin.Init(CreateContext(snackbar: snackbar, settings: CreateTtsSettings("s2-pro"), logger: logger));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout); network.Set(true);
        await plugin.PlayAudioAsync("hello");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Request_Timeout", snackbar.LastError, "Streaming timeout must remain localized");
        AssertEqual(true, logger.Contains(LogLevel.Error, "TTS request failed"), "Timeout must be logged without transport details");
        AssertEqual(1, session.DisposeCount, "Failed sessions must be disposed");
    }
}
