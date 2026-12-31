using System.Text.Json;
using System.Text.Json.Serialization;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

public sealed class SettingsJsonConverter : JsonConverter<Settings>
{
    public override Settings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return SettingsMigrator.Read(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, Settings value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber(nameof(Settings.SchemaVersion), SettingsSchema.Current);
        writer.WritePropertyName(nameof(Settings.Guide));
        writer.WriteStartObject();
        foreach (var (key, completed) in value.Guide.Items)
            writer.WriteNumber(key, completed);
        writer.WriteEndObject();
        writer.WriteBoolean(nameof(Settings.AutoSelectVoice), value.AutoSelectVoice);
        writer.WritePropertyName(nameof(Settings.LanguageVoices));
        writer.WriteStartObject();
        foreach (var (language, profile) in value.LanguageVoices)
        {
            writer.WritePropertyName(language);
            writer.WriteStartObject();
            writer.WriteString(nameof(VoiceProfile.VoiceId), profile.VoiceId);
            writer.WritePropertyName(nameof(VoiceProfile.CachedVoice));
            JsonSerializer.Serialize(writer, profile.CachedVoice, options);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.WritePropertyName(nameof(Settings.FavoriteVoiceIds));
        JsonSerializer.Serialize(writer, value.FavoriteVoiceIds, options);
        if (value.FavoriteVoiceImportPending)
            writer.WriteBoolean(nameof(Settings.FavoriteVoiceImportPending), true);
        writer.WriteString(nameof(Settings.ApiKey), value.ApiKey);
        writer.WriteString(nameof(Settings.VoiceId), value.VoiceId);
        writer.WriteString(nameof(Settings.SelectedModel), value.SelectedModel);
        writer.WriteNumber(nameof(Settings.Speed), value.Speed);
        writer.WriteNumber(nameof(Settings.Volume), value.Volume);
        writer.WriteBoolean(nameof(Settings.NormalizeLoudness), value.NormalizeLoudness);
        writer.WriteNumber(nameof(Settings.Temperature), value.Temperature);
        writer.WriteNumber(nameof(Settings.TopP), value.TopP);
        writer.WriteString(nameof(Settings.Latency), value.Latency);
        writer.WriteBoolean(nameof(Settings.Normalize), value.Normalize);
        writer.WriteString(nameof(Settings.AudioFormat), value.AudioFormat);
        writer.WriteNumber(nameof(Settings.Mp3Bitrate), value.Mp3Bitrate);
        writer.WriteNumber(nameof(Settings.OpusBitrate), value.OpusBitrate);
        writer.WriteBoolean(nameof(Settings.ConditionOnPreviousChunks), value.ConditionOnPreviousChunks);
        writer.WritePropertyName(nameof(Settings.CachedVoice));
        JsonSerializer.Serialize(writer, value.CachedVoice, options);
        writer.WriteEndObject();
    }
}
