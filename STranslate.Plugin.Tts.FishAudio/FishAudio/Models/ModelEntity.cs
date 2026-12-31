using System.Text.Json.Serialization;
using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.Model;

public class ModelListResponse
{
    [JsonPropertyName("total")]
    public int? Total { get; set; }

    [JsonPropertyName("has_more")]
    public bool? HasMore { get; set; }

    [JsonPropertyName("max_offset")]
    public int? MaxOffset { get; set; }

    [JsonPropertyName("accessible_upper_bound")]
    public int? AccessibleUpperBound { get; set; }

    [JsonPropertyName("window_limited")]
    public bool? WindowLimited { get; set; }

    [JsonPropertyName("total_is_exact")]
    public bool? TotalIsExact { get; set; }

    [JsonPropertyName("items")]
    public List<ModelEntity> Items { get; set; } = [];
}

public class ModelEntity
{
    private DateTimeOffset? _createdAt;

    [JsonPropertyName("created_at")]
    [JsonConverter(typeof(VoiceCreationDateJsonConverter))]
    public DateTimeOffset? CreatedAt
    {
        get => _createdAt;
        set => _createdAt = value?.ToUniversalTime();
    }

    [JsonPropertyName("_id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("visibility")]
    public string? Visibility { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("cover_image")]
    public string CoverImage { get; set; } = "";

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];

    internal string? VoiceTag => VoiceTagMetadata.Resolve(Tags);

    [JsonPropertyName("samples")]
    public List<SampleEntity> Samples { get; set; } = [];

    [JsonPropertyName("languages")]
    public List<string> Languages { get; set; } = [];

    [JsonPropertyName("task_count")]
    public int TaskCount { get; set; }

    [JsonPropertyName("like_count")]
    public int LikeCount { get; set; }

    [JsonPropertyName("author")]
    public AuthorEntity? Author { get; set; }
}

public class SampleEntity
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("audio")]
    public string Audio { get; set; } = "";
}

public class AuthorEntity
{
    [JsonPropertyName("_id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("nickname")]
    public string Nickname { get; set; } = "";

    [JsonPropertyName("avatar")]
    public string Avatar { get; set; } = "";
}
