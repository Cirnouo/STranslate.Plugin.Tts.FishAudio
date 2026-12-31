namespace STranslate.Plugin.Tts.FishAudio.Configuration;

public static class SettingsNormalizer
{
    public const double MinimumTopP = 0.05;
    public static IReadOnlyList<string> Latencies { get; } = ["normal", "balanced", "low"];
    public static IReadOnlyList<int> Mp3Bitrates { get; } = [192, 128, 64];
    public static IReadOnlyList<int> OpusBitrates { get; } = [Settings.DefaultOpusBitrate, 64, 48, 32, 24];
    public static IReadOnlyList<string> AudioFormats { get; } = ["pcm", "mp3", "opus"];

    public static bool Normalize(Settings settings, DateTimeOffset nowUtc) => Normalize(settings);

    internal static bool Normalize(Settings settings)
    {
        var changed = NormalizeSelectedModel(settings);

        if (settings.IsReadOnly && settings.Guide.Pending.Any())
        {
            settings.Guide = GuideProgress.Completed;
            changed = true;
        }

        foreach (var profile in settings.LanguageVoices.Values)
        {
            if (profile.VoiceId.Length == 0 && profile.CachedVoice is not null)
            {
                profile.CachedVoice = null;
                changed = true;
            }
        }

        if (!AudioFormats.Contains(settings.AudioFormat, StringComparer.Ordinal))
        {
            settings.AudioFormat = Settings.DefaultAudioFormat;
            changed = true;
        }

        if (!Latencies.Contains(settings.Latency, StringComparer.Ordinal))
        {
            settings.Latency = Settings.DefaultLatency;
            changed = true;
        }

        if (!OpusBitrates.Contains(settings.OpusBitrate))
        {
            settings.OpusBitrate = Settings.DefaultOpusBitrate;
            changed = true;
        }

        if (!Mp3Bitrates.Contains(settings.Mp3Bitrate))
        {
            settings.Mp3Bitrate = Settings.DefaultMp3Bitrate;
            changed = true;
        }

        changed |= NormalizeRangeAndPrecision(settings.Speed, 0.5, 2.0, 2, Settings.DefaultSpeed, out var speed);
        settings.Speed = speed;
        changed |= NormalizeRangeAndPrecision(settings.Volume, -10.0, 10.0, 2, Settings.DefaultVolume, out var volume);
        settings.Volume = volume;
        changed |= NormalizeRangeAndPrecision(settings.Temperature, 0.0, 1.0, 2, Settings.DefaultTemperature, out var temperature);
        settings.Temperature = temperature;
        NormalizeRangeAndPrecision(settings.TopP, 0.0, 1.0, 2, Settings.DefaultTopP, out var topP);
        topP = NormalizeTopP(topP);
        changed |= topP != settings.TopP;
        settings.TopP = topP;

        return changed;
    }

    // Client compatibility floor; the provider's published numeric domain still includes zero.
    public static double NormalizeTopP(double value)
    {
        if (!double.IsFinite(value) || value < 0 || value > 1)
            return Settings.DefaultTopP;
        return Math.Max(MinimumTopP, value);
    }

    public static bool NormalizeSelectedModel(Settings settings, DateTimeOffset nowUtc) =>
        NormalizeSelectedModel(settings);

    private static bool NormalizeSelectedModel(Settings settings)
    {
        if (settings.SelectedModel is "" or "s1" || FishAudioModelPolicy.IsSupported(settings.SelectedModel)
            || settings.IsReadOnly)
            return false;

        settings.SelectedModel = "";
        return true;
    }

    internal static double RoundToPrecision(decimal value, int decimalPlaces)
    {
        var rounded = Math.Round(value, decimalPlaces, MidpointRounding.AwayFromZero);
        return rounded == 0m ? 0d : (double)rounded;
    }

    private static bool NormalizeRangeAndPrecision(
        double value,
        double min,
        double max,
        int decimalPlaces,
        double defaultValue,
        out double normalized)
    {
        if (!double.IsFinite(value) || value < min || value > max)
        {
            normalized = defaultValue;
            return true;
        }

        normalized = RoundToPrecision((decimal)value, decimalPlaces);
        return normalized != value || (value == 0d && double.IsNegative(value));
    }
}
