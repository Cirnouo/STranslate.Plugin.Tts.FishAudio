using System.Text;
using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

// Built from the detached entry snapshot after resolving this operation's voice.
internal sealed class SynthesisRequest(Settings settings, string? voiceId = null)
{
    internal const int MaximumTextBytes = 262144;

    // Chunk very large selections at scalar boundaries to avoid Int32 byte-count overflow.
    internal static long TextBytes(ReadOnlySpan<char> text)
    {
        long count = 0;
        while (text.Length > MaximumTextBytes)
        {
            var size = char.IsHighSurrogate(text[MaximumTextBytes - 1]) ? MaximumTextBytes - 1 : MaximumTextBytes;
            count += Encoding.UTF8.GetByteCount(text[..size]);
            text = text[size..];
        }
        return count + Encoding.UTF8.GetByteCount(text);
    }

    internal string ApiKey { get; } = settings.ApiKey;
    internal string VoiceId { get; } = voiceId ?? settings.VoiceId;
    internal string Model { get; } = settings.SelectedModel;
    internal string AudioFormat { get; } = settings.AudioFormat;
    internal int Mp3Bitrate { get; } = settings.Mp3Bitrate;
    internal int OpusBitrate { get; } = settings.OpusBitrate;
    internal double Speed { get; } = settings.Speed;
    internal double Volume { get; } = settings.Volume;
    internal bool NormalizeLoudness { get; } = settings.NormalizeLoudness;
    internal double Temperature { get; } = settings.Temperature;
    internal double TopP { get; } = SettingsNormalizer.NormalizeTopP(settings.TopP);
    internal bool Normalize { get; } = settings.Normalize;
    internal string Latency { get; } = settings.Latency;
    internal bool ConditionOnPreviousChunks { get; } = settings.ConditionOnPreviousChunks;
}
