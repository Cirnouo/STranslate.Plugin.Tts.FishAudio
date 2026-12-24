using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace FishAudioBuild;

internal static class PackageVerifier
{
    private const string Assembly = RepositoryLayout.Plugin + ".dll";
    private const string Manifest = "plugin.json";
    private const string Icon = "icon.png";
    private static readonly string[] Languages = ["en", "zh-cn", "zh-tw", "ja", "ko", "ru", "tr"];
    private static readonly string[] CopiedAssets =
    [
        Icon, "Assets/Licenses/CLD2.LICENSE.txt", "Assets/Licenses/Octicons.LICENSE.txt", "Assets/Licenses/flag-icons.LICENSE.txt",
        .. Languages.SelectMany(locale => new[] { $"Languages/{locale}.xaml", $"Languages/{locale}.json" })
    ];
    private static readonly string[] Required =
    [
        Manifest, Assembly, "NAudio.Core.dll", "NAudio.WinMM.dll", "MessagePack.dll",
        "MessagePack.Annotations.dll", "Microsoft.NET.StringTools.dll",
        RepositoryLayout.Plugin + ".deps.json",
        "Panlingo.LanguageIdentification.CLD2.dll", "Panlingo.LanguageIdentification.CLD2.Native.dll",
        "runtimes/win-x64/native/libcld2.dll",
        .. CopiedAssets
    ];

    internal static void Verify(string package, string? output, string? pluginSource = null)
    {
        using var zip = ZipFile.OpenRead(package);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var path = entry.FullName;
            var name = path.EndsWith('/') ? path[..^1] : path;
            if (name.Contains('\\') || name.Contains(':') ||
                name.Split('/').Any(part => part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ')) ||
                !entries.TryAdd(name, entry))
                throw new InvalidDataException("Unsafe or duplicate package entry.");
            var file = Path.GetFileName(name);
            if (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                (file.Equals("STranslate.Plugin.dll", StringComparison.OrdinalIgnoreCase) ||
                 file.StartsWith("iNKORE.UI.WPF.", StringComparison.OrdinalIgnoreCase) ||
                 file.ToLowerInvariant() is "presentationframework.dll" or "presentationcore.dll" or "windowsbase.dll" or "system.xaml.dll"))
                throw new InvalidDataException("Shared host assembly in package.");
        }

        foreach (var name in Required)
            if (!entries.TryGetValue(name, out var entry) || entry.Length == 0 || entry.FullName.EndsWith('/'))
                throw new InvalidDataException($"Missing required package file: {name}");

        using var manifest = entries[Manifest].Open();
        using var json = JsonDocument.Parse(manifest);
        if (json.RootElement.GetProperty("PluginID").GetString() != "f1183ad1f848454dad5c4a770a68f36a" ||
            json.RootElement.GetProperty("ExecuteFileName").GetString() != Assembly ||
            json.RootElement.EnumerateObject().Count(property => property.Name.Equals("IconPath", StringComparison.OrdinalIgnoreCase)) != 1 ||
            !json.RootElement.TryGetProperty("IconPath", out var icon) || icon.ValueKind != JsonValueKind.String || !icon.ValueEquals(Icon))
            throw new InvalidDataException("Unexpected plugin identity.");

        if (output is null) return;
        foreach (var name in new[] { Manifest, Assembly }) Compare(name, compareSource: false);
        foreach (var name in CopiedAssets) Compare(name, compareSource: pluginSource is not null);

        void Compare(string name, bool compareSource)
        {
            using var payload = entries[name].Open();
            using var built = File.OpenRead(Path.Combine(output, name));
            var digest = SHA256.HashData(payload);
            if (!digest.AsSpan().SequenceEqual(SHA256.HashData(built)))
                throw new InvalidDataException($"Package does not match output: {name}");
            if (!compareSource) return;
            using var source = File.OpenRead(Path.Combine(pluginSource!, name));
            if (!digest.AsSpan().SequenceEqual(SHA256.HashData(source)))
                throw new InvalidDataException($"Package does not match source: {name}");
        }
    }
}
