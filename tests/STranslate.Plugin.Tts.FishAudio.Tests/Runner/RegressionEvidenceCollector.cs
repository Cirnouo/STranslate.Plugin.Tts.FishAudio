using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class RegressionEvidenceCollector
{
    internal static void Collect(string reportPath, string destination)
    {
        var report = Path.GetFullPath(reportPath);
        var source = Path.GetDirectoryName(report)!;
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Path.Exists(target) || target.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid evidence destination.");

        var generations = report + ".generations";
        if (!File.Exists(report) && !Directory.Exists(generations))
            throw new InvalidDataException("No regression report.");
        var copied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(target);
        if (File.Exists(report)) Copy(report);
        if (!Directory.Exists(generations)) return;
        RequireLocal(generations);
        var owners = Directory.GetDirectories(generations);
        if (owners.Length != 1 || !Regex.IsMatch(Path.GetFileName(owners[0]), @"\A[a-f0-9]{32}\z"))
            throw new InvalidDataException("Invalid generation owner.");
        var owner = owners[0];
        RequireLocal(owner);
        var id = Path.GetFileName(owner);
        var files = Directory.GetFiles(owner, "*.json");
        if (files.Length == 0 || files.Any(path =>
            !Regex.IsMatch(Path.GetFileName(path), @"\A[0-9]{20}\.json\z") ||
            !long.TryParse(Path.GetFileNameWithoutExtension(path), NumberStyles.None, CultureInfo.InvariantCulture, out _)))
            throw new InvalidDataException("Invalid committed generations.");
        Copy(Generation(0));
        // The filename establishes authority even when the newest committed bytes are corrupt.
        Copy(files.Max(StringComparer.Ordinal)!);
        if (File.Exists(report))
        {
            try
            {
                using var projection = JsonDocument.Parse(File.ReadAllBytes(report));
                if (projection.RootElement.ValueKind == JsonValueKind.Object &&
                    projection.RootElement.TryGetProperty("generation", out var value))
                {
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number) || number < 0)
                        throw new InvalidDataException("Invalid projected generation.");
                    Copy(Generation(number));
                }
            }
            catch (JsonException) { /* Preserve the corrupt projection for the verifier. */ }
        }

        var children = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(source, $"{id}.*.child.json*"))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".request.json", StringComparison.Ordinal) || name.EndsWith(".tmp", StringComparison.Ordinal)) continue;
            var match = Regex.Match(name, @"\A([a-f0-9]{32}\.[a-f0-9]{32}\.child\.json)(?:\.snapshot-[0-9]{6}\.json)?\z");
            if (!match.Success) throw new InvalidDataException("Invalid child name.");
            var child = match.Groups[1].Value;
            children.TryAdd(child, null);
            if (name != child && string.CompareOrdinal(name, children[child]) > 0) children[child] = name;
        }
        foreach (var (child, snapshot) in children)
        {
            var path = Path.Combine(source, child);
            if (File.Exists(path)) Copy(path);
            if (snapshot is not null) Copy(Path.Combine(source, snapshot));
        }

        string Generation(long number) => Path.Combine(owner, number.ToString("D20", CultureInfo.InvariantCulture) + ".json");
        void Copy(string path)
        {
            if (!copied.Add(path)) return;
            RequireLocal(path);
            var output = Path.Combine(target, Path.GetRelativePath(source, path));
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.Copy(path, output, overwrite: false);
        }

        static void RequireLocal(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked evidence is not owned by this run.");
        }
    }
}
