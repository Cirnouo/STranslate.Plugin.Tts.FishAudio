using System.Text.Json;
using STranslate.Plugin;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using static ContextProxy;
using static TestAssertions;

internal static class ProfileFavoritesStorageSuite
{
    private const string First = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Second = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string Legacy = """{"SchemaVersion":2,"Guide":2,"AudioFormat":"mp3","Mp3Bitrate":128,"Speed":1.25}""";

    internal static void EachProfileImportsOnce() => WithDirectory((directory, path) =>
    {
        var original = JsonSerializer.Serialize(new[] { Second, "invalid", First, Second });
        File.WriteAllText(path, original);
        var old = new Profile(directory, Legacy);
        var first = old.Open(out var lease);
        AssertEnumerableEqual(new[] { Second, First }, first.FavoriteVoiceIds, "Legacy order survives first-seen normalization");
        AssertEqual(GuideItem.DefaultVoice, first.Guide.Pending.First(), "An old profile starts on the new voice guide");
        AssertEqual(SettingsSchema.Current, old.Saved.SourceSchemaVersion, "The host must store the upgraded schema");
        AssertEqual(1, old.SaveCount, "The list and migrated settings share one commit");
        var copy = new Profile(directory, old.Json);
        AssertEqual(true, SetIds(old.Context, first, lease, []), "The first service can remove all likes");
        SettingsStore.Retire(first, lease);
        AssertEqual(false, SetIds(old.Context, first, lease, [First]), "A retired editor cannot restore a removed like");

        var other = new Profile(directory, Legacy);
        var second = other.Open(out var otherLease);
        AssertEnumerableEqual(new[] { Second, First }, second.FavoriteVoiceIds, "A later service gets the unchanged legacy list");
        AssertEqual(true, SetIds(other.Context, second, otherLease, [First]), "The second service can remove one like");
        var fresh = new Profile(directory, null);
        var empty = fresh.Open(out var freshLease);
        AssertEqual(GuideItem.Account, empty.Guide.Pending.First(), "Adding a service starts at Account");
        AssertEqual(0, empty.FavoriteVoiceIds.Length, "A fresh service ignores the shared file");
        AssertEqual(true, SetIds(fresh.Context, empty, freshLease, [Second]), "The new service owns its additions");

        var duplicate = copy.Open(out var copyLease);
        AssertEnumerableEqual(new[] { Second, First }, duplicate.FavoriteVoiceIds, "A duplicate inherits the saved list at copy time");
        AssertEqual(true, SetIds(copy.Context, duplicate, copyLease, [First, Second]), "A duplicate can change order independently");
        AssertEqual(0, old.Open(out _).FavoriteVoiceIds.Length, "Restarting after clearing cannot reimport");
        AssertEqual(2, old.SaveCount, "A migrated profile does not save again on restart");
        AssertEnumerableEqual(new[] { First }, other.Saved.FavoriteVoiceIds, "The second service retains its own changes");
        AssertEnumerableEqual(new[] { Second }, fresh.Saved.FavoriteVoiceIds, "The new service retains its own changes");
        AssertEqual(original, File.ReadAllText(path), "No service rewrites the migration source");
    });

