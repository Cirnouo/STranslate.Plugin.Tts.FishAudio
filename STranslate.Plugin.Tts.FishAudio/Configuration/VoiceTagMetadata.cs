namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal static class VoiceTagMetadata
{
    internal const string Male = "male";
    internal const string Female = "female";

    internal static string? Normalize(string? value)
    {
        var tag = value?.Trim();
        if (string.Equals(tag, Male, StringComparison.OrdinalIgnoreCase)) return Male;
        if (string.Equals(tag, Female, StringComparison.OrdinalIgnoreCase)) return Female;
        return null;
    }

    internal static string? Resolve(IEnumerable<string?>? tags)
    {
        string? result = null;
        foreach (var tag in tags ?? [])
        {
            var known = Normalize(tag);
            if (known is null) continue;
            if (result is not null && result != known) return null;
            result = known;
        }
        return result;
    }
}
