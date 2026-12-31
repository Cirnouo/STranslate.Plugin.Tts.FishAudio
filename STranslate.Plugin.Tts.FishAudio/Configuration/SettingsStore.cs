using Microsoft.Extensions.Logging;
using System.IO;
using System.Text.Json;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

public static class SettingsStore
{
    private static readonly object Gate = new();
    private static long _lastWriteLease;

    public static Settings Load(IPluginContext context, DateTimeOffset nowUtc)
    {
        lock (Gate)
        {
            var settings = Load(context, out var lease);
            try
            {
                Commit(context, settings, lease);
                return lease.StorageSettings!;
            }
            finally
            {
                Retire(settings, lease);
            }
        }
    }

    internal static Settings Load(IPluginContext context, out SettingsWriteLease writeLease)
    {
        lock (Gate)
        {
            var storageSettings = context.LoadSettingStorage<Settings>() ?? new Settings();
            var settings = Clone(storageSettings);
            // Host storage can be the same object on reload. An unpublished or retired
            // initialization must never change the active generation's permissions.
            settings.CredentialIdentity = new CredentialIdentity();
            if (SettingsNormalizer.Normalize(settings))
                settings.NeedsCanonicalSave = true;

            if (!settings.IsReadOnly && settings.SelectedModel == "s1")
            {
                // S1 is the only explicitly approved automatic migration.
                settings.SelectedModel = FishAudioModelPolicy.S3ProModel;
                settings.NeedsCanonicalSave = true;
            }

            if (!settings.IsReadOnly && settings.FavoriteVoiceImportPending)
                ImportLegacyFavorites(context, settings);

            writeLease = new SettingsWriteLease(NextWriteLease(), context, storageSettings);
            settings.ActiveWriteLease = writeLease.Value;
            return settings;
        }
    }

    private static void ImportLegacyFavorites(IPluginContext context, Settings settings)
    {
        try
        {
            settings.FavoriteVoiceIds = FavoriteVoiceStore.ReadLegacyIds(context.MetaData?.PluginSettingsDirectoryPath);
            settings.FavoriteVoiceImportPending = false;
            settings.NeedsCanonicalSave = true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or JsonException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // Keep the marker on unrelated saves. The next initialization can retry the original file.
            HostLog.Write(context, log => log.LogWarning("Fish Audio favorite voice import is pending ({ErrorType})", error.GetType().Name));
        }
    }

    internal static void RetryFavoriteImport(IPluginContext context, Settings settings, SettingsWriteLease lease)
    {
        lock (Gate)
        {
            if (!lease.IsValid || settings.ActiveWriteLease != lease.Value || settings.IsReadOnly
                || !settings.FavoriteVoiceImportPending || lease.PendingSave is not null) return;
            var candidate = Clone(settings);
            ImportLegacyFavorites(context, candidate);
            if (candidate.FavoriteVoiceImportPending || settings.ActiveWriteLease != lease.Value) return;
            if (Persist(context, settings, lease, candidate))
                Copy(candidate, settings);
        }
    }

    public static void Save(IPluginContext context, Settings settings)
    {
        lock (Gate)
        {
            if (settings.ActiveWriteLease != 0)
            {
                HostLog.Write(context, log => log.LogDebug(
                    "Fish Audio settings save skipped because a write lease is required"));
                return;
            }

            SaveCore(context, settings);
        }
    }

    internal static bool Save(
        IPluginContext context,
        Settings settings,
        SettingsWriteLease writeLease)
    {
        lock (Gate)
        {
            if (!writeLease.IsValid || settings.ActiveWriteLease != writeLease.Value)
            {
                HostLog.Write(context, log => log.LogDebug(
                    "Fish Audio settings save skipped because its write lease is no longer active"));
                return false;
            }

            return Persist(context, settings, writeLease, settings);
        }
    }

