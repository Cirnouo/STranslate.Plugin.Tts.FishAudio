using System.Net;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static FavoriteVoicesSuite;
using static TestAssertions;

internal static class FavoritePageFlowSuite
{
    internal static void FullListRollback()
    {
        var settings = new Settings { VoiceId = Id(1), FavoriteVoiceIds = [.. Enumerable.Range(1, 300).Select(Id)] };
        var original = settings.FavoriteVoiceIds.ToArray();
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: settings, httpService: service, snackbar: snackbar, logger: logger);
        var host = (ContextProxy)(object)context;
        using var vm = new SettingsViewModel(context, settings);
        var selected = new VoiceSearchItem { Id = Id(1) };
        var other = new VoiceSearchItem { Id = Id(301) };
        vm.SearchResults = [selected, other];
        vm.FavoritePageInput = "050";
        vm.CommitFavoritePageInputCommand.Execute(null);
        var last = vm.FavoriteResults;
        AssertEqual((50, "50", 6), (vm.FavoritePage, vm.FavoritePageInput, last.Count),
            "A valid leading-zero jump reaches the final six IDs");
        vm.FavoriteNextPageCommand.Execute(null);
        vm.ToggleFavoriteCommand.Execute(other);
        AssertEqual(true, snackbar.LastError?.EndsWith("Favorites_Limit", StringComparison.Ordinal) == true,
            "A full list names the limit before trying to save");
        AssertEqual(true, ReferenceEquals(last, vm.FavoriteResults) && !other.IsFavorite, "The limit preserves the current page and heart");
        AssertEqual(0, host.SaveCount, "A limit refusal never touches storage");

