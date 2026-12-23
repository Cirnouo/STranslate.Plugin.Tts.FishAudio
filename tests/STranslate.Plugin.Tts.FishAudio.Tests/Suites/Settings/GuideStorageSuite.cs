using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using static TestAssertions;

internal static class GuideStorageSuite
{
    internal static GuideProgress ResumeAt(GuideItem item)
    {
        var progress = new GuideProgress();
        foreach (var earlier in GuideProgress.Order.TakeWhile(step => step != item)) progress.Complete(earlier);
        return progress;
    }

    internal static void RoundTripAndMigrate()
    {
        static Settings Read(string json) => JsonSerializer.Deserialize<Settings>(json)!;
        var fresh = new Settings();
        AssertEnumerableEqual(GuideProgress.Order, fresh.Guide.Pending, "A new service sees every tip in order");
        AssertEqual("pcm", fresh.AudioFormat, "New services retain the PCM default");
        GuideItem[] added = [GuideItem.DefaultVoice, GuideItem.LanguagePresets];
        foreach (var schema in new[] { 0, 1, 2, 3 })
        foreach (var cursor in new[] { "", ",\"Guide\":null", ",\"Guide\":1,\"Guide\":2", ",\"Guide\":\"5\"" }
            .Concat(Enumerable.Range(0, 10).Select(i => $",\"Guide\":{i}")))
        {
            var original = Read($"{{\"SchemaVersion\":{schema},\"FavoriteVoiceIds\":[]{cursor}}}");
            AssertEqual(true, original.AutoSelectVoice && !original.UsesLanguagePresets,
                "Upgrades enable the menu without loading a model before the first assignment");
            AssertEnumerableEqual(added, original.Guide.Pending, "Upgrades only introduce new tips, even after a skip");
            AssertEqual(schema < 3, original.FavoriteVoiceImportPending, "An empty per-service list stays empty");
            AssertEqual(true, original.NeedsCanonicalSave, "The original version still has to be upgraded on disk");
            var snapshot = SettingsStore.CaptureSnapshot(original);
            snapshot.Guide.Complete(GuideItem.DefaultVoice);
            var copy = Read(JsonSerializer.Serialize(snapshot));
            AssertEnumerableEqual(new[] { GuideItem.LanguagePresets }, copy.Guide.Pending, "Only the unfinished tip resumes");
            AssertEnumerableEqual(added, original.Guide.Pending, "A copied service owns its progress");
            AssertEqual(false, copy.NeedsCanonicalSave, "A second load requires no upgrade");
        }
        var later = new Settings { Guide = GuideProgress.Completed };
        later.Guide.Items.Remove("LanguagePresets");
        later.Guide.Items["FutureItem"] = 1;
        var upgraded = Read(JsonSerializer.Serialize(later));
        AssertEnumerableEqual(new[] { GuideItem.LanguagePresets }, upgraded.Guide.Pending, "Missing items default to pending");
        AssertEqual(1, Read(JsonSerializer.Serialize(upgraded)).Guide.Items["FutureItem"], "Keep unknown flags on downgrade");

        var damaged = Read("""{"SchemaVersion":4,"Guide":{"\uD800":1}}""");
        AssertEqual(true, damaged.IsReadOnly, "An undecodable guide key cannot erase saved progress");
        AssertEqual(false, damaged.Guide.Pending.Any(), "A protected profile does not launch a guide");

        var old = Read("{\"SchemaVersion\":2,\"AudioFormat\":\"mp3\",\"Mp3Bitrate\":128}");
        AssertEqual(GuideItem.DefaultVoice, old.Guide.Pending.First(), "An older service can have an empty key");
        AssertEqual("mp3", old.AudioFormat, "Preserve existing output format");
        AssertEqual(128, old.Mp3Bitrate, "Preserve existing bitrate");
        foreach (var json in new[] { "{\"SchemaVersion\":5,\"Guide\":1}", "{\"SchemaVersion\":3,\"SchemaVersion\":3,\"Guide\":1}" })
        {
            var readOnly = Read(json);
            AssertEqual(true, readOnly.IsReadOnly, "Future and ambiguous schema versions remain protected");
            AssertEqual(false, readOnly.Guide.Pending.Any(), "Read-only services cannot enter a guide requiring saves");
        }
    }

    internal static void NestedProfileEdits()
    {
        const string original = "0123456789abcdef0123456789abcdef";
        var context = ContextProxy.CreateContext(settings: new Settings { VoiceId = original });
        var proxy = (ContextProxy)context;
        var settings = SettingsStore.Load(context, out var lease);
        bool Save(Action<Settings> edit) => SettingsStore.TryUpdateAndSave(context, settings, lease, candidate =>
        {
            edit(candidate);
            return true;
        });
        var saves = proxy.SaveCount;
        proxy.OnSave = () =>
        {
            proxy.OnSave = null;
            AssertEqual(false, Save(candidate => candidate.LanguageVoices.Add("en", new VoiceProfile())),
                "A nested language addition cannot report success before the outer publication");
            AssertEqual(false, Save(candidate => candidate.VoiceId = ""),
                "Clearing the default during another save leaves it assigned");
            AssertEqual(false, Save(candidate => candidate.Guide.Complete(GuideItem.Account)),
                "The guide cannot advance when its change would be lost");
        };
        AssertEqual(true, Save(candidate => candidate.Speed = 1.5), "The outer edit can still commit");
        AssertEqual(null, proxy.OnSave, "The host reentered the active write lease");
        AssertEqual(saves + 1, proxy.SaveCount, "Rejected edits never reach host storage");
        foreach (var saved in new[] { settings, proxy.Settings })
        {
            AssertEqual(1.5, saved.Speed, "Keep the accepted speed");
            AssertEqual(0, saved.LanguageVoices.Count, "A rejected profile remains available to add");
            AssertEqual(original, saved.VoiceId, "The original default survives");
            AssertEqual(GuideItem.Account, saved.Guide.Pending.First(), "The pending item can be completed again");
        }
        AssertEqual(true, Save(candidate => candidate.LanguageVoices.Add("en", new VoiceProfile())),
            "The user can add the profile after the outer callback returns");
        AssertEqual(true, proxy.Settings.LanguageVoices.ContainsKey("en"), "The accepted edit reaches storage");
        SettingsStore.Retire(settings, lease);
    }

