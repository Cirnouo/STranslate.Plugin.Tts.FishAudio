using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace FishAudioBuild;

internal static class PackageVerifier
{
    private const string Assembly = RepositoryLayout.Plugin + ".dll";
    private const string Manifest = "plugin.json";
    private static readonly string[] Required =
    [
        Manifest, Assembly, "Concentus.dll", "Assets/Licenses/Concentus.LICENSE.txt",
        "NAudio.Core.dll", "NAudio.WinMM.dll",
        RepositoryLayout.Plugin + ".deps.json",
        "Panlingo.LanguageIdentification.CLD2.dll", "Panlingo.LanguageIdentification.CLD2.Native.dll",
        "runtimes/win-x64/native/libcld2.dll", "Assets/Licenses/CLD2.LICENSE.txt",
        "Assets/Licenses/Octicons.LICENSE.txt", "Assets/Licenses/flag-icons.LICENSE.txt",
        .. new[] { "en", "zh-cn", "zh-tw", "ja", "ko", "ru", "tr" }
            .SelectMany(locale => new[] { $"Languages/{locale}.xaml", $"Languages/{locale}.json" })
    ];

    internal static void Verify(string package, string? output)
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
            json.RootElement.GetProperty("ExecuteFileName").GetString() != Assembly)
            throw new InvalidDataException("Unexpected plugin identity.");

        using var dependencies = entries[RepositoryLayout.Plugin + ".deps.json"].Open();
        using var deps = JsonDocument.Parse(dependencies);
        var root = deps.RootElement;
        var target = root.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var runtime = root.GetProperty("targets").GetProperty(target);
        if (!runtime.EnumerateObject().Any(item => item.Name.StartsWith("Concentus/", StringComparison.Ordinal)
            && item.Value.TryGetProperty("runtime", out var files)
            && files.EnumerateObject().Any(file => Path.GetFileName(file.Name) == "Concentus.dll")))
            throw new InvalidDataException("Plugin dependency manifest does not resolve Concentus.dll.");

        if (output is null) return;
        foreach (var name in Required)
        {
            using var payload = entries[name].Open();
            using var built = File.OpenRead(Path.Combine(output, name));
            if (!SHA256.HashData(payload).AsSpan().SequenceEqual(SHA256.HashData(built)))
                throw new InvalidDataException($"Package does not match output: {name}");
        }
    }
}