        host.OnSave = () => throw new IOException("private-save-message");
        vm.ToggleSelectedVoiceFavoriteCommand.Execute(null);
        AssertEqual(true, snackbar.LastError?.EndsWith("Favorites_SaveFailed", StringComparison.Ordinal) == true,
            "Storage failure has independent guidance");
        AssertEnumerableEqual(original, settings.FavoriteVoiceIds, "Standalone host settings roll back the in-place removal");
        AssertEqual(true, vm.IsSelectedVoiceFavorite && selected.IsFavorite && last[^1].IsFavorite && ReferenceEquals(last, vm.FavoriteResults),
            "Every projection of the selected voice retains its heart and row");
        AssertEqual(false, logger.Contains("private-save-message"), "Storage details are never passed to host diagnostics");
        host.OnSave = null;
        vm.ToggleFavoriteCommand.Execute(last[^1]);
        AssertEqual((299, 50, 5), (vm.FavoriteCount, vm.FavoritePage, vm.FavoriteResults.Count), "A retry updates the same final page");
        AssertEqual(false, selected.IsFavorite || vm.IsSelectedVoiceFavorite, "All matching hearts now reflect removal");
        vm.ToggleFavoriteCommand.Execute(other);
        AssertEqual((300, 50, true), (vm.FavoriteCount, vm.FavoritePage, other.IsFavorite), "A freed slot can be filled without moving pages");
        AssertEnumerableEqual(original.Skip(1).Append(Id(301)), settings.FavoriteVoiceIds, "The retry commits only the successful changes");
        AssertEqual(3, host.SaveCount, "Each accepted change and the one failed save reach storage once");
        AssertEqual(Id(1), vm.VoiceId, "Changing hearts cannot change the selected voice");
        AssertEqual(0, http.GetCallCount, "A hidden favorite list never requests metadata");
    }

    internal static async Task InterruptedPageAndMissingDetailAsync()
    {
        var clock = new ManualStreamingTimeProvider();
        var cache = new VoiceMetadataCache(clock);
        for (var id = 2; id <= 7; id++) cache.Put(Metadata(id));
        var settings = new Settings { FavoriteVoiceIds = [.. Enumerable.Range(1, 8).Select(Id)] };
        var (service, http) = TestHttpServiceProxy.Create();
        var logger = new TestLogger();
        var context = CreateContext(settings: settings, httpService: service, logger: logger);
        using var vm = new SettingsViewModel(context, settings, null, null, voiceMetadataCache: cache);
        var held = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken oldToken = default;
        CancellationTokenRegistration registration = default;
        http.GetAsyncHandler = (url, _, token) =>
        {
            if (url.EndsWith(Id(8), StringComparison.Ordinal))
            {
                oldToken = token;
                registration = token.Register(() => throw new IOException("private-cancel-message"));
                return held.Task;
            }
            return Task.FromException<string>(new HttpRequestException("private-missing-detail", null, HttpStatusCode.NotFound));
        };
        vm.SwitchToFavoritesCommand.Execute(null);
        var oldTask = vm.PendingFavoriteMetadataTask;
        var retired = vm.FavoriteResults[0];
        try
        {
            AssertEqual(true, retired.IsLoadingMetadata && !retired.HasMetadata, "The only missing first-page card is loading");
            vm.FavoriteNextPageCommand.Execute(null);
            await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(true, oldToken.IsCancellationRequested && !retired.IsLoadingMetadata, "Leaving the page cancels its request and retires its spinner");
            AssertEqual(true, logger.Contains("Favorite page cancellation failed") && !logger.Contains("private-"),
                "A broken cancellation callback is reported without leaking exception messages");
            AssertEqual(2, vm.FavoritePage, "Callback failure cannot abort the newer navigation");
            AssertEqual(2, http.GetCallCount, "Each page requested only its single cache miss");
        }
        finally
        {
            held.TrySetResult(Detail(8, "Late"));
            registration.Dispose();
        }
        await oldTask.WaitAsync(RegressionExecution.Timeout);
        var missing = vm.FavoriteResults.Single(card => card.Id == Id(1));
        AssertEqual(true, missing.IsFavorite && !missing.IsLoadingMetadata && !missing.HasMetadata && missing.MetadataError is not null,
            "An unavailable voice stays removable on the same page");
        AssertEqual(false, retired.HasMetadata || cache.TryGet(Id(8), out _), "A late success cannot refresh or cache the retired page");
        clock.Advance(TimeSpan.FromSeconds(59));
        vm.SwitchToFavoritesCommand.Execute(null);
        AssertEqual(2, http.GetCallCount, "Reopening during cooldown cannot retry a missing ID");
        clock.Advance(TimeSpan.FromSeconds(1));
        http.GetAsyncHandler = null;
        http.GetResponseJson = Detail(1, "");
        vm.SwitchToFavoritesCommand.Execute(null);
        await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, ReferenceEquals(missing, vm.FavoriteResults[^1]) && missing.HasMetadata && missing.MetadataError is null,
            "The first eligible retry recovers the existing placeholder");
        AssertEqual(Id(1), missing.Title, "Missing titles fall back to the canonical ID");
        AssertEqual(3, http.GetCallCount, "Only the explicit return after cooldown sends one more request");
        AssertEqual(0, ((ContextProxy)(object)context).SaveCount, "Metadata recovery does not rewrite Likes");
    }

    internal static void ReentrantNavigation()
    {
        var cache = new VoiceMetadataCache();
        for (var id = 1; id <= 13; id++) cache.Put(Metadata(id));
        var settings = new Settings { FavoriteVoiceIds = [.. Enumerable.Range(1, 13).Select(Id)] };
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: settings, httpService: service);
        using var vm = new SettingsViewModel(context, settings, null, null, voiceMetadataCache: cache);
        vm.SwitchToFavoritesCommand.Execute(null);
        var interrupt = nameof(vm.FavoritePage);
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != interrupt || vm.FavoritePage != 2) return;
            var jump = interrupt == nameof(vm.FavoritePage) ? "3" : "1";
            interrupt = "";
            vm.FavoritePageInput = jump;
            vm.CommitFavoritePageInputCommand.Execute(null);
        };
        vm.FavoriteNextPageCommand.Execute(null);
        AssertEqual((3, "3", Id(1)), (vm.FavoritePage, vm.FavoritePageInput, vm.FavoriteResults.Single().Id),
            "A jump from the page notification supersedes the original page turn");
        interrupt = nameof(vm.FavoritePageInput);
        vm.FavoritePrevPageCommand.Execute(null);
        AssertEqual((1, "1", Id(13)), (vm.FavoritePage, vm.FavoritePageInput, vm.FavoriteResults[0].Id),
            "A newer jump from the page draft also owns the visible cards");

        var displayed = vm.FavoriteResults[0];
        cache.Put(Metadata(13) with { Title = "New details" }, notify: false);
        displayed.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(displayed.Title)) vm.FavoriteNextPageCommand.Execute(null);
        };
        vm.SwitchToFavoritesCommand.Execute(null);
        AssertEqual((2, "2"), (vm.FavoritePage, vm.FavoritePageInput), "A turn during metadata refresh must not be overwritten");
        AssertEnumerableEqual(Enumerable.Range(2, 6).Reverse().Select(Id), vm.FavoriteResults.Select(card => card.Id),
            "The outer rebuild cannot replace the new page's card list");
        AssertEqual(0, http.GetCallCount, "All reentrant navigations use the shared metadata cache");
    }

    internal static async Task LeaveDuringDetailPublicationAsync()
    {
        var settings = new Settings { FavoriteVoiceIds = [Id(1), Id(2)] };
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = Detail(2, "Now loaded");
        var context = CreateContext(settings: settings, httpService: service);
        using var vm = new SettingsViewModel(context, settings);
        var duplicate = new VoiceSearchItem { Id = Id(2), Title = "Before" };
        vm.SearchResults = [duplicate];
        var retired = vm.FavoriteResults[0];
        duplicate.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(duplicate.Title)) vm.BrowseMode = VoiceBrowseMode.Search;
        };
        vm.SwitchToFavoritesCommand.Execute(null);
        await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(VoiceBrowseMode.Search, vm.BrowseMode, "A detail update can synchronously switch away from Likes");
        AssertEqual("Now loaded", duplicate.Title, "The initiating card accepted the current detail");
        AssertEqual(false, retired.HasMetadata || retired.IsLoadingMetadata, "The retired view receives no further projection");
        AssertEqual(1, http.GetCallCount, "Queued detail work stops before sending the next ID");

        http.GetResponseJson = Detail(1, "Second detail");
        vm.SwitchToFavoritesCommand.Execute(null);
        await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        AssertEnumerableEqual(new[] { "Now loaded", "Second detail" }, vm.FavoriteResults.Select(card => card.Title),
            "Reopening restores the first card from cache and loads the remaining ID");
        AssertEqual(2, http.GetCallCount, "Reopening fetches just the missing detail");
        AssertEnumerableEqual(new[] { Id(1), Id(2) }, settings.FavoriteVoiceIds, "Leaving cannot remove a membership");
    }

    internal static void LeasedVisibilityRevocation()
    {
        var directory = CreateTempDirectory();
        var storage = new Settings { FavoriteVoiceIds = [Id(1), Id(2)] };
        var clock = new ManualStreamingTimeProvider();
        var cache = new VoiceMetadataCache(clock);
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: storage, httpService: service, pluginCacheDirectoryPath: directory);
        var settings = SettingsStore.Load(context, out var lease);
        try
        {
            using var store = new FavoriteVoiceStore(directory, settings);
            var memberships = store.ReadState().Memberships;
            store.UpdateSnapshots(memberships.Select(pair => new FavoriteVoiceSnapshotUpdate(pair.Key, pair.Value,
                new FavoriteVoiceSnapshot
                {
                    VoiceId = pair.Key, Title = "Formerly public", VoiceTag = "female", ObservedAtUtc = clock.GetUtcNow(),
                }, 0)));
            AssertEqual(2, store.ReadState().Snapshots.Count, "The shared public cache starts with both memberships");
            cache.Put(Metadata(1) with { Visibility = "private" });
            using var vm = new SettingsViewModel(context, settings, null, null, settingsWriteLease: lease, voiceMetadataCache: cache);
            vm.SwitchToFavoritesCommand.Execute(null);
            AssertEnumerableEqual(new[] { Id(2) }, store.ReadState().Snapshots.Keys,
                "A known private cache hit revokes only its previous public observation when Likes opens");
            AssertEqual("female", vm.FavoriteResults[0].VoiceTag, "The other public observation stays visible");
            var active = vm.FavoriteResults[0];
            cache.Put(Metadata(2) with { Visibility = "unlisted" });
            AssertEqual(0, store.ReadState().Snapshots.Count, "A live visibility change revokes the remaining snapshot through the lease");
            AssertEqual(true, active.HasMetadata && active.VoiceTag is null && active.Title == "Favorite 2",
                "Current credentials can still display private metadata without the stale marker");
            AssertEqual(0, http.GetCallCount, "Fresh observations eliminate all detail requests");
            AssertEqual(0, ((ContextProxy)(object)context).SaveCount, "Sidecar revocations cannot rewrite the service profile");
            AssertEnumerableEqual(new[] { Id(1), Id(2) }, storage.FavoriteVoiceIds, "Both private bookmarks remain removable");
        }
        finally { SettingsStore.Retire(settings, lease); }
    }
}
