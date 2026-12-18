using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using static TestAssertions;

internal static class GuideStorageSuite
{
    internal static void RoundTripAndMigrate()
    {
        static Settings Read(string json) => JsonSerializer.Deserialize<Settings>(json)!;
        var fresh = new Settings();
        AssertEqual(GuideProgress.Account, fresh.Guide, "Each new service starts its own guide");
        AssertEqual("pcm", fresh.AudioFormat, "New services retain the PCM default");
        foreach (var (stored, progress) in new[]
        {
            (0, GuideProgress.Completed), (1, GuideProgress.Account), (2, GuideProgress.Voice),
            (3, GuideProgress.Model), (4, GuideProgress.Skipped), (5, GuideProgress.Audio),
            (6, GuideProgress.Prosody), (7, GuideProgress.Generation),
        })
        {
            var original = Read($$"""{"SchemaVersion":3,"Guide":{{stored}},"FavoriteVoiceIds":[]}""");
            AssertEqual(progress, original.Guide, $"Schema 3 retains the meaning of Guide={stored}");
            AssertEqual(false, original.NeedsCanonicalSave, "Known guide values need no migration");
            var snapshot = SettingsStore.CaptureSnapshot(original);
            var copy = Read(JsonSerializer.Serialize(snapshot));
            AssertEqual(progress, copy.Guide, "Service copies must preserve progress through snapshots and JSON");
            copy.Guide = GuideProgress.Skipped;
            AssertEqual(progress, original.Guide, "A copied service owns a separate settings instance");
        }

        foreach (var schema in new[] { 0, 1, 2 })
        foreach (var progress in Enum.GetValues<GuideProgress>())
        {
            var existing = Read($$"""{"SchemaVersion":{{schema}},"Guide":{{(int)progress}}}""");
            var expected = progress == GuideProgress.Skipped ? GuideProgress.Skipped : GuideProgress.Completed;
            AssertEqual(expected, existing.Guide, "Upgrading an existing service bypasses unfinished guide steps and keeps a confirmed skip");
            AssertEqual(true, existing.FavoriteVoiceImportPending, "An upgrade needs the service's own import");
        }

        foreach (var json in new[]
        {
            "{}", "{\"SchemaVersion\":1}", "{\"SchemaVersion\":2}", "{\"SchemaVersion\":2,\"Guide\":null}",
            "{\"SchemaVersion\":2,\"Guide\":1,\"Guide\":2}", "{\"SchemaVersion\":2,\"Guide\":99}",
            "{\"SchemaVersion\":3}", "{\"SchemaVersion\":3,\"Guide\":1,\"Guide\":2}", "{\"SchemaVersion\":3,\"Guide\":99}",
            "{\"SchemaVersion\":3,\"Guide\":8}", "{\"SchemaVersion\":3,\"Guide\":\"5\"}", "{\"SchemaVersion\":3,\"Guide\":4,\"Guide\":5}",
        })
            AssertEqual(GuideProgress.Completed, Read(json).Guide, "Existing and unrecognized settings open the full editor");

        var old = Read("{\"SchemaVersion\":2,\"AudioFormat\":\"mp3\",\"Mp3Bitrate\":128}");
        AssertEqual(GuideProgress.Completed, old.Guide, "An older service can have an empty key");
        AssertEqual("mp3", old.AudioFormat, "Preserve existing output format");
        AssertEqual(128, old.Mp3Bitrate, "Preserve existing bitrate");
        foreach (var json in new[] { "{\"SchemaVersion\":4,\"Guide\":1}", "{\"SchemaVersion\":3,\"SchemaVersion\":3,\"Guide\":1}" })
        {
            var readOnly = Read(json);
            AssertEqual(true, readOnly.IsReadOnly, "Future and ambiguous schema versions remain protected");
            AssertEqual(GuideProgress.Completed, readOnly.Guide, "Read-only services cannot enter a guide requiring saves");
        }
    }
}
