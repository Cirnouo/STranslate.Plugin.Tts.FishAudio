using System.Text.Json;
using System.Xml.Linq;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static TestAssertions;

internal static class StreamingSettingsSuite
{
    internal static void MissingConfigurationLoadsMp3()
    {
        var context = CreateContext();
        ((ContextProxy)context).LoadSettings = () => null!;
        var settings = SettingsStore.Load(context, out _);
        AssertEqual(SettingsSchema.Current, settings.SchemaVersion, "Missing configuration starts at the current schema");
        AssertEqual("mp3", settings.AudioFormat, "Missing configuration starts with MP3");
    }

    internal static void LegacyFormatsMigrateAndCurrentDefaultsUseMp3()
    {
        AssertEqual(6, SettingsSchema.Current, "Schema 6 protects independent output preferences");
        AssertEqual("mp3", new Settings().AudioFormat, "New settings use MP3");
        foreach (var schema in new[] { "", "\"SchemaVersion\":0,", "\"SchemaVersion\":1," })
        {
            var settings = Read("{" + schema + "\"ApiKey\":\"legacy-key\",\"VoiceId\":\"voice\",\"SelectedModel\":\"s2-pro\",\"Mp3Bitrate\":128}");
            AssertEqual(SettingsSchema.Current, settings.SchemaVersion, "Legacy schema upgrades to the current schema");
            AssertEqual("mp3", settings.AudioFormat, "Missing legacy format remains MP3");
            AssertEqual(128, settings.Mp3Bitrate, "Legacy bitrate remains intact");
            AssertEqual("legacy-key", settings.ApiKey, "Migration preserves key");
            AssertEqual("voice", settings.VoiceId, "Migration preserves voice");
            AssertEqual("s2-pro", settings.SelectedModel, "Migration preserves selected model");
            AssertEqual(true, settings.NeedsCanonicalSave, "Legacy schema needs canonical save");
        }

        var previous = Read("{\"SchemaVersion\":2}");
        AssertEqual("pcm", previous.AudioFormat, "Missing schema 2 format uses PCM");
        AssertEqual(true, previous.NeedsCanonicalSave, "A schema 2 profile still needs migration");
        var current = Read("""{"SchemaVersion":3,"Guide":0,"FavoriteVoiceIds":[]}""");
        AssertEqual("pcm", current.AudioFormat, "Missing schema 3 format uses PCM");
        AssertEqual(true, current.NeedsCanonicalSave, "Schema 3 needs profile migration");

        AssertEqual("pcm", Read("{\"SchemaVersion\":1,\"AudioFormat\":\"pcm\"}").AudioFormat, "Explicit valid legacy format is preserved");
        AssertEqual("mp3", Read("{\"SchemaVersion\":2,\"AudioFormat\":\"mp3\"}").AudioFormat, "Explicit current MP3 format is preserved");

        foreach (var schema in new[] { 0, 1, 2, 3, 4, 5 })
        {
            foreach (var valid in new[] { "mp3", "pcm" })
            {
                var settings = Read($$"""{"SchemaVersion":{{schema}},"AudioFormat":"{{valid}}","Mp3Bitrate":128}""");
                AssertEqual(valid, settings.AudioFormat, "Every supported schema keeps an explicit format");
                AssertEqual(128, settings.Mp3Bitrate, "Every supported schema keeps a valid bitrate");
            }
            foreach (var invalid in new[] { "\"wav\"", "17", "null", "\"PCM\"", "\"pcm\",\"AudioFormat\":\"mp3\"" })
            {
                var settings = Read($"{{\"SchemaVersion\":{schema},\"Guide\":0,\"FavoriteVoiceIds\":[],\"AudioFormat\":{invalid},\"Mp3Bitrate\":64}}");
                AssertEqual(Settings.DefaultAudioFormat, settings.AudioFormat, "Invalid or duplicate format uses the current default");
                AssertEqual(64, settings.Mp3Bitrate, "Invalid format preserves bitrate");
                AssertEqual(true, settings.NeedsCanonicalSave, "Invalid format requires cleanup");
            }
        }
    }

