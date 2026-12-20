using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FishAudioBuild;

internal static class BindingExport
{
    internal static async Task<string?> PinnedSdkAsync(string root, RegressionTree endpoint)
    {
        if (!endpoint.ContainsFile("global.json")) return null;
        var bytes = await RegressionSource.ReadGitObjectsAsync(root, ["cat-file", "blob", endpoint.Commit + ":global.json"]);
        if (bytes is null || bytes.Length > 65536) return null;
        try
        {
            using var json = JsonDocument.Parse(bytes);
            if (json.RootElement.TryGetProperty("sdk", out var sdk) &&
                sdk.TryGetProperty("rollForward", out var policy) && policy.GetString() == "disable" &&
                sdk.TryGetProperty("version", out var version)) return version.GetString();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { }
        return null;
    }

    internal static string RequireRevision(string? version, string commit)
    {
        if (version?.Split('+') is not [var prefix, var revision] || string.IsNullOrEmpty(prefix) ||
            revision != commit) throw new InvalidDataException();
        return revision;
    }

    internal static async Task<int> RunAsync(string expected, TextWriter output)
    {
        var repo = RepositoryLayout.Current();
        var assembly = typeof(BindingExport).Assembly;
        if (RegressionSource.FindSourceRoot() != repo.Root || Environment.GetEnvironmentVariable("GIT_INDEX_FILE") is not null ||
            Environment.GetEnvironmentVariable("GIT_DIR") is not null || Environment.GetEnvironmentVariable("GIT_WORK_TREE") is not null ||
            Environment.GetEnvironmentVariable("GIT_COMMON_DIR") is not null) throw new InvalidDataException();
        var revision = RequireRevision(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion, expected);
        var endpoint = await RegressionTree.ReadAsync(repo.Root, expected);
        var sdk = RegressionReport.BuildMetadata("RegressionBuildSdk");
        if (sdk != await PinnedSdkAsync(repo.Root, endpoint)) throw new InvalidDataException();
        const string relative = $"tests/{RepositoryLayout.Runner}/bin/Release/net10.0-windows/{RepositoryLayout.Runner}.dll";
        var dll = repo.OwnedPath(relative);
        if (assembly.Location != dll) throw new InvalidDataException();

        await RequireCleanAsync(repo, endpoint);
        using var input = File.OpenRead(dll);
        var identity = Convert.ToHexStringLower(SHA256.HashData(input));
        var cases = RegressionCatalog.Create();
        var manifest = BindingManifest.Create(endpoint, revision, RegressionReport.BuildMetadata("RegressionBuildConfiguration"),
            sdk, identity, cases) with
        {
            Format = BindingManifest.WithMethods,
            MethodBindings = await MethodMap.CaptureAsync(repo, endpoint, input, Path.ChangeExtension(relative, ".pdb"), cases)
        };
        if (!manifest.Matches(endpoint, sdk)) throw new InvalidDataException();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
        BindingManifest.Decode(bytes);
        await RequireCleanAsync(repo, endpoint);
        var digest = await InputEvidenceStore.PublishAsync(repo, BindingEvidence.Folder, bytes, CancellationToken.None);
        if (BindingEvidence.Load(repo, digest, endpoint, sdk).Manifest is null) throw new InvalidDataException();
        await output.WriteLineAsync(digest);
        return 0;
    }

    private static async Task RequireCleanAsync(RepositoryLayout repo, RegressionTree endpoint)
    {
        async Task<string> Read(params string[] args)
        {
            var result = await RegressionSource.ReadGitObjectsAsync(repo.Root, args) ?? throw new InvalidDataException();
            return new UTF8Encoding(false, true).GetString(result).TrimEnd('\r', '\n');
        }

        if (Path.GetFullPath(await Read("rev-parse", "--show-toplevel")) != repo.Root ||
            await Read("rev-parse", "HEAD") != endpoint.Commit || await Read("rev-parse", "HEAD^{tree}") != endpoint.Tree ||
            await Read("status", "--porcelain=v1", "--untracked-files=all", "--ignore-submodules=none", "-z") != "")
            throw new InvalidDataException();
        var tracked = (await Read("ls-files", "-v", "-z")).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (tracked.Length != endpoint.Count || tracked.Any(item => !item.StartsWith("H ", StringComparison.Ordinal) ||
            !endpoint.ContainsFile(item[2..]) || !File.Exists(repo.OwnedPath(item[2..])))) throw new InvalidDataException();
    }
}
