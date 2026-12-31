using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static TestAssertions;

internal static class VoiceTagSuite
{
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
