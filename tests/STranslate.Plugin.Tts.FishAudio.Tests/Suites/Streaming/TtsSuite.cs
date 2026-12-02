using STranslate.Plugin.Tts.FishAudio.Configuration;
using Microsoft.Extensions.Logging;
using static AsyncTestWait;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static TestAssertions;

internal static class TtsSuite
{
    internal static async Task PlayAudioUsesOldInitializationWhileReinitLoadIsBlockedAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var oldSettings = CreateTtsSettings(FishAudioModelPolicy.S2ProModel);
        var (oldService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => Task.FromResult(url.Contains("/wallet/") ? "{\"credit\":\"1.00\"}" : throw new InvalidOperationException("Unexpected startup GET"));
        var session = new StreamingSessionDouble { Handler = (_, _, token) => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        plugin.Init(CreateContext(settings: oldSettings, httpService: oldService));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var oldVm = plugin.GetOrCreateSettingsViewModel();
        var newSettings = CreateTtsSettings(FishAudioModelPolicy.S1Model);
        newSettings.ApiKey = DraftKey;
        var (newService, newHttp) = TestHttpServiceProxy.Create();
        newHttp.GetAsyncHandler = (url, _, _) => Task.FromResult(url.Contains("/wallet/") ? "{\"credit\":\"2.00\"}" : throw new InvalidOperationException("Unexpected startup GET"));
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
    }

    internal static async Task PlayAudioUsesInitializationSnapshotAcrossReinitAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var oldLogger = new TestLogger();
        var (oldService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => Task.FromResult(url.Contains("/wallet/") ? "{\"credit\":\"1.00\"}" : throw new InvalidOperationException("Unexpected startup GET"));
        var session = new StreamingSessionDouble { Handler = (_, _, token) => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        plugin.Init(CreateContext(settings: CreateTtsSettings("s2-pro"), httpService: oldService, logger: oldLogger));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var oldVm = plugin.GetOrCreateSettingsViewModel();
        var oldPlayback = plugin.PlayAudioAsync("snapshot test");
        await session.Entered.Task.WaitAsync(RegressionExecution.Timeout);
        var newSettings = CreateTtsSettings("s2-pro"); newSettings.ApiKey = DraftKey;
        var newLogger = new TestLogger();
        var creditEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCredit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (newService, newHttp) = TestHttpServiceProxy.Create();
        var creditRequests = 0;
        newHttp.GetAsyncHandler = (url, _, _) =>
        {
            if (!url.Contains("/wallet/")) throw new InvalidOperationException("Unexpected startup GET");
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
        AssertEqual(1, oldHttp.GetUrls.Count(url => url.Contains("/wallet/")), "Cancelled playback must not add post-TTS credit work");
        AssertEqual(false, oldLogger.Contains(AppliedKey), "Old logs must not disclose the old key");
        AssertEqual(false, newLogger.Contains(DraftKey), "New logs must not disclose the new key");
        releaseCredit.TrySetResult("{\"credit\":\"2.00\"}");
        await newStartup.WaitAsync(RegressionExecution.Timeout);
        await WaitUntilAsync(() => !newVm.IsApiKeyInputLocked, "new startup credit lock release");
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

    internal static async Task RetiredModelBlocksPlaybackUntilExplicitReplacementAsync()
    {
        const string retiredModel = "s2.1-pro-free";
        using var network = OverrideNetworkAvailability(false);
        var settings = new Settings { ApiKey = AppliedKey, SelectedModel = retiredModel };
        var snackbar = new TestSnackbar();
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"credit":"1.00"}""";
        var session = new StreamingSessionDouble();
        var sessionCreations = 0;
        using var plugin = StreamingEntrySuite.CreatePlugin(() =>
        {
            sessionCreations++;
            return session;
        });
        var context = CreateContext(snackbar: snackbar, settings: settings, httpService: httpService);
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        network.Set(true);

        await plugin.PlayAudioAsync("offline model selection fixture");

        AssertEqual("STranslate_Plugin_Tts_FishAudio_Model_Retired", snackbar.LastWarning, "Playback needs a localized instruction to select a supported model");
        AssertEqual(0, sessionCreations, "The retired model must be rejected before creating even a replacement session");
        AssertEqual(0, http.GetCallCount + http.PostAsBytesCallCount, "A retired selection must not start a network request");
        AssertEqual(retiredModel, settings.SelectedModel, "Blocked playback must not replace the saved model");

        plugin.GetOrCreateSettingsViewModel().SelectedAvailableModel = "s2-pro";
        await plugin.PlayAudioAsync("offline model selection fixture");

        AssertEqual(1, sessionCreations, "An explicit supported choice enables one session");
        AssertEqual(1, session.Calls, "An accepted playback must not retry");
        AssertEqual("s2-pro", session.Request!.Model, "The session must use the exact explicitly selected model");
    }

    internal static async Task PlayAudioWithFormattedKeyStreamsWithoutCreditValidationAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var (service, http) = TestHttpServiceProxy.Create(); var session = new StreamingSessionDouble();
        using var plugin = StreamingEntrySuite.CreatePlugin(() => session);
        plugin.Init(CreateContext(settings: CreateTtsSettings("s2-pro"), httpService: service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout); network.Set(true);
        await plugin.PlayAudioAsync("hello");
        AssertEqual(0, http.GetCallCount, "TTS must not add synchronous credit validation");
        AssertEqual(1, session.Calls, "A formatted key must start one session");
        AssertEqual(AppliedKey, session.Request!.ApiKey, "The session must receive the full key unchanged");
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
