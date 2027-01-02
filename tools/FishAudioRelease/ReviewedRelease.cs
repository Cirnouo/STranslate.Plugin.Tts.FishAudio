using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static FishAudioRelease.Publisher;

namespace FishAudioRelease;

internal sealed record Draft(long Id, long Asset, string Url, string Body, string Digest, string Created)
{
    internal string Identity => Hash(JsonSerializer.Serialize(new { Id, Asset, Body, Digest, Created }));
    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

internal sealed class ReviewedRelease(ReleaseInput input, IReleaseIO io, byte[] package)
{
    readonly ReleaseChecks checks = new(input, io);
    readonly string digest = Convert.ToHexStringLower(SHA256.HashData(package));

    Task<JsonNode?> Get(string path) => io.Request("GET", $"{input.Root}/{path}");

    internal async Task<string?> Execute(string manifest, string changelog, string? receipt, Action<Draft> preview)
    {
        var version = Protocol.Version(input.Tag);
        PackageIdentity(manifest, package, version);
        var changes = Protocol.Changes(changelog, version);
        Protocol.Require(io.Git("rev-parse", "--verify", "HEAD") == input.Sha, "Unexpected checkout.");
        var artifact = await checks.Verify(wait: receipt is null);
        var releases = await Releases(io, input.Root);
        var candidates = releases.Where(entry => Text(entry, "tag_name") == input.Tag).ToArray();
        Protocol.Require(candidates.Length <= 1, "Ambiguous release identity.");
        var existing = candidates.SingleOrDefault();
        if (existing is not null && !Flag(existing, "draft"))
        {
            var published = await Inspect(existing, false);
            await new ReleaseTag(input, io, published).RequireExisting();
            Console.WriteLine("Verified an already published release. No writes.");
            return null;
        }

        var baseline = await Get("releases/latest");
        var previous = Text(baseline, "tag_name");
        Protocol.Require(!Flag(baseline, "draft") && !Flag(baseline, "prerelease") &&
            releases.Count(item => Id(item) == Id(baseline) && Text(item, "tag_name") == previous) == 1 &&
            releases.Where(item => !Flag(item, "draft") && !Flag(item, "prerelease")).All(item =>
                Version.Parse(Protocol.Version(Text(item, "tag_name"))) <= Version.Parse(Protocol.Version(previous))),
            "Published baseline disagrees with stable release history.");
        await PreparationPullRequest.VerifyMerge(input, io, changelog, previous);
        var generated = await io.Request("POST", $"{input.Root}/releases/generate-notes", new JsonObject
        {
            ["tag_name"] = input.Tag, ["target_commitish"] = input.Sha, ["previous_tag_name"] = previous
        });
        var body = Protocol.Notes(changes, input.Tag, Text(generated, "body"), input.Repository, previous);
        if (existing is null)
        {
            Protocol.Require(receipt is null && input.Round == 1 && await Get($"git/ref/tags/{input.Tag}") is null,
                "Missing draft during approval or rerun, or conflicting tag.");
            await checks.Main();
            existing = await io.Request("POST", $"{input.Root}/releases", new JsonObject
            {
                ["tag_name"] = input.Tag, ["name"] = input.Tag, ["target_commitish"] = input.Sha,
                ["body"] = body, ["draft"] = true, ["prerelease"] = false
            });
        }

        RequireBody(existing, body);
        var draft = await Inspect(existing!, true, canUpload: receipt is null);
        var tag = new ReleaseTag(input, io, draft);
        await tag.CheckIfPresent();
        await ConfirmDraft(draft, Id(baseline));
        if (receipt is null)
            preview(draft);

        var (environment, reviewers, reviews) = await checks.ReviewState();
        string Ticket(int omit) => Draft.Hash(JsonSerializer.Serialize(new
        {
            input, artifact, draft.Identity, baseline = Id(baseline), environment, reviewers,
            history = reviews.Where((_, index) => index != omit).Select(ReviewKey).Order(StringComparer.Ordinal)
        }));
        if (receipt is null)
            return Ticket(-1);

        Protocol.Require(Enumerable.Range(0, reviews.Count).Any(i =>
            Text(reviews[i], "state") == "approved" && reviewers.Contains(Id(reviews[i]?["user"])) &&
            reviews[i]?["environments"] is JsonArray environments &&
            environments.Any(item => Id(item) == environment && Text(item, "name") == "release") &&
            Ticket(i) == receipt), "No fresh approval for this exact draft, package, environment and workflow attempt.");

        await ConfirmDraft(draft, Id(baseline));
        var tagObject = await tag.CreateOrResume();
        await ConfirmDraft(draft, Id(baseline));
        await tag.RequireExisting(tagObject);
        var result = await io.Request("PATCH", $"{input.Root}/releases/{draft.Id}", new JsonObject
        {
            ["draft"] = false, ["prerelease"] = false, ["make_latest"] = "legacy"
        });
        var final = await Inspect(result!, false);
        Protocol.Require(final.Identity == draft.Identity, "Published release differs from the approved draft.");
        await tag.RequireExisting(tagObject);
        Console.WriteLine("Published " + final.Url);
        return null;
    }

    static string ReviewKey(JsonNode? review) => JsonSerializer.Serialize(new
    {
        user = Id(review?["user"]), state = Text(review, "state"),
        environments = review?["environments"]?.AsArray().Select(Id).Order()
    });

    void RequireBody(JsonNode? release, string expected)
    {
        Record(release, input, true);
        Protocol.Require(Text(release, "body").ReplaceLineEndings("\n") == expected.ReplaceLineEndings("\n"),
            "Draft notes changed. Review the conflict without overwriting the draft.");
    }

    async Task<Draft> Inspect(JsonNode release, bool draft, bool canUpload = false)
    {
        Record(release, input, draft);
        var id = Id(release);
        var assets = await Get($"releases/{id}/assets") as JsonArray ?? throw new InvalidOperationException("Missing assets.");
        Protocol.Require(assets.Count == 1 || (canUpload && draft && assets.Count == 0), "Missing or unexpected release assets.");
        if (assets.Count == 0)
            await checks.Main();
        var asset = assets.Count == 1 ? assets[0] : await io.Upload(id, AssetName, package);
        Protocol.Require(Text(asset, "digest") == $"sha256:{digest}", "Unexpected asset digest.");
        await VerifyAsset(io, asset!, package);
        return new(id, Id(asset), Text(release, "html_url"), Text(release, "body"), digest, Text(release, "created_at"));
    }

    async Task ConfirmDraft(Draft draft, long baseline)
    {
        var current = await Get($"releases/{draft.Id}");
        Record(current, input, true, draft.Id);
        Protocol.Require(Text(current, "body") == draft.Body && Text(current, "created_at") == draft.Created &&
            Id(await Get("releases/latest")) == baseline, "Draft or published baseline changed.");
        var list = await Get($"releases/{draft.Id}/assets") as JsonArray;
        Protocol.Require(list is { Count: 1 } && Id(list[0]) == draft.Asset &&
            Text(list[0], "digest") == $"sha256:{digest}", "Reviewed asset changed.");
        Asset(list![0], package.Length);
        await checks.Main();
    }
}
