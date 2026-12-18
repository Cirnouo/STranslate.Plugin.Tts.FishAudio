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
            lock (_pathGate.Gate)
            {
                var ids = ReadCore();
                return CreateState(ids, includeMetadata ? ReadSnapshotFile().Snapshots : new(StringComparer.Ordinal));
            }
        }
    }

    private FavoriteVoiceState AfterSave(IReadOnlyList<string> current, string voiceId, bool favorite,
        FavoriteVoiceSnapshot? snapshot, long observationSequence)
    {
        var cache = ReadSnapshotFile();
        // An Unlike or a Like without a visibility observation changes this profile only.
        if (!cache.IsFutureSchema && favorite && (snapshot is not null || observationSequence > 0)
            && ApplyObservation(cache.Snapshots, voiceId, snapshot, observationSequence))
            SaveSnapshots(cache.Snapshots);
        return CreateState(current, cache.Snapshots);
    }

    // Membership is local to the settings generation. Public observations and
    // revocations are ordered across all profiles that share the cache path.
    internal IReadOnlyDictionary<string, FavoriteVoiceSnapshot> UpdateSnapshots(IEnumerable<FavoriteVoiceSnapshotUpdate> updates)
    {
        lock (_instanceGate)
        {
            EnsureAvailable();
            lock (_pathGate.Gate)
            {
                SynchronizeMemberships(ReadCore());
                var read = ReadSnapshotFile();
                if (read.IsFutureSchema)
                    return read.Snapshots;

                var changed = false;
                foreach (var update in updates)
                {
                    if (_memberships.TryGetValue(update.VoiceId, out var current) && ReferenceEquals(current, update.Membership))
                        changed |= ApplyObservation(read.Snapshots, update.VoiceId, update.Snapshot, update.ObservationSequence);
                }
                if (changed)
                    SaveSnapshots(read.Snapshots);
                return ProfileSnapshots(read.Snapshots);
            }
        }
    }

    private bool ApplyObservation(Dictionary<string, FavoriteVoiceSnapshot> snapshots, string id,
        FavoriteVoiceSnapshot? snapshot, long sequence)
    {
        var observations = _pathGate.Observations;
        if (observations.TryGetValue(id, out var latest)
            ? latest > sequence
            : _pathGate.ObservationFloor > 0 && sequence <= _pathGate.ObservationFloor)
            return false;

        // Keep the sequence even after a revocation so delayed public results
        // cannot restore the entry, including across an Unlike and a new Like.
        observations[id] = sequence;
        if (observations.Count > MaximumCount)
        {
            // Once an ID's history is gone, only a newer observation can safely replace it.
            var oldest = observations.MinBy(pair => pair.Value);
            observations.Remove(oldest.Key);
            _pathGate.ObservationFloor = oldest.Value;
        }
        if (snapshot is null)
            return snapshots.Remove(id);
        snapshots[id] = snapshot;
        return true;
    }

    private FavoriteVoiceState CreateState(IReadOnlyList<string> ids, Dictionary<string, FavoriteVoiceSnapshot> snapshots)
    {
        SynchronizeMemberships(ids);
        return new FavoriteVoiceState(ids, ProfileSnapshots(snapshots), new Dictionary<string, object>(_memberships, StringComparer.Ordinal));
    }

    private void SynchronizeMemberships(IReadOnlyList<string> ids)
    {
        var current = new HashSet<string>(ids, StringComparer.Ordinal);
        foreach (var id in _memberships.Keys.Where(id => !current.Contains(id)).ToArray())
            _memberships.Remove(id);
        foreach (var id in ids)
        {
            if (!_memberships.ContainsKey(id))
                _memberships.Add(id, new object());
        }
    }

    private Dictionary<string, FavoriteVoiceSnapshot> ProfileSnapshots(Dictionary<string, FavoriteVoiceSnapshot> snapshots) =>
        snapshots.Where(pair => _memberships.ContainsKey(pair.Key)).ToDictionary(StringComparer.Ordinal);

    private SnapshotRead ReadSnapshotFile()
    {
        var snapshots = new Dictionary<string, FavoriteVoiceSnapshot>(StringComparer.Ordinal);
        if (_filePath is null)
            return new SnapshotRead(snapshots, false);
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
                    if (snapshot?.VoiceId is not null && SettingsValidation.IsValidVoiceIdFormat(snapshot.VoiceId)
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
        if (_filePath is null)
            return;
        while (snapshots.Count > MaximumCount)
            snapshots.Remove(snapshots.MinBy(pair => pair.Value.ObservedAtUtc).Key);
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
