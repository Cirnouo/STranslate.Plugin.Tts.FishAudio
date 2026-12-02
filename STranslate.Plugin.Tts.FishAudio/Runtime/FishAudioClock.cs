namespace STranslate.Plugin.Tts.FishAudio.Runtime;

internal static class FishAudioClock
{
    internal static Func<DateTimeOffset>? LocalUtcNowOverride { get; set; }

    internal static DateTimeOffset LocalUtcNow() => LocalUtcNowOverride?.Invoke() ?? DateTimeOffset.UtcNow;
}
