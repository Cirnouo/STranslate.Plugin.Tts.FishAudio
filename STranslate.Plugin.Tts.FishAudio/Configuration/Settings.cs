using System.Text.Json.Serialization;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal enum GuideProgress
{
    Completed = 0,
    Account = 1,
    Voice = 2,
    Model = 3,
    // Schema 3 already uses 4 for a confirmed skip. New steps keep that decision intact.
    Skipped = 4,
    Audio = 5,
    Prosody = 6,
    Generation = 7,
}

[JsonConverter(typeof(SettingsJsonConverter))]
public sealed class Settings
{
    public const double DefaultSpeed = 1.0;
    public const double DefaultVolume = 0.0;
    public const bool DefaultNormalizeLoudness = true;
    public const double DefaultTemperature = 0.7;
    public const double DefaultTopP = 0.7;
    public const string DefaultLatency = "normal";
    public const bool DefaultNormalize = false;
    public const int DefaultMp3Bitrate = 192;
    public const string DefaultAudioFormat = "pcm";
    public const bool DefaultConditionOnPreviousChunks = true;

    public int SchemaVersion { get; internal set; } = SettingsSchema.Current;
    internal GuideProgress Guide { get; set; } = GuideProgress.Account;
    internal string[] FavoriteVoiceIds { get; set; } = [];
    internal bool FavoriteVoiceImportPending { get; set; }
    public string ApiKey { get; set; } = "";
    public string VoiceId { get; set; } = "";
    public string SelectedModel { get; set; } = FishAudioModelPolicy.DefaultModel;
    public double Speed { get; set; } = DefaultSpeed;
    public double Volume { get; set; }
    public bool NormalizeLoudness { get; set; } = DefaultNormalizeLoudness;
    public double Temperature { get; set; } = DefaultTemperature;
    public double TopP { get; set; } = DefaultTopP;
    public string Latency { get; set; } = DefaultLatency;
    public bool Normalize { get; set; }
    public int Mp3Bitrate { get; set; } = DefaultMp3Bitrate;
    public string AudioFormat { get; set; } = DefaultAudioFormat;
    public bool ConditionOnPreviousChunks { get; set; } = DefaultConditionOnPreviousChunks;
    public CachedVoiceInfo? CachedVoice { get; set; }

    // Migration changes SchemaVersion in memory. Keep the original version for host read-back.
    internal int SourceSchemaVersion { get; set; } = SettingsSchema.Current;
    internal bool IsReadOnly { get; set; }
    internal bool NeedsCanonicalSave { get; set; }
    internal string ReadOnlyReason { get; set; } = "";
    internal long ActiveWriteLease { get; set; }
    // Runtime publication identity, independent of the credential-scoped cache key.
    internal object CredentialIdentity { get; set; } = new();
}
