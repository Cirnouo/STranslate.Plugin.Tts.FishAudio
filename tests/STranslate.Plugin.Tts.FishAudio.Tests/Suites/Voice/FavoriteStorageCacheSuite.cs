using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static FavoriteVoicesSuite;
using static RuntimeOverrideScopes;
using static TestAssertions;

internal static class FavoriteStorageCacheSuite
{
    internal static async Task SamePathWritersKeepIdsAndCorruptFilesRemainUntouchedAsync()
    {
        var directory = CreateTempDirectory();
        using var first = WritableStore(directory, new Settings());
        using var second = WritableStore(directory, new Settings());
        var now = new MetadataTestClock().GetUtcNow();
        var firstSnapshot = new FavoriteVoiceSnapshot { VoiceId = Id(1), Title = "First", ObservedAtUtc = now };
        var secondSnapshot = firstSnapshot with { VoiceId = Id(2), Title = "Second" };
        await Task.WhenAll(
            Task.Run(() => first.SetFavorite(Id(1), true, firstSnapshot, 1)),
            Task.Run(() => second.SetFavorite(Id(2), true, secondSnapshot, 2)));
        AssertEnumerableEqual(new[] { Id(1) }, first.Read(), "The first profile must only see its own Like");
        AssertEnumerableEqual(new[] { Id(2) }, second.Read(), "The second profile must only see its own Like");
        AssertEqual("First", first.ReadState().Snapshots.Single().Value.Title, "A concurrent writer must keep the first snapshot");
        AssertEqual("Second", second.ReadState().Snapshots.Single().Value.Title, "A concurrent writer must keep the second snapshot");
        AssertEqual(false, File.Exists(FilePath(directory)), "Profile writes must never create the legacy ID file");

        var firstMembership = first.ReadState().Memberships[Id(1)];
        var shared = second.SetFavorite(Id(1), true, null);
        AssertEqual("First", shared.Snapshots[Id(1)].Title, "A Like with no observation must reuse the public snapshot");
        var secondMembership = shared.Memberships[Id(1)];
        AssertEqual(false, ReferenceEquals(firstMembership, secondMembership), "A shared Voice ID must have distinct profile memberships");
        second.UpdateSnapshots([new(Id(1), firstMembership, null, 3)]);
        first.SetFavorite(Id(1), false);
        AssertEqual("First", second.ReadState().Snapshots[Id(1)].Title, "Neither a foreign token nor another profile's Unlike may revoke a snapshot");
        first.SetFavorite(Id(1), true);
        var visible = first.UpdateSnapshots([new(Id(1), firstMembership, null, 4)]);
        AssertEqual("First", visible.Single().Value.Title, "Re-liking must reject the old token and return only this profile's snapshots");
        second.UpdateSnapshots([new(Id(1), secondMembership, null, 5)]);
        AssertEqual(0, first.ReadState().Snapshots.Count, "A valid nonpublic observation must revoke the shared copy across profiles");
        first.SetFavorite(Id(1), false);
        first.SetFavorite(Id(1), true, firstSnapshot, 1);
        AssertEqual(false, second.ReadState().Snapshots.ContainsKey(Id(1)), "Re-liking with an older observation cannot restore revoked data");
        AssertEnumerableEqual(new[] { Id(2), Id(1) }, second.Read(), "The other profile's order survives a removal and re-like");

        foreach (var corrupt in new[] { "{broken", "{}", "[17]", new string(' ', FavoriteVoiceStore.MaximumFileBytes + 1), JsonSerializer.Serialize(Enumerable.Range(1, 301).Select(Id)) })
        {
            File.WriteAllText(FilePath(directory), corrupt);
            var before = File.ReadAllBytes(FilePath(directory));
            var legacy = JsonSerializer.Deserialize<Settings>("{\"SchemaVersion\":2}")!;
            var context = CreateContext(settings: legacy, pluginSettingsDirectoryPath: directory);
            var runtime = SettingsStore.Load(context, out var lease);
            using var view = new SettingsViewModel(context, runtime, null, null, settingsWriteLease: lease);
            AssertEqual(true, runtime.FavoriteVoiceImportPending, "Invalid legacy data must keep migration pending");
            AssertEqual(true, view.FavoritesError is not null, "Corrupt/oversized storage must be unavailable rather than look empty");
            view.ToggleFavoriteCommand.Execute(new VoiceSearchItem { Id = Id(1), Title = "New" });
            AssertEnumerableEqual(before, File.ReadAllBytes(FilePath(directory)), "A failed read must never overwrite a damaged or oversized ID file");
            AssertEqual(0, view.FavoriteCount, "Damaged persistence cannot report memory-only success");
        }
    }

