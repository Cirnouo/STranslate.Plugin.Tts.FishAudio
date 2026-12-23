using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

// Built from the detached entry snapshot after resolving this operation's voice.
internal sealed class SynthesisRequest(Settings settings, string? voiceId = null)
{
    internal string ApiKey { get; } = settings.ApiKey;
    internal string VoiceId { get; } = voiceId ?? settings.VoiceId;
    internal string Model { get; } = settings.SelectedModel;
    internal string AudioFormat { get; } = settings.AudioFormat;
    internal int Mp3Bitrate { get; } = settings.Mp3Bitrate;
    internal double Speed { get; } = settings.Speed;
    internal double Volume { get; } = settings.Volume;
    internal bool NormalizeLoudness { get; } = settings.NormalizeLoudness;
    internal double Temperature { get; } = settings.Temperature;
    internal double TopP { get; } = SettingsNormalizer.NormalizeTopP(settings.TopP);
    internal bool Normalize { get; } = settings.Normalize;
    internal string Latency { get; } = settings.Latency;
    internal bool ConditionOnPreviousChunks { get; } = settings.ConditionOnPreviousChunks;
}