    internal static void Commit(
        IPluginContext context,
        Settings settings,
        SettingsWriteLease writeLease)
    {
        lock (Gate)
        {
            if (!writeLease.IsValid || settings.ActiveWriteLease != writeLease.Value)
                throw new InvalidOperationException("The Fish Audio settings write lease is no longer active.");

            if (settings.NeedsCanonicalSave && !settings.IsReadOnly)
            {
                try
                {
                    if (!Persist(context, settings, writeLease, settings))
                        throw new IOException("The host did not persist the migrated Fish Audio settings.");
                }
                catch (Exception error)
                {
                    HostLog.Write(context, log => log.LogError("Fish Audio migration failed at storage commit ({ErrorType})", error.GetType().Name));
                    throw;
                }
            }
            else
            {
                Copy(settings, writeLease.StorageSettings!);
            }
        }
    }

    internal static bool TryUpdate(
        Settings settings,
        SettingsWriteLease writeLease,
        Action update)
    {
        lock (Gate)
        {
            if (!writeLease.IsValid || settings.ActiveWriteLease != writeLease.Value)
                return false;

            update();
            return true;
        }
    }

    internal static bool TryUpdateAndSave(
        IPluginContext context,
        Settings settings,
        SettingsWriteLease writeLease,
        Func<Settings, bool> update)
    {
        lock (Gate)
        {
            if (!writeLease.IsValid || settings.ActiveWriteLease != writeLease.Value)
            {
                HostLog.Write(context, log => log.LogDebug(
                    "Fish Audio settings update skipped because its write lease is no longer active"));
                return false;
            }

            var updatedSettings = Clone(settings);
            if (!update(updatedSettings) || settings.ActiveWriteLease != writeLease.Value
                || settings.FavoriteVoiceImportPending != updatedSettings.FavoriteVoiceImportPending
                || settings.FavoriteVoiceImportPending && !settings.FavoriteVoiceIds.SequenceEqual(updatedSettings.FavoriteVoiceIds))
                return false;

            if (!Persist(context, settings, writeLease, updatedSettings))
                return false;

            Copy(updatedSettings, settings, publishCredentialChange: true);
            var storage = writeLease.StorageSettings!;
            lock (storage)
                storage.CredentialIdentity = updatedSettings.CredentialIdentity;
            return true;
        }
    }

    private static bool SameVoiceAndGuideChoices(Settings left, Settings right) =>
        left.AudioFormat == right.AudioFormat && left.Mp3Bitrate == right.Mp3Bitrate && left.OpusBitrate == right.OpusBitrate &&
        left.AutoSelectVoice == right.AutoSelectVoice && left.VoiceId == right.VoiceId &&
        left.Guide.Matches(right.Guide) &&
        VoiceProfile.SameAssignments(left.LanguageVoices, right.LanguageVoices);