    internal static async Task LeaseRetirementLinearizesIdWritesWithoutBlockingSnapshotsAsync()
    {
        var directory = CreateTempDirectory();
        var context = CreateContext(pluginSettingsDirectoryPath: directory);
        var runtime = SettingsStore.Load(context, out var lease);
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var retireStarted = new ManualResetEventSlim();
        ((ContextProxy)(object)context).OnSave = () =>
        {
            started.Set();
            if (!release.Wait(RegressionExecution.Timeout)) throw new TimeoutException("Test release missing");
        };
        using var store = new FavoriteVoiceStore(directory, runtime, ids =>
            SettingsStore.TryUpdateAndSave(context, runtime, lease, candidate =>
            {
                candidate.FavoriteVoiceIds = ids;
                return true;
            }));
        var writer = Task.Run(() => SettingsStore.TryExecuteWithWriteLease(runtime, lease, () => store.SetFavorite(Id(1), true)));
        AssertEqual(true, started.Wait(RegressionExecution.Timeout), "The authorized host save should reach its commit boundary");
        try
        {
            var snapshot = await Task.Run(() => SettingsStore.CaptureSnapshot(runtime)).WaitAsync(RegressionExecution.Timeout);
            AssertEqual(0, snapshot.FavoriteVoiceIds.Length, "An in-flight host save must leave the last committed snapshot available");
            var retirement = Task.Run(() => { retireStarted.Set(); SettingsStore.Retire(runtime, lease); });
            AssertEqual(true, retireStarted.Wait(RegressionExecution.Timeout), "Retirement should be attempting the persistence gate");
            AssertEqual(false, retirement.IsCompleted, "Retirement must wait for an already-authorized atomic commit");
            release.Set();
            AssertEqual(true, await writer.WaitAsync(RegressionExecution.Timeout), "An already-authorized write should complete before retirement");
            await retirement.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(false, SettingsStore.TryExecuteWithWriteLease(runtime, lease, () => store.SetFavorite(Id(2), true)), "Retirement that wins first must reject the next host save");
            AssertEnumerableEqual(new[] { Id(1) }, store.Read(), "Retired generation must not add another ID");
        }
        finally { release.Set(); }
    }

    internal static void MetadataCacheIsBoundedDetachedAndUsesAnIndependentClientTtl()
    {
        var clock = new MetadataTestClock();
        var cache = new VoiceMetadataCache(clock);
        var input = new CachedVoiceInfo { Title = "Detached", CoverImage = "remote-source", SampleAudioUrl = "https://platform.r2.fish.audio/sample.mp3?private=fixture" };
        cache.Put(VoiceMetadata.FromCachedVoice(Id(1), input));
        input.Title = "Later mutation";
        AssertEqual(true, cache.TryGet(Id(1), out var detached), "A fresh metadata entry is available");
        AssertEqual("Detached", detached.Title, "Cache entries must be detached from mutable selected/card metadata");
        AssertEqual("remote-source", detached.CoverImage, "Cache must retain the canonical remote cover source");
        AssertEqual(false, detached.ToString().Contains("private=fixture", StringComparison.Ordinal), "Metadata value printing must not expose signed-resource details");
        for (var number = 2; number <= VoiceMetadataCache.MaximumCount; number++) cache.Put(Metadata(number));
        cache.TryGet(Id(1), out _);
        cache.Put(Metadata(301));
        AssertEqual(true, cache.TryGet(Id(1), out _), "Recently used entries survive LRU eviction");
        AssertEqual(false, cache.TryGet(Id(2), out _), "LRU capacity should evict the least-recently-used entry");
        clock.Advance(VoiceMetadataCache.Lifetime);
        AssertEqual(false, cache.TryGet(Id(1), out _), "The explicit fifteen-minute client TTL must expire metadata independently of sample URL shape");

        var directory = CreateTempDirectory();
        var full = new Settings { FavoriteVoiceIds = Enumerable.Range(1, 300).Select(Id).ToArray() };
        using var first = new FavoriteVoiceStore(directory, full);
        var members = first.ReadState().Memberships;
        var now = clock.GetUtcNow();
        first.UpdateSnapshots(members.Select((pair, index) => new FavoriteVoiceSnapshotUpdate(pair.Key, pair.Value,
            new FavoriteVoiceSnapshot { VoiceId = pair.Key, ObservedAtUtc = pair.Key == Id(2) ? now.AddMinutes(-1) : now }, index + 1)));
        using var second = WritableStore(directory, new Settings());
        var newest = new FavoriteVoiceSnapshot { VoiceId = Id(301), ObservedAtUtc = now };
        var added = second.SetFavorite(Id(301), true, newest, 301);
        var remaining = first.ReadState().Snapshots;
        AssertEqual(299, remaining.Count, "A new profile can displace just one entry from a full shared cache");
        AssertEqual(false, remaining.ContainsKey(Id(2)), "The oldest observation must be evicted first");
        AssertEqual(true, second.ReadState().Snapshots.ContainsKey(Id(301)), "The new profile's observation must persist");
        AssertEqual(300, first.Read().Count, "Metadata eviction must preserve every Like");

        // Exercise an old page completing after the individual revocation has
        // been displaced by a full cache of newer observations.
        var revokedId = Id(3);
        var delayed = remaining[revokedId] with { ObservedAtUtc = now.AddMinutes(1) };
        first.UpdateSnapshots([new(revokedId, members[revokedId], null, 302)]);
        first.UpdateSnapshots(members.Where(pair => pair.Key != revokedId).Select((pair, index) =>
            new FavoriteVoiceSnapshotUpdate(pair.Key, pair.Value, newest with { VoiceId = pair.Key }, 303 + index)));
        second.UpdateSnapshots([new(Id(301), added.Memberships[Id(301)], newest, 602)]);
        first.UpdateSnapshots([new(revokedId, members[revokedId], delayed, 301)]);
        AssertEqual(false, first.ReadState().Snapshots.ContainsKey(revokedId), "An evicted revocation must still reject older public work");
        first.UpdateSnapshots([new(revokedId, members[revokedId], delayed, 603)]);
        AssertEqual(true, first.ReadState().Snapshots.ContainsKey(revokedId), "A new public observation may restore the snapshot");
    }

