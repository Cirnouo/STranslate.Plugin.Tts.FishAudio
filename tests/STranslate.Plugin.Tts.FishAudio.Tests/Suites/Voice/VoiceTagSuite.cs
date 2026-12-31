using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static TestAssertions;

internal static class VoiceTagSuite
{
    internal static async Task ManualFilterAsync()
    {
        const string response = """
            {"total":24,"items":[
                {"_id":"11111111111111111111111111111111","title":"No tag"},
                {"_id":"22222222222222222222222222222222","title":"Other tag","tags":["male"]}
            ]}
            """;
        const string favoriteId = "33333333333333333333333333333333";
        const string byId = "44444444444444444444444444444444";
        var settings = new Settings { FavoriteVoiceIds = [favoriteId] };
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: settings, httpService: service);
        using var vm = new SettingsViewModel(context, settings);
        AssertEqual<string?>(null, vm.SearchTag, "All is the default");
        vm.EditSearchOptions(null, "score", "male");
        AssertEqual(true, vm.HasSearchAdjustments && vm.HasUnsubmittedSearch, "The tag alone is a pending adjustment");
        vm.SearchQuery = "A & B";
        vm.EditSearchOptions(["zh", "en"], "task_count", "female");
        foreach (var invalid in new[] { "", "all", " Male ", "other", "male&tag=female" })
        {
            try { vm.EditSearchOptions(null, "score", invalid); throw new InvalidOperationException("Unsupported tag accepted"); }
            catch (ArgumentOutOfRangeException) { }
        }
        AssertEqual("female", vm.SearchTag, "A rejected option preserves the valid draft");
        AssertEqual(0, http.GetCallCount, "No edit can issue a GET");
        static string Request(int page, string tag) =>
            $"https://api.fish.audio/model?page_size=6&page_number={page}&sort_by=task_count&title=A%20%26%20B&language=en&language=zh&tag={tag}";

        var held = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => held.Task;
        var pending = vm.SearchVoicesCommand.ExecuteAsync(null);
        try
        {
            AssertEqual(Request(1, "female"), http.LastGetUrl, "One GET captures a single tag and every other criterion");
            vm.EditSearchOptions(vm.SearchLanguages, vm.SearchSort, "male");
            AssertEqual(1, http.GetCallCount, "A tag switch during a search never replaces it");
        }
        finally { held.TrySetResult(response); }
        await pending.WaitAsync(RegressionExecution.Timeout);
        AssertEqual("male", vm.SearchTag, "Publication cannot overwrite a later edit");
        AssertEqual(true, vm.HasUnsubmittedSearch, "Tag differences alone remain pending");
        AssertEnumerableEqual(new string?[] { null, "male" }, vm.SearchResults.Select(item => item.VoiceTag),
            "The server owns filtering. Retain every published item and its actual metadata");
        AssertEqual(24, vm.DisplayedSearchCount, "Tag filtering never recalculates the server total");
        var first = vm.SearchResults;
        http.GetAsyncHandler = null;
        http.GetException = new TimeoutException();
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(Request(1, "male"), http.LastGetUrl, "An explicit replacement uses the new tag");
        AssertEqual(true, ReferenceEquals(first, vm.SearchResults), "The old list survives replacement failure");
        http.GetException = null;
        http.GetResponseJson = response;
        await vm.NextPageCommand.ExecuteAsync(null);
        AssertEqual(Request(2, "female"), http.LastGetUrl, "Paging retains the successful tag after failure");
        vm.EditSearchOptions(null, "score", tag: null);
        vm.SearchQuery = "";
        await vm.NextPageCommand.ExecuteAsync(null);
        AssertEqual(Request(3, "female"), http.LastGetUrl, "Resetting All cannot rewrite an existing page");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual("https://api.fish.audio/model?page_size=6&page_number=1&sort_by=score", http.LastGetUrl,
            "All omits the parameter and restarts at page one");
        AssertEqual(5, http.GetCallCount, "Only submissions and page turns made requests");

