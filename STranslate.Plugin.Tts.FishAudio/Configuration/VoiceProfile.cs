namespace STranslate.Plugin.Tts.FishAudio.Configuration;

// A present profile with an empty ID explicitly requests a random provider voice.
internal sealed class VoiceProfile
{
    public string VoiceId { get; set; } = "";
    public CachedVoiceInfo? CachedVoice { get; set; }

    internal VoiceProfile Copy() => new() { VoiceId = VoiceId, CachedVoice = CachedVoice?.Copy() };

    internal static bool SameAssignments(Dictionary<string, VoiceProfile> left, Dictionary<string, VoiceProfile> right) =>
        left.Count == right.Count && left.All(pair =>
            right.TryGetValue(pair.Key, out var other) && pair.Value.VoiceId == other.VoiceId);
}
