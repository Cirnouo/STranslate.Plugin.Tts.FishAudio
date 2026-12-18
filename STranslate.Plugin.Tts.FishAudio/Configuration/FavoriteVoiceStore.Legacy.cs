using System.IO;
using System.Text.Json;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal sealed partial class FavoriteVoiceStore
{
    internal const string FileName = "favorite-voices.json";

    internal static string[] ReadLegacyIds(string? pluginSettingsDirectoryPath)
    {
        if (string.IsNullOrWhiteSpace(pluginSettingsDirectoryPath) || !Path.IsPathFullyQualified(pluginSettingsDirectoryPath))
            throw new InvalidDataException("The host plugin data directory is unavailable.");
        using var document = ReadDocument(Path.Combine(pluginSettingsDirectoryPath, FileName), MaximumFileBytes);
        return document is null ? [] : ParseIds(document.RootElement);
    }

    internal static string[] ParseIds(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Favorite IDs must be a JSON array.");
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Favorite IDs must contain strings only.");
            string id;
            try { id = element.GetString()!; }
            catch (InvalidOperationException error)
            {
                throw new InvalidDataException("Invalid Unicode in favorite voice ID.", error);
            }
            if (!SettingsValidation.IsValidVoiceIdFormat(id) || !seen.Add(id))
                continue;
            if (ids.Count == MaximumCount)
                throw new InvalidDataException("The favorite IDs file exceeds its item limit.");
            ids.Add(id);
        }
        return [.. ids];
    }
}
