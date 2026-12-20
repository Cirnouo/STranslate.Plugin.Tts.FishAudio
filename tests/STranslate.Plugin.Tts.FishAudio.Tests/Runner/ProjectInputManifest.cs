using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FishAudioBuild;

internal sealed record ProjectInputItem(string Path, string Kind, string Link, string LogicalName, string TargetPath,
    string CopyToOutputDirectory, string CopyToPublishDirectory);

internal sealed record ProjectInputOwner(string Project, string Framework, string Assets, string Imports,
    ProjectInputItem[] Items);

internal sealed record ProjectInputManifest(string Format, string Commit, string Tree, string Configuration,
    string Sdk, string MsBuild, string Platform, ProjectInputOwner[] Projects)
{
    internal const string Version = "evaluated-project-items-v1";
    internal const int MaxBytes = 16 * 1024 * 1024;
    internal static readonly string[] Kinds =
    [
        "Compile", "Page", "Content", "EmbeddedResource", "Resource", "None",
        "ApplicationDefinition", "AdditionalFiles", "ProjectReference"
    ];

    private static readonly JsonSerializerOptions Strict = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 12
    };

    internal static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static bool IsDigest(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
    internal static bool SafeName(string path) =>
        !path.Contains('\\') && !path.Contains(':') && !path.Any(char.IsControl) &&
        path.Split('/').All(part => part is not ("" or "." or ".."));

    internal static ProjectInputManifest Decode(byte[] bytes)
    {
        if (bytes.Length is 0 or > MaxBytes) throw new InvalidDataException();
        var value = JsonSerializer.Deserialize<ProjectInputManifest>(bytes, Strict) ?? throw new InvalidDataException();
        // Only accept the exact wire form written by this collector, including unique fields.
        if (!bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(value))) throw new InvalidDataException();
        return value;
    }

    internal bool Matches(RegressionTree endpoint, string sdk)
    {
        if (Format != Version || Commit != endpoint.Commit || Tree != endpoint.Tree || Configuration != "Release" || Platform != "AnyCPU" ||
            Sdk != sdk || !System.Version.TryParse(sdk, out _) || !System.Version.TryParse(MsBuild, out _) ||
            Projects.Length != RepositoryLayout.Projects.Length) return false;
        for (var i = 0; i < Projects.Length; i++)
        {
            var owner = Projects[i];
            if (owner is null || owner.Project != RepositoryLayout.Projects[i] || !endpoint.ContainsFile(owner.Project) ||
                owner.Framework.Length == 0 || !owner.Framework.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') ||
                !IsDigest(owner.Assets) || !IsDigest(owner.Imports) ||
                owner.Items.Any(item => item is null || !endpoint.ContainsFile(item.Path) ||
                    !Kinds.Contains(item.Kind, StringComparer.Ordinal) ||
                    item.Link.Length > 0 && !SafeName(item.Link) ||
                    item.LogicalName.Length > 0 && !SafeName(item.LogicalName) ||
                    item.TargetPath.Length > 0 && !SafeName(item.TargetPath) ||
                    !CopyMode(item.CopyToOutputDirectory) || !CopyMode(item.CopyToPublishDirectory)) ||
                !owner.Items.Any(item => item.Kind == "Compile")) return false;
        }
        return true;

        static bool CopyMode(string mode) => mode is "" or "Never" or "Always" or "PreserveNewest" or "IfDifferent";
    }
}

internal sealed record ProjectRole(string Project, string Framework, string Kind, string Link, string LogicalName, string TargetPath,
    string CopyToOutputDirectory, string CopyToPublishDirectory);

internal sealed class ProjectInputEvidence
{
    private readonly Dictionary<string, ProjectRole[]>? roles;
    internal string Digest { get; }
    internal string Status { get; }
    internal ProjectInputManifest? Manifest { get; }

    private ProjectInputEvidence(string digest, string status, ProjectInputManifest? manifest = null)
    {
        Digest = digest;
        Status = status;
        Manifest = manifest;
        if (manifest is null) return;
        roles = manifest.Projects.SelectMany(owner => owner.Items.Select(item => (item.Path, Role:
            new ProjectRole(owner.Project, owner.Framework, item.Kind, item.Link, item.LogicalName, item.TargetPath,
                item.CopyToOutputDirectory, item.CopyToPublishDirectory))))
            .GroupBy(pair => pair.Path, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(pair => pair.Role).ToArray(), StringComparer.Ordinal);
    }

    internal static ProjectInputEvidence Load(RepositoryLayout location, string digest, RegressionTree endpoint)
    {
        if (digest == "-") return new(digest, "missing");
        if (!ProjectInputManifest.IsDigest(digest)) throw new InvalidDataException();
        try
        {
            var file = location.OwnedPath($".scratch/input-evidence/{digest}.json");
            if (!File.Exists(file)) return new(digest, "missing");
            using var input = File.OpenRead(file);
            if (input.Length is 0 or > ProjectInputManifest.MaxBytes) return new(digest, "invalid");
            var bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            if (ProjectInputManifest.Digest(bytes) != digest) return new(digest, "digest-mismatch");
            var manifest = ProjectInputManifest.Decode(bytes);
            return manifest.Matches(endpoint, RegressionReport.BuildMetadata("RegressionBuildSdk"))
                ? new(digest, "recorded", manifest) : new(digest, "stale");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new(digest, "invalid");
        }
    }

    internal object Summary() => new
    {
        Digest, Status, Sdk = Manifest?.Sdk, MsBuild = Manifest?.MsBuild, Configuration = Manifest?.Configuration, Platform = Manifest?.Platform,
        Projects = Manifest?.Projects.Select(owner => new { owner.Project, owner.Framework, owner.Assets, owner.Imports })
    };

    internal ProjectRole[]? For(string path) => roles is null ? null : roles.GetValueOrDefault(path, []);

    internal IEnumerable<string> ChangedRoles(ProjectInputEvidence target)
    {
        if (roles is null || target.roles is null) yield break;
        foreach (var path in roles.Keys.Union(target.roles.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            if (!For(path)!.SequenceEqual(target.For(path)!)) yield return path;
    }
}
