using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static TestAssertions;
using static FavoriteVoicesSuite;

internal static class FavoriteSettingsIntegrationSuite
{
    internal static void IdFileTransactionsLeaveStreamingSettingsAndSnapshotsUntouched()
    {
        var directory = CreateTempDirectory();
        var storage = new Settings
        {
            ApiKey = AppliedKey, VoiceId = Id(99), SelectedModel = "s2-pro", AudioFormat = "mp3", Mp3Bitrate = 64,
            Speed = 1.25, Volume = -1.3, Temperature = 0.4, TopP = 0.8, Latency = "low", Normalize = true,
            ConditionOnPreviousChunks = false, CachedVoice = new() { Title = "Selected metadata" },
        };
        var context = CreateContext(settings: storage, pluginSettingsDirectoryPath: directory);
        var runtime = SettingsStore.Load(context, out var lease);
        var before = JsonSerializer.Serialize(runtime);
        var snapshot = SettingsStore.CaptureSnapshot(runtime);
        var cache = new VoiceMetadataCache();
        using (var view = new SettingsViewModel(context, runtime, null, null, settingsWriteLease: lease, voiceMetadataCache: cache))
        {
            view.ToggleFavoriteCommand.Execute(new VoiceSearchItem { Id = Id(1), Title = "Favorite metadata", CoverImage = "remote-cover-source" });
            AssertEqual(1, view.FavoriteCount, "A favorite transaction should publish its durable ID");
        }
        var expected = SettingsStore.CaptureSnapshot(snapshot);
        expected.FavoriteVoiceIds = [Id(1)];
        var persisted = JsonSerializer.Serialize(expected);
        var proxy = (ContextProxy)(object)context;
        proxy.OnSave = () => throw new IOException("Synthetic profile write failure");
        using var failedView = new SettingsViewModel(context, runtime, null, null, settingsWriteLease: lease, voiceMetadataCache: cache);
        failedView.ToggleFavoriteCommand.Execute(failedView.FavoriteResults[0]);
        AssertEqual(1, failedView.FavoriteCount, "Failed removal preserves the displayed favorite");
        AssertEqual(persisted, JsonSerializer.Serialize(runtime), "Only the ID array may change in the runtime settings");
        AssertEqual(persisted, JsonSerializer.Serialize(storage), "The host retains the last accepted ID array and synthesis parameters");
        AssertEqual(before, JsonSerializer.Serialize(snapshot), "Captured synthesis settings must not gain favorite state");
        runtime.CachedVoice!.Title = "Later selected edit";
        AssertEqual("Selected metadata", snapshot.CachedVoice!.Title, "Existing selected metadata snapshot deep-copy behavior must remain intact");
        AssertEqual(2, proxy.SaveCount, "One accepted and one rejected host save were attempted");
        AssertEqual(false, JsonSerializer.Serialize(storage).Contains("Favorite metadata", StringComparison.Ordinal), "Favorite metadata must stay out of durable ID storage");
    }

    internal static void LegacySettingsAndFavoriteIdsRestartIndependently()
    {
        var legacy = SettingsStorageSuite.DeserializeSettings(JsonSerializer.Serialize(new
        {
            SchemaVersion = 1, ApiKey = AppliedKey, VoiceId = Id(99), SelectedModel = "s2-pro", Speed = 1.35,
            Volume = -2.4, NormalizeLoudness = false, Temperature = 0.55, TopP = 0.85, Latency = "balanced",
            Normalize = true, Mp3Bitrate = 128, ConditionOnPreviousChunks = false,
            CachedVoice = new CachedVoiceInfo { Title = "Saved selection", Description = "Selected description", TaskCount = 42 },
            IsS21ProFreePromoDismissed = true,
        }));
        AssertEqual(SettingsSchema.Current, legacy.SchemaVersion, "Schema 1 upgrades to the profile schema");
        AssertEqual("mp3", legacy.AudioFormat, "Independent favorites must not change the legacy MP3 fallback");
        var expected = SettingsStore.CaptureSnapshot(legacy);
        expected.FavoriteVoiceIds = [Id(1), Id(2)];
        expected.FavoriteVoiceImportPending = false;
        var directory = CreateTempDirectory();
        var cacheDirectory = CreateTempDirectory();
        File.WriteAllText(FilePath(directory), JsonSerializer.Serialize(new[] { Id(1), Id(2) }));
        File.WriteAllText(FilePath(cacheDirectory), JsonSerializer.Serialize(new[] { Id(3) }));
        var context = CreateContext(settings: legacy, pluginSettingsDirectoryPath: directory, pluginCacheDirectoryPath: cacheDirectory);
        var migrated = SettingsStore.Load(context, DateTimeOffset.UtcNow);
        using (var view = new SettingsViewModel(context, migrated))
        {
            AssertEqual(2, view.FavoriteCount, "Independent IDs must load alongside migrated Settings");
            AssertEqual(false, view.FavoriteResults[0].HasMetadata, "A restart without memory cache must show a removable ID placeholder");
            AssertEqual(Id(2), view.FavoriteResults[0].Title, "A cache miss displays the newest ID instead of dropping the favorite");
        }
        AssertEqual(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(migrated), "Loading favorites must preserve the key, selected voice/cache and every synthesis parameter");
        var restored = SettingsStorageSuite.DeserializeSettings(JsonSerializer.Serialize(migrated));
        using var restarted = new SettingsViewModel(CreateContext(settings: restored, pluginSettingsDirectoryPath: directory,
            pluginCacheDirectoryPath: cacheDirectory), restored);
        AssertEqual(2, restarted.FavoriteCount, "ID persistence is independent of in-memory metadata lifetime");
        AssertEnumerableEqual(expected.FavoriteVoiceIds, restored.FavoriteVoiceIds, "Restoring the new profile preserves the original order");
    }
}