    internal static void VoiceAssignments()
    {
        static Settings Read(string json) => JsonSerializer.Deserialize<Settings>(json)!;
        static Settings Reload(Settings settings) => Read(JsonSerializer.Serialize(settings));
        const string id = "0123456789abcdef0123456789abcdef";
        var legacy = Read($$$"""{"SchemaVersion":3,"FavoriteVoiceIds":[],"VoiceId":"{{{id}}}","CachedVoice":{"Title":"Default"}}""");
        AssertEqual(id, legacy.DefaultVoice.VoiceId, "Existing selection becomes the default");
        AssertEqual("Default", legacy.DefaultVoice.CachedVoice!.Title, "Keep the existing display data");
        AssertEqual(0, legacy.LanguageVoices.Count, "Upgrades do not inject language assignments");
        legacy.AutoSelectVoice = false;
        var disk = Reload(legacy);
        var context = ContextProxy.CreateContext();
        var proxy = (ContextProxy)context;
        var drop = true;
        proxy.LoadSettings = () => Reload(disk);
        proxy.SaveSettings = value => { if (!drop) disk = Reload(value); };
        var settings = SettingsStore.Load(context, out var lease);
        bool Add() => SettingsStore.TryUpdateAndSave(context, settings, lease, candidate =>
        {
            candidate.AutoSelectVoice = true;
            candidate.LanguageVoices.Add("zh", new VoiceProfile());
            candidate.LanguageVoices.Add("en", new VoiceProfile
            {
                VoiceId = id, CachedVoice = new CachedVoiceInfo { Title = "Example", Languages = ["ja"] },
            });
            return true;
        });
        AssertEqual(false, settings.AutoSelectVoice, "An explicit opt-out survives reload");
        AssertEqual(false, Add(), "A silently dropped language change must fail");
        AssertEqual(false, settings.AutoSelectVoice, "A dropped write cannot enable detection");
        AssertEqual(0, settings.LanguageVoices.Count, "Failed writes cannot affect speech");
        drop = false;
        AssertEqual(true, Add(), "Retry writes through the rebound host object");
        var snapshot = SettingsStore.CaptureSnapshot(settings);
        AssertEqual(true, disk.AutoSelectVoice && snapshot.UsesLanguagePresets, "The switch survives a verified save and snapshot");
        snapshot.LanguageVoices["en"].CachedVoice!.Title = "Changed";
        snapshot.LanguageVoices.Clear();
        AssertEqual("Example", settings.LanguageVoices["en"].CachedVoice!.Title, "Nested metadata is detached");
        AssertEqual("ja", disk.LanguageVoices["en"].CachedVoice!.Languages.Single(), "A mismatched language is allowed");
        AssertEqual("", disk.LanguageVoices["zh"].VoiceId, "Random survives a disk round trip");
        drop = true;
        AssertEqual(false, SettingsStore.TryUpdateAndSave(context, settings, lease, candidate =>
        {
            candidate.AutoSelectVoice = false;
            return true;
        }), "Readback must detect a dropped switch-only write");
        AssertEqual(true, settings.AutoSelectVoice, "A dropped opt-out is not published");
        AssertEqual(false, SettingsStore.TryUpdateAndSave(context, settings, lease,
            candidate => candidate.LanguageVoices.Remove("zh")), "A dropped removal of a random profile must fail");
        AssertEqual(true, settings.LanguageVoices.ContainsKey("zh"), "Retain the assignment after a failed deletion");
        SettingsStore.Retire(settings, lease);
        AssertEqual(false, SettingsStore.TryUpdateAndSave(context, settings, lease,
            candidate => candidate.LanguageVoices.Remove("en")), "Retired owners cannot remove assignments");

        foreach (var invalid in new[] { "null", "[]", """{"zh":{"VoiceId":"bad"}}""", """{"ja":{},"ja":{}}""",
            """{"xx":{"VoiceId":""}}""", """{"zh":{"VoiceId":"","VoiceId":""}}""",
            """{"en":{"VoiceId":"\uD800"}}""", """{"\uD800":{"VoiceId":""}}""" })
        {
            var damaged = Read($"{{\"SchemaVersion\":4,\"LanguageVoices\":{invalid}}}");
            AssertEqual(true, damaged.IsReadOnly, "Ambiguous assignments cannot be overwritten during cleanup");
        }
    }
}
