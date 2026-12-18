using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.Text.Json;
using static AsyncTestWait;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static TestAssertions;

internal static class FirstRunGuideSuite
{
    private const string Voice = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string SaveFailed = "STranslate_Plugin_Tts_FishAudio_Guide_SaveFailed";
    private static readonly GuideProgress[] Pages =
    [
        GuideProgress.Account, GuideProgress.Voice, GuideProgress.Model,
        GuideProgress.Audio, GuideProgress.Prosody, GuideProgress.Generation,
    ];

    internal static async Task StepConditionsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = "{\"credit\":\"0\"}";
        var session = new StreamingSessionDouble();
        using var plugin = new Main(null, streamingSessionFactory: () => session);
        var snackbar = new TestSnackbar();
        var context = CreateContext(snackbar, settings, service);
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        AssertEqual(1, vm.GuideStep, "A new service starts at account setup");
        AssertEqual(6, vm.GuideStepCount, "The guide covers all six settings sections");
        AssertEqual(false, vm.GuideBackCommand.CanExecute(null), "The first step has no predecessor");
        vm.ApiKey = AppliedKey;
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsApiKeyVerified, "The optional check accepts zero balance");
        AssertEqual(1, vm.GuideStep, "Validation never advances on its own");
        vm.ApiKey = DraftKey;
        AssertEqual(false, vm.IsApiKeyVerified, "An edited key loses its previous verification");
        AssertEqual(true, vm.GuideNextCommand.CanExecute(null), "An unverified key allows navigation");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(2, vm.GuideStep, "Next opens voice selection");

        var voice = new VoiceSearchItem { Id = Voice, Title = "Offline voice" };
        vm.SearchQuery = "transient search";
        vm.SearchResults = [voice];
        vm.SelectVoiceCommand.Execute(voice);
        AssertEqual(2, vm.GuideStep, "Applying a voice stays on the voice step");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(true, vm.IsModelStep && vm.RecommendFreeModel, "The model step recommends the available free model");
        vm.SelectedAvailableModel = FishAudioModelPolicy.S3ProModel;
        vm.ClearVoiceCommand.Execute(null);
        AssertEqual("", settings.VoiceId, "Clearing removes the saved selection");
        AssertEqual(3, vm.GuideStep, "Clearing a voice never redirects to the browser");
        AssertEqual(true, vm.GuideNextCommand.CanExecute(null), "Next remains available after clearing");
        vm.GuideBackCommand.Execute(null);
        AssertEqual(2, vm.GuideStep, "Back returns to voice selection");
        vm.SelectVoiceCommand.Execute(voice);
        vm.GuideNextCommand.Execute(null);
        AssertEqual(FishAudioModelPolicy.S3ProModel, vm.SelectedModel, "Revisiting the model step respects the accepted choice");
        var proxy = (ContextProxy)context;
        proxy.OnSave = () => throw new IOException("simulated write failure");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(3, vm.GuideStep, "Failed navigation keeps the model step open");
        AssertEqual(GuideProgress.Model, settings.Guide, "Failed navigation leaves the stored step intact");
        AssertEqual(SaveFailed, snackbar.LastError, "A rejected move explains the save failure");
        proxy.OnSave = null;
        snackbar.Clear();
        vm.GuideNextCommand.Execute(null);
        AssertEqual(true, vm.IsAudioStep && !vm.RecommendFreeModel, "Retry opens output without the model hint");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(true, vm.IsProsodyStep, "Prosody follows output");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(true, vm.IsGenerationStep && vm.IsLastStep, "Only generation offers Finish");
        proxy.OnSave = () => throw new IOException("simulated write failure");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(6, vm.GuideStep, "Failed completion keeps the guide open");
        AssertEqual(GuideProgress.Generation, settings.Guide, "Failed completion leaves the stored step intact");
        AssertEqual(SaveFailed, snackbar.LastError, "A rejected finish explains the save failure");
        proxy.OnSave = null;
        vm.GuideNextCommand.Execute(null);
        AssertEqual(true, vm.IsFullEditor, "Retry finishes setup");
        AssertEqual(0, session.Calls, "No synthesis during setup or completion");
        AssertEqual(GuideProgress.Completed, settings.Guide, "Finish is durable");
        AssertEqual(DraftKey, settings.ApiKey, "Use the accepted key in the formal editor");
        AssertEqual(Voice, settings.VoiceId, "Keep the selected voice");
        AssertEqual(FishAudioModelPolicy.S3ProModel, settings.SelectedModel, "Keep the selected model");
        AssertEqual("pcm", settings.AudioFormat, "The guide preserves the default format");
        AssertEqual(Settings.DefaultSpeed, settings.Speed, "The guide preserves default prosody");
        AssertEqual(Settings.DefaultTemperature, settings.Temperature, "The guide preserves sampling preferences");
        AssertEqual(false, JsonSerializer.Serialize(settings).Contains("transient search", StringComparison.Ordinal), "Search terms are transient");
    }

    internal static async Task FinishWithoutCredentialsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings();
        var snackbar = new TestSnackbar();
        var (service, http) = TestHttpServiceProxy.Create();
        var session = new StreamingSessionDouble();
        using var plugin = new Main(null, streamingSessionFactory: () => session);
        plugin.Init(CreateContext(snackbar, settings, service));
        var vm = plugin.GetOrCreateSettingsViewModel();
        foreach (var target in new[] { 2, 3, 4, 5, 6, 5, 4, 3, 2, 1, 2, 3 })
        {
            var command = target > vm.GuideStep ? vm.GuideNextCommand : vm.GuideBackCommand;
            AssertEqual(true, command.CanExecute(null), "Empty credentials and selection allow navigation");
            command.Execute(null);
            AssertEqual(target, vm.GuideStep, "Each click moves exactly one page");
            AssertEqual(Pages[target - 1], settings.Guide, "The service saves each destination");
            AssertEqual(target == 6, vm.IsLastStep, "The primary action finishes only on the sixth step");
            AssertEqual(target > 1, vm.ShowGuideBack, "Back is visible after the first step");
        }

        vm.SelectedAvailableModel = FishAudioModelPolicy.S2ProModel;
        vm.GuideNextCommand.Execute(null);
        vm.AudioFormat = "mp3";
        vm.Mp3Bitrate = 128;
        AssertEqual(GuideProgress.Audio, settings.Guide, "Choosing MP3 stays on output");
        vm.GuideNextCommand.Execute(null);
        vm.Speed = 1.37;
        vm.Volume = -2.75;
        AssertEqual(GuideProgress.Prosody, settings.Guide, "Editing prosody preserves progress");
        vm.GuideNextCommand.Execute(null);
        vm.Temperature = 0.43;
        vm.TopP = 0.82;
        AssertEqual(GuideProgress.Generation, settings.Guide, "Sampling changes do not complete setup");
        AssertEqual(true, vm.GuideNextCommand.CanExecute(null), "An incomplete service can finish");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(true, vm.IsFullEditor && !vm.IsConfirmingSkip, "One click opens the editor without confirmation");
        AssertEqual(GuideProgress.Completed, settings.Guide, "Finishing records completion separately from Skip");
        AssertEqual(FishAudioModelPolicy.S2ProModel, settings.SelectedModel, "A choice made without a voice survives completion");
        AssertEqual("", settings.ApiKey, "Finishing leaves the key empty");
        AssertEqual("", settings.VoiceId, "Finishing leaves the voice unset");
        AssertEqual(null, snackbar.LastWarning ?? snackbar.LastError ?? snackbar.LastSuccess, "Finish needs no notification");
        AssertEqual(0, http.GetCallCount + http.PostAsBytesCallCount + session.Calls, "Browsing and finishing send no requests");

        var reopened = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
        plugin.Init(CreateContext(snackbar, reopened, service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var editor = plugin.GetOrCreateSettingsViewModel();
        AssertEqual(true, editor.IsFullEditor, "Incomplete setup stays completed after reopening");
        AssertEqual("mp3", editor.AudioFormat, "Output edited during setup reopens in the editor");
        AssertEqual(128, editor.Mp3Bitrate, "Keep the selected MP3 bitrate");
        AssertEqual(1.37, editor.Speed, "Keep the edited speed");
        AssertEqual(-2.75, editor.Volume, "Keep the edited gain");
        AssertEqual(0.43, editor.Temperature, "Keep the edited temperature");
        AssertEqual(0.82, editor.TopP, "Keep the edited top_p");
        await plugin.PlayAudioAsync("formal preflight");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_ApiKey_Empty", snackbar.LastError, "Formal reading still requires an API Key");
        AssertEqual(0, session.Calls, "A missing key stops formal synthesis before session creation");
    }

    internal static async Task RestoreAfterRestartAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings
        {
            AudioFormat = "mp3", Mp3Bitrate = 128, Speed = 1.25, SelectedModel = FishAudioModelPolicy.S2ProModel,
        };
        var session = new StreamingSessionDouble();
        using var plugin = new Main(null, streamingSessionFactory: () => session);
        plugin.Init(CreateContext(settings: settings));
        for (var target = 2; target <= Pages.Length; target++)
        {
            var previous = plugin.GetOrCreateSettingsViewModel();
            previous.GuideNextCommand.Execute(null);
            AssertEqual(Pages[target - 1], settings.Guide, "Navigation saves the last step before closing");
            settings = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
            plugin.Init(CreateContext(settings: settings));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            var vm = plugin.GetOrCreateSettingsViewModel();
            previous.GuideBackCommand.Execute(null);
            AssertEqual(target, previous.GuideStep, "A retired view cannot move its old service");
            AssertEqual(target, vm.GuideStep, "Reopen the exact saved page without a key or voice");
            AssertEqual(Pages[target - 1], settings.Guide, "Reopening does not rewrite progress");
            AssertEqual("mp3", settings.AudioFormat, "Keep the existing format");
            AssertEqual(128, settings.Mp3Bitrate, "Keep the existing bitrate");
            AssertEqual(1.25, settings.Speed, "Keep the existing speed");
            AssertEqual(FishAudioModelPolicy.S2ProModel, vm.SelectedModel, "The recommendation cannot change a saved model");
        }
        AssertEqual(0, session.Calls, "Reopening never synthesizes");
    }

    internal static async Task StartupBalanceAsync(bool validKey, bool hasVoice)
    {
        using var network = OverrideNetworkAvailability(true);
        var saved = new Settings
        {
            Guide = GuideProgress.Model, ApiKey = AppliedKey, VoiceId = hasVoice ? Voice : "",
        };
        var copy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(saved))!;
        var (service, http) = TestHttpServiceProxy.Create();
        var balance = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (url, _, _) => url.Contains("/wallet/", StringComparison.Ordinal)
            ? balance.Task : Task.FromResult("null");
        var session = new StreamingSessionDouble();
        using var plugin = new Main(null, streamingSessionFactory: () => session);
        plugin.Init(CreateContext(settings: copy, httpService: service));
        var vm = plugin.GetOrCreateSettingsViewModel();
        try
        {
            AssertEqual(true, vm.IsLoadingCredit, "The startup balance is still pending");
            AssertEqual(3, vm.GuideStep, "Restore the model step immediately, even with no voice");
            AssertEqual(true, vm.GuideNextCommand.CanExecute(null), "Startup credit cannot lock the guide");
            vm.GuideBackCommand.Execute(null);
            AssertEqual(2, vm.GuideStep, "Back works before startup credit completes");
        }
        finally
        {
            balance.SetResult(validKey ? "{\"credit\":\"1\"}" : "null");
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        }
        await WaitUntilAsync(() => !vm.IsLoadingCredit, "publish the startup balance result");
        AssertEqual(validKey, vm.IsApiKeyVerified, "Credit still updates credential verification");
        AssertEqual(false, vm.ShowValidationSuccess, "Startup cannot replay a manual success hint");
        AssertEqual(2, vm.GuideStep, "A late balance result keeps the user's page");
        AssertEqual(GuideProgress.Voice, copy.Guide, "A late balance result leaves saved navigation intact");
        AssertEqual(GuideProgress.Model, saved.Guide, "Copied services keep independent progress");
        AssertEqual(0, session.Calls, "Startup never synthesizes");
    }

    internal static async Task ManualValidationAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        var session = new StreamingSessionDouble();
        using var plugin = new Main(null, streamingSessionFactory: () => session);
        plugin.Init(CreateContext(settings: settings, httpService: service));
        var vm = plugin.GetOrCreateSettingsViewModel();
        vm.ApiKey = AppliedKey;
        foreach (var succeeds in new[] { false, true })
        {
            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (_, _, _) => response.Task;
            var check = vm.RefreshCreditCommand.ExecuteAsync(null);
            try
            {
                AssertEqual(true, vm.IsLoadingCredit && vm.GuideNextCommand.CanExecute(null), "Checking a key allows navigation");
                vm.GuideNextCommand.Execute(null);
                vm.GuideNextCommand.Execute(null);
                AssertEqual(3, vm.GuideStep, "The model page opens during validation");
            }
            finally
            {
                response.SetResult(succeeds ? "{\"credit\":\"0\"}" : "null");
                await check.WaitAsync(RegressionExecution.Timeout);
            }
            AssertEqual(succeeds, vm.IsApiKeyVerified, "The delayed validation publishes its own result");
            AssertEqual(!succeeds, vm.HasValidationError, "Failure feedback remains available on the account page");
            AssertEqual(3, vm.GuideStep, "Validation cannot redirect the user");
            AssertEqual(GuideProgress.Model, settings.Guide, "Validation cannot change saved progress");
            if (!succeeds)
            {
                vm.GuideBackCommand.Execute(null);
                vm.GuideBackCommand.Execute(null);
                AssertEqual(true, vm.IsAccountStep && vm.GuideNextCommand.CanExecute(null), "A failed check still permits another visit");
            }
        }
        vm.ClearApiKeyCommand.Execute(null);
        AssertEqual("", settings.ApiKey, "The verified key clears normally");
        AssertEqual(3, vm.GuideStep, "Clearing the key keeps the current page");
        AssertEqual(0, session.Calls, "Validation and clearing do not synthesize");
    }

    internal static async Task SkipAndSaveFailureAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = new Settings();
        var snackbar = new TestSnackbar();
        var context = CreateContext(snackbar, settings);
        using var plugin = new Main();
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        vm.ApiKey = AppliedKey;
        for (var step = 1; step < 4; step++)
            vm.GuideNextCommand.Execute(null);
        vm.AudioFormat = "mp3";
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(true, vm.IsGuiding, "Skipping needs a second action");
        vm.RequestSkipCommand.Execute(null);
        AssertEqual(true, vm.IsConfirmingSkip, "Skip opens confirmation");
        AssertEqual(false, vm.GuideNextCommand.CanExecute(null), "Pending confirmation suspends ordinary navigation");
        AssertEqual(false, vm.GuideBackCommand.CanExecute(null), "Pending confirmation suspends Back");
        vm.GuideNextCommand.Execute(null);
        vm.GuideBackCommand.Execute(null);
        AssertEqual(GuideProgress.Audio, settings.Guide, "Requesting Skip cannot save or navigate");
        vm.CancelSkipCommand.Execute(null);
        AssertEqual(true, !vm.IsConfirmingSkip && vm.IsAudioStep && vm.GuideBackCommand.CanExecute(null),
            "Cancel restores navigation at the same step");
        var proxy = (ContextProxy)(object)context;
        proxy.OnSave = () => throw new IOException("simulated save failure");
        vm.RequestSkipCommand.Execute(null);
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(GuideProgress.Audio, settings.Guide, "Failed storage keeps the old progress");
        AssertEqual(true, vm.IsConfirmingSkip, "A failed skip still offers confirmation and retry");
        AssertEqual(4, vm.GuideStep, "A failed write must not hide setup");
        AssertEqual(SaveFailed, snackbar.LastError, "Explain the failed save");
        proxy.OnSave = null;
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(GuideProgress.Skipped, settings.Guide, "Confirmed skip persists");
        AssertEqual(AppliedKey, settings.ApiKey, "Skip keeps edits");
        AssertEqual("mp3", settings.AudioFormat, "Skipping from output keeps the chosen format");
        AssertEqual(true, vm.IsFullEditor, "Skip opens settings");

        foreach (var existing in new[]
        {
            JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!,
            JsonSerializer.Deserialize<Settings>("{}")!,
            JsonSerializer.Deserialize<Settings>("""{"SchemaVersion":3,"Guide":4,"FavoriteVoiceIds":[]}""")!,
            new Settings { Guide = GuideProgress.Completed },
        })
        {
            using var other = new Main();
            other.Init(CreateContext(settings: existing));
            AssertEqual(true, other.GetOrCreateSettingsViewModel().IsFullEditor, "Existing, completed and skipped services bypass the guide");
        }
        using var fresh = new Main();
        fresh.Init(CreateContext(settings: new Settings()));
        AssertEqual(1, fresh.GetOrCreateSettingsViewModel().GuideStep, "A second new service has independent progress");
    }

    internal static async Task SilentSaveFailureAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var snackbar = new TestSnackbar();
        var context = CreateContext(snackbar);
        var proxy = (ContextProxy)(object)context;
        var disk = new Settings();
        var dropSave = false;
        proxy.LoadSettings = () => SettingsStore.CaptureSnapshot(disk);
        proxy.SaveSettings = value =>
        {
            if (!dropSave) disk = SettingsStore.CaptureSnapshot(value);
        };
        using var plugin = new Main();
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        vm.ApiKey = AppliedKey;
        dropSave = true;
        vm.GuideNextCommand.Execute(null);
        AssertEqual(1, vm.GuideStep, "A dropped Next stays on Account");
        AssertEqual(GuideProgress.Account, disk.Guide, "A dropped transition preserves stored progress");
        AssertEqual(AppliedKey, disk.ApiKey, "The accepted key survives a dropped transition");
        AssertEqual(SaveFailed, snackbar.LastError, "A dropped Next reports the missing write");

        dropSave = false;
        vm.GuideNextCommand.Execute(null);
        AssertEqual(GuideProgress.Voice, disk.Guide, "Retry persists the next page on the rebound object");
        vm.GuideBackCommand.Execute(null);
        snackbar.Clear();
        vm.RequestSkipCommand.Execute(null);
        dropSave = true;
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(1, vm.GuideStep, "A swallowed host write failure keeps setup open");
        AssertEqual(GuideProgress.Account, disk.Guide, "The saved step remains unchanged");
        AssertEqual(SaveFailed, snackbar.LastError, "Report the missing write");

        dropSave = false;
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(true, vm.IsFullEditor, "Successful retry opens the full editor");
        AssertEqual(GuideProgress.Skipped, disk.Guide, "Retry saves through the replacement host object");
        vm.ApiKey = DraftKey;
        AssertEqual(DraftKey, disk.ApiKey, "Later edits follow the host object after a successful read-back");
        AssertEqual(GuideProgress.Skipped, disk.Guide, "Later edits retain the confirmed skip");
    }

    internal static async Task PendingPreviewAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { Guide = GuideProgress.Voice };
        var (service, http) = TestHttpServiceProxy.Create();
        var player = new TestPreviewAudioPlayer();
        var session = new StreamingSessionDouble();
        using var plugin = new Main((context, runtime, lease, cycle) => new SettingsViewModel(
            context, runtime, null, null, previewAudioPlayerFactory: () => player,
            startupCreditRefreshCycle: cycle, settingsWriteLease: lease, enableGuide: true),
            streamingSessionFactory: () => session);
        plugin.Init(CreateContext(settings: settings, httpService: service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        var voice = new VoiceSearchItem
        {
            Id = Voice, Title = "Preview", SampleAudioUrl = "https://platform.r2.fish.audio/audio/pending.mp3",
        };
        vm.SearchResults = [voice];
        foreach (var leave in new Action[]
        {
            vm.LeaveGuidePage,
            () => vm.RequestSkipCommand.Execute(null),
            () => vm.GuideBackCommand.Execute(null),
        })
        {
            var response = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken captured = default;
            http.GetAsStreamAsyncHandler = (_, _, token) =>
            {
                captured = token;
                return response.Task;
            };
            var preview = vm.ToggleSearchItemPreviewCommand.ExecuteAsync(voice);
            try
            {
                AssertEqual(Voice, vm.PreparingPreviewVoiceId, "Preparing the preview on the voice step");
                using var callback = captured.Register(static () => throw new InvalidOperationException("Preview cancellation"));
                leave();
                AssertEqual(true, captured.IsCancellationRequested, "Leaving retires pending voice requests");
                AssertEqual(null, vm.PreparingPreviewVoiceId, "Leaving removes pending preview state");
            }
            finally
            {
                response.SetResult(new MemoryStream([1, 2, 3]));
                await preview.WaitAsync(RegressionExecution.Timeout);
            }
            AssertEqual(0, player.PlayCallCount, "A late sample cannot start local playback");
            if (vm.IsConfirmingSkip)
                vm.CancelSkipCommand.Execute(null);
        }

        vm.GuideNextCommand.Execute(null);
        http.GetAsStreamAsyncHandler = null;
        await vm.ToggleSearchItemPreviewCommand.ExecuteAsync(voice);
        AssertEqual(Voice, vm.PreviewingVoiceId, "Returning to Voice permits a fresh preview");
        AssertEqual(1, player.PlayCallCount, "The sample reaches the local player exactly once");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(3, vm.GuideStep, "A playing sample cannot block navigation");
        AssertEqual(null, vm.PreviewingVoiceId, "The model page no longer presents a playing preview");
        AssertEqual(1, player.StopCallCount, "Leaving Voice stops accepted audio");
        AssertEqual(1, player.DisposeCallCount, "Leaving releases the player once");
        AssertEqual(false, player.LastOpenedStream!.CanRead, "Leaving releases the sample buffer");

        vm.GuideBackCommand.Execute(null);
        player = new TestPreviewAudioPlayer();
        await vm.ToggleSearchItemPreviewCommand.ExecuteAsync(voice);
        AssertEqual(Voice, vm.PreviewingVoiceId, "Returning to Voice can play another sample");
        vm.RequestSkipCommand.Execute(null);
        AssertEqual(true, vm.IsConfirmingSkip && vm.PreviewingVoiceId is null, "Skip silences playback before confirmation");
        AssertEqual(1, player.StopCallCount, "Opening confirmation stops the active sample once");
        vm.CancelSkipCommand.Execute(null);
        AssertEqual(1, player.PlayCallCount, "Canceling Skip does not restart playback");
        AssertEqual(0, session.Calls, "Avatar samples never synthesize");
    }

    internal static async Task FavoritePageAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { Guide = GuideProgress.Voice, FavoriteVoiceIds = [Voice] };
        var (service, http) = TestHttpServiceProxy.Create();
        var previous = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken previousToken = default;
        http.GetAsyncHandler = (_, _, token) =>
        {
            previousToken = token;
            return previous.Task;
        };
        var session = new StreamingSessionDouble();
        using var plugin = new Main(null, streamingSessionFactory: () => session);
        plugin.Init(CreateContext(settings: settings, httpService: service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        AssertEqual(true, vm.IsVoiceStep && vm.IsSearchMode, "Restoring Voice opens Search, even with saved Likes");
        AssertEqual(0, http.GetCallCount, "Restoring Voice does not auto-fetch other tabs");
        vm.SwitchToFavoritesCommand.Execute(null);
        var pending = vm.PendingFavoriteMetadataTask;
        try
        {
            AssertEqual(true, vm.FavoriteResults.Single().IsLoadingMetadata, "Opening Likes starts the visible lookup");
            using var callback = previousToken.Register(static () => throw new InvalidOperationException("Favorite cancellation"));
            var notified = false;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.ShowVoiceBrowser) && !vm.ShowVoiceBrowser)
                    notified = true;
            };
            vm.GuideNextCommand.Execute(null);
            AssertEqual(true, vm.IsModelStep && previousToken.IsCancellationRequested, "Hiding Likes cancels its lookup");
            AssertEqual(true, notified, "A failing cancellation callback cannot suppress the new page notification");
            AssertEqual(false, vm.FavoriteResults.Single().IsLoadingMetadata, "Hidden cards release loading state");
            AssertEqual(1, http.GetCallCount, "The hidden browser starts no replacement lookup");

            http.GetAsyncHandler = (_, _, _) => current.Task;
            vm.GuideBackCommand.Execute(null);
            AssertEqual(true, vm.IsVoiceStep && vm.IsFavoritesMode, "Back restores the Likes tab");
            AssertEqual(2, http.GetCallCount, "Returning resumes the unresolved visible lookup");
            previous.SetResult(JsonSerializer.Serialize(new { _id = Voice, title = "Obsolete" }));
            await pending.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(false, vm.FavoriteResults.Single().HasMetadata, "A late result cannot populate the resumed page");
            AssertEqual(true, vm.FavoriteResults.Single().IsLoadingMetadata, "The resumed lookup still owns loading state");
            current.SetResult(JsonSerializer.Serialize(new { _id = Voice, title = "Current" }));
            await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
            AssertEqual("Current", vm.FavoriteResults.Single().Title, "Fresh metadata reaches the resumed card");
            AssertEqual(false, vm.FavoriteResults.Single().IsLoadingMetadata, "The accepted result clears the spinner");

            // A different account must resolve the same liked ID in its own scope.
            vm.GuideBackCommand.Execute(null);
            vm.ApiKey = AppliedKey;
            var interrupted = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (_, _, _) => interrupted.Task;
            vm.GuideNextCommand.Execute(null);
            var interruptedLoad = vm.PendingFavoriteMetadataTask;
            try
            {
                for (var step = 2; step < 6; step++)
                    vm.GuideNextCommand.Execute(null);
                AssertEqual(true, vm.IsGenerationStep && !vm.ShowVoiceBrowser, "Likes remain inactive through generation");
                AssertEqual(3, http.GetCallCount, "Only revisiting Voice starts a lookup with the new key");
            }
            finally
            {
                interrupted.SetResult(JsonSerializer.Serialize(new { _id = Voice, title = "Interrupted" }));
                await interruptedLoad.WaitAsync(RegressionExecution.Timeout);
            }
            http.GetAsyncHandler = (_, _, _) => Task.FromResult(JsonSerializer.Serialize(new { _id = Voice, title = "Editor" }));
            vm.GuideNextCommand.Execute(null);
            await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(true, vm.IsFullEditor && vm.IsFavoritesMode, "Finish restores the active Likes tab");
            AssertEqual(4, http.GetCallCount, "The editor resumes the interrupted Likes lookup exactly once");
            AssertEqual("Editor", vm.FavoriteResults.Single().Title, "Only the current editor lookup can update the card");
            AssertEqual("", settings.VoiceId, "Loading likes never applies a voice");
            AssertEqual(0, session.Calls, "Loading likes and switching steps never synthesize");
        }
        finally
        {
            previous.TrySetCanceled();
            current.TrySetCanceled();
            await Task.WhenAll(pending, vm.PendingFavoriteMetadataTask).WaitAsync(RegressionExecution.Timeout);
        }
    }

    internal static async Task PlaybackOwnershipAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { Guide = GuideProgress.Voice, ApiKey = AppliedKey, AudioFormat = "mp3" };
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = "{\"credit\":\"1\"}";
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new StreamingSessionDouble { Handler = (_, _, token) => finish.Task.WaitAsync(token) };
        using var plugin = new Main(null, streamingSessionFactory: () => host);
        plugin.Init(CreateContext(settings: settings, httpService: service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        var voice = new VoiceSearchItem { Id = Voice, Title = "Offline voice" };
        vm.SearchResults = [voice];
        vm.SelectVoiceCommand.Execute(voice);
        vm.GuideNextCommand.Execute(null);
        vm.SelectedAvailableModel = FishAudioModelPolicy.S2ProModel;
        AssertEqual(0, host.Calls, "Applying a voice and choosing a model do not start a session");

        var reading = plugin.PlayAudioAsync("host reading");
        try
        {
            await host.Entered.Task.WaitAsync(RegressionExecution.Timeout);
            AssertEqual("host reading", host.Text, "Only host text reaches the synthesis request");
            AssertEqual(Voice, host.Request!.VoiceId, "Formal reading uses the applied voice");
            AssertEqual(FishAudioModelPolicy.S2ProModel, host.Request.Model, "Formal reading uses the selected model");
            AssertEqual(AppliedKey, host.Request.ApiKey, "Formal reading uses the captured credential");
            AssertEqual("mp3", host.Request.AudioFormat, "Formal reading retains the saved output format");
            vm.GuideBackCommand.Execute(null);
            AssertEqual(2, vm.GuideStep, "Host playback does not lock navigation");
            vm.LeaveGuidePage();
            for (var step = 2; step <= 6; step++)
                vm.GuideNextCommand.Execute(null);
            AssertEqual(true, vm.IsFullEditor, "The guide can finish during host playback");
            AssertEqual(false, reading.IsCompleted, "Navigation leaves the host session running");
        }
        finally
        {
            finish.TrySetResult();
            await reading.WaitAsync(RegressionExecution.Timeout);
        }
        AssertEqual(false, host.CancellationObserved, "Leaving and finishing do not cancel formal reading");
        AssertEqual(1, host.Calls, "Only the explicit host call synthesizes");
        AssertEqual(1, host.DisposeCount, "The host session is disposed exactly once");
        AssertEqual(false, JsonSerializer.Serialize(settings).Contains("host reading", StringComparison.Ordinal), "Reading text stays private");
    }
}
