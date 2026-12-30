using System.Text;
using System.Text.Json;

namespace FishAudioRelease;

internal sealed record PreparationFiles(byte[] Manifest, byte[] Changelog)
{
    internal const string ManifestPath = "STranslate.Plugin.Tts.FishAudio/plugin.json";
    internal const string ChangelogPath = "CHANGELOG.md";
}

internal static class ReleasePreparation
{
    static readonly UTF8Encoding Utf8 = new(false, true);

    internal static PreparationFiles Generate(string version, string date, string baselineTag, PreparationFiles source)
    {
        Protocol.Version("v" + version);
        var baseline = Protocol.Version(baselineTag);
        var releaseDate = Protocol.ReleaseDate(date);
        Protocol.Require(Version.Parse(version) > Version.Parse(baseline),
            "Target version must exceed the latest published stable version.");

        var manifest = ChangeManifest(source.Manifest, baseline, version);
        var changelog = Utf8.GetString(source.Changelog);
        var headings = Protocol.Lines(changelog).Where(line => line.Level == 2).ToArray();
        const string unreleased = "[Unreleased]";
        Protocol.Require(headings.Length >= 2 && headings[0].Heading == unreleased &&
            headings.Count(line => line.Heading == unreleased) == 1,
            "Changelog must start with exactly one Unreleased section.");
        Protocol.Require(!headings.Any(line => line.Heading.StartsWith($"[{version}]", StringComparison.Ordinal)),
            "Target version already exists in the changelog.");
        Protocol.Changes(changelog, baseline);
        var baselineHeading = $"[{baseline}] - ";
        Protocol.Require(headings[1].Heading.StartsWith(baselineHeading, StringComparison.Ordinal),
            "The newest dated changelog section must match the published baseline.");
        Protocol.Require(releaseDate >= Protocol.ReleaseDate(headings[1].Heading[baselineHeading.Length..]),
            "Release date precedes the published baseline's changelog date.");

        var afterHeading = headings[0].Start + headings[0].Text.Length;
        var newline = changelog.AsSpan(afterHeading).StartsWith("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var insertion = afterHeading + newline.Length;
        // Reuse the whitespace after Unreleased and insert the dated heading before its body.
        while (insertion < headings[1].Start)
        {
            var end = changelog.IndexOf('\n', insertion);
            if (end < 0 || end >= headings[1].Start || !changelog.AsSpan(insertion, end - insertion).Trim().IsEmpty)
                break;
            insertion = end + 1;
        }

        var separator = insertion == afterHeading + newline.Length ? newline : "";
        var archived = changelog.Insert(insertion, $"{separator}## [{version}] - {date}{newline}{newline}");
        Protocol.Changes(archived, version);
        return new(manifest, Utf8.GetBytes(archived));
    }

    static byte[] ChangeManifest(byte[] manifest, string baseline, string version)
    {
        var offset = manifest.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? 3 : 0;
        var reader = new Utf8JsonReader(manifest.AsSpan(offset));
        Protocol.Require(reader.Read() && reader.TokenType == JsonTokenType.StartObject, "Invalid manifest object.");
        int start = -1, end = -1;
        string? previous = null;
        while (reader.Read())
        {
            if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName ||
                !reader.ValueTextEquals("Version"u8))
                continue;

            Protocol.Require(start < 0 && reader.Read() && reader.TokenType == JsonTokenType.String,
                "Manifest must have exactly one string Version field.");
            previous = reader.GetString();
            start = checked((int)reader.TokenStartIndex + offset + 1);
            end = checked((int)reader.BytesConsumed + offset - 1);
        }

        Protocol.Require(previous == baseline, "Manifest version differs from the latest published stable version.");
        return [.. manifest.AsSpan(0, start), .. Encoding.ASCII.GetBytes(version), .. manifest.AsSpan(end)];
    }

    internal static async Task Preview(string version, string date, string baseline, string source, string destination)
    {
        Protocol.Require(Directory.Exists(destination) && !Directory.EnumerateFileSystemEntries(destination).Any(),
            "Preview destination must be an existing empty directory.");
        var files = Generate(version, date, baseline, new(
            await File.ReadAllBytesAsync(Path.Combine(source, PreparationFiles.ManifestPath)),
            await File.ReadAllBytesAsync(Path.Combine(source, PreparationFiles.ChangelogPath))));
        var manifest = Path.Combine(destination, PreparationFiles.ManifestPath);
        Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        await File.WriteAllBytesAsync(manifest, files.Manifest);
        await File.WriteAllBytesAsync(Path.Combine(destination, PreparationFiles.ChangelogPath), files.Changelog);
        Console.WriteLine("Prepared release files for offline review.");
    }
}
