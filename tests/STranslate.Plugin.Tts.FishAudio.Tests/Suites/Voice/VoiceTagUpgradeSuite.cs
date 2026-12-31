using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Model;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static TestAssertions;

internal static class VoiceTagUpgradeSuite
{
    private static readonly DateTimeOffset Created = new(2026, 9, 18, 0, 0, 0, TimeSpan.Zero);

    private static string Id(int number) => FavoriteVoicesSuite.Id(number);

    private static VoiceProfile Legacy(int number) => new()
    {
        VoiceId = Id(number),
        CachedVoice = new() { Title = "Local title", CreatedAt = Created, Description = "Keep", PreviewNeedsVoiceLookup = true },
    };

    private static string Detail(int number, params string[] tags) => JsonSerializer.Serialize(new
    {
        _id = Id(number), title = "Provider", type = "tts", visibility = "public", created_at = Created, tags,
    });

    private static Settings Reload(Settings settings) => JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;

    internal static async Task StartupUpgradesDistinctAssignmentsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var directory = CreateTempDirectory();
        var storage = Reload(new Settings
        {
            Guide = GuideProgress.Completed,
            VoiceId = Id(1),
            CachedVoice = Legacy(1).CachedVoice,
            LanguageVoices =
            {
                ["en"] = Legacy(1),
                ["zh"] = Legacy(2),
                ["ja"] = Legacy(2),
                ["ko"] = Legacy(3),
                ["fr"] = Legacy(4),
                ["es"] = new() { VoiceId = Id(5), CachedVoice = new() { Title = "Ready", VoiceTag = "female" } },
                ["de"] = new(),
            },
            FavoriteVoiceIds = [Id(1), Id(2), Id(7)],
        });
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(new Uri(url).Segments[^1] switch
        {
            var id when id == Id(1) => Detail(1, "female"),
            var id when id == Id(2) => Detail(2, "MALE"),
            var id when id == Id(3) => Detail(3, "male", "female"),
            var id when id == Id(4) => Detail(4),
            _ => throw new InvalidOperationException("Unexpected discovery request"),
        });
        var context = CreateContext(settings: storage, httpService: service, pluginCacheDirectoryPath: directory);
        using (var plugin = new Main())
        {
            plugin.Init(context);
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            AssertEnumerableEqual(new[] { Id(1), Id(2), Id(4), Id(3) }.Select(id => "/model/" + id),
                http.GetUrls.Select(url => new Uri(url).AbsolutePath), "Only the default and distinct enabled legacy presets need a detail request");
            AssertEqual(0, http.PostAsBytesCallCount, "Upgrading display metadata cannot synthesize");
            var view = plugin.GetOrCreateSettingsViewModel();
            AssertEqual("female", view.CachedVoiceTag, "Opening settings after startup needs no reapplication");
            AssertEqual("female", storage.LanguageVoices["en"].CachedVoice!.VoiceTag, "The default response also fills its duplicate preset");
            AssertEqual("Local title", storage.LanguageVoices["en"].CachedVoice!.Title, "A duplicate assignment retains its own display snapshot");
            AssertEqual(true, view.SelectVoiceProfile("zh"), "The existing preset remains editable");
            AssertEqual("male", view.CachedVoiceTag, "A language card shows its new tag with the same creation date");
            AssertEqual("Keep", view.CachedVoiceDescription, "Tag backfill preserves the preset's other metadata");
            AssertEqual(true, storage.LanguageVoices["ja"].CachedVoice!.PreviewNeedsVoiceLookup, "The shared preset lookup preserves preview ownership");
            AssertEqual("male", storage.LanguageVoices["ja"].CachedVoice!.VoiceTag, "One observation repairs both assignments");
            foreach (var language in new[] { "fr", "ko" })
            {
                var cached = storage.LanguageVoices[language].CachedVoice!;
                AssertEqual<string?>(null, cached.VoiceTag, "No implicit tag is inferred");
                AssertEqual(true, cached.VoiceTagChecked, "A missing or conflicting provider tag completes migration");
            }
            view.VoiceIdInput = Id(2);
            await view.SubmitVoiceIdCommand.ExecuteAsync(null);
            AssertEqual("male", view.ByIdResults.Single().VoiceTag, "By ID uses the scoped detail observation");
            AssertEqual(4, http.GetCallCount, "Using the index adds no request");
            using var favorites = new FavoriteVoiceStore(directory, storage);
            var state = favorites.ReadState();
            AssertEqual("male", state.Snapshots[Id(2)].VoiceTag, "Selected public Likes carry tags across a restart");
            AssertEnumerableEqual(new[] { Id(1), Id(2), Id(7) }, state.Ids, "Metadata never reorders memberships");

            var migratedCopy = new Settings { Guide = GuideProgress.Completed, LanguageVoices = { ["zh"] = Legacy(2) } };
            plugin.Init(CreateContext(settings: migratedCopy, httpService: service));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            AssertEqual("male", migratedCopy.LanguageVoices["zh"].CachedVoice!.VoiceTag, "A new assignment can reuse a current scoped observation");
            AssertEqual(4, http.GetCallCount, "A matching preset cache hit avoids another detail request");
        }

