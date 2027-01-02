using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Security.Cryptography;

namespace FishAudioRelease;

internal interface IGitHubRepository
{
    Task<JsonNode?> Request(string method, string endpoint, JsonObject? body = null);
}

internal interface IReleaseIO : IPreparationIO
{
    string Git(params string[] args);
    Task<byte[]> Download(long assetId);
    Task<JsonNode?> Upload(long releaseId, string name, byte[] bytes);
}

internal static class Publisher
{
    internal const string AssetName = "STranslate.Plugin.Tts.FishAudio.spkg";
    internal static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? throw new InvalidOperationException("Missing GitHub string field.");
    internal static bool Flag(JsonNode? node, string name) => node?[name]?.GetValue<bool>() ?? throw new InvalidOperationException("Missing GitHub boolean field.");
    internal static long Id(JsonNode? node)
    {
        var value = node?["id"]?.GetValue<long>() ?? 0;
        Protocol.Require(value > 0, "Missing GitHub record identity.");
        return value;
    }

    internal static bool ObjectId(string value) => Regex.IsMatch(value, @"\A[a-f0-9]{40}\z") &&
            value != new string('0', 40);

    internal static void PackageIdentity(string manifest, byte[] bytes, string version)
    {
        var source = JsonNode.Parse(manifest) ?? throw new InvalidOperationException("Invalid manifest.");
        Protocol.Require(Text(source, "Version") == version, "Tag/source manifest versions differ.");
        using var stream = new MemoryStream(bytes);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = zip.Entries.Where(x => x.FullName.Equals("plugin.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        Protocol.Require(entries.Length == 1 &&
            entries[0].FullName == "plugin.json" &&
            entries[0].Length <= 1024 * 1024, "Package must contain one root plugin.json.");
        using var reader = new StreamReader(entries[0].Open());
        var packaged = JsonNode.Parse(reader.ReadToEnd());
        Protocol.Require(JsonNode.DeepEquals(source, packaged), "Packaged and source manifests differ.");
        Protocol.Require(!string.IsNullOrEmpty(Text(source, "PluginID")) &&
            !string.IsNullOrEmpty(Text(source, "ExecuteFileName")), "Missing plugin identity.");
    }

    internal static void Record(JsonNode? value, ReleaseInput input, bool draft, long? id = null)
    {
        var actualId = Id(value);
        var matchesReleaseIdentity = (id is null || actualId == id) &&
            Text(value, "tag_name") == input.Tag &&
            Text(value, "target_commitish") == input.Sha &&
            Text(value?["author"], "login") == PreparationInput.Bot &&
            Text(value, "name") == input.Tag &&
            Flag(value, "draft") == draft &&
            !Flag(value, "prerelease") &&
            (draft
                ? Uri.TryCreate(Text(value, "html_url"), UriKind.Absolute, out var draftUrl) &&
            draftUrl.Scheme == "https" &&
            draftUrl.Host == "github.com" &&
            draftUrl.IsDefaultPort &&
            draftUrl.UserInfo.Length == 0 &&
            draftUrl.Query.Length == 0 &&
            draftUrl.Fragment.Length == 0 &&
            draftUrl.AbsolutePath.StartsWith($"/{input.Repository}/releases/tag/", StringComparison.Ordinal)
                : Text(value, "html_url") == $"https://github.com/{input.Repository}/releases/tag/{input.Tag}");
        Protocol.Require(matchesReleaseIdentity, "GitHub release record identity/classification mismatch.");
    }

    internal static async Task<List<JsonNode>> Releases(IGitHubRepository io, string root)
    {
        var result = new List<JsonNode>();
        for (int page = 1; page <= 10000; page++)
        {
            var values = await io.Request("GET", $"{root}/releases?per_page=100&page={page}") as JsonArray ?? throw new InvalidOperationException("Invalid release list.");
            Protocol.Require(values.Count <= 100, "Oversized release page.");
            foreach (var value in values)
            {
                Id(value);
                result.Add(value ?? throw new InvalidOperationException("Null release."));
            }

            if (values.Count < 100)
            {
                return result;
            }
        }

        throw new InvalidOperationException("Release pagination limit reached.");
    }

    internal static void Asset(JsonNode? asset, int size) => Protocol.Require(Id(asset) > 0 &&
            Text(asset, "name") == AssetName &&
            asset?["size"]?.GetValue<long>() == size &&
            Text(asset, "state") == "uploaded", "Package asset metadata mismatch.");
    internal static async Task VerifyAsset(IReleaseIO io, JsonNode asset, byte[] package)
    {
        Asset(asset, package.Length);
        var remote = await io.Download(Id(asset));
        Protocol.Require(CryptographicOperations.FixedTimeEquals(SHA256.HashData(remote), SHA256.HashData(package)), "Existing package SHA256 differs from verified package.");
    }

}
