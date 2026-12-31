using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Model;

namespace STranslate.Plugin.Tts.FishAudio.Caching;

internal sealed record VoiceMetadata(string VoiceId, string Title, string Description, string CoverImage,
    string AuthorName, int TaskCount, string? SampleAudioUrl, IReadOnlyList<string> Languages, DateTimeOffset? CreatedAt = null,
    string? Visibility = null, string? VoiceTag = null, bool VoiceTagChecked = false)
{
    public string? VoiceTag { get; } = VoiceTagMetadata.Normalize(VoiceTag);
    public DateTimeOffset? CreatedAt { get; } = CreatedAt?.ToUniversalTime();
    public IReadOnlyList<string> Languages { get; } = VoiceLanguageMetadata.Normalize(Languages);

    internal bool IsKnownNonPublic => Visibility is "private" or "unlist" or "unlisted";

    public override string ToString() => $"VoiceMetadata({VoiceId})";
    internal static VoiceMetadata FromModel(ModelEntity model, string? voiceId = null) => FromCachedVoice(
        voiceId ?? model.Id,
        new CachedVoiceInfo { Title = model.Title, Description = model.Description, CoverImage = model.CoverImage,
            AuthorName = model.Author?.Nickname ?? "", TaskCount = model.TaskCount, Languages = model.Languages,
            VoiceTag = model.VoiceTag, VoiceTagChecked = true, CreatedAt = model.CreatedAt, SampleAudioUrl = model.Samples.FirstOrDefault()?.Audio })
        with { Visibility = voiceId is null || string.Equals(model.Id, voiceId, StringComparison.Ordinal)
            ? model.Visibility : null };

    internal static VoiceMetadata FromCachedVoice(string id, CachedVoiceInfo voice) => new(id,
        Bound(voice.Title, 512), Bound(voice.Description, 8192), Bound(voice.CoverImage, 4096),
        Bound(voice.AuthorName, 256), Math.Max(0, voice.TaskCount), voice.SampleAudioUrl is null ? null : Bound(voice.SampleAudioUrl, 8192),
        voice.Languages, voice.CreatedAt, VoiceTag: voice.VoiceTag, VoiceTagChecked: !voice.NeedsVoiceTag);

    internal CachedVoiceInfo ToCachedVoice() => new() { Title = Title, Description = Description,
        CoverImage = CoverImage, AuthorName = AuthorName, TaskCount = TaskCount, SampleAudioUrl = SampleAudioUrl,
        Languages = Languages, VoiceTag = VoiceTag, VoiceTagChecked = VoiceTagChecked, CreatedAt = CreatedAt };

    private static string Bound(string? value, int maximum) =>
        string.IsNullOrEmpty(value) ? "" : value.Length <= maximum ? value : value[..maximum];
}

internal readonly record struct VoiceMetadataObservation(long Sequence, DateTimeOffset ObservedAtUtc, bool SelectedPreview);

internal sealed class VoiceMetadataCache(TimeProvider? timeProvider = null)
{
    internal const int MaximumCount = 300;
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    private static long _observationSequence;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly LinkedList<string> _recency = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _favoriteFailures = new(StringComparer.Ordinal);
    private static readonly TimeSpan FavoriteFailureCooldown = TimeSpan.FromMinutes(1);

    internal DateTimeOffset UtcNow => _timeProvider.GetUtcNow().ToUniversalTime();

    internal static string CredentialScope(string? apiKey) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.IsNullOrWhiteSpace(apiKey) ? "" : apiKey)));

    internal event Action<string, VoiceMetadata>? MetadataUpdated;

    internal bool TryGet(string voiceId, out VoiceMetadata metadata, string? credentialScope = null) =>
        TryGetObservation(voiceId, out metadata, out _, credentialScope);

    internal bool TryGetObservation(string voiceId, out VoiceMetadata metadata, out VoiceMetadataObservation observation,
        string? credentialScope = null, bool includeExpired = false)
    {
        var key = CacheKey(voiceId, credentialScope);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry)
                && (includeExpired || _timeProvider.GetElapsedTime(entry.Timestamp) < Lifetime))
            {
                _recency.Remove(entry.Node);
                _recency.AddLast(entry.Node);
                metadata = entry.Metadata;
                observation = entry.Observation;
                return true;
            }
        }
        metadata = null!;
        observation = default;
        return false;
    }

    internal bool HasFavoriteFailureCooldown(string voiceId, string credentialScope)
    {
        lock (_gate)
            return _favoriteFailures.TryGetValue(CacheKey(voiceId, credentialScope), out var timestamp)
                && _timeProvider.GetElapsedTime(timestamp) < FavoriteFailureCooldown;
    }

    internal void RecordFavoriteFailure(string voiceId, string credentialScope)
    {
        lock (_gate)
        {
            var key = CacheKey(voiceId, credentialScope);
            if (_favoriteFailures.Count == MaximumCount && !_favoriteFailures.ContainsKey(key))
            {
                var oldest = _favoriteFailures.MaxBy(pair => _timeProvider.GetElapsedTime(pair.Value));
                _favoriteFailures.Remove(oldest.Key);
            }
            _favoriteFailures[key] = _timeProvider.GetTimestamp();
        }
    }

    private static string CacheKey(string voiceId, string? scope) => (scope ?? CredentialScope(null)) + ":" + voiceId;

    internal VoiceMetadataObservation Put(VoiceMetadata metadata, string? credentialScope = null, bool notify = true,
        bool selectedPreview = false)
    {
        if (!SettingsValidation.IsValidVoiceIdFormat(metadata.VoiceId))
            return default;
        var scope = credentialScope ?? CredentialScope(null);
        var key = CacheKey(metadata.VoiceId, scope);
        VoiceMetadataObservation observation;
        lock (_gate)
        {
            if (_entries.Remove(key, out var previous))
                _recency.Remove(previous.Node);
            var node = _recency.AddLast(key);
            observation = new VoiceMetadataObservation(Interlocked.Increment(ref _observationSequence), UtcNow, selectedPreview);
            _entries.Add(key, new Entry(metadata, _timeProvider.GetTimestamp(), observation, node));
            _favoriteFailures.Remove(key);
            if (_entries.Count > MaximumCount)
            {
                _entries.Remove(_recency.First!.Value);
                _recency.RemoveFirst();
            }
        }
        if (!notify)
            return observation;
        // Subscribers marshal presentation work themselves; never notify under the cache gate.
        foreach (var subscriber in MetadataUpdated?.GetInvocationList() ?? [])
        {
            try { ((Action<string, VoiceMetadata>)subscriber)(scope, metadata); }
            catch { /* A transient view cannot invalidate a successful metadata cache update. */ }
        }
        return observation;
    }

    private sealed record Entry(VoiceMetadata Metadata, long Timestamp, VoiceMetadataObservation Observation, LinkedListNode<string> Node);
}
