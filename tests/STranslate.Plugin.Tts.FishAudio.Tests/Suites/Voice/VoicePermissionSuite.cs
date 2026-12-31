using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.Text.Json;
using static AccountRequestFixture;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static TestAssertions;

internal static class VoicePermissionSuite
{
    private const string WithoutModels = """{"key_type":"scoped","effective_scopes":["tts:write","billing:read"]}""";
    private const string SearchUrl = "https://api.fish.audio/model?page_size=6&page_number=1&sort_by=score";
    private const string ModelUrl = "https://api.fish.audio/model/";
    private const string Selected = "11111111111111111111111111111111";
    private const string Other = "22222222222222222222222222222222";
    private const string Sample = "https://platform.r2.fish.audio/audio/refreshed.mp3";

    internal static async Task ManualCheckChangesSearchAndLookupRouteAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var snackbar = new TestSnackbar();
        var settings = new Settings { ApiKey = AppliedKey };
        var (service, http) = TestHttpServiceProxy.Create();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken searchToken = default;
        var permissions = WithoutModels;
        http.GetAsyncHandler = (url, _, token) =>
        {
            if (url == SearchUrl && http.GetCallCount == 1)
            {
                searchToken = token;
                return pending.Task;
            }

            return Task.FromResult(url switch
            {
                SelfUrl => permissions,
                SearchUrl => JsonSerializer.Serialize(new { total = 1, items = new[] { new { _id = Selected, title = "Public result" } } }),
                ModelUrl + Other => Detail(Other, permissions == WithoutModels ? "Public detail" : "Account detail"),
                _ => throw new InvalidOperationException("Unexpected discovery request"),
            });
        };
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings);
        var previous = vm.SearchVoicesCommand.ExecuteAsync(null);
        try
        {
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(true, searchToken.IsCancellationRequested, "Losing listing access retires pending authenticated search");
            AssertNoModelFeedback(vm, snackbar);
        }
        finally
        {
            pending.TrySetResult(JsonSerializer.Serialize(new { total = 1, items = new[] { new { _id = Selected, title = "Old account result" } } }));
            await previous.WaitAsync(RegressionExecution.Timeout);
        }
        AssertEqual(false, vm.HasSearched, "A late authenticated response cannot publish after the route changes");
        AssertEqual(2, http.GetCallCount, "A manual permission check does not retry the retired search");

        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual("Public result", vm.SearchResults.Single().Title, "Discovery remains available without listing access");
        vm.VoiceIdInput = Other;
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual("Public detail", vm.ByIdResults.Single().Title, "Lookup uses the anonymous response");
        AssertNoModelFeedback(vm, snackbar);

        permissions = ScopedWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual("Public detail", vm.ByIdResults.Single().Title, "Restoring model access keeps existing cards until a new lookup");
        vm.VoiceIdInput = Other;
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual("Account detail", vm.ByIdResults.Single().Title, "Authenticated lookup cannot inherit an anonymous cache hit");
        AssertGets(http, (SearchUrl, AppliedKey), (SelfUrl, AppliedKey), (SearchUrl, "dummy"),
            (ModelUrl + Other, "dummy"), (SelfUrl, AppliedKey), (ModelUrl + Other, AppliedKey));
        AssertNoModelFeedback(vm, snackbar);
    }

    internal static async Task AnonymousFavoritesAndPreviewRecoveryAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings
        {
            ApiKey = AppliedKey, VoiceId = Selected, FavoriteVoiceIds = [Other],
            CachedVoice = new CachedVoiceInfo { Title = "Saved", SampleAudioUrl = PreviewSuite.CreateExpiredPreviewUrl("old.mp3") },
        };
        var snackbar = new TestSnackbar();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => WithoutModels,
            ModelUrl + Other => Detail(Other, "Liked voice"),
            ModelUrl + Selected => Detail(Selected, "Refreshed voice"),
            _ => throw new InvalidOperationException("Unexpected favorite or preview request"),
        });
        var player = new TestPreviewAudioPlayer();
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings, null, null,
            previewAudioPlayerFactory: () => player);
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(1, http.GetCallCount, "A key check cannot reload hidden favorites or selected metadata");
        vm.SwitchToFavoritesCommand.Execute(null);
        await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual("Liked voice", vm.FavoriteResults.Single().Title, "The visible favorite resolves over the anonymous route");

        await vm.ToggleDisplayPreviewCommand.ExecuteAsync(null).WaitAsync(RegressionExecution.Timeout);
        AssertEqual("Refreshed voice", settings.CachedVoice?.Title, "Anonymous recovery saves the current selected voice metadata");
        AssertEqual(Sample, http.LastGetStreamUrl, "The player receives the refreshed sample");
        AssertEqual(1, http.GetAsStreamCallCount, "The sample is fetched exactly once");
        AssertEqual(false, http.LastGetStreamOptions?.Headers?.Keys.Any(
            key => string.Equals(key, "Authorization", StringComparison.OrdinalIgnoreCase)) == true,
            "The sample resource receives neither account nor dummy credentials");
        AssertEqual(1, player.PlayCallCount, "The local fake player accepts the recovered sample");
        AssertGets(http, (SelfUrl, AppliedKey), (ModelUrl + Other, "dummy"), (ModelUrl + Selected, "dummy"));
        AssertNoModelFeedback(vm, snackbar);
    }

    internal static async Task StartupResolvesSelectedVoiceBeforeWalletAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey, VoiceId = Selected };
        var snackbar = new TestSnackbar();
        var (service, http) = TestHttpServiceProxy.Create();
        var wallet = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (url, _, _) =>
        {
            if (url == SelfUrl) return Task.FromResult(WithoutModels);
            if (url == WalletUrl) return wallet.Task;
            if (url != ModelUrl + Selected) throw new InvalidOperationException("Unexpected startup request");
            requested.TrySetResult();
            return Task.FromResult(Detail(Selected, "Public selected voice"));
        };
        using var plugin = new Main();
        plugin.Init(CreateContext(snackbar, settings, service));
        try
        {
            await requested.Task.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(false, plugin.PendingStartupTask.IsCompleted, "The wallet remains pending while metadata uses the confirmed route");
            AssertGets(http, (SelfUrl, AppliedKey), (WalletUrl, AppliedKey), (ModelUrl + Selected, "dummy"));
        }
        finally
        {
            wallet.TrySetResult("""{"credit":"3.45"}""");
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        }
        var vm = plugin.GetOrCreateSettingsViewModel();
        AssertEqual("Public selected voice", vm.CachedVoiceTitle, "Startup publishes the selected voice from the anonymous request");
        AssertEqual("3.45", vm.UserCredit, "Voice routing does not change wallet authorization");
        AssertEqual(false, vm.HasMissingPermissions || vm.ShowValidationSuccess, "Startup does not publish manual validation feedback");
        AssertNoModelFeedback(vm, snackbar);
    }

    private static string Detail(string id, string title) =>
        JsonSerializer.Serialize(new { _id = id, title, samples = new[] { new { audio = Sample } } });

    private static void AssertNoModelFeedback(SettingsViewModel vm, TestSnackbar snackbar)
    {
        AssertEqual(true, vm.IsApiKeyVerified, "Missing model listing access does not invalidate speech");
        AssertEqual(false, vm.HasValidationError || vm.IsSpeechRestricted || vm.IsBillingRestricted,
            "Missing model listing access does not add an error or a missing permission to the comparison");
        AssertEqual(0, snackbar.ErrorCount, "Anonymous routing does not raise an error");
        AssertEqual(null, snackbar.LastWarning, "Anonymous routing does not raise a warning");
    }

    private static void AssertGets(TestHttpServiceProxy http, params (string Url, string Token)[] expected)
    {
        AssertEnumerableEqual(expected.Select(request => request.Url), http.GetUrls, "Only the intended account and metadata routes run");
        for (var index = 0; index < expected.Length; index++)
        {
            var options = http.GetOptionsByUrl[index].Options;
            var headers = AssertHeaders(options, "Account and metadata requests carry explicit authorization");
            AssertEqual(true, headers["Authorization"] == "Bearer " + expected[index].Token, $"Request {index + 1} uses its own route credential");
            AssertEqual(TimeSpan.FromSeconds(15), options?.Timeout, "All account and metadata calls have bounded timeouts");
        }
    }
}