    private static bool Persist(IPluginContext context, Settings settings, SettingsWriteLease writeLease, Settings candidate)
    {
        var storage = writeLease.StorageSettings!;
        if (storage.IsReadOnly || candidate.IsReadOnly)
            return false;

        var outer = writeLease.PendingSave;
        var before = settings.FavoriteVoiceIds;
        var editsFavorites = !before.SequenceEqual(candidate.FavoriteVoiceIds);
        // Only Likes have a merge path below. A nested profile or guide edit would
        // otherwise report success and then disappear when the outer save publishes.
        if (outer is not null && (!outer.FavoriteVoiceIds.SequenceEqual(before) ||
            candidate.SelectedModel != settings.SelectedModel || !SameVoiceAndGuideChoices(candidate, settings)))
            return false;

        var verify = candidate.NeedsCanonicalSave || candidate.SelectedModel != storage.SelectedModel ||
            !SameVoiceAndGuideChoices(candidate, storage) || editsFavorites ||
            candidate.FavoriteVoiceImportPending != storage.FavoriteVoiceImportPending ||
            !candidate.FavoriteVoiceIds.SequenceEqual(storage.FavoriteVoiceIds);
        var snapshot = Clone(storage);
        Copy(candidate, storage);
        writeLease.SetPendingSave(candidate);
        try
        {
            SaveCore(context, storage);
            if (verify)
            {
                // A swallowed host write can return the old file. Compare its original schema,
                // before migration or legacy import could make it resemble the staged profile.
                var persisted = context.LoadSettingStorage<Settings>();
                if (persisted is not null)
                    writeLease.Rebind(persisted);
                if (persisted is null || persisted.IsReadOnly || persisted.NeedsCanonicalSave ||
                    persisted.SourceSchemaVersion != SettingsSchema.Current ||
                    !SameVoiceAndGuideChoices(persisted, candidate) ||
                    persisted.FavoriteVoiceImportPending != candidate.FavoriteVoiceImportPending ||
                    !persisted.FavoriteVoiceIds.SequenceEqual(candidate.FavoriteVoiceIds) ||
                    persisted.ApiKey != candidate.ApiKey ||
                    persisted.SelectedModel != candidate.SelectedModel || settings.ActiveWriteLease != writeLease.Value)
                {
                    // Leave a different object returned by the SDK intact, including its source version.
                    if (!ReferenceEquals(storage, persisted))
                        Copy(snapshot, storage);
                    else
                        RollBack();
                    return false;
                }
            }
            candidate.NeedsCanonicalSave = false;
            candidate.SourceSchemaVersion = SettingsSchema.Current;
            if (outer is not null && editsFavorites)
            {
                // A synchronous host callback accepted this Like before the outer save returned.
                // Resume the outer edit with its staged fields and the latest committed list.
                outer.FavoriteVoiceIds = [.. candidate.FavoriteVoiceIds];
                Copy(outer, storage);
                if (!ReferenceEquals(storage, writeLease.StorageSettings))
                    Copy(outer, writeLease.StorageSettings!);
            }
            return true;
        }
        catch
        {
            RollBack();
            throw;
        }
        finally
        {
            writeLease.SetPendingSave(outer);
        }

        void RollBack()
        {
            if (!before.SequenceEqual(settings.FavoriteVoiceIds))
            {
                // A nested save may also have rebound the lease to a new host object.
                Copy(settings, storage);
                if (!ReferenceEquals(storage, writeLease.StorageSettings) && !writeLease.StorageSettings!.IsReadOnly)
                    Copy(settings, writeLease.StorageSettings!);
            }
            else
            {
                Copy(snapshot, storage);
            }
        }
    }

    internal static void Retire(Settings settings, SettingsWriteLease writeLease)
    {
        lock (Gate)
        {
            if (settings.ActiveWriteLease == writeLease.Value)
                settings.ActiveWriteLease = 0;
        }
    }

    internal static bool TryExecuteWithWriteLease(Settings settings, SettingsWriteLease writeLease, Action persist)
    {
        // This is the persistence gate, not the short settings snapshot lock.
        // Retirement either wins before the external file transaction or waits for an authorized one.
        lock (Gate)
        {
            if (!writeLease.IsValid || settings.ActiveWriteLease != writeLease.Value)
                return false;
            persist();
            return true;
        }
    }

    internal static void Restore(
        Settings? previousSettings,
        SettingsWriteLease previousWriteLease,
        Settings? replacementSettings,
        SettingsWriteLease replacementWriteLease)
    {
        lock (Gate)
        {
            if (replacementSettings is not null
                && replacementSettings.ActiveWriteLease == replacementWriteLease.Value)
            {
                replacementSettings.ActiveWriteLease = 0;
            }

            if (previousSettings is not null && previousWriteLease.IsValid)
            {
                // A failed replacement can still have changed this host's active storage object.
                if (replacementWriteLease.IsValid && ReferenceEquals(previousWriteLease.Context, replacementWriteLease.Context))
                    previousWriteLease.Rebind(replacementWriteLease.StorageSettings!);
                previousSettings.ActiveWriteLease = previousWriteLease.Value;
            }
        }
    }