    internal static void NewAndExistingDefaultsSurviveReopening()
    {
        var fresh = Read(JsonSerializer.Serialize(new Settings()));
        AssertEqual("s3-pro", fresh.SelectedModel, "New service selects S3 Pro");
        AssertEqual(true, fresh.Normalize && fresh.NormalizeLoudness, "New services enable both independent normalization options");
        AssertEqual(("mp3", 128, "balanced"), (fresh.AudioFormat, fresh.Mp3Bitrate, fresh.Latency), "New defaults round-trip");
        foreach (var schema in Enumerable.Range(0, SettingsSchema.ModelSelection))
        {
            var legacy = Read($$"""{"SchemaVersion":{{schema}},"SelectedModel":"s2-pro"}""");
            var reopened = Read(JsonSerializer.Serialize(legacy));
            AssertEqual((schema < 2 ? "mp3" : "pcm", 192, "normal", false),
                (reopened.AudioFormat, reopened.Mp3Bitrate, reopened.Latency, reopened.Normalize), "Keep omitted legacy preferences");
            var explicitOptions = Read($$"""{"SchemaVersion":{{schema}},"Latency":"low","Normalize":true,"NormalizeLoudness":false,"Mp3Bitrate":64}""");
            AssertEqual(("low", true, false, 64), (explicitOptions.Latency, explicitOptions.Normalize,
                explicitOptions.NormalizeLoudness, explicitOptions.Mp3Bitrate), "Preserve every valid override");
        }
    }

    internal static void FutureAndDuplicateSchemasRemainReadOnly()
    {
        foreach (var json in new[]
        {
            "{\"SchemaVersion\":99,\"AudioFormat\":\"future-format\",\"StreamingProxyAddress\":\"https://name:secret@proxy.test:443\",\"Unknown\":true}",
            "{\"SchemaVersion\":1,\"SchemaVersion\":2,\"AudioFormat\":\"mp3\"}",
        })
        {
            var settings = Read(json);
            AssertEqual(true, settings.IsReadOnly, "Unknown or duplicated schemas are read-only");
            var context = CreateContext(settings: settings);
            _ = SettingsStore.Load(context, DateTimeOffset.UnixEpoch);
            SettingsStore.Save(context, settings);
            AssertEqual(0, ((ContextProxy)context).SaveCount, "Read-only settings never overwrite host storage");
        }

        var protectedProfile = Read("""{"SchemaVersion":3,"FavoriteVoiceIds":false,"SelectedModel":"s2-pro"}""");
        var host = CreateContext(settings: protectedProfile);
        var loaded = SettingsStore.Load(host, DateTimeOffset.UnixEpoch);
        AssertEqual((true, 3, "pcm", 192, "normal", false, "s2-pro"),
            (loaded.IsReadOnly, loaded.SchemaVersion, loaded.AudioFormat, loaded.Mp3Bitrate, loaded.Latency,
                loaded.Normalize, loaded.SelectedModel), "A protected older profile retains its original omitted preferences");
        AssertEqual(0, ((ContextProxy)host).SaveCount, "The read-only document stays untouched");

        var future = Read("{\"SchemaVersion\":99}");
        AssertEqual(99, future.SchemaVersion, "Future schema number is retained");
    }

    internal static void InvalidStreamingFieldTypesDefaultIndependently()
    {
        foreach (var fields in new[]
        {
            "\"AudioFormat\":false,\"StreamingProxyMode\":[],\"StreamingProxyAddress\":17",
            "\"AudioFormat\":\"mp3\",\"AudioFormat\":\"pcm\",\"StreamingProxyMode\":\"custom\",\"StreamingProxyMode\":\"direct\",\"StreamingProxyAddress\":\"one\",\"StreamingProxyAddress\":\"two\"",
        })
        {
            var settings = Read("{\"SchemaVersion\":3,\"Guide\":0,\"FavoriteVoiceIds\":[],\"ApiKey\":\"preserved\",\"Mp3Bitrate\":128," + fields + "}");
            AssertEqual(Settings.DefaultAudioFormat, settings.AudioFormat, "Malformed or duplicate format uses the current default");
            AssertEqual("preserved", settings.ApiKey, "Bad streaming fields preserve existing settings");
            AssertEqual(128, settings.Mp3Bitrate, "Bad streaming fields preserve MP3 bitrate");
            AssertEqual(true, settings.NeedsCanonicalSave, "Bad streaming fields require canonical save");
        }
    }

