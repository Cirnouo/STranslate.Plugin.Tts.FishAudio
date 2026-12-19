using System.Text.Json;

internal static class ManifestImpact
{
    internal const string FileName = "STranslate.Plugin.Tts.FishAudio/plugin.json";
    internal const int Limit = 1024 * 1024;
    private static readonly string[] Keys =
        ["PluginID", "Name", "Description", "Author", "Version", "Website", "ExecuteFileName", "IconPath"];

    // Version syntax is checked by the real repository contract, even for an invalid new version.
    internal static bool VersionOnly(byte[]? before, byte[]? after)
    {
        var baseline = Fields(before);
        var target = Fields(after);
        return baseline is not null && target is not null && baseline["Version"] != target["Version"] &&
            Keys.All(key => key == "Version" || baseline[key] == target[key]);
    }

    private static Dictionary<string, string>? Fields(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 and <= Limit }) return null;
        try
        {
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!Keys.Contains(property.Name, StringComparer.Ordinal) ||
                    property.Value.ValueKind != JsonValueKind.String || !fields.TryAdd(property.Name, property.Value.GetString()!))
                    return null;
            }
            return fields.Count == Keys.Length ? fields : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
    }
}