    internal static async Task FreshPublicFavoriteDisplaysAfterRestartWithoutDetailRequestAsync()
    {
        var directory = CreateTempDirectory();
        var settings = new Settings();
        var clock = new MetadataTestClock();
        var (sourceService, sourceHttp) = TestHttpServiceProxy.Create();
        sourceHttp.GetResponseJson = JsonSerializer.Serialize(new
        {
            total = 1,
            items = new[] { new { _id = Id(1), title = "Public favorite", visibility = "public", type = "tts", samples = Array.Empty<object>() } },
        });
        using (var source = new SettingsViewModel(CreateContext(settings: settings, httpService: sourceService, pluginSettingsDirectoryPath: directory),
                   settings, null, null, voiceMetadataCache: new VoiceMetadataCache(clock)))
        {
            await source.SearchVoicesCommand.ExecuteAsync(null).WaitAsync(RegressionExecution.Timeout);
            source.ToggleFavoriteCommand.Execute(source.SearchResults.Single());
        }

        clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromTicks(1));
        var reloaded = ReloadProfile(settings);
        var (restartedService, restartedHttp) = TestHttpServiceProxy.Create();
        var heldDetail = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        restartedHttp.GetAsyncHandler = (url, _, _) => new Uri(url).AbsolutePath == "/model/" + Id(1)
            ? heldDetail.Task
            : throw new InvalidOperationException("Unexpected request while opening Favorites");
        using var restarted = new SettingsViewModel(CreateContext(settings: reloaded, httpService: restartedService, pluginSettingsDirectoryPath: directory),
            reloaded, null, null, voiceMetadataCache: new VoiceMetadataCache(clock));
        restarted.SwitchToFavoritesCommand.Execute(null);
        var displayed = restarted.FavoriteResults.Single();
        var initialTitle = displayed.Title;
        var initialHasMetadata = displayed.HasMetadata;
        heldDetail.SetResult(Detail(1, "Unexpected remote replacement"));
        await restarted.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual("Public favorite", initialTitle, "A favorite must display its persisted public title before a detail response can complete");
        AssertEqual(true, initialHasMetadata, "A fresh public snapshot must open as metadata, not a bare ID placeholder");
        AssertEqual(0, restartedHttp.GetCallCount, "A public snapshot younger than fifteen minutes must suppress its detail GET");
    }

    internal static async Task FavoriteSnapshotsPersistOnlyPublicDisplayMetadataAsync()
    {
        const string publicTitle = "Durable public title";
        const string privateTitle = "Private title";
        const string unknownTitle = "Unclassified title";
        const string sample = "https://platform.r2.fish.audio/sample.mp3?signature=offline-cd5d3d";
        const string ownerKey = "offline-owner-key";
        var directory = CreateTempDirectory();
        var clock = new MetadataTestClock();
        var settings = new Settings { ApiKey = ownerKey };
        var (sourceService, sourceHttp) = TestHttpServiceProxy.Create();
        sourceHttp.GetResponseJson = FavoriteSearchResponse(
            FavoriteModel(Id(1), publicTitle, "public", sample),
            FavoriteModel(Id(2), privateTitle, "private"),
            FavoriteModel(Id(3), unknownTitle));
        using (var source = new SettingsViewModel(CreateContext(settings: settings, httpService: sourceService, pluginSettingsDirectoryPath: directory),
                   settings, null, null, voiceMetadataCache: new VoiceMetadataCache(clock)))
        {
            await source.SearchVoicesCommand.ExecuteAsync(null).WaitAsync(RegressionExecution.Timeout);
            AssertEqual(sample, source.SearchResults.Single(card => card.Id == Id(1)).SampleAudioUrl, "Fixture must publish the live preview URL");
            foreach (var card in source.SearchResults)
                source.ToggleFavoriteCommand.Execute(card);
        }

        var reloaded = ReloadProfile(settings);
        AssertEnumerableEqual(new[] { Id(1), Id(2), Id(3) }, reloaded.FavoriteVoiceIds, "Visibility changes no user's durable Like intent");
        var persisted = File.ReadAllText(Path.Combine(directory, FavoriteVoiceStore.MetadataFileName));
        AssertEqual(true, persisted.Contains(publicTitle, StringComparison.Ordinal), "The public favorite's title must be durable");
        AssertEqual(false, persisted.Contains(Id(2), StringComparison.Ordinal) || persisted.Contains(privateTitle, StringComparison.Ordinal),
            "Private favorite metadata must never reach the display snapshot file");
        AssertEqual(false, persisted.Contains(Id(3), StringComparison.Ordinal) || persisted.Contains(unknownTitle, StringComparison.Ordinal),
            "Unclassified metadata must never reach the display snapshot file");
        AssertEqual(false, persisted.Contains("offline-cd5d3d", StringComparison.Ordinal) || persisted.Contains("sample.mp3", StringComparison.Ordinal),
            "A live preview URL must be excluded from durable display metadata");
        AssertEqual(false, persisted.Contains(ownerKey, StringComparison.Ordinal) || persisted.Contains(VoiceMetadataCache.CredentialScope(ownerKey), StringComparison.Ordinal), "Favorite snapshots must exclude credentials");

        var (restartedService, restartedHttp) = TestHttpServiceProxy.Create();
        restartedHttp.GetException = new HttpRequestException("Synthetic unavailable voice", null, System.Net.HttpStatusCode.NotFound);
        reloaded.ApiKey = "";
        using var restarted = new SettingsViewModel(CreateContext(settings: reloaded, httpService: restartedService, pluginSettingsDirectoryPath: directory),
            reloaded, null, null, voiceMetadataCache: new VoiceMetadataCache(clock));
        restarted.SwitchToFavoritesCommand.Execute(null);
        await restarted.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        var publicCard = restarted.FavoriteResults.Single(card => card.Id == Id(1));
        AssertEqual(publicTitle, publicCard.Title, "A fresh public snapshot displays after restart with a different credential");
        AssertEqual<string?>(null, publicCard.SampleAudioUrl, "A restarted card must not have a stale preview URL");
        AssertEnumerableEqual(new[] { Id(2), Id(3) }, restartedHttp.GetUrls.Select(RequestedVoiceId).Order(StringComparer.Ordinal),
            "Only the two non-public snapshots must retrieve new metadata");
        AssertEqual(true, restarted.FavoriteResults.Where(card => card.Id != Id(1)).All(card => card.IsFavorite && !card.HasMetadata),
            "Failed private or unknown detail requests leave the original removable ID cards");
    }

    internal static async Task PublicFavoriteSnapshotRefreshesAtObservationExpiryAsync()
    {
        var directory = CreateTempDirectory();
        var settings = new Settings();
        var clock = new MetadataTestClock();
        var (sourceService, sourceHttp) = TestHttpServiceProxy.Create();
        sourceHttp.GetResponseJson = FavoriteSearchResponse(FavoriteModel(Id(1), "Public at observation", "public"));
        using (var source = new SettingsViewModel(CreateContext(settings: settings, httpService: sourceService, pluginSettingsDirectoryPath: directory),
                   settings, null, null, voiceMetadataCache: new VoiceMetadataCache(clock)))
        {
            await source.SearchVoicesCommand.ExecuteAsync(null).WaitAsync(RegressionExecution.Timeout);
            clock.Advance(TimeSpan.FromMinutes(5));
            source.ToggleFavoriteCommand.Execute(source.SearchResults.Single());
        }

        clock.Advance(TimeSpan.FromMinutes(10));
        var reloaded = ReloadProfile(settings);
        var (restartedService, restartedHttp) = TestHttpServiceProxy.Create();
        var heldDetail = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        restartedHttp.GetAsyncHandler = (_, _, _) => heldDetail.Task;
        using (var restarted = new SettingsViewModel(CreateContext(settings: reloaded, httpService: restartedService, pluginSettingsDirectoryPath: directory),
                   reloaded, null, null, voiceMetadataCache: new VoiceMetadataCache(clock)))
        {
            restarted.SwitchToFavoritesCommand.Execute(null);
            var initialTitle = restarted.FavoriteResults.Single().Title;
            heldDetail.SetResult(JsonSerializer.Serialize(FavoriteModel(Id(1), "Public after refresh", "public")));
            await restarted.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
            AssertEqual("Public at observation", initialTitle, "An expired public snapshot remains visible while its refresh is in flight");
            AssertEnumerableEqual(new[] { Id(1) }, restartedHttp.GetUrls.Select(RequestedVoiceId),
                "A Like made five minutes after observation must still refresh once at exactly fifteen minutes from observation");
            AssertEqual("Public after refresh", restarted.FavoriteResults.Single().Title, "Accepted refresh must update its same favorite slot");
        }

        using var refreshed = new SettingsViewModel(CreateContext(settings: reloaded, httpService: restartedService, pluginSettingsDirectoryPath: directory),
            reloaded, null, null, voiceMetadataCache: new VoiceMetadataCache(clock));
        refreshed.SwitchToFavoritesCommand.Execute(null);
        await refreshed.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual("Public after refresh", refreshed.FavoriteResults.Single().Title, "The accepted refresh must replace the durable display snapshot");
        AssertEqual(1, restartedHttp.GetCallCount, "Reopening the newly refreshed snapshot needs no second detail GET");
    }

    internal static async Task PrivateDetailRevokesPublicSnapshotBeforePageFinishesAsync()
    {
        var directory = CreateTempDirectory();
        var clock = new MetadataTestClock();
        var settings = new Settings();
        using var store = WritableStore(directory, settings);
        var oldSnapshot = new FavoriteVoiceSnapshot { VoiceId = Id(1), Title = "Previously public", ObservedAtUtc = clock.GetUtcNow() };
        store.SetFavorite(Id(1), true, oldSnapshot);
        store.SetFavorite(Id(2), true);
        using var otherProfile = new FavoriteVoiceStore(directory, new Settings { FavoriteVoiceIds = [Id(1)] });
        var membership = otherProfile.ReadState().Memberships[Id(1)];
        // A wall-clock correction makes the persisted observation appear newer than
        // the forthcoming private reply. It must still be eligible for refresh and revocation.
        clock.AdjustUtc(TimeSpan.FromSeconds(-5));

        var (service, http) = TestHttpServiceProxy.Create();
        var heldOther = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (url, _, _) => RequestedVoiceId(url) == Id(2)
            ? heldOther.Task
            : Task.FromResult(JsonSerializer.Serialize(FavoriteModel(Id(1), "Private detail", "private")));
        using var view = new SettingsViewModel(CreateContext(settings: settings, httpService: service, pluginSettingsDirectoryPath: directory),
            settings, null, null, voiceMetadataCache: new VoiceMetadataCache(clock));
        view.SwitchToFavoritesCommand.Execute(null);
        try
        {
            await WaitUntilAsync(() => view.FavoriteResults.Any(card => card.Id == Id(1) && card.Title == "Private detail"));
            AssertEqual(false, view.PendingFavoriteMetadataTask.IsCompleted, "The unrelated detail response should still be pending");
            AssertEqual(false, store.ReadState().Snapshots.ContainsKey(Id(1)),
                "A confirmed private response must revoke its durable public copy without waiting for the rest of the page");

            otherProfile.UpdateSnapshots([new(Id(1), membership, oldSnapshot, 0)]);
            AssertEqual(false, store.ReadState().Snapshots.ContainsKey(Id(1)),
                "An older accepted public result from a second profile must not resurrect the revoked snapshot");
            AssertEqual(true, store.Read().Contains(Id(1)), "Revoking a public snapshot must keep the bookmark");
        }
        finally
        {
            view.SwitchToSearchCommand.Execute(null);
            heldOther.TrySetResult(Detail(2, "Released pending result"));
            await view.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        }
    }

    internal static async Task StartupSelectedVoiceRevokesPublicFavoriteBeforeOpeningSettingsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var directory = CreateTempDirectory();
        var settings = new Settings { VoiceId = Id(1) };
        using var store = WritableStore(directory, settings);
        store.SetFavorite(Id(1), true, new FavoriteVoiceSnapshot
        {
            VoiceId = Id(1),
            Title = "Formerly public selection",
            ObservedAtUtc = DateTimeOffset.UtcNow,
        });
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) => new Uri(url).AbsolutePath == "/model/" + Id(1)
            ? Task.FromResult(JsonSerializer.Serialize(FavoriteModel(Id(1), "Private selected voice", "private")))
            : Task.FromResult("{}");
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: settings, httpService: service, pluginSettingsDirectoryPath: directory));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(1, http.GetUrls.Count(url => new Uri(url).AbsolutePath == "/model/" + Id(1)),
            "Startup must confirm the selected voice's visibility without opening settings");
        AssertEqual(false, store.ReadState().Snapshots.ContainsKey(Id(1)), "Startup must revoke the former public favorite");
        AssertEnumerableEqual(new[] { Id(1) }, store.Read(), "Startup changes no saved favorite membership");

        File.WriteAllText(FilePath(directory), "{}");
        using var reopened = new Main();
        var legacy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(new { SchemaVersion = 2, VoiceId = Id(1) }))!;
        reopened.Init(CreateContext(settings: legacy, httpService: service, pluginSettingsDirectoryPath: directory));
        await reopened.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(2, http.GetUrls.Count(url => new Uri(url).AbsolutePath == "/model/" + Id(1)),
            "A malformed ID store must not block the independent selected-voice detail request");
        AssertEqual("{}", File.ReadAllText(FilePath(directory)), "Startup must preserve the malformed bookmark file");
    }

    internal static void OptionalSnapshotFileFailureKeepsBookmarks()
    {
        var directory = CreateTempDirectory();
        var snapshotPath = Path.Combine(directory, FavoriteVoiceStore.MetadataFileName);
        var observation = new MetadataTestClock().GetUtcNow();
        var snapshot = new FavoriteVoiceSnapshot { VoiceId = Id(1), Title = "Public", ObservedAtUtc = observation };
        var settings = new Settings();
        using var deniedSidecar = WritableStore(directory, settings, (_, _) => throw new IOException("Synthetic sidecar-only failure"));
        AssertEnumerableEqual(new[] { Id(1) }, deniedSidecar.SetFavorite(Id(1), true, snapshot).Ids,
            "Metadata persistence can fail independently of saving the bookmark");

        File.WriteAllText(snapshotPath, "{broken");
        using var store = new FavoriteVoiceStore(directory, ReloadProfile(settings));
        var state = store.ReadState();
        AssertEnumerableEqual(new[] { Id(1) }, state.Ids, "Malformed optional metadata cannot hide existing IDs");
        AssertEqual(0, state.Snapshots.Count, "Malformed metadata must be a cache miss");
        File.WriteAllText(snapshotPath, """{"SchemaVersion":1,"Entries":[{"VoiceId":null}]}""");
        AssertEqual(0, store.ReadState().Snapshots.Count, "An invalid entry cannot interrupt access to profile settings");
        const string future = "{\"SchemaVersion\":999,\"Entries\":[]}";
        File.WriteAllText(snapshotPath, future);
        store.UpdateSnapshots([new(Id(1), state.Memberships[Id(1)], snapshot, 0)]);
        AssertEqual(future, File.ReadAllText(snapshotPath), "A newer sidecar version must be preserved");
    }

    internal static async Task FailedFavoriteRefreshCooldownIsScopedByCredentialAndIdAsync()
    {
        const string originalKey = "offline-favorite-account-a";
        var directory = CreateTempDirectory();
        var settings = new Settings { ApiKey = originalKey, FavoriteVoiceIds = [Id(1)] };
        using var store = WritableStore(directory, settings);
        var clock = new MetadataTestClock();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetException = new HttpRequestException("Synthetic detail failure", null, System.Net.HttpStatusCode.ServiceUnavailable);
        using var view = new SettingsViewModel(CreateContext(settings: settings, httpService: service, pluginSettingsDirectoryPath: directory),
            settings, null, null, voiceMetadataCache: new VoiceMetadataCache(clock));

        async Task ReopenAsync()
        {
            view.SwitchToSearchCommand.Execute(null);
            view.SwitchToFavoritesCommand.Execute(null);
            await view.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        }

        await ReopenAsync();
        AssertEqual(true, view.FavoriteResults.Single().IsFavorite && view.FavoriteResults.Single().MetadataError is not null,
            "A failed detail request leaves an unavailable yet removable favorite");
        clock.Advance(TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(1));
        store.SetFavorite(Id(2), true);
        await ReopenAsync();
        AssertEnumerableEqual(new[] { Id(1), Id(2) }, http.GetUrls.Select(RequestedVoiceId),
            "The same credential must suppress the failed ID just before sixty seconds while allowing a different ID");
        view.ApiKey = "offline-favorite-account-b";
        await ReopenAsync();
        AssertEnumerableEqual(new[] { Id(1), Id(2) }, http.GetUrls.Skip(2).Select(RequestedVoiceId).Order(StringComparer.Ordinal),
            "A different accepted credential must not inherit either cooldown");
        view.ApiKey = originalKey;
        await ReopenAsync();
        AssertEqual(4, http.GetCallCount, "Returning to the original credential must preserve its unexpired cooldowns");

        clock.Advance(TimeSpan.FromTicks(1));
        http.GetException = null;
        http.GetResponseJson = JsonSerializer.Serialize(FavoriteModel(Id(1), "Available again", "public"));
        await ReopenAsync();
        AssertEnumerableEqual(new[] { Id(1) }, http.GetUrls.Skip(4).Select(RequestedVoiceId),
            "Exactly sixty seconds later only the first failed ID is eligible for a new attempt");
        AssertEqual("Available again", view.FavoriteResults.Single(card => card.Id == Id(1)).Title, "The single eligible retry must publish its successful metadata");
    }

    internal static async Task FavoriteDetailFromOldCredentialCannotPersistAsync()
    {
        const string originalKey = "offline-favorite-account-a";
        const string staleTitle = "Canceled credential detail";
        var directory = CreateTempDirectory();
        var settings = new Settings { ApiKey = originalKey, FavoriteVoiceIds = [Id(1)] };
        var (service, http) = TestHttpServiceProxy.Create();
        var heldDetail = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken capturedToken = default;
        http.GetAsyncHandler = (_, _, token) =>
        {
            capturedToken = token;
            return heldDetail.Task;
        };
        var cache = new VoiceMetadataCache(new MetadataTestClock());
        using var view = new SettingsViewModel(CreateContext(settings: settings, httpService: service, pluginSettingsDirectoryPath: directory),
            settings, null, null, voiceMetadataCache: cache);
        view.SwitchToFavoritesCommand.Execute(null);
        var originalLoad = view.PendingFavoriteMetadataTask;
        view.ApiKey = "offline-favorite-account-b";
        view.ApiKey = originalKey;
        heldDetail.SetResult(JsonSerializer.Serialize(FavoriteModel(Id(1), staleTitle, "public")));
        await originalLoad.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(1, http.GetCallCount, "Credential changes alone must not issue replacement favorite requests");
        AssertEqual(true, capturedToken.IsCancellationRequested, "An accepted key change must cancel the held detail request");
        AssertEqual(Id(1), view.FavoriteResults.Single().Title, "Returning to the original key must not let an older request decorate the current card");
        AssertEqual(false, cache.TryGet(Id(1), out _, VoiceMetadataCache.CredentialScope(originalKey)), "The late detail cannot seed the request cache");
        AssertEqual(false, FavoriteSnapshotContains(directory, staleTitle), "A canceled credential request must not write display metadata to disk");
        AssertEnumerableEqual(new[] { Id(1) }, settings.FavoriteVoiceIds, "Credential edits and late responses must preserve the durable Like");
    }

    internal static async Task FavoriteDetailForDifferentVoiceCannotPublishAsync()
    {
        var directory = CreateTempDirectory();
        var settings = new Settings { FavoriteVoiceIds = [Id(1)] };
        const string wrongTitle = "Another public voice";
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = JsonSerializer.Serialize(FavoriteModel(Id(2), wrongTitle, "public"));
        var cache = new VoiceMetadataCache();
        using var view = new SettingsViewModel(CreateContext(settings: settings, httpService: service, pluginSettingsDirectoryPath: directory),
            settings, null, null, voiceMetadataCache: cache);
        view.SwitchToFavoritesCommand.Execute(null);
        await view.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);

        var card = view.FavoriteResults.Single();
        AssertEqual(Id(1), card.Id, "The placeholder retains the requested Voice ID");
        AssertEqual(true, card.IsFavorite && !card.HasMetadata && card.MetadataError is not null,
            "A mismatched response must leave the requested favorite removable and unavailable");
        AssertEqual(false, cache.TryGet(Id(1), out _) || cache.TryGet(Id(2), out _),
            "A mismatched detail must not populate either in-memory ID");
        AssertEqual(false, FavoriteSnapshotContains(directory, wrongTitle), "A mismatched detail must not persist public metadata");
    }

    internal static async Task FavoriteMissesLoadOnlyVisiblePageAndRejectRemovedCardResultsAsync()
    {
        var directory = CreateTempDirectory();
        var (service, http) = TestHttpServiceProxy.Create();
        const string staleTitle = "Canceled page or removed favorite detail";
        var retiredResponses = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activeResponses = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokens = new List<CancellationToken>();
        http.GetAsyncHandler = async (url, _, token) =>
        {
            tokens.Add(token);
            var canceledPageOrRemovedCard = tokens.Count <= 7;
            await (canceledPageOrRemovedCard ? retiredResponses.Task : activeResponses.Task);
            return JsonSerializer.Serialize(FavoriteModel(RequestedVoiceId(url),
                canceledPageOrRemovedCard ? staleTitle : "Current-page detail",
                canceledPageOrRemovedCard ? "public" : null));
        };
        var settings = SelectedSettings();
        settings.FavoriteVoiceIds = Enumerable.Range(1, 7).Select(Id).ToArray();
        var cache = new VoiceMetadataCache();
        using var view = new SettingsViewModel(CreateContext(settings: settings, httpService: service, pluginSettingsDirectoryPath: directory), settings, null, null, voiceMetadataCache: cache);
        AssertEqual(0, http.GetCallCount, "Opening Search must not fetch all bookmarked voices");
        view.SwitchToFavoritesCommand.Execute(null);
        var oldPage = view.PendingFavoriteMetadataTask;
        AssertEqual(6, http.GetCallCount, "Only the six visible cache misses should issue public detail requests");
        var removed = view.FavoriteResults[0];
        AssertEqual(Id(7), removed.Id, "The initial loading page starts with the newest durable addition");
        AssertEqual(true, removed.IsLoadingMetadata && !removed.HasMetadata && removed.IsFavorite, "A miss must be a loading, removable ID placeholder");
        view.SelectVoiceCommand.Execute(removed);
        AssertEqual(Id(99), settings.VoiceId, "A metadata placeholder cannot Apply a selection");
        view.FavoriteNextPageCommand.Execute(null);
        var newPage = view.PendingFavoriteMetadataTask;
        AssertEqual(true, tokens.Take(6).All(token => token.IsCancellationRequested), "Changing pages must cancel the previous page's requests");
        AssertEqual(7, http.GetCallCount, "The new page should fetch only its single visible cache miss");
        AssertEqual(Id(1), view.FavoriteResults.Single().Id, "The held final-page request belongs to the oldest addition");
        view.ToggleFavoriteCommand.Execute(view.FavoriteResults[0]);
        var afterRemoval = view.PendingFavoriteMetadataTask;
        AssertEqual(1, view.FavoritePage, "Removing the only final-page placeholder must immediately clamp");
        retiredResponses.SetResult();
        bool retiredMetadataWasPersisted;
        try
        {
            await Task.WhenAll(oldPage, newPage).WaitAsync(RegressionExecution.Timeout);
            retiredMetadataWasPersisted = FavoriteSnapshotContains(directory, staleTitle);
        }
        finally { activeResponses.TrySetResult(); }
        await afterRemoval.WaitAsync(RegressionExecution.Timeout);
        AssertEnumerableEqual(new[] { 7, 6, 5, 4, 3, 2 }.Select(Id), view.FavoriteResults.Select(card => card.Id), "Metadata completions fill the established newest-first slots without reordering IDs");
        AssertEqual(true, view.FavoriteResults.All(card => card.Title == "Current-page detail"), "Only current-page detail may update the current cards");
        AssertEqual(false, retiredMetadataWasPersisted, "An old page or removed favorite cannot write display metadata to disk");
        AssertEqual(false, cache.TryGet(Id(1), out _), "Removed originating-card results may not publish metadata into the shared cache");
        AssertEqual(false, settings.FavoriteVoiceIds.Contains(Id(1)), "Late metadata cannot restore a removed bookmark");
        http.GetAsyncHandler = null;
        http.GetException = new HttpRequestException("Synthetic unavailable voice", null, System.Net.HttpStatusCode.NotFound);
        view.SwitchToSearchCommand.Execute(null);
        view.SwitchToFavoritesCommand.Execute(null);
        await view.PendingFavoriteMetadataTask;
        AssertEqual(6, view.FavoriteCount, "A metadata failure must not delete favorite IDs");
        // The prior successful current-page responses populated entries 2..7. Use a cold cache below.
        var reloaded = ReloadProfile(settings);
        using var cold = new SettingsViewModel(CreateContext(settings: reloaded, httpService: service, pluginSettingsDirectoryPath: directory), reloaded);
        cold.SwitchToFavoritesCommand.Execute(null);
        await cold.PendingFavoriteMetadataTask;
        AssertEqual(6, cold.FavoriteCount, "The cold profile must retain all six remaining favorites");
        AssertEqual(true, cold.FavoriteResults.All(card => !card.HasMetadata && card.MetadataError is not null && card.IsFavorite), "Failed metadata keeps unavailable but removable ID cards");
    }

    internal static void BookmarkMutationsCannotRefreshOrReplaceRemoteMetadata()
    {
        var clock = new MetadataTestClock();
        var cache = new VoiceMetadataCache(clock);
        cache.Put(VoiceMetadata.FromCachedVoice(Id(1), new() { Title = "Remote T0" }));
        var staleCard = new VoiceSearchItem { Id = Id(1), Title = "Retained T0 card" };
        clock.Advance(TimeSpan.FromMinutes(5));
        cache.Put(VoiceMetadata.FromCachedVoice(Id(1), new() { Title = "Remote T5" }));
        var directory = CreateTempDirectory();
        var settings = new Settings();
        using var view = new SettingsViewModel(CreateContext(settings: settings, pluginSettingsDirectoryPath: directory), settings, null, null, voiceMetadataCache: cache);
        clock.Advance(TimeSpan.FromMinutes(5));
        view.ToggleFavoriteCommand.Execute(staleCard);
        AssertEqual(true, cache.TryGet(Id(1), out var newer), "A bookmark should retain a fresh remote entry");
        AssertEqual("Remote T5", newer.Title, "A retained old card cannot overwrite newer remote metadata");
        clock.Advance(TimeSpan.FromMinutes(10));
        AssertEqual(false, cache.TryGet(Id(1), out _), "The remote T5 entry must expire at T20 rather than being renewed by the T10 bookmark");
        view.ToggleFavoriteCommand.Execute(staleCard);
        AssertEqual(false, cache.TryGet(Id(1), out _), "Removing a favorite must not revive expired metadata from a retained card");
        view.ToggleFavoriteCommand.Execute(staleCard);
        AssertEqual(false, cache.TryGet(Id(1), out _), "Adding a favorite without a cache hit must not promote stale card metadata");
    }

    internal static async Task PluginCacheIsSharedAcrossSearchByIdAndReinitializationAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var directory = CreateTempDirectory();
        var (firstService, firstHttp) = TestHttpServiceProxy.Create();
        firstHttp.GetResponseJson = JsonSerializer.Serialize(new { total = 1, items = new[] { new { _id = Id(1), title = "Shared search", samples = Array.Empty<object>() } } });
        var settings = new Settings();
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: settings, httpService: firstService, pluginSettingsDirectoryPath: directory));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var original = plugin.GetOrCreateSettingsViewModel();
        await original.SearchVoicesCommand.ExecuteAsync(null);
        original.VoiceIdInput = Id(1);
        await original.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual(1, firstHttp.GetCallCount, "By-ID must reuse the Search metadata cache hit");
        original.ToggleFavoriteCommand.Execute(original.SearchResults[0]);
        var (nextService, nextHttp) = TestHttpServiceProxy.Create();
        plugin.Init(CreateContext(settings: settings, httpService: nextService, pluginSettingsDirectoryPath: directory));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var replacement = plugin.GetOrCreateSettingsViewModel();
        replacement.SwitchToFavoritesCommand.Execute(null);
        await replacement.PendingFavoriteMetadataTask;
        AssertEqual("Shared search", replacement.FavoriteResults.Single().Title, "The plugin-owned cache must outlive a settings generation");
        AssertEqual(0, nextHttp.GetCallCount, "Reinitialized Favorites should not refetch a live cache hit");
        original.ToggleFavoriteCommand.Execute(new VoiceSearchItem { Id = Id(2), Title = "Retired" });
        AssertEnumerableEqual(new[] { Id(1) }, settings.FavoriteVoiceIds, "Retired views cannot mutate the profile's saved favorites");
    }

    internal static async Task SearchAndFavoritesReuseExistingCoverCacheAndClearKeepsIdsAsync()
    {
        var directory = CreateTempDirectory();
        var cacheDirectory = CreateTempDirectory();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = JsonSerializer.Serialize(new { total = 1, items = new[] { new { _id = Id(1), title = "Shared cover", cover_image = "remote-cover", samples = Array.Empty<object>() } } });
        http.GetAsStreamAsyncHandler = (_, _, _) => Task.FromResult<Stream>(new MemoryStream([0xFF, 0xD8, 0xFF, 1, 2, 3]));
        var settings = new Settings();
        using var view = new SettingsViewModel(CreateContext(settings: settings, httpService: service, pluginSettingsDirectoryPath: directory, pluginCacheDirectoryPath: cacheDirectory), settings);
        await view.SearchVoicesCommand.ExecuteAsync(null);
        var coverPath = Path.Combine(cacheDirectory, "cover_images", Id(1) + ".jpg");
        await WaitUntilAsync(() => File.Exists(coverPath));
        var before = http.GetAsStreamCallCount;
        view.ToggleFavoriteCommand.Execute(view.SearchResults[0]);
        view.SwitchToFavoritesCommand.Execute(null);
        AssertEqual(before, http.GetAsStreamCallCount, "Search and Favorites must reuse the same local cover file without another download");
        AssertEqual(new Uri(coverPath).AbsoluteUri, view.FavoriteResults.Single().CoverUrl, "Favorite cover display must resolve through the existing cover cache");
        await view.ClearCoverImageCacheCommand.ExecuteAsync(null);
        AssertEqual(false, File.Exists(coverPath), "Clear covers removes the shared image file");
        AssertEqual(1, view.FavoriteCount, "Clearing covers must keep favorite IDs");
        AssertEnumerableEqual(new[] { Id(1) }, settings.FavoriteVoiceIds, "Clear covers must preserve saved favorites");
        view.SwitchToSearchCommand.Execute(null);
        view.SwitchToFavoritesCommand.Execute(null);
        await WaitUntilAsync(() => File.Exists(coverPath));
        AssertEqual(before + 1, http.GetAsStreamCallCount, "The next favorite display should redownload through the existing image cache");
        AssertEqual(1, Directory.GetDirectories(cacheDirectory).Length, "Favorites must not create a duplicate image-cache namespace");
    }

    private static Settings ReloadProfile(Settings settings) =>
        JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;

    private static FavoriteVoiceStore WritableStore(string directory, Settings settings, Action<string, string>? commitFile = null) =>
        new(directory, settings, ids =>
        {
            settings.FavoriteVoiceIds = ids;
            return true;
        }, commitFile);

    private static object FavoriteModel(string id, string title, string? visibility = null, string? sample = null) => new
    {
        _id = id,
        title,
        type = "tts",
        visibility,
        samples = sample is null ? Array.Empty<object>() : new object[] { new { audio = sample } },
    };

    private static string FavoriteSearchResponse(params object[] models) =>
        JsonSerializer.Serialize(new { total = models.Length, items = models });

    private static string RequestedVoiceId(string url) => new Uri(url).Segments[^1];

    private static bool FavoriteSnapshotContains(string directory, string title)
    {
        var path = Path.Combine(directory, FavoriteVoiceStore.MetadataFileName);
        return File.Exists(path) && File.ReadAllText(path).Contains(title, StringComparison.Ordinal);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        var deadline = DateTime.UtcNow.Add(RegressionExecution.Timeout);
        while (!predicate())
        {
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("Offline cache work did not finish");
            await Task.Delay(10);
        }
    }

    private sealed class MetadataTestClock : TimeProvider
    {
        private long _timestamp;
        private TimeSpan _utcAdjustment;
        private static readonly DateTimeOffset Epoch = new(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Epoch.AddTicks(_timestamp).Add(_utcAdjustment);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        internal void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
        internal void AdjustUtc(TimeSpan adjustment) => _utcAdjustment += adjustment;
    }
}