    internal static void NewFieldsRoundTripAndSnapshotsPreserveAllSettings()
    {
        var original = CreatePopulatedSettings();
        var restored = Read(JsonSerializer.Serialize(original));
        AssertEqual(JsonSerializer.Serialize(original), JsonSerializer.Serialize(restored), "All persisted fields round-trip");
        AssertEqual(false, restored.NeedsCanonicalSave, "Known new fields need no cleanup");
        var snapshot = SettingsStore.CaptureSnapshot(original);
        AssertEqual(JsonSerializer.Serialize(original), JsonSerializer.Serialize(snapshot), "Snapshot copies all settings");
        original.AudioFormat = "pcm";
        original.CachedVoice!.Title = "changed";
        AssertEqual("mp3", snapshot.AudioFormat, "Snapshot format is detached");
        AssertEqual(false, ReferenceEquals(original.FavoriteVoiceIds, snapshot.FavoriteVoiceIds), "Snapshots detach the ordered favorite list");
        AssertEqual("Saved voice", snapshot.CachedVoice!.Title, "Snapshot deep-copies cached metadata");
    }

    internal static void LeaseCommitAndRollbackPreserveStreamingSettings()
    {
        var storage = CreatePopulatedSettings();
        var baseline = JsonSerializer.Serialize(storage);
        var context = CreateContext(settings: storage);
        var candidate = SettingsStore.Load(context, out var lease);
        AssertEqual(baseline, JsonSerializer.Serialize(candidate), "Initialization clone includes every setting");
        candidate.AudioFormat = "pcm";
        ((ContextProxy)context).OnSave = () => throw new InvalidOperationException("Expected save failure");
        try
        {
            SettingsStore.Save(context, candidate, lease);
            throw new InvalidOperationException("Expected host save to fail");
        }
        catch (InvalidOperationException error) when (error.Message == "Expected save failure") { }
        AssertEqual(baseline, JsonSerializer.Serialize(storage), "Save failure rolls back every stored setting");
        ((ContextProxy)context).OnSave = null;
        SettingsStore.Save(context, candidate, lease);
        AssertEqual("pcm", storage.AudioFormat, "Successful lease save copies format");

        var beforeUpdate = JsonSerializer.Serialize(candidate);
        ((ContextProxy)context).OnSave = () => throw new InvalidOperationException("Expected update failure");
        try
        {
            SettingsStore.TryUpdateAndSave(context, candidate, lease, updated =>
            {
                updated.AudioFormat = "mp3";
                updated.ApiKey = "replacement";
                return true;
            });
            throw new InvalidOperationException("Expected update save to fail");
        }
        catch (InvalidOperationException error) when (error.Message == "Expected update failure") { }
        AssertEqual(beforeUpdate, JsonSerializer.Serialize(candidate), "Failed update preserves runtime snapshot");
        AssertEqual(beforeUpdate, JsonSerializer.Serialize(storage), "Failed update preserves stored snapshot");
    }

    internal static void ModelOrderDefaultsAndSavedChoicesStayIndependent()
    {
        AssertEnumerableEqual(new[] { "drama-3", "s3-pro", "s2.1-pro", "s2-pro" }, FishAudioModelPolicy.AvailableModels, "All four models must be available in the expected order");
        AssertEqual("s3-pro", new Settings().SelectedModel, "New settings default to S3 Pro");
        foreach (var model in FishAudioModelPolicy.AvailableModels)
        {
            var settings = new Settings { SelectedModel = model };
            AssertEqual(false, SettingsNormalizer.NormalizeSelectedModel(settings, DateTimeOffset.UnixEpoch), "Valid saved choice remains unchanged");
            AssertEqual(model, settings.SelectedModel, "Model ranking never replaces saved choice");
        }
        AssertEqual(true, FishAudioModelPolicy.SupportsNormalizeLoudness("s3-pro"), "S3 Pro supports loudness normalization");
        AssertEqual(false, FishAudioModelPolicy.SupportsNormalizeLoudness("drama-3"), "Drama normalization stays unavailable until its effect is officially confirmed");
        AssertEqual(false, FishAudioModelPolicy.SupportsNormalizeLoudness("s1"), "S1 remains unsupported");
        AssertEqual(true, FishAudioModelPolicy.SupportsNormalizeLoudness("s2-pro"), "S2 Pro retains loudness normalization");
        AssertEqual(true, FishAudioModelPolicy.SupportsNormalizeLoudness("s2.1-pro"), "S2.1 Pro retains loudness normalization");
        AssertEqual(false, FishAudioModelPolicy.SupportsNormalizeLoudness("s2.1-pro-free"), "Retired models are not supported for loudness normalization");
    }