    internal static void FailedImportCanRecover() => WithDirectory((directory, path) =>
    {
        var tooMany = JsonSerializer.Serialize(Enumerable.Range(1, FavoriteVoiceStore.MaximumCount + 1).Select(i => i.ToString("x32")));
        foreach (var content in new[] { "[", "[123]", new string(' ', FavoriteVoiceStore.MaximumFileBytes + 1), tooMany, "[]" })
        {
            File.WriteAllText(path, content);
            var profile = new Profile(directory, Legacy);
            Settings settings;
            SettingsWriteLease lease;
            using (var unavailable = content == "[]" ? File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None) : null)
                settings = profile.Open(out lease);
            AssertEqual(true, settings.FavoriteVoiceImportPending, "An invalid or unreadable file leaves an explicit retry marker");
            AssertEqual(false, SetIds(profile.Context, settings, lease, [First]), "An unresolved import blocks membership edits");
            AssertEqual(true, SettingsStore.TryUpdateAndSave(profile.Context, settings, lease, candidate =>
            {
                candidate.Speed = 1.35;
                return true;
            }), "Import failure cannot block other preferences");
            AssertEqual(true, profile.Saved.FavoriteVoiceImportPending, "An unrelated save cannot complete the import");
            AssertEqual(content, File.ReadAllText(path), "The original file survives failure");
            SettingsStore.Retire(settings, lease);

            File.WriteAllText(path, JsonSerializer.Serialize(new[] { First }));
            var recovered = profile.Open(out _);
            AssertEqual(false, profile.Saved.FavoriteVoiceImportPending, "A repaired file clears the durable marker");
            AssertEnumerableEqual(new[] { First }, recovered.FavoriteVoiceIds, "The next initialization retries the import");
            AssertEqual(1.35, recovered.Speed, "Recovery keeps accepted edits");
            AssertEqual(3, profile.SaveCount, "Only migration, the accepted edit and recovery save");
        }
    });

    internal static void DroppedWritesDoNotPublish() => WithDirectory((directory, path) =>
    {
        var profile = new Profile(directory, Legacy) { DropWrites = true };
        var settings = SettingsStore.Load(profile.Context, out var lease);
        AssertEqual(false, settings.FavoriteVoiceImportPending, "A missing file is a successful empty import");
        try
        {
            SettingsStore.Commit(profile.Context, settings, lease);
            throw new InvalidOperationException("A swallowed migration must fail even if the old file looks migrated in memory");
        }
        catch (IOException) { }
        AssertEqual(Legacy, profile.Json, "A dropped migration leaves the legacy profile intact");
        AssertEqual(true, settings.NeedsCanonicalSave, "A failed commit remains retryable");
        profile.DropWrites = false;
        SettingsStore.Commit(profile.Context, settings, lease);
        AssertEqual(SettingsSchema.Current, profile.Saved.SourceSchemaVersion, "Retry follows the object returned by the failed read-back");
        AssertEqual(false, profile.Saved.FavoriteVoiceImportPending, "Missing files do not leave a pending marker");
        AssertEqual(true, SetIds(profile.Context, settings, lease, [First, Second]), "A favorite edit follows the rebound storage");

        profile.DropWrites = true;
        AssertEqual(false, SetIds(profile.Context, settings, lease, [Second, First]), "Read-back checks order as well as membership");
        AssertEqual(false, SetIds(profile.Context, settings, lease, []), "A dropped removal cannot publish an empty list");
        AssertEnumerableEqual(new[] { First, Second }, settings.FavoriteVoiceIds, "Rejected updates leave runtime order intact");
        profile.DropWrites = false;
        AssertEqual(true, SetIds(profile.Context, settings, lease, []), "A retry saves to the current host object");
        AssertEqual(0, profile.Saved.FavoriteVoiceIds.Length, "A successful retry is durable");
        AssertEqual("mp3", profile.Saved.AudioFormat, "Migration and likes preserve the format");
        AssertEqual(128, profile.Saved.Mp3Bitrate, "Migration and likes preserve the bitrate");
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { First }));
        SettingsStore.Retire(settings, lease);
        AssertEqual(0, profile.Open(out _).FavoriteVoiceIds.Length, "A later legacy file cannot populate a migrated profile");
    });

    internal static void ReentrantFavoritesSurviveOuterSave() => WithDirectory((directory, _) =>
    {
        foreach (var replaceOnLoad in new[] { false, true })
        foreach (var failOuter in new[] { false, true })
        {
            var profile = new Profile(directory, null);
            var context = replaceOnLoad ? profile.Context : CreateContext();
            var proxy = (ContextProxy)context;
            var settings = SettingsStore.Load(context, out var lease);
            var failure = new IOException("Simulated outer save failure");
            proxy.OnSave = () =>
            {
                proxy.OnSave = null;
                AssertEqual(true, SetIds(context, settings, lease, [First]), "The nested Like commits during an ordinary host save");
                AssertEqual(1.0, settings.Speed, "A nested Like cannot publish an unfinished speed edit");
                if (failOuter)
                    throw failure;
            };

            try
            {
                var saved = SettingsStore.TryUpdateAndSave(context, settings, lease, candidate =>
                {
                    candidate.Speed = 1.5;
                    return true;
                });
                AssertEqual(false, failOuter, "A failing outer save must propagate its error");
                AssertEqual(true, saved, "The outer setting still commits on success");
            }
            catch (IOException error) when (ReferenceEquals(error, failure)) { }

            var expectedSpeed = failOuter ? 1.0 : 1.5;
            AssertEqual(expectedSpeed, settings.Speed, "The speed edit follows only its own save result");
            AssertEqual(expectedSpeed, proxy.Settings.Speed, "The host uses the same accepted speed");
            AssertEnumerableEqual(new[] { First }, settings.FavoriteVoiceIds, "Outer publication and rollback preserve the nested Like");
            AssertEnumerableEqual(new[] { First }, proxy.Settings.FavoriteVoiceIds, "The host object retains the accepted Like");
            if (replaceOnLoad)
            {
                AssertEqual(expectedSpeed, profile.Saved.Speed, "The host serialized only accepted edits");
                AssertEnumerableEqual(new[] { First }, profile.Saved.FavoriteVoiceIds, "A nested Like survives a host reload");
            }
            AssertEqual(2, proxy.SaveCount, "Each edit reaches the host once");
        }
    });

    internal static void ProtectedProfilesCannotImportOrSave() => WithDirectory((directory, path) =>
    {
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { First }));
        var tooMany = JsonSerializer.Serialize(Enumerable.Range(1, FavoriteVoiceStore.MaximumCount + 1).Select(i => i.ToString("x32")));
        foreach (var field in new[] { "null", "{}", "[42]", "[\"\\uD800\"]", "[\"bad\"]", tooMany, "[],\"FavoriteVoiceIds\":[]" })
        {
            var json = $$"""{"SchemaVersion":3,"Guide":1,"FavoriteVoiceIds":{{field}},"Speed":1.25,"Obsolete":0}""";
            var profile = new Profile(directory, json);
            var settings = profile.Open(out var lease);
            AssertEqual(true, settings.IsReadOnly, "A damaged membership record cannot be replaced by a canonical empty list");
            AssertEqual(false, settings.Guide.Pending.Any(), "A protected profile skips the writable guide");
            AssertEqual(1.25, settings.Speed, "Compatible settings remain usable");
            AssertEqual(false, SettingsStore.TryUpdateAndSave(profile.Context, settings, lease, candidate =>
            {
                candidate.Speed = 1.5;
                return true;
            }), "An unrelated save cannot destroy a damaged list");
            AssertEqual(0, profile.SaveCount, "Even required cleanup skips host writes");
            AssertEqual(json, profile.Json, "Preserve the exact damaged document");
        }
        foreach (var schema in new[] { (SettingsSchema.Current + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "3,\"SchemaVersion\":3" })
        {
            var json = $$"""{"SchemaVersion":{{schema}},"Guide":1,"FavoriteVoiceIds":["{{Second}}"]}""";
            var profile = new Profile(directory, json);
            var settings = profile.Open(out var lease);
            AssertEnumerableEqual(new[] { Second }, settings.FavoriteVoiceIds, "Protected profiles can display their own compatible list");
            AssertEqual(false, SetIds(profile.Context, settings, lease, []), "Protected profiles refuse changes");
            AssertEqual(0, profile.SaveCount, "A protected profile never writes");
            AssertEqual(json, profile.Json, "Protection preserves the original profile");
        }
    });

    private static bool SetIds(IPluginContext context, Settings settings, SettingsWriteLease lease, string[] ids) =>
        SettingsStore.TryUpdateAndSave(context, settings, lease, candidate =>
        {
            candidate.FavoriteVoiceIds = ids;
            return true;
        });

    private static void WithDirectory(Action<string, string> scenario)
    {
        var directory = Directory.CreateTempSubdirectory();
        var completed = false;
        try
        {
            scenario(directory.FullName, Path.Combine(directory.FullName, FavoriteVoiceStore.FileName));
            completed = true;
        }
        finally
        {
            try { directory.Delete(recursive: true); }
            catch when (!completed) { }
        }
    }

    // Load replaces the SDK's save target. Only serialized JSON survives a reload.
    private sealed class Profile
    {
        internal Profile(string directory, string? json)
        {
            Json = json;
            Context = CreateContext(pluginSettingsDirectoryPath: directory);
            var proxy = (ContextProxy)Context;
            proxy.LoadSettings = () => Json is null ? new Settings() : Saved;
            proxy.SaveSettings = value =>
            {
                if (!DropWrites)
                    Json = JsonSerializer.Serialize(value);
            };
        }

        internal IPluginContext Context { get; }
        internal int SaveCount => ((ContextProxy)Context).SaveCount;
        internal string? Json { get; private set; }
        internal bool DropWrites { get; set; }
        internal Settings Saved => JsonSerializer.Deserialize<Settings>(Json!)!;

        internal Settings Open(out SettingsWriteLease lease)
        {
            var settings = SettingsStore.Load(Context, out lease);
            SettingsStore.Commit(Context, settings, lease);
            return settings;
        }
    }
}
