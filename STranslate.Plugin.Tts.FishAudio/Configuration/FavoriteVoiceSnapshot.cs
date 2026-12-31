using System.Text.Json.Serialization;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal sealed record FavoriteVoiceSnapshot
{
    public string VoiceId { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string AuthorName { get; init; } = "";
    public string CoverImage { get; init; } = "";
    public int TaskCount { get; init; }
    public IReadOnlyList<string> Languages { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VoiceTag { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool VoiceTagChecked { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public bool HasPreviewSample { get; init; }
    public DateTimeOffset ObservedAtUtc { get; init; }

    internal FavoriteVoiceSnapshot Normalize() => this with
    {
        Title = Bound(Title, 512),
        Description = Bound(Description, 8192),
        AuthorName = Bound(AuthorName, 256),
        TaskCount = Math.Max(0, TaskCount),
        Languages = VoiceLanguageMetadata.Normalize(Languages).Where(code => code.Length <= 35).Take(64).ToArray(),
        VoiceTag = VoiceTagMetadata.Normalize(VoiceTag),
        CreatedAt = CreatedAt?.ToUniversalTime(),
        CoverImage = SafeCoverSource(CoverImage),
        ObservedAtUtc = ObservedAtUtc.ToUniversalTime(),
    };

    private static string Bound(string? value, int maximum) =>
        string.IsNullOrEmpty(value) ? "" : value.Length <= maximum ? value : value[..maximum];

    private static string SafeCoverSource(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096)
            return "";
        // The provider's cover reference is relative to its CDN. Reject URI schemes,
        // queries, fragments, escapes and local paths rather than rewriting them.
        if (value.Split('/').Any(segment => segment.Length == 0 || segment is "." or ".."
                || segment.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '.' and not '-' and not '_')))
            return "";
        return value;
    }
}
