using System.IO;
using System.Text.Json;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal sealed partial class FavoriteVoiceStore
{
    internal const string MetadataFileName = "favorite-voice-metadata.json";
    private const int MetadataSchemaVersion = 1;
    private const int MaximumMetadataFileBytes = 32 * 1024 * 1024;

    internal FavoriteVoiceState ReadState(bool includeMetadata = true)
    {
        lock (_instanceGate)
        {
            EnsureAvailable();
            lock (_pathGate!.Gate)
            {
                var ids = ReadCore();
                return CreateState(ids, includeMetadata ? ReadSnapshots() : new(StringComparer.Ordinal));
            }
        }
    }

    // This runs under the same active-generation authorization and path gate
    // as bookmarks. An unlike/re-like has a different membership.
    internal IReadOnlyDictionary<string, FavoriteVoiceSnapshot> UpdateSnapshots(IEnumerable<FavoriteVoiceSnapshotUpdate> updates)
    {
        lock (_instanceGate)
        {
            EnsureAvailable();
            lock (_pathGate!.Gate)
            {
                var ids = ReadCore();
                SynchronizeMemberships(ids);
                var read = ReadSnapshotFile();
                if (read.IsFutureSchema)
                    return read.Snapshots;

                var changed = RemoveOrphanSnapshots(read.Snapshots, ids);
                foreach (var update in updates)
                {
                    var id = update.VoiceId;
                    if (!_pathGate.Memberships.TryGetValue(id, out var current) || !ReferenceEquals(current, update.Membership))
                        continue;
                    if (_pathGate.Observations.TryGetValue(id, out var latest) && latest > update.ObservationSequence)
                        continue;

                    // The live order survives a removal and does not depend on wall-clock corrections.
                    _pathGate.Observations[id] = update.ObservationSequence;
                    if (update.Snapshot is { } snapshot)
                    {
                        read.Snapshots[id] = snapshot;
                        changed = true;
                    }
                    else
                    {
                        changed |= read.Snapshots.Remove(id);
                    }
                }
                if (changed)
                    SaveSnapshots(read.Snapshots);
                return read.Snapshots;
            }
        }
    }

    private FavoriteVoiceState CreateState(IReadOnlyList<string> ids, Dictionary<string, FavoriteVoiceSnapshot> snapshots)
    {
        SynchronizeMemberships(ids);
        RemoveOrphanSnapshots(snapshots, ids);
        return new FavoriteVoiceState(ids, snapshots, new Dictionary<string, object>(_pathGate!.Memberships, StringComparer.Ordinal));
    }

    private void SynchronizeMemberships(IReadOnlyList<string> ids)
    {
        var memberships = _pathGate!.Memberships;
        var current = new HashSet<string>(ids, StringComparer.Ordinal);
        foreach (var id in memberships.Keys.Where(id => !current.Contains(id)).ToArray())
        {
            memberships.Remove(id);
            _pathGate.Observations.Remove(id);
        }
        foreach (var id in ids)
        {
            if (!memberships.ContainsKey(id))
                memberships.Add(id, new object());
        }
    }

    private static bool RemoveOrphanSnapshots(Dictionary<string, FavoriteVoiceSnapshot> snapshots, IReadOnlyList<string> ids)
    {
        var changed = false;
        foreach (var id in snapshots.Keys.Where(id => !ids.Contains(id, StringComparer.Ordinal)).ToArray())
            changed |= snapshots.Remove(id);
        return changed;
    }

    private Dictionary<string, FavoriteVoiceSnapshot> ReadSnapshots() => ReadSnapshotFile().Snapshots;

    private SnapshotRead ReadSnapshotFile()
    {
        var snapshots = new Dictionary<string, FavoriteVoiceSnapshot>(StringComparer.Ordinal);
        try
        {
            using var file = ReadDocument(GetMetadataPath(), MaximumMetadataFileBytes);
            var root = file?.RootElement;
            if (root is not { ValueKind: JsonValueKind.Object } obj
                || !obj.TryGetProperty("SchemaVersion", out var schema)
                || schema.ValueKind != JsonValueKind.Number
                || !schema.TryGetInt32(out var schemaVersion))
                return new SnapshotRead(snapshots, false);
            if (schemaVersion != MetadataSchemaVersion)
                return new SnapshotRead(snapshots, schemaVersion > MetadataSchemaVersion);
            if (!obj.TryGetProperty("Entries", out var entries) || entries.ValueKind != JsonValueKind.Array
                || entries.GetArrayLength() > MaximumCount)
                return new SnapshotRead(snapshots, false);
            foreach (var item in entries.EnumerateArray())
            {
                try
                {
                    var snapshot = item.Deserialize<FavoriteVoiceSnapshot>();
                    if (snapshot is not null && SettingsValidation.IsValidVoiceIdFormat(snapshot.VoiceId)
                        && snapshot.ObservedAtUtc != default)
                        snapshots.TryAdd(snapshot.VoiceId, snapshot.Normalize());
                }
                catch (JsonException) { }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            // Optional cache data must never make the durable bookmarks unavailable.
            snapshots.Clear();
        }
        return new SnapshotRead(snapshots, false);
    }

    private void SaveSnapshots(Dictionary<string, FavoriteVoiceSnapshot> snapshots)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                SchemaVersion = MetadataSchemaVersion,
                Entries = snapshots.Values,
            });
            if (bytes.Length <= MaximumMetadataFileBytes)
                WriteFile(GetMetadataPath(), bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The accepted bookmark or in-memory observation is still usable.
        }
    }

    private string GetMetadataPath() => Path.Combine(Path.GetDirectoryName(_filePath!)!, MetadataFileName);

    private sealed record SnapshotRead(Dictionary<string, FavoriteVoiceSnapshot> Snapshots, bool IsFutureSchema);
}

internal sealed record FavoriteVoiceState(IReadOnlyList<string> Ids,
    IReadOnlyDictionary<string, FavoriteVoiceSnapshot> Snapshots, IReadOnlyDictionary<string, object> Memberships)
{
    internal static FavoriteVoiceState Empty { get; } = new([], new Dictionary<string, FavoriteVoiceSnapshot>(),
        new Dictionary<string, object>());
}

internal sealed record FavoriteVoiceSnapshotUpdate(string VoiceId, object Membership, FavoriteVoiceSnapshot? Snapshot,
    long ObservationSequence);