        vm.EditSearchOptions(null, "score", "female");
        vm.ClearSearchResultsCommand.Execute(null);
        AssertEqual("female", vm.SearchTag, "Clear retains the draft tag");
        vm.VoiceIdInput = byId;
        http.GetResponseJson = """{"_id":"44444444444444444444444444444444","title":"By ID","tags":["male"]}""";
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual("https://api.fish.audio/model/" + byId, http.LastGetUrl, "By ID has no tag filter");
        AssertEqual("male", vm.ByIdResults.Single().VoiceTag, "By ID shows independent metadata");
        http.GetResponseJson = """{"_id":"33333333333333333333333333333333","title":"Liked","tags":["male"]}""";
        vm.SwitchToFavoritesCommand.Execute(null);
        await vm.PendingFavoriteMetadataTask.WaitAsync(RegressionExecution.Timeout);
        AssertEqual("https://api.fish.audio/model/" + favoriteId, http.LastGetUrl, "Favorites has no tag filter");
        AssertEqual("male", vm.FavoriteResults.Single().VoiceTag, "Favorites shows independent metadata");
        AssertEqual("female", vm.SearchTag, "Browsing other lists preserves the draft tag");
        AssertEqual(7, http.GetCallCount, "No hidden follow-up filter requests");
    }

    internal static async Task ProviderTagsFollowProfilesAsync()
    {
        const string response = """
            {"total":6,"items":[
                {"_id":"11111111111111111111111111111111","title":"Same","tags":["female","other"," FEMALE "]},
                {"_id":"22222222222222222222222222222222","title":"Same","tags":["male"]},
                {"_id":"33333333333333333333333333333333","title":"Male","description":"female"},
                {"_id":"44444444444444444444444444444444","title":"Same","tags":null},
                {"_id":"55555555555555555555555555555555","title":"Same","tags":["male","female","male"]},
                {"_id":"66666666666666666666666666666666","title":"Same","tags":[null,"","male voice","not-female"]}
            ]}
            """;
        var storage = new Settings();
        var logger = new TestLogger();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = response;
        var context = CreateContext(settings: storage, httpService: service, logger: logger);
        var runtime = SettingsStore.Load(context, out var lease);
        var cache = new VoiceMetadataCache();
        using var vm = new SettingsViewModel(context, runtime, null, null, settingsWriteLease: lease, voiceMetadataCache: cache);
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEnumerableEqual(new string?[] { "female", "male", null, null, null, null },
            vm.SearchResults.Select(card => card.VoiceTag), "Only unambiguous provider tags survive mapping");
        AssertEqual(true, logger.Contains("items=6 tagged=2"), "Debug metadata records aggregate counts");
        AssertEqual(false, logger.Contains("11111111") || logger.Contains("female") || logger.Contains("Same"),
            "Tag diagnostics omit individual metadata and IDs");
        var first = vm.SearchResults[0];
        var second = vm.SearchResults[1];
        vm.VoiceIdInput = first.Id;
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual("female", vm.ByIdResults.Single().VoiceTag, "A By-ID cache hit restores the explicit tag");
        AssertEqual(1, http.GetCallCount, "Displaying cached metadata requires no extra request");
        AssertEqual(true, cache.TryGet(first.Id, out var metadata), "Search populated the metadata cache");
        AssertEqual("female", metadata.ToCachedVoice().VoiceTag, "Cache conversion carries the marker");

        vm.SelectVoiceCommand.Execute(first);
        AssertEqual("female", vm.CachedVoiceTag, "Applying a search result projects its tag");
        AssertEqual(true, vm.AddVoiceProfile("en"), "A new profile starts with a random voice");
        AssertEqual<string?>(null, vm.CachedVoiceTag, "Random never inherits a previous marker");
        vm.SelectVoiceCommand.Execute(second);
        AssertEqual("male", vm.CachedVoiceTag, "An equal title cannot retain another voice's marker");
        AssertEqual("male", storage.LanguageVoices["en"].CachedVoice!.VoiceTag, "The language profile saves the tag with its ID");
        AssertEqual("female", storage.CachedVoice!.VoiceTag, "The default metadata remains independent");
        ((ContextProxy)(object)context).OnSave = () => throw new IOException("Simulated profile failure");
        vm.SelectVoiceCommand.Execute(first);
        AssertEqual("male", vm.CachedVoiceTag, "A rejected replacement keeps the previous tag");
        ((ContextProxy)(object)context).OnSave = null;

        var saved = JsonSerializer.Serialize(storage);
        var reopened = JsonSerializer.Deserialize<Settings>(saved)!;
        using var next = new SettingsViewModel(CreateContext(settings: reopened), reopened);
        AssertEqual("female", next.CachedVoiceTag, "Reopen restores the default marker");
        next.SelectVoiceProfile("en");
        AssertEqual("male", next.CachedVoiceTag, "Reopen restores the preset marker");
        next.ClearVoiceCommand.Execute(null);
        AssertEqual<string?>(null, next.CachedVoiceTag, "Clearing the selected voice removes its marker");
        next.SelectDefaultVoiceProfile();
        AssertEqual("female", next.CachedVoiceTag, "Clearing a preset cannot remove the default marker");

        foreach (var replacement in new[] { "null", "5", "\"unknown\"", "\"male\",\"VoiceTag\":\"female\"" })
        {
            var malformed = saved.Replace("\"VoiceTag\":\"female\"", "\"VoiceTag\":" + replacement, StringComparison.Ordinal);
            var recovered = JsonSerializer.Deserialize<Settings>(malformed)!;
            AssertEqual<string?>(null, recovered.CachedVoice!.VoiceTag, "Invalid or conflicting cached markers are discarded");
            AssertEqual("Same", recovered.CachedVoice.Title, "Optional tag recovery preserves other cached fields");
            AssertEqual("male", recovered.LanguageVoices["en"].CachedVoice!.VoiceTag, "Recovery is scoped to its profile");
        }
        SettingsStore.Retire(runtime, lease);
    }
}
