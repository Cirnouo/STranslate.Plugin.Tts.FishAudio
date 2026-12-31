using System.IO;
using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio.FishAudio;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal static class SettingsMigrator
{
    private static readonly HashSet<string> KnownSettingsProperties =
    [
        "SchemaVersion",
        "Guide",
        "AutoSelectVoice",
        "LanguageVoices",
        "FavoriteVoiceIds",
        "FavoriteVoiceImportPending",
        "ApiKey",
        "VoiceId",
        "ReferenceId",
        "SelectedModel",
        "Speed",
        "Volume",
        "NormalizeLoudness",
        "Temperature",
        "TopP",
        "Latency",
        "Normalize",
        "AudioFormat",
        "Mp3Bitrate",
        "OpusBitrate",
        "ConditionOnPreviousChunks",
        "CachedVoice",
        "CachedModel",
    ];

    private static readonly HashSet<string> KnownCachedVoiceProperties =
    [
        "Title",
        "Description",
        "CoverImage",
        "AuthorName",
        "TaskCount",
        "SampleAudioUrl",
        "PreviewNeedsVoiceLookup",
        "Languages",
        "VoiceTag",
        "VoiceTagChecked",
        "CreatedAt",
    ];

    internal static Settings Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("Fish Audio settings must be a JSON object.");

        var properties = CollectProperties(root);
        // Keep absent or malformed selections distinguishable until startup validation.
        var settings = new Settings { SelectedModel = "" };
        ReadSchema(properties, settings);
        settings.SourceSchemaVersion = settings.SchemaVersion;
        ReadProfile(properties, settings);

        if (properties.Keys.Any(name => !KnownSettingsProperties.Contains(name)))
            settings.NeedsCanonicalSave = true;

        ReadString(properties, "ApiKey", value => settings.ApiKey = value, settings);
        ReadVoiceId(properties, settings);
        ReadString(properties, "SelectedModel", value => settings.SelectedModel = value, settings);
        ReadDouble(properties, "Speed", value => settings.Speed = value, settings);
        ReadDouble(properties, "Volume", value => settings.Volume = value, settings);
        ReadBoolean(properties, "NormalizeLoudness", value => settings.NormalizeLoudness = value, settings);
        ReadDouble(properties, "Temperature", value => settings.Temperature = value, settings);
        ReadDouble(properties, "TopP", value => settings.TopP = value, settings);
        ReadString(properties, "Latency", value => settings.Latency = value, settings);
        ReadBoolean(properties, "Normalize", value => settings.Normalize = value, settings);
        ReadString(properties, "AudioFormat", value => settings.AudioFormat = value, settings);
        if (settings.SchemaVersion >= SettingsSchema.OpusOutput)
            ReadInt32(properties, "OpusBitrate", value => settings.OpusBitrate = value, settings);
        ReadInt32(properties, "Mp3Bitrate", value => settings.Mp3Bitrate = value, settings);
        ReadBoolean(properties, "ConditionOnPreviousChunks", value => settings.ConditionOnPreviousChunks = value, settings);
        ReadCachedVoice(properties, settings);

        ApplyMigrations(properties, settings);
        if (!SettingsNormalizer.AudioFormats.Contains(settings.AudioFormat, StringComparer.Ordinal))
        {
            settings.AudioFormat = Settings.DefaultAudioFormat;
            settings.NeedsCanonicalSave = true;
        }

        return settings;
    }

    private static void ApplyMigrations(Dictionary<string, List<JsonElement>> properties, Settings settings)
    {
        if (settings.SchemaVersion >= SettingsSchema.Current) return;
        if (settings.IsReadOnly)
        {
            if (settings.SchemaVersion < SettingsSchema.ModelSelection)
                RestoreOmittedPreferences(properties, settings);
            return;
        }

        // The field readers already resolve the original VoiceId and CachedVoice aliases.
        // Apply every later step in order. SourceSchemaVersion stays intact for readback.
        if (settings.SchemaVersion < SettingsSchema.PcmDefault)
        {
            if (!properties.ContainsKey(nameof(Settings.AudioFormat)))
                settings.AudioFormat = "mp3";
            settings.SchemaVersion = SettingsSchema.PcmDefault;
        }

        if (settings.SchemaVersion < SettingsSchema.ServiceFavorites)
        {
            settings.FavoriteVoiceImportPending = true;
            settings.SchemaVersion = SettingsSchema.ServiceFavorites;
        }

        if (settings.SchemaVersion < SettingsSchema.VoiceProfiles)
        {
            settings.Guide = GuideProgress.UpgradeLegacy();
            settings.SchemaVersion = SettingsSchema.VoiceProfiles;
        }

        if (settings.SchemaVersion < SettingsSchema.ModelSelection)
        {
            RestoreOmittedPreferences(properties, settings);
            settings.SchemaVersion = SettingsSchema.ModelSelection;
        }

        if (settings.SchemaVersion < SettingsSchema.OpusOutput)
        {
            if (settings.AudioFormat == "opus") settings.AudioFormat = Settings.DefaultAudioFormat;
            settings.OpusBitrate = Settings.DefaultOpusBitrate;
            settings.SchemaVersion = SettingsSchema.OpusOutput;
        }
        settings.NeedsCanonicalSave = true;
    }

    private static void RestoreOmittedPreferences(Dictionary<string, List<JsonElement>> properties, Settings settings)
    {
        // Only an omitted field inherits the old writer's default. Invalid input
        // follows the same field-level fallback as a current document.
        if (settings.SourceSchemaVersion >= SettingsSchema.PcmDefault && !properties.ContainsKey(nameof(Settings.AudioFormat)))
            settings.AudioFormat = "pcm";
        if (!properties.ContainsKey(nameof(Settings.Latency))) settings.Latency = "normal";
        if (!properties.ContainsKey(nameof(Settings.Mp3Bitrate))) settings.Mp3Bitrate = 192;
        if (!properties.ContainsKey(nameof(Settings.Normalize))) settings.Normalize = false;
    }

    private static void ReadProfile(Dictionary<string, List<JsonElement>> properties, Settings settings)
    {
        if (settings.SchemaVersion >= SettingsSchema.VoiceProfiles)
        {
            ReadBoolean(properties, nameof(Settings.AutoSelectVoice), value => settings.AutoSelectVoice = value, settings);
            try
            {
                ReadGuide(properties, settings);
                ReadLanguageVoices(properties, settings);
            }
            catch (InvalidOperationException)
            {
                // JsonDocument can tokenize unpaired surrogate escapes and only
                // reject them when a profile name or value is decoded.
                if (!settings.IsReadOnly)
                {
                    settings.IsReadOnly = true;
                    settings.ReadOnlyReason = "Invalid Unicode in voice profiles or guide progress";
                }
            }
        }

        if (settings.IsReadOnly)
            settings.Guide = GuideProgress.Completed;
        else
        {
            if (settings.SchemaVersion < SettingsSchema.ServiceFavorites) return;
            ReadBoolean(properties, nameof(Settings.FavoriteVoiceImportPending),
                value => settings.FavoriteVoiceImportPending = value, settings);
            settings.NeedsCanonicalSave |= !properties.ContainsKey(nameof(Settings.FavoriteVoiceIds));
        }

        var state = ReadCandidate(properties, nameof(Settings.FavoriteVoiceIds), TryReadFavoriteIds, out string[] ids, settings);
        if (!settings.IsReadOnly && state is CandidateState.Invalid or CandidateState.Duplicate)
        {
            // Unlike an absent field, an unreadable list may contain durable user choices.
            // Never replace it with an empty array on an unrelated canonical save.
            settings.IsReadOnly = true;
            settings.ReadOnlyReason = "FavoriteVoiceIds is invalid or duplicated";
            settings.Guide = GuideProgress.Completed;
        }
        if (state == CandidateState.Valid)
        {
            settings.FavoriteVoiceIds = ids;
            settings.NeedsCanonicalSave |= ids.Length != properties[nameof(Settings.FavoriteVoiceIds)][0].GetArrayLength();
            // A populated profile already owns its list, even with a stray pending marker.
            if (ids.Length != 0 && settings.FavoriteVoiceImportPending)
            {
                settings.FavoriteVoiceImportPending = false;
                settings.NeedsCanonicalSave = true;
            }
        }
    }

    private static void ReadGuide(Dictionary<string, List<JsonElement>> properties, Settings settings)
    {
        if (!properties.TryGetValue(nameof(Settings.Guide), out var values) ||
            values.Count != 1 || values[0].ValueKind != JsonValueKind.Object)
        {
            settings.Guide = GuideProgress.UpgradeLegacy();
            settings.NeedsCanonicalSave = true;
            return;
        }

        var items = CollectProperties(values[0]);
        settings.NeedsCanonicalSave |= settings.Guide.Items.Keys.Any(key => !items.ContainsKey(key));
        foreach (var (name, flags) in items)
        {
            if (flags.Count == 1 && SettingsValidation.TryGetInt32(flags[0], out var flag) && flag is 0 or 1)
                // Keep a newer build's flags when a service is opened by an older schema-4 build.
                settings.Guide.Items[name] = flag;
            else
                settings.NeedsCanonicalSave = true;
        }
    }

    private static void ReadLanguageVoices(Dictionary<string, List<JsonElement>> properties, Settings settings)
    {
        if (!properties.TryGetValue(nameof(Settings.LanguageVoices), out var values))
        {
            settings.NeedsCanonicalSave = true;
            return;
        }
        if (values.Count != 1 || values[0].ValueKind != JsonValueKind.Object)
        {
            ProtectAssignments();
            return;
        }

        foreach (var (language, entries) in CollectProperties(values[0]))
        {
            if (!VoiceSearchOptions.PresetLanguages.Contains(language, StringComparer.Ordinal) ||
                entries.Count != 1 || entries[0].ValueKind != JsonValueKind.Object)
            {
                ProtectAssignments();
                continue;
            }

            var fields = CollectProperties(entries[0]);
            if (ReadCandidate(fields, nameof(VoiceProfile.VoiceId), SettingsValidation.TryGetString,
                    out string id, settings) != CandidateState.Valid ||
                id.Length != 0 && !SettingsValidation.IsValidVoiceIdFormat(id))
            {
                ProtectAssignments();
                continue;
            }

            ReadCachedVoiceCandidate(fields, nameof(VoiceProfile.CachedVoice), out var cached, settings);
            settings.NeedsCanonicalSave |= fields.Keys.Any(name => name is not ("VoiceId" or "CachedVoice"));
            settings.LanguageVoices.Add(language, new VoiceProfile { VoiceId = id, CachedVoice = cached });
        }

        void ProtectAssignments()
        {
            // Do not silently drop an unsupported or ambiguous assignment on the next unrelated save.
            if (settings.IsReadOnly) return;
            settings.IsReadOnly = true;
            settings.ReadOnlyReason = "LanguageVoices contains an invalid or duplicated assignment";
        }
    }

    private static bool TryReadFavoriteIds(JsonElement element, out string[] ids)
    {
        try
        {
            ids = FavoriteVoiceStore.ParseIds(element);
            // Legacy imports can ignore malformed strings. In a profile keep the original
            // document protected, allowing cleanup only for repeated canonical IDs.
            return ids.Length == element.GetArrayLength() ||
                element.EnumerateArray().All(item => SettingsValidation.IsValidVoiceIdFormat(item.GetString()!));
        }
        catch (InvalidDataException)
        {
            ids = [];
            return false;
        }
    }

    private static Dictionary<string, List<JsonElement>> CollectProperties(JsonElement element)
    {
        var properties = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!properties.TryGetValue(property.Name, out var values))
            {
                values = [];
                properties.Add(property.Name, values);
            }

            values.Add(property.Value.Clone());
        }

        return properties;
    }

    private static void ReadSchema(Dictionary<string, List<JsonElement>> properties, Settings settings)
    {
        if (!properties.TryGetValue("SchemaVersion", out var values))
        {
            settings.SchemaVersion = SettingsSchema.Legacy;
            settings.NeedsCanonicalSave = true;
            return;
        }

        if (values.Count != 1)
        {
            settings.IsReadOnly = true;
            settings.ReadOnlyReason = "SchemaVersion is duplicated";
            if (values.Count > 0 && SettingsValidation.TryGetInt32(values[0], out var duplicateVersion))
                settings.SchemaVersion = duplicateVersion;
            return;
        }

        if (!SettingsValidation.TryGetInt32(values[0], out var schemaVersion) || schemaVersion < SettingsSchema.Legacy)
        {
            settings.SchemaVersion = SettingsSchema.Legacy;
            settings.NeedsCanonicalSave = true;
            return;
        }

        settings.SchemaVersion = schemaVersion;
        if (schemaVersion > SettingsSchema.Current)
        {
            settings.IsReadOnly = true;
            settings.ReadOnlyReason = $"SchemaVersion {schemaVersion} is newer than supported version {SettingsSchema.Current}";
        }
    }

    private static void ReadVoiceId(Dictionary<string, List<JsonElement>> properties, Settings settings)
    {
        var currentState = ReadCandidate(properties, "VoiceId", SettingsValidation.TryGetString, out string current, settings);
        if (currentState == CandidateState.Valid)
        {
            settings.VoiceId = current;
            MarkLegacyPropertyForCleanup(properties, "ReferenceId", settings);
            return;
        }

        if (currentState == CandidateState.Duplicate)
        {
            MarkLegacyPropertyForCleanup(properties, "ReferenceId", settings);
            return;
        }

        var legacyState = ReadCandidate(properties, "ReferenceId", SettingsValidation.TryGetString, out string legacy, settings);
        if (legacyState == CandidateState.Valid)
            settings.VoiceId = legacy;
    }

    private static void ReadCachedVoice(Dictionary<string, List<JsonElement>> properties, Settings settings)
    {
        var currentState = ReadCachedVoiceCandidate(properties, "CachedVoice", out var current, settings);
        if (currentState == CandidateState.Valid)
        {
            settings.CachedVoice = current;
            MarkLegacyPropertyForCleanup(properties, "CachedModel", settings);
            return;
        }

        if (currentState == CandidateState.Duplicate)
        {
            MarkLegacyPropertyForCleanup(properties, "CachedModel", settings);
            return;
        }

        var legacyState = ReadCachedVoiceCandidate(properties, "CachedModel", out var legacy, settings);
        if (legacyState == CandidateState.Valid)
            settings.CachedVoice = legacy;
    }

    private static CandidateState ReadCachedVoiceCandidate(
        Dictionary<string, List<JsonElement>> properties,
        string name,
        out CachedVoiceInfo? value,
        Settings settings)
    {
        value = null;
        if (!properties.TryGetValue(name, out var values))
            return CandidateState.Missing;

        settings.NeedsCanonicalSave |= name == "CachedModel";
        if (values.Count != 1)
        {
            settings.NeedsCanonicalSave = true;
            return CandidateState.Duplicate;
        }

        var element = values[0];
        if (element.ValueKind == JsonValueKind.Null)
            return CandidateState.Valid;

        if (element.ValueKind != JsonValueKind.Object)
        {
            settings.NeedsCanonicalSave = true;
            return CandidateState.Invalid;
        }

        value = ReadCachedVoiceObject(element, settings);
        return CandidateState.Valid;
    }

    private static CachedVoiceInfo ReadCachedVoiceObject(JsonElement element, Settings settings)
    {
        var properties = CollectProperties(element);
        var cached = new CachedVoiceInfo();
        if (properties.Keys.Any(name => !KnownCachedVoiceProperties.Contains(name)))
            settings.NeedsCanonicalSave = true;

        ReadString(properties, "Title", value => cached.Title = value, settings);
        ReadString(properties, "Description", value => cached.Description = value, settings);
        ReadString(properties, "CoverImage", value => cached.CoverImage = value, settings);
        ReadString(properties, "AuthorName", value => cached.AuthorName = value, settings);
        ReadInt32(properties, "TaskCount", value => cached.TaskCount = value, settings);
        ReadNullableString(properties, "SampleAudioUrl", value => cached.SampleAudioUrl = value, settings);
        ReadBoolean(properties, "PreviewNeedsVoiceLookup", value => cached.PreviewNeedsVoiceLookup = value, settings);
        ReadBoolean(properties, "VoiceTagChecked", value => cached.VoiceTagChecked = value, settings);
        ReadNullableString(properties, "VoiceTag", value =>
        {
            cached.VoiceTag = value;
            settings.NeedsCanonicalSave |= cached.VoiceTag != value;
        }, settings);
        if (ReadCandidate(properties, "Languages", TryReadLanguages, out IReadOnlyList<string> languages, settings) == CandidateState.Valid)
        {
            cached.Languages = languages;
            var original = properties["Languages"][0];
            settings.NeedsCanonicalSave |= original.ValueKind != JsonValueKind.Array
                || !original.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String)
                || !original.EnumerateArray().Select(item => item.GetString()).SequenceEqual(cached.Languages);
        }
        if (ReadCandidate(properties, "CreatedAt", VoiceCreationDate.TryRead, out DateTimeOffset? createdAt, settings) == CandidateState.Valid)
            cached.CreatedAt = createdAt;
        return cached;
    }

    private static bool TryReadLanguages(JsonElement element, out IReadOnlyList<string> languages)
    {
        languages = Array.Empty<string>();
        if (element.ValueKind == JsonValueKind.Null)
            return true;
        if (element.ValueKind != JsonValueKind.Array)
            return false;

        languages = VoiceLanguageMetadata.Normalize(element.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString()));
        return true;
    }

    private static void ReadString(
        Dictionary<string, List<JsonElement>> properties,
        string name,
        Action<string> assign,
        Settings settings)
    {
        if (ReadCandidate(properties, name, SettingsValidation.TryGetString, out string value, settings) == CandidateState.Valid)
            assign(value);
    }

    private static void ReadNullableString(
        Dictionary<string, List<JsonElement>> properties,
        string name,
        Action<string?> assign,
        Settings settings)
    {
        if (ReadCandidate(properties, name, SettingsValidation.TryGetNullableString, out string? value, settings) == CandidateState.Valid)
            assign(value);
    }

    private static void ReadBoolean(
        Dictionary<string, List<JsonElement>> properties,
        string name,
        Action<bool> assign,
        Settings settings)
    {
        if (ReadCandidate(properties, name, SettingsValidation.TryGetBoolean, out bool value, settings) == CandidateState.Valid)
            assign(value);
    }

    private static void ReadDouble(
        Dictionary<string, List<JsonElement>> properties,
        string name,
        Action<double> assign,
        Settings settings)
    {
        if (ReadCandidate(properties, name, SettingsValidation.TryGetDouble, out double value, settings) == CandidateState.Valid)
            assign(value);
    }

    private static void ReadInt32(
        Dictionary<string, List<JsonElement>> properties,
        string name,
        Action<int> assign,
        Settings settings)
    {
        if (ReadCandidate(properties, name, SettingsValidation.TryGetInt32, out int value, settings) == CandidateState.Valid)
            assign(value);
    }

    private static CandidateState ReadCandidate<T>(
        Dictionary<string, List<JsonElement>> properties,
        string name,
        TryReadValue<T> tryRead,
        out T value,
        Settings settings)
    {
        value = default!;
        if (!properties.TryGetValue(name, out var values))
            return CandidateState.Missing;

        if (name is "ReferenceId")
            settings.NeedsCanonicalSave = true;

        if (values.Count != 1)
        {
            settings.NeedsCanonicalSave = true;
            return CandidateState.Duplicate;
        }

        if (!tryRead(values[0], out value))
        {
            settings.NeedsCanonicalSave = true;
            return CandidateState.Invalid;
        }

        return CandidateState.Valid;
    }

    private static void MarkLegacyPropertyForCleanup(
        Dictionary<string, List<JsonElement>> properties,
        string name,
        Settings settings)
    {
        if (properties.ContainsKey(name))
            settings.NeedsCanonicalSave = true;
    }

    private delegate bool TryReadValue<T>(JsonElement element, out T value);

    private enum CandidateState
    {
        Missing,
        Valid,
        Invalid,
        Duplicate,
    }
}