    internal static void ViewModelFormatAndModelTogglesPreserveSettings()
    {
        var settings = CreatePopulatedSettings();
        var context = CreateContext(settings: settings, pluginCacheDirectoryPath: CreateTempDirectory());
        using var vm = new SettingsViewModel(context, settings, DateTimeOffset.UnixEpoch);
        AssertEqual(0, ((ContextProxy)context).SaveCount, "Constructing view model does not write settings");
        AssertEqual(true, vm.IsMp3BitrateEnabled, "MP3 enables bitrate control");
        vm.AudioFormat = "pcm";
        AssertEqual(false, vm.IsMp3BitrateEnabled, "PCM disables bitrate control");
        AssertEqual(64, vm.Mp3Bitrate, "PCM retains remembered MP3 bitrate");
        vm.AudioFormat = "mp3";
        AssertEqual(64, settings.Mp3Bitrate, "Returning to MP3 restores remembered bitrate");
        vm.SelectedModel = "drama-3";
        AssertEqual(false, vm.IsNormalizeLoudnessEnabled, "Drama disables loudness switch");
        AssertEqual(true, vm.NormalizeLoudness, "Unsupported model retains stored loudness preference");
        AssertEqual("drama-3", settings.SelectedModel, "The selected Drama model persists independently of format changes");
        AssertEqual(true, vm.IsApiKeyInputEnabled, "Format changes preserve API key lock behavior");
    }

    internal static void StreamingSettingsUiResourcesAreComplete()
    {
        var view = File.ReadAllText(FindRepoFile("STranslate.Plugin.Tts.FishAudio/Presentation/View/SettingsView.xaml"));
        AssertEqual(true, view.Contains("SelectedItem=\"{Binding AudioFormat}\"", StringComparison.Ordinal), "Format selector binds persisted value");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var locale in UiLocales.All)
        {
            var document = XDocument.Load(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"));
            var description = document.Root!.Elements().Single(e =>
                (string?)e.Attribute(x + "Key") == "STranslate_Plugin_Tts_FishAudio_Format_Description").Value;
            foreach (var format in new[] { "PCM", "MP3", "Opus" })
                AssertEqual(true, description.Contains(format, StringComparison.Ordinal), $"{locale} explains the {format} option");
            foreach (var suffix in new[] { "OpusBitrate", "OpusAuto", "Guide_OpusHint", "Streaming_Failed", "Streaming_Incomplete", "Model_Unavailable", "Model_SaveFailed",
                "Model_Sampling" })
                AssertEqual(true, document.Root!.Elements().Any(e => (string?)e.Attribute(x + "Key") == "STranslate_Plugin_Tts_FishAudio_" + suffix && !string.IsNullOrWhiteSpace(e.Value)), $"{locale} translates {suffix}");
        }
    }

    private static Settings Read(string json) => JsonSerializer.Deserialize<Settings>(json)!;

    private static Settings CreatePopulatedSettings() => new()
    {
        ApiKey = AppliedKey, VoiceId = "0123456789abcdef0123456789abcdef", SelectedModel = "s2-pro",
        AudioFormat = "mp3", FavoriteVoiceIds = ["0123456789abcdef0123456789abcdef"],
        Mp3Bitrate = 64, OpusBitrate = 48, Speed = 1.25, Volume = -1.3, NormalizeLoudness = true,
        Temperature = 0.4, TopP = 0.8, Latency = "low", Normalize = true, ConditionOnPreviousChunks = false,
        CachedVoice = new CachedVoiceInfo { Title = "Saved voice", Description = "Description", CoverImage = "", AuthorName = "Author", TaskCount = 42, SampleAudioUrl = null },
    };
}
