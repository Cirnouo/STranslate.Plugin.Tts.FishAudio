using System.Text.Json.Nodes;
using static FishAudioRelease.Publisher;

namespace FishAudioRelease;

// Only the approved job creates refs. A lost response may leave the exact annotation
// in place, but publication never adopts a lightweight tag or moves any ref.
internal sealed class ReleaseTag(ReleaseInput input, IReleaseIO io, Draft draft)
{
    const string Email = "41898282+github-actions[bot]@users.noreply.github.com";
    string Message => $"{input.Tag}\n\nRelease {draft.Id}\nReviewed contents {draft.Identity}";

    void Verify(JsonNode? annotation, string sha)
    {
        Protocol.Require(ObjectId(sha) && Text(annotation, "sha") == sha &&
            Text(annotation, "tag") == input.Tag && Text(annotation, "message").TrimEnd('\n') == Message &&
            Text(annotation?["object"], "type") == "commit" && Text(annotation?["object"], "sha") == input.Sha &&
            Text(annotation?["tagger"], "name") == PreparationInput.Bot && Text(annotation?["tagger"], "email") == Email &&
            Text(annotation?["tagger"], "date") == draft.Created, "Unexpected annotation, package identity or tag target.");
    }

    internal async Task<string?> CheckIfPresent()
    {
        var reference = await io.Request("GET", $"{input.Root}/git/ref/tags/{input.Tag}");
        if (reference is null)
            return null;
        Protocol.Require(Text(reference, "ref") == $"refs/tags/{input.Tag}" &&
            Text(reference["object"], "type") == "tag", "Expected the release annotation.");
        var sha = Text(reference["object"], "sha");
        Protocol.Require(ObjectId(sha), "Invalid tag object.");
        Verify(await io.Request("GET", $"{input.Root}/git/tags/{sha}"), sha);
        return sha;
    }

    internal async Task RequireExisting(string? expected = null)
    {
        var current = await CheckIfPresent();
        Protocol.Require(current is not null && (expected is null || current == expected), "Release annotation missing or moved.");
    }

    internal async Task<string> CreateOrResume()
    {
        var existing = await CheckIfPresent();
        if (existing is not null)
            return existing;
        var tag = await io.Request("POST", $"{input.Root}/git/tags", new JsonObject
        {
            ["tag"] = input.Tag, ["message"] = Message, ["object"] = input.Sha, ["type"] = "commit",
            ["tagger"] = new JsonObject
            {
                ["name"] = PreparationInput.Bot, ["email"] = Email, ["date"] = draft.Created
            }
        });
        var sha = Text(tag, "sha");
        Verify(tag, sha);
        await new ReleaseChecks(input, io).Main();
        await io.Request("POST", $"{input.Root}/git/refs", new JsonObject
        {
            ["ref"] = $"refs/tags/{input.Tag}", ["sha"] = sha
        });
        await RequireExisting(sha);
        return sha;
    }
}
