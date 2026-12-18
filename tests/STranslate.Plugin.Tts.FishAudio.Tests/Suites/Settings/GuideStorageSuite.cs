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
        foreach (var progress in Enum.GetValues<GuideProgress>())
        {
            fresh.Guide = progress;
            var snapshot = SettingsStore.CaptureSnapshot(fresh);
            var copy = Read(JsonSerializer.Serialize(snapshot));
            AssertEqual(progress, copy.Guide, "Service copies must preserve progress through snapshots and JSON");
            copy.Guide = GuideProgress.Skipped;
            AssertEqual(progress, fresh.Guide, "A copied service owns a separate settings instance");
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
