using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.Net;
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
        AssertEqual(true, vm.HasMissingPermissions && vm.NeedsVoicePermission, "Startup reports missing voice access");
        AssertEqual(false, vm.ShowValidationSuccess, "Startup does not publish manual validation feedback");
        AssertNoModelFeedback(vm, snackbar);
    }

    private static HttpRequestException ModelDenial() => new(ModelAccessDenied, null, HttpStatusCode.Forbidden);

    internal static async Task RecoverHostDetailsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var (service, http) = TestHttpServiceProxy.Create();
        var snackbar = new TestSnackbar();
        var logger = new TestLogger { MinimumLevel = LogLevel.Debug };
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service, logger: logger), settings);
        const string search = SearchUrl + "&title=fixture&language=zh";
        http.GetAsyncHandler = (url, options, _) => url switch
        {
            SelfUrl => Task.FromResult(ScopedWithoutBilling),
            search when options?.Headers?["Authorization"] == "Bearer " + AppliedKey => throw ModelDenial(),
            search when options?.Headers?["Authorization"] == "Bearer dummy" =>
                Task.FromResult("""{"total":1,"items":[{"title":"Public voice"}]}"""),
            _ => throw new InvalidOperationException("Unexpected voice lookup"),
        };

        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsApiKeyVerified && vm.NeedsBillingPermission && !vm.NeedsVoicePermission,
            "A key with voice and speech access starts with only billing missing");
        vm.SearchQuery = "fixture";
        vm.EditSearchOptions(["zh"], "score");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertGets(http, (SelfUrl, AppliedKey), (search, AppliedKey), (search, "dummy"));
        AssertEqual("Public voice", vm.SearchResults.Single().Title, "The anonymous result replaces a recoverable denial");
        AssertEqual(true, vm.IsApiKeyVerified && vm.NeedsBillingPermission && vm.NeedsVoicePermission,
            "Model denial updates the same key without disturbing speech or the known billing restriction");
        AssertEqual(false, vm.IsSearching || vm.HasValidationError, "No stuck request or failed validation");
        AssertEqual(0, snackbar.ErrorCount, "Do not display the first error");
        AssertEqual(null, snackbar.LastWarning, "No warning after recovery");
        AssertEqual(true, logger.Contains(LogLevel.Debug, "retry-anonymous") && logger.Contains(LogLevel.Debug, "reason=Models"),
            "A structured denial is observable without the response body");
        AssertEqual(false, logger.Contains(LogLevel.Error, "Search") || logger.Contains(AppliedKey)
            || logger.Contains("private-response"), "The first error and credentials do not leak into logs");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertGets(http, (SelfUrl, AppliedKey), (search, AppliedKey), (search, "dummy"), (search, "dummy"));
    }

    private static HttpRequestException Rejected() => new("private-response", null, HttpStatusCode.Unauthorized);

    internal static async Task RecoverPagingAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var (service, http) = TestHttpServiceProxy.Create();
        var snackbar = new TestSnackbar();
        var logger = new TestLogger { MinimumLevel = LogLevel.Debug };
        var page = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cache = new VoiceMetadataCache();
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service, logger: logger), settings,
            null, null, voiceMetadataCache: cache);
        http.GetAsyncHandler = (url, _, _) => http.GetCallCount switch
        {
            1 or 6 when url == SelfUrl => Task.FromResult(ScopedWithBilling),
            2 => Task.FromResult("""{"total":7,"has_more":true,"items":[{"title":"First"}]}"""),
            3 => throw ModelDenial(),
            4 => page.Task,
            5 or 7 => Task.FromResult(Detail(Selected, "Detail")),
            _ => throw new InvalidOperationException("Extra request"),
        };
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        vm.SearchQuery = "voice";
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        vm.SearchQuery = "edited draft";
        var next = vm.NextPageCommand.ExecuteAsync(null);
        try
        {
            AssertEqual(true, vm.IsSearching, "The same busy state covers the retry");
            AssertEqual("First", vm.SearchResults.Single().Title, "Pending retry retains the previous page");
            AssertEqual(4, http.GetCallCount, "No pre-check or hidden self request");
            AssertEqual(http.GetUrls[2], http.GetUrls[3], "Page and search criteria are identical");
            AssertEqual(true, http.GetUrls[3].Contains("page_number=2") && http.GetUrls[3].Contains("voice"), "Retry uses committed criteria");
        }
        finally
        {
            page.TrySetResult(JsonSerializer.Serialize(new { total = 7, items = new[] { new { _id = Other, title = "Second" } } }));
            await next.WaitAsync(RegressionExecution.Timeout);
        }
        AssertEqual(false, vm.IsSearching, "Busy ends after publication");
        AssertEqual(2, vm.SearchPage, "The requested page commits once");
        AssertEqual("Second", vm.SearchResults.Single().Title, "The anonymous response publishes");
        AssertEqual(true, cache.TryGet(Other, out _, VoiceMetadataCache.CredentialScope("")), "The result belongs to anonymous browsing");
        AssertEqual(false, cache.TryGet(Other, out _, VoiceMetadataCache.CredentialScope(AppliedKey)), "No account cache pollution");
        AssertEqual(new KeyPermissions(true, false, true), settings.CredentialIdentity.Permissions, "Do not revoke unrelated permissions");
        AssertNoModelFeedback(vm, snackbar);
        AssertEqual(true, vm.NeedsVoicePermission && vm.HasMissingPermissions, "Confirmed 403 adds model guidance immediately");
        AssertEqual(true, logger.Contains(LogLevel.Debug, "retry-anonymous"), "The retry is visible at Debug");
        AssertEqual(false, logger.Contains(LogLevel.Error, "Search") || logger.Contains(AppliedKey), "Recovered search produces no error or secret");
        vm.VoiceIdInput = Selected;
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual(false, vm.NeedsVoicePermission || vm.HasMissingPermissions, "Revalidation clears restored access");
        AssertGets(http, (SelfUrl, AppliedKey), (http.GetUrls[1], AppliedKey), (http.GetUrls[2], AppliedKey),
            (http.GetUrls[2], "dummy"), (ModelUrl + Selected, "dummy"), (SelfUrl, AppliedKey), (ModelUrl + Selected, AppliedKey));
    }

    internal static async Task RejectAndRestoreAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var (service, http) = TestHttpServiceProxy.Create();
        var snackbar = new TestSnackbar();
        var context = CreateContext(snackbar, settings, service);
        using var vm = new SettingsViewModel(context, settings);
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ClassicWithBilling,
            WalletUrl => """{"credit":"8.00"}""",
            ModelUrl + Selected when http.GetCallCount == 3 => throw Rejected(),
            ModelUrl + Selected => Detail(Selected, "Public"),
            SearchUrl => """{"total":0,"items":[]}""",
            _ => throw new InvalidOperationException("Extra request"),
        });
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual("8.00", vm.UserCredit, "Wallet populated before the key is revoked");
        vm.VoiceIdInput = Selected;
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual("Public", vm.ByIdResults.Single().Title, "Lookup survives credential revocation");
        AssertEqual(true, vm.IsKeyRejected && !vm.IsApiKeyVerified && !vm.ShowValidationSuccess, "401 invalidates previous key success");
        AssertEqual(false, vm.NeedsVoicePermission || vm.HasMissingPermissions, "401 does not establish a scope denial");
        AssertEqual("", vm.UserCredit, "401 clears the previous balance");
        AssertEqual(false, vm.RefreshCreditCommand.CanExecute(null) || settings.CredentialIdentity.IsClassic, "No stale Classic or wallet grant");
        await vm.RefreshCreditSilentlyAsync();
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(0, snackbar.ErrorCount, "No error on a successful retry");
        AssertEqual(false, FishAudioRequestPolicy.AllowsSynthesis(context, settings.CredentialIdentity), "Unauthorized key cannot synthesize");
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsApiKeyVerified && !vm.IsKeyRejected, "Explicit verification can restore authorization");
        AssertGets(http, (SelfUrl, AppliedKey), (WalletUrl, AppliedKey), (ModelUrl + Selected, AppliedKey),
            (ModelUrl + Selected, "dummy"), (SearchUrl, "dummy"), (SelfUrl, AppliedKey), (SearchUrl, AppliedKey));
    }

    internal static async Task RetryBoundariesAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var failure in new Exception[]
        {
            new HttpRequestException("models:read", null, HttpStatusCode.Forbidden),
            new HttpRequestException(WalletScopeDenial, null, HttpStatusCode.Forbidden),
            new HttpRequestException(WalletAccessDenied, null, HttpStatusCode.Forbidden),
            new HttpRequestException(ModelAccessDenied),
            new HttpRequestException(ModelAccessDenied, null, HttpStatusCode.BadRequest),
            new HttpRequestException(ModelAccessDenied + " trailing", null, HttpStatusCode.Forbidden),
            new HttpRequestException("Forbidden: 403 (Forbidden), Details: " + ModelAccessDenied, null, HttpStatusCode.Forbidden),
            new HttpRequestException(ModelAccessDenied.Replace("[\"models:read\"]", "[\"billing:read\"]"), null, HttpStatusCode.Forbidden),
            new HttpRequestException("missing", null, HttpStatusCode.NotFound),
            new HttpRequestException("busy", null, HttpStatusCode.TooManyRequests),
            new HttpRequestException("upstream", null, HttpStatusCode.BadGateway),
            new HttpRequestException("offline"), new TimeoutException(),
        })
        {
            var settings = new Settings { ApiKey = AppliedKey };
            var (service, http) = TestHttpServiceProxy.Create();
            http.GetException = failure;
            var snackbar = new TestSnackbar();
            using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings);
            await vm.SearchVoicesCommand.ExecuteAsync(null);
            AssertGets(http, (SearchUrl, AppliedKey));
            AssertEqual(AppliedKey, settings.VoiceApiKey, "An unrelated failure leaves the route intact");
            AssertEqual(1, snackbar.ErrorCount, "Only one failure is visible");
        }
        foreach (var key in new[] { "", "dummy", AppliedKey })
        {
            var settings = new Settings { ApiKey = key };
            var (service, http) = TestHttpServiceProxy.Create();
            var snackbar = new TestSnackbar();
            using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings);
            http.GetException = ModelDenial();
            await vm.SearchVoicesCommand.ExecuteAsync(null);
            AssertEqual(key == AppliedKey ? 2 : 1, http.GetCallCount, "An anonymous denial is terminal");
            AssertEqual(null, settings.CredentialIdentity.Permissions, "No invented TTS or billing grant");
            AssertEqual(1, snackbar.ErrorCount, "Only the final error is shown");
            AssertEqual("STranslate_Plugin_Tts_FishAudio_Voice_AnonymousDenied", snackbar.LastError, "Report the failed anonymous request");
        }
    }

    internal static async Task StaleDenialAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var edit in new[] { false, true })
        {
            var settings = new Settings { ApiKey = AppliedKey };
            var (service, http) = TestHttpServiceProxy.Create();
            var snackbar = new TestSnackbar();
            using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings);
            var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (url, _, _) => url == SelfUrl ? Task.FromResult(ScopedWithBilling) : pending.Task;
            var search = vm.SearchVoicesCommand.ExecuteAsync(null);
            if (edit)
            {
                vm.ApiKey = "";
                vm.ApiKey = AppliedKey;
            }
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            pending.SetException(Rejected());
            await search.WaitAsync(RegressionExecution.Timeout);
            AssertGets(http, (SearchUrl, AppliedKey), (SelfUrl, AppliedKey));
            AssertEqual(AppliedKey, settings.VoiceApiKey, "A newer self result wins over an older 401");
            AssertEqual(false, vm.IsSearching || vm.IsKeyRejected, "No stale busy or rejection state");
            AssertNoModelFeedback(vm, snackbar);
        }
    }

    internal static async Task ConcurrentFavoritesAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey, FavoriteVoiceIds = [Selected, Other] };
        var (service, http) = TestHttpServiceProxy.Create();
        var first = new TaskCompletionSource<string>();
        var second = new TaskCompletionSource<string>();
        var snackbar = new TestSnackbar();
        var cache = new VoiceMetadataCache();
        http.GetAsyncHandler = (url, options, _) =>
        {
            var id = url[ModelUrl.Length..];
            if (options?.Headers?["Authorization"] == "Bearer dummy")
                return Task.FromResult(Detail(id, "Public"));
            return id == Selected ? first.Task : second.Task;
        };
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings,
            null, null, voiceMetadataCache: cache);
        vm.SwitchToFavoritesCommand.Execute(null);
        AssertEqual(2, http.GetCallCount, "Both initial lookups are in flight");
        first.SetException(ModelDenial());
        second.SetException(Rejected());
        await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(4, http.GetCallCount, "Each card recovers once");
        AssertEqual(true, vm.IsKeyRejected, "A concurrent 401 takes priority over models denial");
        foreach (var card in vm.FavoriteResults)
        {
            AssertEqual(false, card.IsLoadingMetadata, "No abandoned loading state");
            AssertEqual("Public", card.Title, "Each recovered card updates");
            AssertEqual(true, cache.TryGet(card.Id, out _, VoiceMetadataCache.CredentialScope("")), "Only anonymous metadata is stored");
        }
        AssertEqual(0, snackbar.ErrorCount, "Recovery is silent");
    }

    internal static async Task RecoverSelectedPreviewAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings
        {
            ApiKey = AppliedKey, VoiceId = Selected,
            CachedVoice = new CachedVoiceInfo { Title = "Saved", SampleAudioUrl = PreviewSuite.CreateExpiredPreviewUrl("old.mp3") },
        };
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (_, _, _) => http.GetCallCount == 1
            ? throw ModelDenial() : Task.FromResult(Detail(Selected, "Public"));
        var player = new TestPreviewAudioPlayer();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings,
            null, null, previewAudioPlayerFactory: () => player);
        await vm.ToggleDisplayPreviewCommand.ExecuteAsync(null).WaitAsync(RegressionExecution.Timeout);
        AssertGets(http, (ModelUrl + Selected, AppliedKey), (ModelUrl + Selected, "dummy"));
        AssertEqual("Public", settings.CachedVoice?.Title, "Refresh commits the retried metadata");
        AssertEqual(1, http.GetAsStreamCallCount, "Do not retry the sample download");
        AssertEqual(1, player.PlayCallCount, "Play only once");
    }

    internal static async Task StartupDenialAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var unauthorized in new[] { true, false })
        {
            var settings = new Settings { ApiKey = AppliedKey, VoiceId = Selected };
            var (service, http) = TestHttpServiceProxy.Create();
            var wallet = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var retried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (url, options, _) =>
            {
                if (url == SelfUrl) return Task.FromResult(ScopedWithBilling);
                if (url == WalletUrl) return wallet.Task;
                if (options?.Headers?["Authorization"] != "Bearer dummy")
                    throw unauthorized ? Rejected() : ModelDenial();
                retried.TrySetResult();
                return Task.FromResult(Detail(Selected, "Public"));
            };
            using var plugin = new Main();
            plugin.Init(CreateContext(settings: settings, httpService: service));
            try { await retried.Task.WaitAsync(RegressionExecution.Timeout); }
            finally
            {
                wallet.TrySetResult("""{"credit":"3.45"}""");
                await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            }
            var vm = plugin.GetOrCreateSettingsViewModel();
            AssertEqual("Public", vm.CachedVoiceTitle, "The selected voice refresh uses the retry");
            AssertEqual(unauthorized ? "" : "3.45", vm.UserCredit, "Only a 401 invalidates the pending wallet");
            AssertEqual(unauthorized, vm.IsKeyRejected, "Late-created settings sees the current credential state");
            AssertEqual(!unauthorized, vm.NeedsVoicePermission, "Only a scoped denial shows the voice access row");
            AssertGets(http, (SelfUrl, AppliedKey), (WalletUrl, AppliedKey), (ModelUrl + Selected, AppliedKey),
                (ModelUrl + Selected, "dummy"));
        }
    }

    private static string Detail(string id, string title) =>
        JsonSerializer.Serialize(new { _id = id, title, samples = new[] { new { audio = Sample } } });

    private static void AssertNoModelFeedback(SettingsViewModel vm, TestSnackbar snackbar)
    {
        AssertEqual(true, vm.IsApiKeyVerified, "Missing model listing access does not invalidate speech");
        AssertEqual(false, vm.HasValidationError || vm.IsSpeechRestricted || vm.IsBillingRestricted,
            "Optional model access does not restrict speech or billing");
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
