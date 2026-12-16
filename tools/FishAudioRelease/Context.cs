using System.Text.Json;
using System.Text.Json.Nodes;

namespace FishAudioRelease;

internal static class Context
{
    internal const string TagObjectsVariable = "FISH_AUDIO_RELEASE_TAG_OBJECTS";

    internal static ReleaseInput Parse(IReadOnlyDictionary<string, string> env, JsonNode? push)
    {
        string Get(string key) => env.TryGetValue(key, out var value) ? value : "";
        Protocol.Require(Get("GITHUB_EVENT_NAME") == "push" &&
            Get("GITHUB_REF_TYPE") == "tag" &&
            push is JsonObject &&
            Publisher.Flag(push, "created") &&
            !Publisher.Flag(push, "deleted") &&
            !Publisher.Flag(push, "forced") &&
            Publisher.Text(push, "ref") == Get("GITHUB_REF") &&
            Get("GITHUB_REF") == "refs/tags/" + Get("GITHUB_REF_NAME"), "Only matching newly created non-forced tag push is admitted.");
        var tag = Get("GITHUB_REF_NAME");
        var sha = Get("GITHUB_SHA");
        var after = Publisher.Text(push, "after");
        // A tag push can report only the peeled commit. In that case use the annotation recorded before the push.
        var tagObject = after == sha ? PinnedTagObject(Get(TagObjectsVariable), tag, sha) : after;
        var input = new ReleaseInput(Get("GITHUB_REPOSITORY"), tag, sha, tagObject);
        Publisher.ValidateInput(input);
        return input;
    }

    private static string PinnedTagObject(string pins, string tag, string commit)
    {
        JsonObject? tagObjects;
        try
        {
            tagObjects = string.IsNullOrWhiteSpace(pins) ? null : JsonNode.Parse(pins) as JsonObject;
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("Invalid recorded annotation map.", exception);
        }

        var tagObject = tagObjects?[tag] is JsonValue pin && pin.TryGetValue<string>(out var value) ? value : "";
        Protocol.Require(tagObject is not null && Publisher.ObjectId(tagObject) && tagObject != commit,
            "A commit-only tag push requires its recorded annotated tag object.");
        return tagObject!;
    }

    internal static void RequirePublisher(ReleaseInput input, Func<string, string?> read)
    {
        var expected = $"{input.Repository}/.github/workflows/dotnet.yml@refs/tags/{input.Tag}";
        Protocol.Require(read("GITHUB_ACTIONS") == "true" && read("GITHUB_JOB") == "publish" &&
            string.Equals(read("GITHUB_WORKFLOW_REF"), expected, StringComparison.Ordinal),
            "Publication requires the authorized tag workflow and publish job.");
    }

    internal static void Tests()
    {
        var env = new Dictionary<string, string>
        {
            ["GITHUB_EVENT_NAME"] = "push",
            ["GITHUB_REF_TYPE"] = "tag",
            ["GITHUB_REF"] = "refs/tags/v1.2.3",
            ["GITHUB_REF_NAME"] = "v1.2.3",
            ["GITHUB_REPOSITORY"] = "owner/repo",
            ["GITHUB_SHA"] = PublisherTests.Sha
        };
        var push = new JsonObject
        {
            ["created"] = true,
            ["deleted"] = false,
            ["forced"] = false,
            ["ref"] = "refs/tags/v1.2.3",
            ["after"] = PublisherTests.TagObject
        };
        var input = Parse(env, push);
        SelfTest.Equal("v1.2.3", input.Tag);
        env["GITHUB_ACTIONS"] = "true";
        env["GITHUB_JOB"] = "publish";
        env["GITHUB_WORKFLOW_REF"] = "owner/repo/.github/workflows/dotnet.yml@refs/tags/v1.2.3";
        RequirePublisher(input, name => env.GetValueOrDefault(name));
        foreach (var (key, value) in new[] { ("GITHUB_ACTIONS", ""), ("GITHUB_JOB", "build-test-package"),
            ("GITHUB_WORKFLOW_REF", "owner/repo/.github/workflows/other.yml@refs/tags/v1.2.3"),
            ("GITHUB_WORKFLOW_REF", "owner/repo/.github/workflows/dotnet.yml@refs/heads/main") })
            SelfTest.Reject(() => RequirePublisher(input, name => name == key ? value : env.GetValueOrDefault(name)));
        foreach (var field in new[]
        {
            "created",
            "deleted",
            "forced"
        })
        {
            var changed = push.DeepClone();
            changed[field] = field != "created";
            SelfTest.Reject(() => Parse(env, changed));
        }

        var peeled = (JsonObject)push.DeepClone();
        peeled["after"] = PublisherTests.Sha;
        env[TagObjectsVariable] = new JsonObject { ["v1.2.3"] = PublisherTests.TagObject }.ToJsonString();
        SelfTest.Equal(PublisherTests.TagObject, Parse(env, peeled).TagObject);
        foreach (var invalidObjects in new[] { "", "{broken", """{"v1.2.4":"1111111111111111111111111111111111111111"}""",
            """{"v1.2.3":5}""", new JsonObject { ["v1.2.3"] = PublisherTests.Sha }.ToJsonString() })
        {
            env[TagObjectsVariable] = invalidObjects;
            SelfTest.Reject(() => Parse(env, peeled));
        }

        env["GITHUB_EVENT_NAME"] = "workflow_dispatch";
        SelfTest.Reject(() => Parse(env, push));
        Console.WriteLine("Release event admission tests passed.");
    }
}
