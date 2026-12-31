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
using static AsyncTestWait;
using static AccountRequestFixture;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class InitializationLifecycleSuite
{
    internal static Task ReinitializedSettingsViewUsesNewContextAndSettingsAsync() =>
        RunOnStaThreadAsync(async () =>
    {
        using var network = OverrideNetworkAvailability(true);
        var oldSettings = new Settings { ApiKey = AppliedKey };
        var releaseOldCredit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => url switch
        {
            SelfUrl => Task.FromResult(ScopedWithBilling),
            WalletUrl => releaseOldCredit.Task,
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        };
        var oldContext = CreateContext(settings: oldSettings, httpService: oldHttpService);
        var plugin = new Main();

        plugin.Init(oldContext);
        var oldStartupTask = plugin.PendingStartupTask;
        var settingsView = plugin.GetSettingUI();
        var oldViewModel = (SettingsViewModel)settingsView.DataContext;

        var newSettings = new Settings { ApiKey = DraftKey };
        var (newHttpService, newHttp) = TestHttpServiceProxy.Create();
        newHttp.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ScopedWithBilling,
            WalletUrl => "{\"credit\":\"78.90\"}",
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        });
        var newContext = CreateContext(settings: newSettings, httpService: newHttpService);
        var newContextProxy = (ContextProxy)(object)newContext;

        plugin.Init(newContext);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var newViewModel = plugin.GetOrCreateSettingsViewModel();
        var reusedSettingsView = plugin.GetSettingUI();

        AssertEqual(true, ReferenceEquals(settingsView, reusedSettingsView), "Reinitialization should reuse the existing SettingsView control");
        AssertEqual(false, ReferenceEquals(oldViewModel, newViewModel), "Reinitialization should replace the ViewModel that owns readonly context and settings dependencies");
        AssertEqual(true, ReferenceEquals(newViewModel, reusedSettingsView.DataContext), "The cached SettingsView should bind the replacement ViewModel");
        AssertEqual(DraftKey, newViewModel.ApiKey, "The replacement ViewModel should load the second Settings object");
        AssertEqual("78.90", newViewModel.UserCredit, "The replacement ViewModel should display the second initialization balance");
        AssertEqual(true, newViewModel.IsApiKeyVerified, "The published key owns its self check");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, newHttp.GetUrls, "The replacement checks the new key once");

        releaseOldCredit.SetResult("{\"credit\":\"99.99\"}");
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual("78.90", newViewModel.UserCredit, "The first initialization result should not overwrite the replacement ViewModel");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, oldHttp.GetUrls, "The previous wallet response remains isolated");

        const string editedNewKey = "ffffffffffffffffffffffffffffffff";
        newViewModel.ApiKey = editedNewKey;
        AssertEqual(editedNewKey, newSettings.ApiKey, "Replacement ViewModel edits should update the second Settings object");
        AssertEqual(AppliedKey, oldSettings.ApiKey, "Replacement ViewModel edits should not mutate the first Settings object");
        AssertEqual(1, newContextProxy.SaveCount, "Replacement ViewModel edits should save through the second Context");
    });

    internal static async Task ReinitializationRetiresOldViewModelWithoutSavingSharedBackingStoreAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var backingStore = new SharedSettingsBackingStore(new Settings
        {
            ApiKey = AppliedKey,
            SelectedModel = FishAudioModelPolicy.S2ProModel,
        });
        var oldContext = CreateContext();
        var oldContextProxy = (ContextProxy)(object)oldContext;
        oldContextProxy.LoadSettings = backingStore.Load;
        oldContextProxy.SaveSettings = backingStore.Save;
        var plugin = new Main();

        plugin.Init(oldContext);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        _ = plugin.GetOrCreateSettingsViewModel();

        backingStore.Replace(new Settings
        {
            ApiKey = DraftKey,
            SelectedModel = FishAudioModelPolicy.Drama3Model,
        });
        var newContext = CreateContext();
        var newContextProxy = (ContextProxy)(object)newContext;
        newContextProxy.LoadSettings = backingStore.Load;
        newContextProxy.SaveSettings = backingStore.Save;

        plugin.Init(newContext);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var newViewModel = plugin.GetOrCreateSettingsViewModel();
        var finalSnapshot = backingStore.Load();

        AssertEqual(DraftKey, newViewModel.ApiKey, "The replacement ViewModel should use the latest shared backing-store settings");
        AssertEqual(DraftKey, finalSnapshot.ApiKey, "Retiring the old ViewModel should not overwrite the replacement backing-store snapshot");
        AssertEqual(0, oldContextProxy.SaveCount, "Retiring an already auto-saved ViewModel should not issue a redundant host save");
    }

    internal static async Task StartupSettingsSaveWinsBeforeFailedReplacementTransitionAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { VoiceId = "fedcba9876543210fedcba9876543210", CachedVoice = new() { Title = "Old Voice" } };
        var releaseOldVoiceResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var revisionPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRevision = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacementGenerationDeclared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseReplacementGeneration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (_, _, _) => releaseOldVoiceResponse.Task;
        var oldContext = CreateContext(settings: settings, httpService: oldHttpService);
        var oldContextProxy = (ContextProxy)(object)oldContext;
        var plugin = new Main(
            (viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
                new SettingsViewModel(
                    viewModelContext,
                    viewModelSettings,
                    clearCoverImageCacheAsync: null,
                    clearCoverImageCacheTimeout: null,
                    startupCreditRefreshCycle: startupCreditRefreshCycle,
                    settingsWriteLease: settingsWriteLease),
            startupSettingsRevisionPublished: () =>
            {
                revisionPublished.TrySetResult();
                releaseRevision.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            },
            initializationGenerationDeclared: generation =>
            {
                if (generation != 2)
                    return;

                replacementGenerationDeclared.TrySetResult();
                releaseReplacementGeneration.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            });

        plugin.Init(oldContext);
        var oldStartupTask = plugin.PendingStartupTask;
        var oldViewModel = plugin.GetOrCreateSettingsViewModel();
        releaseOldVoiceResponse.SetResult("""{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""");
        await revisionPublished.Task.WaitAsync(RegressionExecution.Timeout);

        var failedContext = CreateContext();
        ((ContextProxy)(object)failedContext).LoadSettings = () =>
            throw new InvalidOperationException("failed replacement transition");
        var replacementFailed = false;
        var replacementTask = Task.Run(() =>
        {
            try
            {
                plugin.Init(failedContext);
            }
            catch (InvalidOperationException ex) when (ex.Message == "failed replacement transition")
            {
                replacementFailed = true;
            }
        });
        await replacementGenerationDeclared.Task.WaitAsync(RegressionExecution.Timeout);

        releaseRevision.SetResult();
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(1, oldContextProxy.SaveCount, "Startup settings Save should complete when it wins the transition gate before replacement Load");
        AssertEqual("Fresh Voice", oldViewModel.CachedVoiceTitle, "The winning startup save should apply its metadata to the old ViewModel");

        releaseReplacementGeneration.SetResult();
        await replacementTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, replacementFailed, "The later replacement Load failure should remain observable");
    }

    internal static void FailedSameInstanceNormalizationRestoresOldStateAndBackingStore()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = new Settings { SelectedModel = "s2.1-pro", Latency = "normal" };
        var backingStore = new SharedSettingsBackingStore(settings);
        var context = CreateContext(settings: settings);
        var contextProxy = (ContextProxy)(object)context;
        contextProxy.SaveSettings = backingStore.Save;
        var factoryCallCount = 0;
        var plugin = new Main((viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
        {
            factoryCallCount++;
            if (factoryCallCount == 2)
                throw new InvalidOperationException("failed normalized replacement factory");

            return new SettingsViewModel(
                viewModelContext,
                viewModelSettings,
                clearCoverImageCacheAsync: null,
                clearCoverImageCacheTimeout: null,
                startupCreditRefreshCycle: startupCreditRefreshCycle,
                settingsWriteLease: settingsWriteLease);
        });

        plugin.Init(context);
        var oldViewModel = plugin.GetOrCreateSettingsViewModel();
        settings.SelectedModel = "s2.1-pro-free";
        settings.Latency = "invalid-replacement-latency";
        var factoryFailed = false;
        try
        {
            plugin.Init(context);
        }
        catch (InvalidOperationException ex) when (ex.Message == "failed normalized replacement factory")
        {
            factoryFailed = true;
        }

        AssertEqual(true, factoryFailed, "The normalized replacement factory failure should remain observable");
        AssertEqual("s2.1-pro-free", settings.SelectedModel, "Failed replacement normalization should not mutate the host-owned old Settings instance");
        AssertEqual("s2.1-pro", oldViewModel.SelectedModel, "Failed replacement normalization should preserve the old ViewModel model");
        AssertEqual("s2.1-pro", backingStore.Load().SelectedModel, "Failed replacement normalization should not canonical-save over the backing store");
        AssertEqual("invalid-replacement-latency", settings.Latency, "A prepared candidate must not normalize its host-owned settings before commit");
        AssertEqual("normal", oldViewModel.SelectedLatency, "The failed replacement must preserve the published latency");
        AssertEqual("normal", backingStore.Load().Latency, "The failed replacement must preserve the saved latency");
        AssertEqual(0, contextProxy.SaveCount, "Failed replacement normalization should not reach the host save boundary");
    }

    internal static async Task SettingsViewModelCreationWaitsForReplacementCommitAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var plugin = new Main();
        plugin.Init(
            CreateContext(settings: new Settings { SelectedModel = FishAudioModelPolicy.S2ProModel }));

        var replacementCommitStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseReplacementCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacementContext = CreateContext(settings: new Settings
        {
            SelectedModel = "invalid-replacement-model",
        });
        var replacementContextProxy = (ContextProxy)(object)replacementContext;
        replacementContextProxy.OnSave = () =>
        {
            replacementCommitStarted.TrySetResult();
            releaseReplacementCommit.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
        };

        var reinitializeTask = Task.Run(() =>
            plugin.Init(replacementContext));
        await replacementCommitStarted.Task.WaitAsync(RegressionExecution.Timeout);

        var viewModelTask = Task.Run(plugin.GetOrCreateSettingsViewModel);
        var viewModelPublishedBeforeCommit = ReferenceEquals(
            await Task.WhenAny(viewModelTask, Task.Delay(TimeSpan.FromMilliseconds(500))),
            viewModelTask);

        releaseReplacementCommit.SetResult();
        await reinitializeTask.WaitAsync(RegressionExecution.Timeout);
        var viewModel = await viewModelTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(false, viewModelPublishedBeforeCommit, "Settings ViewModel publication should wait for an in-flight replacement commit");
        AssertEqual("s3-pro", viewModel.SelectedModel, "The waiting settings ViewModel request should bind the validated replacement state");
        AssertEqual(1, replacementContextProxy.SaveCount, "Replacement normalization should canonical-save exactly once");
    }

    internal static void SameSettingsInstanceSeparatesOldAndNewViewModelWriteLeases()
    {
        var settings = new Settings { ApiKey = AppliedKey };
        var context = CreateContext(settings: settings);
        var contextProxy = (ContextProxy)(object)context;
        var firstSettings = SettingsStore.Load(
            context,
            out var firstWriteLease);
        var oldViewModel = new SettingsViewModel(
            context,
            firstSettings,
            clearCoverImageCacheAsync: null,
            clearCoverImageCacheTimeout: null,
            settingsWriteLease: firstWriteLease);

        SettingsStore.Retire(firstSettings, firstWriteLease);
        var secondSettings = SettingsStore.Load(
            context,
            out var secondWriteLease);
        var newViewModel = new SettingsViewModel(
            context,
            secondSettings,
            clearCoverImageCacheAsync: null,
            clearCoverImageCacheTimeout: null,
            settingsWriteLease: secondWriteLease);

        oldViewModel.ApiKey = "ffffffffffffffffffffffffffffffff";
        AssertEqual(0, contextProxy.SaveCount, "An old ViewModel lease should not save after the same Settings instance receives a new lease");
        AssertEqual(AppliedKey, settings.ApiKey, "An old ViewModel lease should not mutate a Settings instance now owned by the replacement lease");

        newViewModel.ApiKey = DraftKey;
        AssertEqual(1, contextProxy.SaveCount, "The replacement ViewModel lease should save the reused Settings instance");
        AssertEqual(DraftKey, settings.ApiKey, "The current ViewModel should retain write ownership of a reused Settings instance");
    }

    internal static async Task FailedReinitializationRestoresOldViewModelWriteLeaseAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var backingStore = new SharedSettingsBackingStore(new Settings { ApiKey = AppliedKey });
        var oldContext = CreateContext();
        var oldContextProxy = (ContextProxy)(object)oldContext;
        oldContextProxy.LoadSettings = backingStore.Load;
        oldContextProxy.SaveSettings = backingStore.Save;
        var plugin = new Main();

        plugin.Init(oldContext);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var oldViewModel = plugin.GetOrCreateSettingsViewModel();
        var failedLoadContext = CreateContext();
        ((ContextProxy)(object)failedLoadContext).LoadSettings = () =>
            throw new InvalidOperationException("blocked replacement load");

        var loadFailed = false;
        try
        {
            plugin.Init(failedLoadContext);
        }
        catch (InvalidOperationException ex) when (ex.Message == "blocked replacement load")
        {
            loadFailed = true;
        }

        AssertEqual(true, loadFailed, "The replacement load failure should remain observable");
        oldViewModel.ApiKey = DraftKey;
        AssertEqual(1, oldContextProxy.SaveCount, "A failed replacement Load should restore the old ViewModel write lease");
        AssertEqual(DraftKey, backingStore.Load().ApiKey, "The restored old lease should persist edits after a failed replacement Load");

        var factoryCallCount = 0;
        var factoryContext = CreateContext(settings: new Settings { ApiKey = AppliedKey });
        var factoryContextProxy = (ContextProxy)(object)factoryContext;
        var factoryPlugin = new Main((viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
        {
            factoryCallCount++;
            if (factoryCallCount == 2)
                throw new InvalidOperationException("blocked replacement factory");

            return new SettingsViewModel(
                viewModelContext,
                viewModelSettings,
                clearCoverImageCacheAsync: null,
                clearCoverImageCacheTimeout: null,
                startupCreditRefreshCycle: startupCreditRefreshCycle,
                settingsWriteLease: settingsWriteLease);
        });
        factoryPlugin.Init(factoryContext);
        var factoryOldViewModel = factoryPlugin.GetOrCreateSettingsViewModel();

        var factoryFailed = false;
        try
        {
            factoryPlugin.Init(CreateContext(settings: new Settings { ApiKey = DraftKey }));
        }
        catch (InvalidOperationException ex) when (ex.Message == "blocked replacement factory")
        {
            factoryFailed = true;
        }

        AssertEqual(true, factoryFailed, "The replacement ViewModel factory failure should remain observable");
        factoryOldViewModel.ApiKey = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        AssertEqual(1, factoryContextProxy.SaveCount, "A failed replacement ViewModel construction should restore the old write lease");
    }

    internal static void DisposeRetiresSettingsWriteLease()
    {
        using var network = OverrideNetworkAvailability(false);
        Settings? runtimeSettings = null;
        var plugin = new Main((context, settings, settingsWriteLease, startupCreditRefreshCycle) =>
        {
            runtimeSettings = settings;
            return new SettingsViewModel(
                context,
                settings,
                clearCoverImageCacheAsync: null,
                clearCoverImageCacheTimeout: null,
                startupCreditRefreshCycle: startupCreditRefreshCycle,
                settingsWriteLease: settingsWriteLease);
        });
        plugin.Init(
            CreateContext(settings: new Settings { ApiKey = AppliedKey }));
        _ = plugin.GetOrCreateSettingsViewModel();

        AssertEqual(true, runtimeSettings?.ActiveWriteLease != 0, "Initialization should grant the detached runtime Settings a write lease");
        plugin.Dispose();
        AssertEqual(0L, runtimeSettings?.ActiveWriteLease, "Dispose should retire the detached runtime Settings write lease");
    }

    internal static async Task OvertakenInitializationSkipsSettingsLoadAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var staleGenerationDeclared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStaleGeneration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var plugin = new Main(
            (_, _, _, _) => throw new InvalidOperationException("This test should not construct a settings ViewModel."),
            initializationGenerationDeclared: generation =>
            {
                if (generation != 2)
                    return;

                staleGenerationDeclared.TrySetResult();
                releaseStaleGeneration.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            });
        plugin.Init(CreateContext(settings: new Settings { ApiKey = AppliedKey }));

        var staleContext = CreateContext(settings: new Settings
        {
            ApiKey = "ffffffffffffffffffffffffffffffff",
            SelectedModel = "obsolete-model",
        });
        var staleContextProxy = (ContextProxy)(object)staleContext;
        var staleInitializationTask = Task.Run(() =>
            plugin.Init(staleContext));
        await staleGenerationDeclared.Task.WaitAsync(RegressionExecution.Timeout);

        var currentSettings = new Settings { ApiKey = DraftKey };
        var currentContext = CreateContext(settings: currentSettings);
        plugin.Init(currentContext);
        releaseStaleGeneration.SetResult();
        await staleInitializationTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(0, staleContextProxy.LoadCount, "An overtaken initialization should not call SettingsStore.Load");
        AssertEqual(0, staleContextProxy.SaveCount, "An overtaken initialization should not canonical-save stale settings");
        AssertEqual(DraftKey, ((ContextProxy)(object)currentContext).Settings.ApiKey, "The newest initialization should remain current");
    }

    internal static async Task ReinitializationWaitsForInFlightViewModelSaveAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var backingStore = new SharedSettingsBackingStore(new Settings { ApiKey = AppliedKey });
        var oldSaveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldContext = CreateContext();
        var oldContextProxy = (ContextProxy)(object)oldContext;
        oldContextProxy.LoadSettings = backingStore.Load;
        oldContextProxy.SaveSettings = settings =>
        {
            oldSaveStarted.TrySetResult();
            releaseOldSave.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            backingStore.Save(settings);
        };
        var plugin = new Main();

        plugin.Init(oldContext);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var oldViewModel = plugin.GetOrCreateSettingsViewModel();
        var oldEditTask = Task.Run(() => oldViewModel.ApiKey = DraftKey);
        await oldSaveStarted.Task.WaitAsync(RegressionExecution.Timeout);

        var replacementLoadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var newContext = CreateContext();
        var newContextProxy = (ContextProxy)(object)newContext;
        newContextProxy.LoadSettings = () =>
        {
            replacementLoadStarted.TrySetResult();
            return backingStore.Load();
        };
        newContextProxy.SaveSettings = backingStore.Save;
        var reinitializeTask = Task.Run(() =>
            plugin.Init(newContext));
        var loadStartedBeforeOldSaveCompleted = ReferenceEquals(
            await Task.WhenAny(replacementLoadStarted.Task, Task.Delay(TimeSpan.FromMilliseconds(500))),
            replacementLoadStarted.Task);

        releaseOldSave.SetResult();
        await oldEditTask.WaitAsync(RegressionExecution.Timeout);
        await reinitializeTask.WaitAsync(RegressionExecution.Timeout);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var newViewModel = plugin.GetOrCreateSettingsViewModel();

        AssertEqual(false, loadStartedBeforeOldSaveCompleted, "Replacement Load should wait for an in-flight old ViewModel save to finish");
        AssertEqual(DraftKey, newViewModel.ApiKey, "Replacement Load should observe the completed old ViewModel save");
        AssertEqual(DraftKey, backingStore.Load().ApiKey, "The serialized old save and replacement Load should leave backing storage consistent");
    }

    internal static async Task LegacyFreeModelMigratesWithoutAStartupTimeRequestAsync()
    {
        const string nextModel = "s3-pro";
        using var network = OverrideNetworkAvailability(true);
        var settings = JsonSerializer.Deserialize<Settings>("""
            {"SchemaVersion":2,"SelectedModel":"s2.1-pro-free"}
            """)!;
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (_, _, _) => Task.FromResult("""{"dateTime":"2026-12-02T00:00:00Z"}""");
        var context = CreateContext(settings: settings, httpService: httpService);
        using var plugin = new Main();

        plugin.Init(context, new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(nextModel, settings.SelectedModel, "Startup must apply the default to an unsupported model after migration");
        AssertEqual(1, ((ContextProxy)(object)context).SaveCount, "Migration must persist once");
        AssertEqual(nextModel, plugin.GetOrCreateSettingsViewModel().SelectedModel, "The view model must reflect the committed migration");
        AssertEqual(0, http.GetCallCount, "Startup with no selected voice or API key must not issue a time lookup");
    }

    internal static void MainInitNormalizesStructuredSettingsWithoutClearingKeys()
    {
        var settings = new Settings
        {
            ApiKey = "ABC",
            VoiceId = "not-a-voice-id",
            SelectedModel = "s2.1-pro-free",
            Latency = "turbo",
            Mp3Bitrate = 999,
            Speed = 10,
            Volume = -100,
            Temperature = 8,
            TopP = -2,
        };
        var context = CreateContext(settings: settings);
        var proxy = (ContextProxy)(object)context;
        var plugin = new Main();

        plugin.Init(context);

        AssertEqual("ABC", settings.ApiKey, "Startup normalization should not clear malformed API Key text");
        AssertEqual("not-a-voice-id", settings.VoiceId, "Startup normalization should not clear malformed Voice ID text");
        AssertEqual("s3-pro", settings.SelectedModel, "An invalid model should normalize to the default alongside other settings");
        AssertEqual("balanced", settings.Latency, "Invalid latency should normalize to default");
        AssertEqual(128, settings.Mp3Bitrate, "Invalid MP3 bitrate should normalize to default");
        AssertEqual(1.0, settings.Speed, "Invalid speed should normalize to default");
        AssertEqual(0.0, settings.Volume, "Invalid volume should normalize to default");
        AssertEqual(0.7, settings.Temperature, "Invalid temperature should normalize to default");
        AssertEqual(0.7, settings.TopP, "Invalid top_p should normalize to default");
        AssertEqual(1, proxy.SaveCount, "Startup normalization should save corrected settings once");
    }

    internal static async Task StartupRefreshSelectedVoiceMetadataAsync()
    {
        foreach (var apiKey in new[] { "configured-startup-key", "", " \t" })
        {
            using var network = OverrideNetworkAvailability(true);
            var settings = new Settings
            {
                ApiKey = apiKey,
                VoiceId = "fedcba9876543210fedcba9876543210",
                CachedVoice = new CachedVoiceInfo { Title = "Old", CoverImage = "old" },
            };
            var (httpService, http) = TestHttpServiceProxy.Create();
            http.GetResponseJson = "{\"_id\":\"fedcba9876543210fedcba9876543210\",\"title\":\"Fresh Voice\",\"description\":\"Fresh description\",\"cover_image\":\"fresh-cover\",\"samples\":[{\"audio\":\"https://audio.example/fresh.mp3\"}],\"task_count\":42,\"author\":{\"nickname\":\"Fresh Author\"}}";
            var context = CreateContext(settings: settings, httpService: httpService);
            var proxy = (ContextProxy)(object)context;
            var plugin = new Main();

            plugin.Init(context);
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

            AssertEqual(true, http.LastGetUrl?.Contains("/model/fedcba9876543210fedcba9876543210", StringComparison.Ordinal), "Startup refresh should call Get Model for the selected voice");
            var headers = AssertHeaders(http.LastGetOptions, "Startup voice refresh should send Authorization headers");
            AssertEqual($"Bearer {(string.IsNullOrWhiteSpace(apiKey) ? "dummy" : apiKey)}", headers["Authorization"], "Startup voice refresh should use the configured key without TTS validation");
            AssertEqual("Fresh Voice", settings.CachedVoice?.Title, "Startup voice refresh should update cached voice title");
            AssertEqual("Fresh description", settings.CachedVoice?.Description, "Startup voice refresh should update cached voice description");
            AssertEqual("fresh-cover", settings.CachedVoice?.CoverImage, "Startup voice refresh should update cached voice image");
            AssertEqual("Fresh Author", settings.CachedVoice?.AuthorName, "Startup voice refresh should update cached voice author");
            AssertEqual(42, settings.CachedVoice?.TaskCount, "Startup voice refresh should update cached voice task count");
            AssertEqual("https://audio.example/fresh.mp3", settings.CachedVoice?.SampleAudioUrl, "Startup voice refresh should update cached sample URL");
            AssertEqual(1, proxy.SaveCount, "Successful startup voice refresh should save updated cached voice");

            network.Set(false);
            settings = new Settings
            {
                VoiceId = "0123456789abcdef0123456789abcdef",
                CachedVoice = new CachedVoiceInfo { Title = "Keep" },
            };
            (httpService, http) = TestHttpServiceProxy.Create();
            plugin = new Main();
            plugin.Init(CreateContext(settings: settings, httpService: httpService));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

            AssertEqual(0, http.GetCallCount, "Startup voice refresh should skip server call when offline");
            AssertEqual("Keep", settings.CachedVoice?.Title, "Skipped startup voice refresh should preserve cached voice");
        }
    }

    internal static async Task StartupMetadataRejectsChangedCredentialsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var returnToOriginal in new[] { false, true })
        {
            var settings = new Settings { ApiKey = "first-startup-account", VoiceId = "fedcba9876543210fedcba9876543210",
                CachedVoice = new() { Title = "Retained startup snapshot" } };
            var (service, http) = TestHttpServiceProxy.Create();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (url, _, _) =>
            {

                started.TrySetResult();
                return response.Task;
            };
            Settings? runtime = null;
            using var plugin = new Main((context, candidate, lease, cycle) =>
            {
                runtime = candidate;
                return new SettingsViewModel(context, candidate, null, null, startupCreditRefreshCycle: cycle, settingsWriteLease: lease);
            });
            var context = CreateContext(settings: settings, httpService: service);
            plugin.Init(context);
            var view = plugin.GetOrCreateSettingsViewModel();
            await started.Task.WaitAsync(RegressionExecution.Timeout);
            view.ApiKey = "next-startup-account";
            if (returnToOriginal) view.ApiKey = "first-startup-account";
            var saves = ((ContextProxy)(object)context).SaveCount;
            response.SetResult("{\"_id\":\"fedcba9876543210fedcba9876543210\",\"title\":\"Late private voice\"}");
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            AssertEqual("Retained startup snapshot", runtime!.CachedVoice?.Title, "Startup cannot overwrite retained metadata captured under a replaced credential identity, including A to B to A");
            AssertEqual("Retained startup snapshot", view.CachedVoiceTitle, "Late startup metadata cannot alter the preserved selected display");
            AssertEqual(saves, ((ContextProxy)(object)context).SaveCount, "Late startup metadata cannot write storage after any accepted credential change");
        }
    }

    internal static async Task StartupVoiceUiApplyRechecksExpectedVoiceIdAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        const string requestedVoiceId = "fedcba9876543210fedcba9876543210";
        const string replacementVoiceId = "0123456789abcdef0123456789abcdef";
        var backingStore = new SharedSettingsBackingStore(new Settings
        {
            VoiceId = requestedVoiceId,
            SelectedModel = FishAudioModelPolicy.S2ProModel,
            CachedVoice = new CachedVoiceInfo { Title = "Voice A (old)" },
        });
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startupVoiceSaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queuedUiApply = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) =>
        {


            requestStarted.TrySetResult();
            return releaseResponse.Task;
        };
        var context = CreateContext(httpService: httpService);
        var contextProxy = (ContextProxy)(object)context;
        contextProxy.LoadSettings = backingStore.Load;
        contextProxy.SaveSettings = backingStore.Save;
        contextProxy.OnSave = () => startupVoiceSaved.TrySetResult();
        Settings? runtimeSettings = null;
        var plugin = new Main((viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
        {
            runtimeSettings = viewModelSettings;
            return new SettingsViewModel(
                viewModelContext,
                viewModelSettings,
                clearCoverImageCacheAsync: null,
                clearCoverImageCacheTimeout: null,
                startupCreditRefreshCycle: startupCreditRefreshCycle,
                settingsWriteLease: settingsWriteLease);
        });

        plugin.Init(context);
        var viewModel = plugin.GetOrCreateSettingsViewModel();
        await requestStarted.Task.WaitAsync(RegressionExecution.Timeout);
        SettingsViewModel.UiThreadInvokerOverride = action => queuedUiApply.TrySetResult(action);
        try
        {
            releaseResponse.SetResult($$"""
                {"_id":"{{requestedVoiceId}}","title":"Voice A (fresh)","description":"fresh response","cover_image":"","samples":[{"audio":"https://audio.example/voice-a.mp3"}],"task_count":1}
                """);
            await startupVoiceSaved.Task.WaitAsync(RegressionExecution.Timeout);
            var applyStartupVoiceToUi = await queuedUiApply.Task.WaitAsync(RegressionExecution.Timeout);

            var replacementCard = new VoiceSearchItem
            {
                Id = replacementVoiceId,
                Title = "Voice B",
                Description = "Replacement voice",
                SampleAudioUrl = "https://audio.example/voice-b.mp3",
            };
            viewModel.SearchResults = [replacementCard];
            viewModel.SelectVoiceCommand.Execute(replacementCard);
            applyStartupVoiceToUi();
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        }
        finally
        {
            SettingsViewModel.UiThreadInvokerOverride = null;
        }

        var persistedSettings = backingStore.Load();
        AssertEqual(2, contextProxy.SaveCount, "The final startup UI apply should not issue another save after the user selects another voice");
        AssertEqual(replacementVoiceId, runtimeSettings?.VoiceId, "The final startup UI apply should preserve the runtime replacement Voice ID");
        AssertEqual("Voice B", runtimeSettings?.CachedVoice?.Title, "The final startup UI apply should preserve runtime replacement metadata");
        AssertEqual(replacementVoiceId, persistedSettings.VoiceId, "The final startup UI apply should preserve the persisted replacement Voice ID");
        AssertEqual("Voice B", persistedSettings.CachedVoice?.Title, "The final startup UI apply should preserve persisted replacement metadata");
        AssertEqual(replacementVoiceId, viewModel.VoiceId, "The final startup UI apply should preserve the visible replacement Voice ID");
        AssertEqual("Voice B", viewModel.CachedVoiceTitle, "The final startup UI apply should preserve visible replacement metadata");
    }

    internal static async Task DelayedStartupVoiceRefreshDoesNotRestoreClearedVoiceAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        const string requestedVoiceId = "fedcba9876543210fedcba9876543210";
        var backingStore = new SharedSettingsBackingStore(new Settings
        {
            VoiceId = requestedVoiceId,
            SelectedModel = FishAudioModelPolicy.S2ProModel,
            CachedVoice = new CachedVoiceInfo { Title = "Voice A (old)" },
        });
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) =>
        {


            requestStarted.TrySetResult();
            return releaseResponse.Task;
        };
        var context = CreateContext(httpService: httpService);
        var contextProxy = (ContextProxy)(object)context;
        contextProxy.LoadSettings = backingStore.Load;
        contextProxy.SaveSettings = backingStore.Save;
        Settings? runtimeSettings = null;
        var plugin = new Main((viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
        {
            runtimeSettings = viewModelSettings;
            return new SettingsViewModel(
                viewModelContext,
                viewModelSettings,
                clearCoverImageCacheAsync: null,
                clearCoverImageCacheTimeout: null,
                startupCreditRefreshCycle: startupCreditRefreshCycle,
                settingsWriteLease: settingsWriteLease);
        });

        plugin.Init(context);
        var viewModel = plugin.GetOrCreateSettingsViewModel();
        await requestStarted.Task.WaitAsync(RegressionExecution.Timeout);
        viewModel.ClearVoiceCommand.Execute(null);

        releaseResponse.SetResult($$"""
            {"_id":"{{requestedVoiceId}}","title":"Voice A (fresh)","description":"stale response","cover_image":"","samples":[{"audio":"https://audio.example/voice-a.mp3"}],"task_count":1}
            """);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var persistedSettings = backingStore.Load();

        AssertEqual(1, contextProxy.SaveCount, "A delayed startup response should not save after the user clears the selected voice");
        AssertEqual("", runtimeSettings?.VoiceId, "A delayed startup response should preserve the cleared runtime Voice ID");
        AssertEqual(null, runtimeSettings?.CachedVoice, "A delayed startup response should preserve cleared runtime metadata");
        AssertEqual("", contextProxy.Settings.VoiceId, "A delayed startup response should preserve the cleared host-owned Voice ID");
        AssertEqual(null, contextProxy.Settings.CachedVoice, "A delayed startup response should preserve cleared host-owned metadata");
        AssertEqual("", persistedSettings.VoiceId, "A delayed startup response should preserve the cleared persisted Voice ID");
        AssertEqual(null, persistedSettings.CachedVoice, "A delayed startup response should preserve cleared persisted metadata");
        AssertEqual("", viewModel.VoiceId, "A delayed startup response should preserve the visible cleared Voice ID");
        AssertEqual(null, viewModel.CachedVoiceTitle, "A delayed startup response should preserve cleared visible metadata");
    }

    internal static async Task DelayedStartupVoiceRefreshDoesNotOverwriteNewSelectionAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        const string requestedVoiceId = "fedcba9876543210fedcba9876543210";
        const string replacementVoiceId = "0123456789abcdef0123456789abcdef";
        var backingStore = new SharedSettingsBackingStore(new Settings
        {
            VoiceId = requestedVoiceId,
            SelectedModel = FishAudioModelPolicy.S2ProModel,
            CachedVoice = new CachedVoiceInfo { Title = "Voice A (old)" },
        });
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) =>
        {


            requestStarted.TrySetResult();
            return releaseResponse.Task;
        };
        var context = CreateContext(httpService: httpService);
        var contextProxy = (ContextProxy)(object)context;
        contextProxy.LoadSettings = backingStore.Load;
        contextProxy.SaveSettings = backingStore.Save;
        Settings? runtimeSettings = null;
        var plugin = new Main((viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
        {
            runtimeSettings = viewModelSettings;
            return new SettingsViewModel(
                viewModelContext,
                viewModelSettings,
                clearCoverImageCacheAsync: null,
                clearCoverImageCacheTimeout: null,
                startupCreditRefreshCycle: startupCreditRefreshCycle,
                settingsWriteLease: settingsWriteLease);
        });

        plugin.Init(context);
        var viewModel = plugin.GetOrCreateSettingsViewModel();
        await requestStarted.Task.WaitAsync(RegressionExecution.Timeout);
        var replacementCard = new VoiceSearchItem
        {
            Id = replacementVoiceId,
            Title = "Voice B",
            Description = "Replacement voice",
            SampleAudioUrl = "https://audio.example/voice-b.mp3",
        };
        viewModel.SearchResults = [replacementCard];
        viewModel.SelectVoiceCommand.Execute(replacementCard);

        releaseResponse.SetResult($$"""
            {"_id":"{{requestedVoiceId}}","title":"Voice A (fresh)","description":"stale response","cover_image":"","samples":[{"audio":"https://audio.example/voice-a.mp3"}],"task_count":1}
            """);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var persistedSettings = backingStore.Load();

        AssertEqual(1, contextProxy.SaveCount, "A delayed startup response should not save after the user selects another voice");
        AssertEqual(replacementVoiceId, runtimeSettings?.VoiceId, "A delayed startup response should preserve the runtime replacement Voice ID");
        AssertEqual("Voice B", runtimeSettings?.CachedVoice?.Title, "A delayed startup response should preserve runtime replacement metadata");
        AssertEqual(replacementVoiceId, contextProxy.Settings.VoiceId, "A delayed startup response should preserve the host-owned replacement Voice ID");
        AssertEqual("Voice B", contextProxy.Settings.CachedVoice?.Title, "A delayed startup response should preserve host-owned replacement metadata");
        AssertEqual(replacementVoiceId, persistedSettings.VoiceId, "A delayed startup response should preserve the persisted replacement Voice ID");
        AssertEqual("Voice B", persistedSettings.CachedVoice?.Title, "A delayed startup response should preserve persisted replacement metadata");
        AssertEqual(replacementVoiceId, viewModel.VoiceId, "A delayed startup response should preserve the visible replacement Voice ID");
        AssertEqual("Voice B", viewModel.CachedVoiceTitle, "A delayed startup response should preserve visible replacement metadata");
    }

    internal static async Task StartupVoiceSaveFailureRollsBackRuntimeAndStorageAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        const string voiceId = "fedcba9876543210fedcba9876543210";
        var backingStore = new SharedSettingsBackingStore(new Settings
        {
            VoiceId = voiceId,
            SelectedModel = FishAudioModelPolicy.S2ProModel,
            CachedVoice = new CachedVoiceInfo { Title = "Old Voice" },
        });
        var releaseVoiceResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (_, _, _) => releaseVoiceResponse.Task;
        var context = CreateContext(httpService: httpService);
        var contextProxy = (ContextProxy)(object)context;
        contextProxy.LoadSettings = backingStore.Load;
        var failStartupSave = true;
        contextProxy.SaveSettings = settings =>
        {
            if (failStartupSave)
            {
                failStartupSave = false;
                throw new InvalidOperationException("expected startup voice save failure");
            }

            backingStore.Save(settings);
        };
        Settings? runtimeSettings = null;
        var plugin = new Main((viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
        {
            runtimeSettings = viewModelSettings;
            return new SettingsViewModel(
                viewModelContext,
                viewModelSettings,
                clearCoverImageCacheAsync: null,
                clearCoverImageCacheTimeout: null,
                startupCreditRefreshCycle: startupCreditRefreshCycle,
                settingsWriteLease: settingsWriteLease);
        });

        plugin.Init(context);
        var viewModel = plugin.GetOrCreateSettingsViewModel();
        releaseVoiceResponse.SetResult("""{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""");
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual("Old Voice", runtimeSettings?.CachedVoice?.Title, "A failed startup voice save should roll back runtime cached metadata");
        AssertEqual("Old Voice", viewModel.CachedVoiceTitle, "A failed startup voice save should leave the existing ViewModel metadata unchanged");
        AssertEqual("Old Voice", contextProxy.Settings.CachedVoice?.Title, "A failed startup voice save should roll back the host-owned cached metadata");
        AssertEqual("Old Voice", backingStore.Load().CachedVoice?.Title, "A failed startup voice save should preserve cached metadata in backing storage");

        var acceptedApiKey = viewModel.ApiKey;
        viewModel.Speed = 1.2;
        var savedSnapshot = backingStore.Load();
        AssertEqual(2, contextProxy.SaveCount, "A later ViewModel edit should still save after startup voice rollback");
        AssertEqual(1.2, savedSnapshot.Speed, "A later independent ViewModel edit should persist after startup voice rollback");
        AssertEqual(acceptedApiKey, savedSnapshot.ApiKey, "An independent later save must preserve the accepted API Key");
        AssertEqual("Old Voice", savedSnapshot.CachedVoice?.Title, "A later save should not resurrect rolled-back startup voice metadata");
    }

    internal static async Task CommittedStartupSettingsInvalidatesPostReservationViewModelCandidateAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { VoiceId = "fedcba9876543210fedcba9876543210", CachedVoice = new() { Title = "Old Voice" } };
        var releaseVoiceResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var revisionPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRevision = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var constructionSnapshotCaptured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseConstruction = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startupVoiceSaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (_, _, _) => releaseVoiceResponse.Task;
        var context = CreateContext(settings: settings, httpService: httpService);
        var contextProxy = (ContextProxy)(object)context;
        contextProxy.OnSave = () => startupVoiceSaved.TrySetResult();
        var plugin = new Main(
            (viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
                new BlockingSettingsViewModel(
                    viewModelContext,
                    viewModelSettings,
                    settingsWriteLease,
                    startupCreditRefreshCycle,
                    constructionSnapshotCaptured,
                    releaseConstruction),
            startupSettingsRevisionPublished: () =>
            {
                revisionPublished.TrySetResult();
                releaseRevision.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            });

        plugin.Init(context);
        releaseVoiceResponse.SetResult("""{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""");
        await revisionPublished.Task.WaitAsync(RegressionExecution.Timeout);

        var viewModelTask = Task.Run(plugin.GetOrCreateSettingsViewModel);
        await constructionSnapshotCaptured.Task.WaitAsync(RegressionExecution.Timeout);
        releaseRevision.SetResult();
        await startupVoiceSaved.Task.WaitAsync(RegressionExecution.Timeout);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        releaseConstruction.SetResult();

        var viewModel = await viewModelTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual("Fresh Voice", settings.CachedVoice?.Title, "The committed startup transaction should update host settings");
        AssertEqual("Fresh Voice", viewModel.CachedVoiceTitle, "A ViewModel candidate captured after revision reservation should retry after runtime commit");
        AssertEqual(1, contextProxy.SaveCount, "Invalidating the post-reservation candidate should not repeat the startup settings save");
    }

    internal static async Task StartupVoiceRefreshInvalidatesSpeculativeSettingsViewModelAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings
        {
            SelectedModel = FishAudioModelPolicy.S2ProModel,
            VoiceId = "fedcba9876543210fedcba9876543210",
            CachedVoice = new CachedVoiceInfo { Title = "Old Voice" },
        };
        var releaseVoiceResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var constructionSnapshotCaptured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseConstruction = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startupVoiceSaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (_, _, _) => releaseVoiceResponse.Task;
        var context = CreateContext(settings: settings, httpService: httpService);
        var contextProxy = (ContextProxy)(object)context;
        contextProxy.OnSave = () => startupVoiceSaved.TrySetResult();
        var plugin = new Main((viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
            new BlockingSettingsViewModel(
                viewModelContext,
                viewModelSettings,
                settingsWriteLease,
                startupCreditRefreshCycle,
                constructionSnapshotCaptured,
                releaseConstruction));

        plugin.Init(context);
        var viewModelTask = Task.Run(plugin.GetOrCreateSettingsViewModel);
        await constructionSnapshotCaptured.Task.WaitAsync(RegressionExecution.Timeout);

        releaseVoiceResponse.SetResult("""{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""");
        await startupVoiceSaved.Task.WaitAsync(RegressionExecution.Timeout);
        releaseConstruction.SetResult();

        var viewModel = await viewModelTask.WaitAsync(RegressionExecution.Timeout);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual("Fresh Voice", settings.CachedVoice?.Title, "Startup voice refresh should update the current Settings cache");
        AssertEqual("Fresh Voice", viewModel.CachedVoiceTitle, "A ViewModel constructed across startup voice refresh should retry with current cached metadata");
        AssertEqual(1, contextProxy.SaveCount, "Disposing a stale cached-voice candidate should not repeat the startup settings save");
    }

    internal static async Task StartupSettingsSaveSkipsAfterNewInitializationRequestAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var backingStore = new SharedSettingsBackingStore(new Settings
        {
            ApiKey = AppliedKey,
            VoiceId = "fedcba9876543210fedcba9876543210",
            CachedVoice = new() { Title = "Old Voice" },
        });
        var releaseOldVoiceResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var revisionPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRevision = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldSaveCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => url switch
        {
            SelfUrl => Task.FromResult(ScopedWithoutBilling),
            "https://api.fish.audio/model/fedcba9876543210fedcba9876543210" => releaseOldVoiceResponse.Task,
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        };
        var oldContext = CreateContext(httpService: oldHttpService);
        var oldContextProxy = (ContextProxy)(object)oldContext;
        oldContextProxy.LoadSettings = backingStore.Load;
        oldContextProxy.SaveSettings = settings =>
        {
            backingStore.Save(settings);
            oldSaveCompleted.TrySetResult();
        };
        var plugin = new Main(
            (_, _, _, _) => throw new InvalidOperationException("This test should not construct a settings ViewModel."),
            startupSettingsRevisionPublished: () =>
            {
                revisionPublished.TrySetResult();
                releaseRevision.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            });

        plugin.Init(oldContext);
        var oldStartupTask = plugin.PendingStartupTask;
        releaseOldVoiceResponse.SetResult("""{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""");
        await revisionPublished.Task.WaitAsync(RegressionExecution.Timeout);

        backingStore.Replace(new Settings
        {
            ApiKey = DraftKey,
            SelectedModel = FishAudioModelPolicy.Drama3Model,
        });
        var newLoadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseNewLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (newHttpService, newHttp) = TestHttpServiceProxy.Create();
        newHttp.GetAsyncHandler = (url, _, _) => url == SelfUrl
            ? Task.FromResult(ScopedWithoutBilling)
            : throw new InvalidOperationException("Unexpected request for the replacement key");
        var newContext = CreateContext(httpService: newHttpService);
        var newContextProxy = (ContextProxy)(object)newContext;
        newContextProxy.LoadSettings = () =>
        {
            var snapshot = backingStore.Load();
            newLoadStarted.TrySetResult();
            releaseNewLoad.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            return snapshot;
        };
        newContextProxy.SaveSettings = backingStore.Save;

        var reinitializeTask = Task.Run(() =>
            plugin.Init(newContext));
        await newLoadStarted.Task.WaitAsync(RegressionExecution.Timeout);

        releaseRevision.SetResult();
        var staleSaveCompletedBeforeLoad = ReferenceEquals(
            await Task.WhenAny(oldSaveCompleted.Task, Task.Delay(TimeSpan.FromMilliseconds(500))),
            oldSaveCompleted.Task);
        releaseNewLoad.SetResult();

        await reinitializeTask.WaitAsync(RegressionExecution.Timeout);
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var finalSnapshot = backingStore.Load();

        AssertEnumerableEqual(new[] { SelfUrl }, newHttp.GetUrls, "The replacement has no voice to look up or billing grant");
        AssertEqual(false, staleSaveCompletedBeforeLoad, "A startup settings save should wait while the replacement initialization is loading");
        AssertEqual(0, oldContextProxy.SaveCount, "A newer initialization request should invalidate the old startup settings save");
        AssertEqual(null, finalSnapshot.CachedVoice, "An invalidated old metadata save must not publish the old voice");
        AssertEqual(DraftKey, finalSnapshot.ApiKey, "An invalidated old startup save should not overwrite the replacement backing-store snapshot");
    }

    internal static async Task InitializationLoadWaitsForAuthorizedStartupSettingsSaveAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        const string voiceId = "fedcba9876543210fedcba9876543210";
        var backingStore = new SharedSettingsBackingStore(new Settings
        {
            VoiceId = voiceId,
            SelectedModel = FishAudioModelPolicy.S2ProModel,
            CachedVoice = new CachedVoiceInfo { Title = "Old Voice" },
        });
        var releaseOldVoiceResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldSaveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (_, _, _) => releaseOldVoiceResponse.Task;
        var oldContext = CreateContext(httpService: oldHttpService);
        var oldContextProxy = (ContextProxy)(object)oldContext;
        oldContextProxy.LoadSettings = backingStore.Load;
        oldContextProxy.SaveSettings = settings =>
        {
            oldSaveStarted.TrySetResult();
            releaseOldSave.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            backingStore.Save(settings);
        };
        var plugin = new Main();

        plugin.Init(oldContext);
        var oldStartupTask = plugin.PendingStartupTask;
        releaseOldVoiceResponse.SetResult("""{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""");
        await oldSaveStarted.Task.WaitAsync(RegressionExecution.Timeout);

        var newLoadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (newHttpService, newHttp) = TestHttpServiceProxy.Create();
        newHttp.GetResponseJson = """{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""";
        var newContext = CreateContext(httpService: newHttpService);
        var newContextProxy = (ContextProxy)(object)newContext;
        newContextProxy.LoadSettings = () =>
        {
            var snapshot = backingStore.Load();
            newLoadStarted.TrySetResult();
            return snapshot;
        };
        newContextProxy.SaveSettings = backingStore.Save;

        var reinitializeTask = Task.Run(() =>
            plugin.Init(newContext));
        await WaitUntilAsync(() => plugin.InitializationGeneration >= 2, "replacement initialization request to publish its generation");
        var loadStartedBeforeSaveCompleted = ReferenceEquals(
            await Task.WhenAny(newLoadStarted.Task, Task.Delay(TimeSpan.FromMilliseconds(500))),
            newLoadStarted.Task);

        releaseOldSave.SetResult();
        await reinitializeTask.WaitAsync(RegressionExecution.Timeout);
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(false, loadStartedBeforeSaveCompleted, "A replacement load should wait for an already-authorized startup settings save");
        AssertEqual("Fresh Voice", newContextProxy.Settings.CachedVoice?.Title, "The replacement load should observe the completed startup settings save");
    }

    internal static async Task FailedReinitializationRestoresStartupSettingsSaveAuthorizationAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { VoiceId = "fedcba9876543210fedcba9876543210", CachedVoice = new() { Title = "Old Voice" } };
        var releaseOldVoiceResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var revisionPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRevision = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (_, _, _) => releaseOldVoiceResponse.Task;
        var oldContext = CreateContext(settings: settings, httpService: oldHttpService);
        var oldContextProxy = (ContextProxy)(object)oldContext;
        var plugin = new Main(
            (viewModelContext, viewModelSettings, settingsWriteLease, startupCreditRefreshCycle) =>
                new SettingsViewModel(
                    viewModelContext,
                    viewModelSettings,
                    clearCoverImageCacheAsync: null,
                    clearCoverImageCacheTimeout: null,
                    startupCreditRefreshCycle: startupCreditRefreshCycle,
                    settingsWriteLease: settingsWriteLease),
            startupSettingsRevisionPublished: () =>
            {
                revisionPublished.TrySetResult();
                releaseRevision.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            });

        plugin.Init(oldContext);
        var oldStartupTask = plugin.PendingStartupTask;
        var oldViewModel = plugin.GetOrCreateSettingsViewModel();
        releaseOldVoiceResponse.SetResult("""{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""");
        await revisionPublished.Task.WaitAsync(RegressionExecution.Timeout);

        var failedContext = CreateContext();
        ((ContextProxy)(object)failedContext).LoadSettings = () =>
            throw new InvalidOperationException("failed replacement load");
        var loadFailed = false;
        try
        {
            plugin.Init(failedContext);
        }
        catch (InvalidOperationException ex) when (ex.Message == "failed replacement load")
        {
            loadFailed = true;
        }

        releaseRevision.SetResult();
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(true, loadFailed, "The replacement Load failure should remain observable");
        AssertEqual(1, oldContextProxy.SaveCount, "A failed replacement should restore an already-revised startup settings save");
        AssertEqual("Fresh Voice", oldViewModel.CachedVoiceTitle, "A failed replacement should let the old ViewModel apply its authorized startup metadata");
    }

    internal static async Task StartupRefreshDisposeCancelsPendingWorkWithoutLoggingAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings
        {
            VoiceId = "fedcba9876543210fedcba9876543210",
            CachedVoice = new CachedVoiceInfo { Title = "Keep" },
        };
        var (httpService, http) = TestHttpServiceProxy.Create();
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, ct) =>
        {
            requestStarted.SetResult();
            ct.Register(() => requestCanceled.TrySetResult());
            return Task.Delay(TimeSpan.FromSeconds(30), ct).ContinueWith<string>(task =>
            {
                if (task.IsCanceled)
                    throw new OperationCanceledException(ct);
                return """{"_id":"fedcba9876543210fedcba9876543210","title":"Fresh Voice"}""";
            }, CancellationToken.None);
        };
        var logger = new TestLogger();
        var context = CreateContext(settings: settings, httpService: httpService, logger: logger);
        var proxy = (ContextProxy)(object)context;
        var plugin = new Main();

        plugin.Init(context);
        var startup = plugin.PendingStartupTask;
        await requestStarted.Task.WaitAsync(RegressionExecution.Timeout);

        plugin.Dispose();

        await requestCanceled.Task.WaitAsync(RegressionExecution.Timeout);
        await startup.WaitAsync(RegressionExecution.Timeout);

        AssertEqual("Keep", settings.CachedVoice?.Title, "Canceled startup refresh should preserve cached voice");
        AssertEqual(0, proxy.SaveCount, "Canceled startup refresh should not save settings");
        AssertEqual(false, logger.Contains("startup refresh failed"), "Canceled startup refresh should not log a failure warning");
    }

    internal static async Task StartupRefreshCancellationAfterResponseSkipsSideEffectsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings
        {
            VoiceId = "fedcba9876543210fedcba9876543210",
            CachedVoice = new CachedVoiceInfo { Title = "Keep" },
        };
        var (httpService, http) = TestHttpServiceProxy.Create();
        var plugin = new Main();
        var logger = new TestLogger();
        var context = CreateContext(settings: settings, httpService: httpService, logger: logger);
        var proxy = (ContextProxy)(object)context;

        var releaseResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = async (_, _, _) =>
        {
            await releaseResponse.Task.WaitAsync(RegressionExecution.Timeout);
            plugin.Dispose();
            return """{"_id":"fedcba9876543210fedcba9876543210","title":"Should Not Apply"}""";
        };

        plugin.Init(context);
        var startup = plugin.PendingStartupTask;
        releaseResponse.SetResult();
        await startup.WaitAsync(RegressionExecution.Timeout);

        AssertEqual("Keep", settings.CachedVoice?.Title, "Startup cancellation after model response should skip cached voice side effects");
        AssertEqual(0, proxy.SaveCount, "Startup cancellation after model response should not save settings");
        AssertEqual(false, logger.Contains("startup refresh failed"), "Startup cancellation after model response should not log failure");
    }

    internal static async Task ReinitializedStartupRefreshCannotMutateNewSettingsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var oldSettings = new Settings
        {
            VoiceId = "11111111111111111111111111111111",
            CachedVoice = new CachedVoiceInfo { Title = "Old Keep" },
        };
        var newSettings = new Settings
        {
            VoiceId = "",
            CachedVoice = new CachedVoiceInfo { Title = "New Keep" },
        };
        var oldRequestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldRelease = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (_, _, _) =>
        {
            oldRequestStarted.SetResult();
            return oldRelease.Task;
        };
        var oldContext = CreateContext(settings: oldSettings, httpService: oldHttpService);
        var oldProxy = (ContextProxy)(object)oldContext;

        var (newHttpService, _) = TestHttpServiceProxy.Create();
        var newContext = CreateContext(settings: newSettings, httpService: newHttpService);
        var newProxy = (ContextProxy)(object)newContext;
        var plugin = new Main();

        plugin.Init(oldContext);
        var oldStartupTask = plugin.PendingStartupTask;
        await oldRequestStarted.Task.WaitAsync(RegressionExecution.Timeout);
        plugin.Init(newContext);
        oldRelease.SetResult("{\"_id\":\"11111111111111111111111111111111\",\"title\":\"Old Should Not Leak\",\"description\":\"\",\"cover_image\":\"\",\"samples\":[],\"task_count\":0}");
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual("Old Keep", oldSettings.CachedVoice?.Title, "Canceled old startup refresh should not mutate old settings after reinitialization");
        AssertEqual("New Keep", newSettings.CachedVoice?.Title, "Canceled old startup refresh should not mutate new settings after reinitialization");
        AssertEqual(0, oldProxy.SaveCount, "Canceled old startup refresh should not save old context after reinitialization");
        AssertEqual(0, newProxy.SaveCount, "Canceled old startup refresh should not save new context after reinitialization");
    }
}
