using System.Text.Json.Serialization;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

[JsonConverter(typeof(SettingsJsonConverter))]
public sealed class Settings
{
    public const double DefaultSpeed = 1.0;
    public const double DefaultVolume = 0.0;
    public const bool DefaultNormalizeLoudness = true;
    public const double DefaultTemperature = 0.7;
    public const double DefaultTopP = 0.7;
    public const string DefaultLatency = "balanced";
    public const bool DefaultNormalize = true;
    public const int DefaultMp3Bitrate = 128;
    public const string DefaultAudioFormat = "mp3";
    public const int DefaultOpusBitrate = -1000;
    public const bool DefaultConditionOnPreviousChunks = true;

    public int SchemaVersion { get; internal set; } = SettingsSchema.Current;
    internal GuideProgress Guide { get; set; } = new();
    internal bool AutoSelectVoice { get; set; } = true;
    internal bool UsesLanguagePresets => AutoSelectVoice && LanguageVoices.Count != 0;
    internal VoiceProfile DefaultVoice { get; } = new();
    internal Dictionary<string, VoiceProfile> LanguageVoices { get; set; } = new(StringComparer.Ordinal);
    internal string[] FavoriteVoiceIds { get; set; } = [];
    internal bool FavoriteVoiceImportPending { get; set; }
    public string ApiKey { get; set; } = "";
    public string VoiceId { get => DefaultVoice.VoiceId; set => DefaultVoice.VoiceId = value; }
    public string SelectedModel { get; set; } = FishAudioModelPolicy.DefaultModel;
    public double Speed { get; set; } = DefaultSpeed;
    public double Volume { get; set; }
    public bool NormalizeLoudness { get; set; } = DefaultNormalizeLoudness;
    public double Temperature { get; set; } = DefaultTemperature;
    public double TopP { get; set; } = DefaultTopP;
    public string Latency { get; set; } = DefaultLatency;
    public bool Normalize { get; set; } = DefaultNormalize;
    public int OpusBitrate { get; set; } = DefaultOpusBitrate;
    public int Mp3Bitrate { get; set; } = DefaultMp3Bitrate;
    public string AudioFormat { get; set; } = DefaultAudioFormat;
    public bool ConditionOnPreviousChunks { get; set; } = DefaultConditionOnPreviousChunks;
    public CachedVoiceInfo? CachedVoice { get => DefaultVoice.CachedVoice; set => DefaultVoice.CachedVoice = value; }

    // Migration changes SchemaVersion in memory. Keep the original version for host read-back.
    internal int SourceSchemaVersion { get; set; } = SettingsSchema.Current;
    internal bool IsReadOnly { get; set; }
    internal bool NeedsCanonicalSave { get; set; }
    internal string ReadOnlyReason { get; set; } = "";
    internal long ActiveWriteLease { get; set; }
    // Runtime publication identity, independent of the credential-scoped cache key.
    internal CredentialIdentity CredentialIdentity { get; set; } = new();
    internal string VoiceApiKey => CredentialIdentity.Permissions is { CanReadModels: false } ? "" : ApiKey;
}
