using System.Text.Json.Serialization;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

public sealed class CachedVoiceInfo
{
    private IReadOnlyList<string> _languages = Array.Empty<string>();

    public IReadOnlyList<string> Languages
    {
        get => _languages;
        set => _languages = VoiceLanguageMetadata.Normalize(value);
    }

    // Language metadata is normalized into an immutable list on assignment.
    internal CachedVoiceInfo Copy() => (CachedVoiceInfo)MemberwiseClone();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VoiceTag
    {
        get;
        set => field = VoiceTagMetadata.Normalize(value);
    }

    // Keep a successful empty/conflicting observation distinct from pre-tag metadata.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool VoiceTagChecked { get; set; }

    internal bool NeedsVoiceTag => VoiceTag is null && !VoiceTagChecked;

    // MemberwiseClone retains the observation across unrelated settings publications.
    // Reapplying the same ID creates a new identity even when created_at is identical.
    internal object MetadataIdentity { get; private set; } = new();

    internal void ObserveVoiceTag(string? value)
    {
        VoiceTag = value;
        VoiceTagChecked = true;
        MetadataIdentity = new();
    }

    private DateTimeOffset? _createdAt;

    public DateTimeOffset? CreatedAt
    {
        get => _createdAt;
        set => _createdAt = value?.ToUniversalTime();
    }

    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string CoverImage { get; set; } = "";
    public string AuthorName { get; set; } = "";
    public int TaskCount { get; set; }
    public string? SampleAudioUrl { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PreviewNeedsVoiceLookup { get; set; }
}
