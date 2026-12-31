using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static FavoriteVoicesSuite;
using static TestAssertions;

internal static class VoiceRequestRetirementSuite
{
    internal static async Task CancellationCallbackAsync()
    {
        var settings = new Settings();
        var logger = new TestLogger();
        var snackbar = new TestSnackbar();
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: settings, httpService: service, logger: logger, snackbar: snackbar);
        using var vm = new SettingsViewModel(context, settings);
        var clearAtStart = true;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(vm.IsSearching) || !vm.IsSearching || !clearAtStart) return;
            clearAtStart = false;
            vm.ClearSearchResultsCommand.Execute(null);
        };
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(0, http.GetCallCount, "A clear from the loading notification retires the request before dispatch");
        AssertEqual(false, vm.IsSearching || vm.HasSearched, "Nothing remains visible after the synchronous clear");

        var held = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = default;
        var cancelled = 0;
        http.GetAsyncHandler = (_, _, token) =>
        {
            registration = token.Register(() =>
            {
                Interlocked.Increment(ref cancelled);
                throw new IOException("private-cancellation-detail");
            });
            return held.Task;
        };
        vm.SearchQuery = "private-previous";
        var retired = vm.SearchVoicesCommand.ExecuteAsync(null);
        try
        {
            vm.SearchQuery = "private-current";
            vm.EditSearchOptions(["en"], "created_at", "female");
            http.GetAsyncHandler = null;
            http.GetResponseJson = """
                {"items":[{"_id":"11111111111111111111111111111111","title":"Displayed"},
                          {"_id":"22222222222222222222222222222222","type":"asr","title":"Other model"}]}
                """;
            await vm.SearchVoicesCommand.ExecuteAsync(null);
            AssertEqual(1, cancelled, "The superseded request is cancelled exactly once");
            AssertEqual("Displayed", vm.SearchResults.Single().Title, "A broken callback cannot suppress the replacement");
            AssertEqual((1, "?"), (vm.DisplayedSearchCount, vm.SearchResultCountText),
                "Without a total, the header counts usable cards and preserves the unknown provider extent");
        }
        finally
        {
            held.TrySetException(new TimeoutException("private-late-failure"));
            registration.Dispose();
        }
        await retired.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, vm.HasSearched && !vm.IsSearching && !vm.HasUnsubmittedSearch,
            "The retired exception cannot reset the successful owner");
        AssertEqual(0, snackbar.ErrorCount, "Callback and stale failures never replace the current result with an error");
        AssertEqual(true, logger.Contains("AggregateException") && !logger.Contains("private-"),
            "Only the cancellation failure category reaches diagnostics");

        http.GetResponseJson = """{"items":null}""";
        logger.ThrowOnWrite = true;
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual((true, 0, false), (vm.HasSearched, vm.DisplayedSearchCount, vm.ShowPagination),
            "A host logger failure cannot block an empty response without a reported total");
        AssertEqual(3, http.GetCallCount, "Cancellation and logging add no requests");
    }

    internal static async Task NewSearchDuringClearAsync()
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":21,"items":[{"_id":"11111111111111111111111111111111","title":"Previous"}]}""";
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings);
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        await vm.NextPageCommand.ExecuteAsync(null);
        AssertEqual(2, vm.SearchPage, "The previous result is on page two");
        Task? replacement = null;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(vm.SearchResults) || vm.SearchResults.Count != 0 || replacement is not null) return;
            vm.EditSearchOptions(["ja"], "task_count", "male");
            http.GetResponseJson = """{"total":9,"items":[{"_id":"22222222222222222222222222222222","title":"Current"}]}""";
            replacement = vm.SearchVoicesCommand.ExecuteAsync(null);
        };
        vm.ClearSearchResultsCommand.Execute(null);
        AssertNotNull(replacement, "The clear publishes the empty projection to its owner");
        await replacement!.WaitAsync(RegressionExecution.Timeout);
        AssertEqual((1, "1", 2, 9), (vm.SearchPage, vm.PageInput, vm.SearchPageInputMaximum, vm.DisplayedSearchCount),
            "The old clear must not reset the replacement's committed pagination");
        AssertEqual("Current", vm.SearchResults.Single().Title, "Only the reentrant submission is displayed");
        await vm.NextPageCommand.ExecuteAsync(null);
        AssertEqual("https://api.fish.audio/model?page_size=6&page_number=2&sort_by=task_count&language=ja&tag=male",
            http.LastGetUrl, "The replacement's captured filters drive the next page");
        AssertEqual(4, http.GetCallCount, "The old clear cannot submit a stale jump");
    }

    internal static async Task LookupEditedDuringPublicationAsync()
    {
        var settings = SelectedSettings();
        var cache = new VoiceMetadataCache();
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: settings, httpService: service);
        using var vm = new SettingsViewModel(context, settings, null, null, voiceMetadataCache: cache);
        vm.VoiceIdInput = Id(1);
        cache.MetadataUpdated += (_, metadata) =>
        {
            if (metadata.VoiceId == Id(1)) vm.VoiceIdInput = Id(2);
        };
        http.GetResponseJson = Detail(1, "Old lookup");
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual(Id(2), vm.VoiceIdInput, "A metadata subscriber can edit the ID before final publication");
        AssertEqual(0, vm.ByIdResults.Count, "The first lookup cannot overwrite the new draft's empty result");
        AssertEqual<string?>(null, vm.VoiceIdError, "Editing an ID is not a lookup failure");
        AssertEqual(1, http.GetCallCount, "A draft edit makes no implicit request");
        http.GetResponseJson = Detail(2, "Current lookup");
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        AssertEqual(Id(2), vm.ByIdResults.Single().Id, "The next explicit lookup publishes normally");
        AssertEqual((Id(99), 0), (vm.VoiceId, ((ContextProxy)(object)context).SaveCount), "No lookup applied a voice");
        vm.Dispose();
        await vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(2, http.GetCallCount, "Commands retained after disposal cannot dispatch again");
    }
}