        var reopened = Reload(storage);
        using var next = new Main();
        next.Init(CreateContext(settings: reopened, httpService: service, pluginCacheDirectoryPath: directory));
        await next.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(5, http.GetCallCount, "A restart only repeats the existing default refresh, even for ambiguous and absent tags");
        AssertEqual("/model/" + Id(1), new Uri(http.GetUrls[^1]).AbsolutePath, "The default retains its ordinary freshness policy");
    }

    internal static async Task StartupSkipsUnusableTargetsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var storage = new Settings { Guide = GuideProgress.Completed, AutoSelectVoice = false, LanguageVoices = { ["en"] = Legacy(1) } };
        var (service, http) = TestHttpServiceProxy.Create();
        var snackbar = new TestSnackbar();
        var context = CreateContext(snackbar, storage, service);
        using var plugin = new Main();
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(0, http.GetCallCount, "A random default and disabled presets require no upgrade traffic");

        storage.AutoSelectVoice = true;
        storage.LanguageVoices["ja"] = Legacy(2);
        storage.LanguageVoices["zh"] = Legacy(3);
        http.GetAsyncHandler = (url, _, _) => new Uri(url).Segments[^1] switch
        {
            var id when id == Id(1) => Task.FromResult(Detail(2, "male")),
            var id when id == Id(2) => Task.FromResult(Detail(2, "female").Replace("\"tts\"", "\"music\"", StringComparison.Ordinal)),
            _ => Task.FromException<string>(new HttpRequestException("Synthetic failure")),
        };
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(3, http.GetCallCount, "No retry is issued for an unavailable or invalid detail");
        AssertEqual(0, ((ContextProxy)(object)context).SaveCount, "Untrusted responses cannot change a profile");
        AssertEqual(true, storage.LanguageVoices.Values.All(profile => profile.CachedVoice!.NeedsVoiceTag),
            "Unsuccessful observations remain eligible for a later upgrade");
        AssertEqual(0, snackbar.ErrorCount + snackbar.InfoCount + snackbar.SuccessCount, "An optional startup repair is silent");
        AssertEqual<string?>(null, snackbar.LastWarning, "No startup warning is shown to the user");
    }

    internal static async Task DelayedPresetRefreshHonorsEditsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var action in new[] { "display", "replace", "remove", "credential", "disable", "reject" })
        {
            var storage = new Settings { Guide = GuideProgress.Completed, LanguageVoices = { ["en"] = Legacy(1) } };
            var (service, http) = TestHttpServiceProxy.Create();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var held = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (_, _, _) => { started.TrySetResult(); return held.Task; };
            var snackbar = new TestSnackbar();
            var context = CreateContext(snackbar, storage, service);
            var host = (ContextProxy)(object)context;
            using var plugin = new Main();
            plugin.Init(context);
            var view = plugin.GetOrCreateSettingsViewModel();
            await started.Task.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(true, view.SelectVoiceProfile("en"), "The pending preset can be edited before the request completes");
            switch (action)
            {
                case "replace":
                    view.ClearVoiceCommand.Execute(null);
                    var same = new VoiceSearchItem { Id = Id(1), Title = "Reapplied", CreatedAt = Created, VoiceTag = "female" };
                    view.SearchResults = [same];
                    view.SelectVoiceCommand.Execute(same);
                    break;
                case "remove":
                    AssertEqual(true, view.RemoveVoiceProfile("en"), "Removal wins while the response is pending");
                    break;
                case "credential":
                    view.ApiKey = "other-account";
                    view.ApiKey = "";
                    break;
                case "disable":
                    view.AutoSelectVoice = false;
                    break;
                case "reject":
                    host.OnSave = () => throw new IOException("Synthetic write failure");
                    break;
            }
            var before = JsonSerializer.Serialize(storage);
            var saves = host.SaveCount;
            held.SetResult(Detail(1, "male"));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            if (action == "display")
            {
                AssertEqual("male", view.CachedVoiceTag, "The already open preset card is repaired in place");
                AssertEqual("Local title", view.CachedVoiceTitle, "A tag repair retains the preset title");
                AssertEqual("male", storage.LanguageVoices["en"].CachedVoice!.VoiceTag, "The displayed tag is durable");
            }
            else
            {
                AssertEqual(before, JsonSerializer.Serialize(storage), $"A late or rejected response preserves settings after {action}");
                AssertEqual(action == "replace" ? "female" : null, view.CachedVoiceTag, $"The current card wins after {action}");
                AssertEqual(saves + (action == "reject" ? 1 : 0), host.SaveCount, $"No extra save follows {action}");
            }
            AssertEqual(0, snackbar.ErrorCount, "An optional metadata write cannot interrupt editing");
        }
    }

    internal static async Task ExplicitBrowseRepairsOfflineSelectionAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var storage = new Settings { Guide = GuideProgress.Completed, VoiceId = Id(1), CachedVoice = Legacy(1).CachedVoice };
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: storage, httpService: service);
        var host = (ContextProxy)(object)context;
        using var plugin = new Main();
        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var view = plugin.GetOrCreateSettingsViewModel();
        AssertEqual(0, http.GetCallCount, "Offline startup makes no requests");
        network.Set(true);
        http.GetResponseJson = Detail(1, "male");
        view.VoiceIdInput = Id(1);
        await view.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual("male", view.CachedVoiceTag, "A successful matching detail repairs the current card without Apply");
        AssertEqual("male", storage.CachedVoice!.VoiceTag, "The repaired tag survives closure");
        AssertEqual("Local title", storage.CachedVoice.Title, "Browsing cannot replace the selected snapshot");
        AssertEqual(true, storage.CachedVoice.PreviewNeedsVoiceLookup, "Browsing cannot import a different preview resource");
        AssertEqual(1, host.SaveCount, "One changed marker is one leased save");

        foreach (var tags in new[] { new[] { "female" }, new[] { "female" }, new[] { "male", "female" }, Array.Empty<string>() })
        {
            http.GetResponseJson = JsonSerializer.Serialize(new
            {
                total = 1, items = new[] { new { _id = Id(1), title = "Changed", tags, created_at = Created } },
            });
            await view.SearchVoicesCommand.ExecuteAsync(null);
            AssertEqual(tags.Length == 1 ? "female" : null, view.CachedVoiceTag, "A new search observation replaces or removes a marker");
        }
        AssertEqual(3, host.SaveCount, "Repeated identical or equally ambiguous observations avoid redundant writes");
        AssertEqual(5, http.GetCallCount, "Only the five explicit operations requested metadata");
        AssertEqual<string?>(null, Reload(storage).CachedVoice!.VoiceTag, "Clearing the provider tag is durable");
    }

    internal static async Task LegacyFavoriteRepairsOnActivePageAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var directory = CreateTempDirectory();
        var storage = new Settings { Guide = GuideProgress.Completed, VoiceId = Id(1), CachedVoice = Legacy(1).CachedVoice, FavoriteVoiceIds = [Id(1)] };
        using var store = new FavoriteVoiceStore(directory, storage);
        var member = store.ReadState().Memberships[Id(1)];
        store.UpdateSnapshots([new(Id(1), member, new FavoriteVoiceSnapshot
        {
            VoiceId = Id(1), Title = "Legacy public title", ObservedAtUtc = DateTimeOffset.UtcNow,
        }, 0)]);
        var (service, http) = TestHttpServiceProxy.Create();
        var held = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => held.Task;
        using (var plugin = new Main())
        {
            plugin.Init(CreateContext(settings: storage, httpService: service, pluginCacheDirectoryPath: directory));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            network.Set(true);
            var view = plugin.GetOrCreateSettingsViewModel();
            AssertEqual(0, http.GetCallCount, "A hidden Likes page cannot request upgrade data");
            view.SwitchToFavoritesCommand.Execute(null);
            AssertEqual("Legacy public title", view.FavoriteResults.Single().Title, "Display the existing title while checking the tag");
            held.SetResult(Detail(1, "female"));
            await view.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
            AssertEqual("female", view.FavoriteResults.Single().VoiceTag, "A visible legacy Like refreshes even inside the normal TTL");
            AssertEqual("female", view.CachedVoiceTag, "The matching selection also gains its marker");
            AssertEqual("female", store.ReadState().Snapshots[Id(1)].VoiceTag, "The public observation updates the sidecar");
        }

        var next = Reload(storage);
        using var reopened = new SettingsViewModel(CreateContext(settings: next, httpService: service,
            pluginCacheDirectoryPath: directory), next);
        reopened.SwitchToFavoritesCommand.Execute(null);
        await reopened.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, http.GetCallCount, "A refreshed public entry reopens without another lookup");
        AssertEqual("female", reopened.CachedVoiceTag, "The selected marker also survives the restart");
    }

    internal static void QueuedOlderObservationCannotWin()
    {
        var storage = new Settings { Guide = GuideProgress.Completed, VoiceId = Id(1), CachedVoice = Legacy(1).CachedVoice };
        var context = CreateContext(settings: storage);
        var runtime = SettingsStore.Load(context, out var lease);
        var cache = new VoiceMetadataCache(new FixedClock());
        using var view = new SettingsViewModel(context, runtime, null, null, voiceMetadataCache: cache, settingsWriteLease: lease);
        var pending = new List<Action>();
        var original = SettingsViewModel.UiThreadInvokerOverride;
        try
        {
            SettingsViewModel.UiThreadInvokerOverride = pending.Add;
            foreach (var tag in new[] { "female", "male" })
                cache.Put(VoiceMetadata.FromModel(new ModelEntity { Id = Id(1), Title = "Matches", CreatedAt = Created, Tags = [tag] }));
            AssertEqual(2, pending.Count, "Both index observations reached the subscriber");
            pending[1]();
            pending[0]();
            AssertEqual("male", view.CachedVoiceTag, "The later observation wins even with identical creation and observation timestamps");
            AssertEqual("male", storage.CachedVoice!.VoiceTag, "The rejected callback cannot rewrite storage");
            AssertEqual(1, ((ContextProxy)(object)context).SaveCount, "A stale callback cannot save");
        }
        finally
        {
            SettingsViewModel.UiThreadInvokerOverride = original;
            SettingsStore.Retire(runtime, lease);
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Created;
    }
}