    private static void SaveCore(IPluginContext context, Settings settings)
    {
        if (settings.IsReadOnly)
        {
            HostLog.Write(context, log => log.LogWarning(
                "Fish Audio settings are read-only; preserving host settings file because {Reason}",
                settings.ReadOnlyReason));
            return;
        }

        context.SaveSettingStorage<Settings>();
        settings.NeedsCanonicalSave = false;
        settings.SourceSchemaVersion = SettingsSchema.Current;
    }

    private static long NextWriteLease()
    {
        _lastWriteLease++;
        if (_lastWriteLease == 0)
            _lastWriteLease++;
        return _lastWriteLease;
    }

    private static Settings Clone(Settings settings)
    {
        var clone = new Settings();
        Copy(settings, clone);
        return clone;
    }

    internal static Settings CaptureSnapshot(Settings settings)
    {
        // Host Load/Save can block while holding the persistence gate. A speech
        // request must still capture the last published initialization then.
        lock (settings)
            return Clone(settings);
    }

    private static void Copy(Settings source, Settings target, bool publishCredentialChange = false)
    {
        // Publishing a complete runtime copy and capturing it use the same short
        // object-local lock, never a host callback or the global persistence gate.
        lock (target)
        {
            if (publishCredentialChange)
                source.CredentialIdentity = string.Equals(source.ApiKey, target.ApiKey, StringComparison.Ordinal)
                    ? target.CredentialIdentity : new CredentialIdentity();
            CopyCore(source, target);
        }
    }

    private static void CopyCore(Settings source, Settings target)
    {
        target.SchemaVersion = source.SchemaVersion;
        target.SourceSchemaVersion = source.SourceSchemaVersion;
        target.Guide = source.Guide.Copy();
        target.AutoSelectVoice = source.AutoSelectVoice;
        target.LanguageVoices = source.LanguageVoices.ToDictionary(pair => pair.Key, pair => pair.Value.Copy(), StringComparer.Ordinal);
        target.FavoriteVoiceIds = [.. source.FavoriteVoiceIds];
        target.FavoriteVoiceImportPending = source.FavoriteVoiceImportPending;
        target.ApiKey = source.ApiKey;
        target.CredentialIdentity = source.CredentialIdentity;
        target.VoiceId = source.VoiceId;
        target.SelectedModel = source.SelectedModel;
        target.Speed = source.Speed;
        target.Volume = source.Volume;
        target.NormalizeLoudness = source.NormalizeLoudness;
        target.Temperature = source.Temperature;
        target.TopP = source.TopP;
        target.Latency = source.Latency;
        target.Normalize = source.Normalize;
        target.AudioFormat = source.AudioFormat;
        target.Mp3Bitrate = source.Mp3Bitrate;
        target.OpusBitrate = source.OpusBitrate;
        target.ConditionOnPreviousChunks = source.ConditionOnPreviousChunks;
        target.CachedVoice = source.CachedVoice?.Copy();
        target.IsReadOnly = source.IsReadOnly;
        target.NeedsCanonicalSave = source.NeedsCanonicalSave;
        target.ReadOnlyReason = source.ReadOnlyReason;
    }
}

internal readonly record struct SettingsWriteLease
{
    // All copies of a generation's lease must follow the host's current object.
    // Only SettingsStore accesses the binding, under its persistence gate.
    private sealed class StorageBinding(Settings settings)
    {
        internal Settings Current { get; set; } = settings;
        internal Settings? PendingSave { get; set; }
    }

    private readonly StorageBinding? _storage;

    internal SettingsWriteLease(long value, IPluginContext context, Settings settings)
    {
        Value = value;
        Context = context;
        _storage = new(settings);
    }

    internal long Value { get; }
    internal IPluginContext? Context { get; }
    internal Settings? StorageSettings => _storage?.Current;
    internal Settings? PendingSave => _storage?.PendingSave;
    internal void SetPendingSave(Settings? settings) => _storage!.PendingSave = settings;
    internal void Rebind(Settings settings) => _storage!.Current = settings;
    public bool IsValid => Value != 0 && _storage is not null;
}
