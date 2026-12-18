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

    internal static async Task StepConditionsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = "{\"credit\":\"0\"}";
        var session = new StreamingSessionDouble();
        using var plugin = new Main(null, streamingSessionFactory: () => session);
        var context = CreateContext(settings: settings, httpService: service);
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        AssertEqual(1, vm.GuideStep, "A new service starts at account setup");
        vm.ApiKey = AppliedKey;
        vm.GuideNextCommand.Execute(null);
        AssertEqual(1, vm.GuideStep, "Entering a key alone cannot advance");
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(true, vm.GuideNextCommand.CanExecute(null), "Advance while the result is still visible");
        vm.ApiKey = DraftKey;
        AssertEqual(false, vm.GuideNextCommand.CanExecute(null), "New key requires another validation");
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        vm.GuideNextCommand.Execute(null);
        AssertEqual(2, vm.GuideStep, "Validation opens voice selection");
        AssertEqual(false, vm.GuideNextCommand.CanExecute(null), "A listed voice must be applied");
        vm.GuideBackCommand.Execute(null);
        AssertEqual(1, vm.GuideStep, "Back is unconditional even without a voice");
        vm.GuideNextCommand.Execute(null);

        var voice = new VoiceSearchItem { Id = Voice, Title = "Offline voice" };
        vm.SearchQuery = "transient search";
        vm.SearchResults = [voice];
        AssertEqual(false, vm.GuideNextCommand.CanExecute(null), "Search alone cannot advance");
        vm.SelectVoiceCommand.Execute(voice);
        AssertEqual(true, vm.GuideNextCommand.CanExecute(null), "No preview sample or favorite is required");
        vm.ClearVoiceCommand.Execute(null);
        AssertEqual(false, vm.GuideNextCommand.CanExecute(null), "Clearing revokes the voice gate");
        vm.SelectVoiceCommand.Execute(voice);
        vm.GuideNextCommand.Execute(null);
        AssertEqual(3, vm.GuideStep, "An applied voice opens the reading step");
        AssertEqual(true, vm.RecommendFreeModel && !vm.ShowPlaybackCost, "Recommend the available free option without a fee warning");
        vm.SelectedAvailableModel = FishAudioModelPolicy.S3ProModel;
        AssertEqual(true, vm.ShowPlaybackCost, "A paid model shows the cost warning");
        AssertEqual(false, vm.GuidePlayCommand.CanExecute(" "), "Empty samples cannot play");
        vm.GuideBackCommand.Execute(null);
        AssertEqual(2, vm.GuideStep, "Change returns to voice selection");
        vm.GuideNextCommand.Execute(null);
        var proxy = (ContextProxy)(object)context;
        proxy.OnSave = () => throw new IOException("simulated write failure");
        vm.GuideNextCommand.Execute(null);
        AssertEqual(3, vm.GuideStep, "Failed completion keeps the guide open");
        AssertEqual(GuideProgress.Reading, settings.Guide, "Failed completion leaves the stored step intact");
        proxy.OnSave = null;
        vm.GuideNextCommand.Execute(null);
        AssertEqual(true, vm.IsFullEditor, "Finish without synthesizing a sample");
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

    internal static async Task RestoreAfterRestartAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var (validKey, hasVoice, expected) in new[] { (true, true, 3), (true, false, 2), (false, true, 1) })
        {
            var saved = new Settings
            {
                Guide = GuideProgress.Reading, ApiKey = AppliedKey, VoiceId = hasVoice ? Voice : "",
                AudioFormat = "mp3", Mp3Bitrate = 128, Speed = 1.25, SelectedModel = FishAudioModelPolicy.S2ProModel,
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
            AssertEqual(false, vm.GuideNextCommand.CanExecute(null), "Pending startup must not authorize an old key");
            balance.SetResult(validKey ? "{\"credit\":\"1\"}" : "null");
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            await WaitUntilAsync(() => vm.GuideStep == expected && !vm.IsLoadingCredit, "resume the verified service");
            AssertEqual(false, vm.ShowValidationSuccess, "Startup cannot replay a validation hint");
            AssertEqual(GuideProgress.Reading, copy.Guide, "Recovery does not overwrite saved progress");
            if (!validKey)
            {
                http.GetAsyncHandler = (_, _, _) => Task.FromResult("{\"credit\":\"1\"}");
                await vm.RefreshCreditCommand.ExecuteAsync(null);
                vm.GuideNextCommand.Execute(null);
                AssertEqual(3, vm.GuideStep, "Revalidation restores the previous voice and step");
            }
            AssertEqual(0, session.Calls, "Never synthesize on resume");
            AssertEqual("mp3", copy.AudioFormat, "Keep the existing format");
            AssertEqual(128, copy.Mp3Bitrate, "Keep the existing bitrate");
            AssertEqual(1.25, copy.Speed, "Keep the existing speed");
            vm.GuideBackCommand.Execute(null);
            AssertEqual(GuideProgress.Reading, saved.Guide, "Copies have independent progress");
        }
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
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(true, vm.IsGuiding, "Skipping needs a second action");
        vm.RequestSkipCommand.Execute(null);
        vm.CancelSkipCommand.Execute(null);
        AssertEqual(false, vm.IsConfirmingSkip, "Cancel stays in setup");
        var proxy = (ContextProxy)(object)context;
        proxy.OnSave = () => throw new IOException("simulated save failure");
        vm.RequestSkipCommand.Execute(null);
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(GuideProgress.Account, settings.Guide, "Failed storage keeps the old progress");
        AssertEqual(1, vm.GuideStep, "A failed write must not hide setup");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Guide_SaveFailed", snackbar.LastError, "Explain the failed save");
        proxy.OnSave = null;
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(GuideProgress.Skipped, settings.Guide, "Confirmed skip persists");
        AssertEqual(AppliedKey, settings.ApiKey, "Skip keeps edits");
        AssertEqual(true, vm.IsFullEditor, "Skip opens settings");

        foreach (var existing in new[] { settings, JsonSerializer.Deserialize<Settings>("{}")!, new Settings { Guide = GuideProgress.Completed } })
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
        vm.RequestSkipCommand.Execute(null);
        dropSave = true;
        vm.ConfirmSkipCommand.Execute(null);
        AssertEqual(1, vm.GuideStep, "A swallowed host write failure keeps setup open");
        AssertEqual(GuideProgress.Account, disk.Guide, "The saved step remains unchanged");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Guide_SaveFailed", snackbar.LastError, "Report the missing write");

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
        var settings = new Settings { Guide = GuideProgress.Voice, ApiKey = AppliedKey };
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = "{\"credit\":\"1\"}";
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: settings, httpService: service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        var voice = new VoiceSearchItem
        {
            Id = Voice, Title = "Preview", SampleAudioUrl = "https://platform.r2.fish.audio/audio/pending.mp3",
        };
        vm.SearchResults = [voice];
        foreach (var unload in new[] { true, false })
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
                if (unload) vm.LeaveGuidePage();
                else vm.GuideBackCommand.Execute(null);
                AssertEqual(true, captured.IsCancellationRequested, "Leaving retires pending voice requests");
                AssertEqual(null, vm.PreparingPreviewVoiceId, "Leaving removes pending preview state");
            }
            finally
            {
                response.TrySetCanceled();
                await preview.WaitAsync(RegressionExecution.Timeout);
            }
        }
    }

    internal static async Task PlaybackOwnershipAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { Guide = GuideProgress.Reading, ApiKey = AppliedKey, VoiceId = Voice };
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(
            url.Contains("/wallet/", StringComparison.Ordinal) ? "{\"credit\":\"1\"}" : "null");
        var sample = new StreamingSessionDouble { Handler = (_, _, token) => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new StreamingSessionDouble { Handler = (_, _, token) => finish.Task.WaitAsync(token) };
        var stopped = new StreamingSessionDouble { Handler = (_, _, token) => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        var sessions = new Queue<StreamingSessionDouble>([stopped, sample, host]);
        using var plugin = new Main(null, streamingSessionFactory: sessions.Dequeue);
        plugin.Init(CreateContext(settings: settings, httpService: service));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var vm = plugin.GetOrCreateSettingsViewModel();
        var pending = vm.GuidePlayCommand.ExecuteAsync("cancel on departure");
        await stopped.Entered.Task.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(false, vm.ToggleDisplayPreviewCommand.CanExecute(null), "Avatar preview cannot overlap sample reading");
        vm.GuideBackCommand.Execute(null);
        await pending.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, stopped.CancellationObserved, "Leaving the reading step cancels its own session");
        AssertEqual(1, stopped.DisposeCount, "Cancellation releases the guide session");
        AssertEqual(true, vm.ToggleDisplayPreviewCommand.CanExecute(null), "Preview is available after reading stops");
        vm.GuideNextCommand.Execute(null);
        var first = vm.GuidePlayCommand.ExecuteAsync("transient sample");
        await sample.Entered.Task.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(Voice, sample.Request!.VoiceId, "Use the applied voice");
        AssertEqual(settings.SelectedModel, sample.Request.Model, "Use the selected model");
        AssertEqual(settings.ApiKey, sample.Request.ApiKey, "Use the captured key");
        AssertEqual(settings.AudioFormat, sample.Request.AudioFormat, "Use the saved output format");
        var reading = plugin.PlayAudioAsync("host reading");
        await host.Entered.Task.WaitAsync(RegressionExecution.Timeout);
        vm.GuideBackCommand.Execute(null);
        await first.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, sample.CancellationObserved, "Host playback supersedes the sample");
        AssertEqual(false, host.CancellationObserved, "Leaving the guide must not stop subsequent host playback");
        finish.SetResult();
        await reading.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, sample.DisposeCount, "Dispose each guide session exactly once");
        AssertEqual(false, JsonSerializer.Serialize(settings).Contains("transient sample", StringComparison.Ordinal), "Sample text is private to the view");
    }
}
