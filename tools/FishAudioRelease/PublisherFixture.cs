using System.Security.Cryptography;
using System.Text.Json.Nodes;
using static FishAudioRelease.ReleaseChecksTests;

namespace FishAudioRelease;

internal static partial class PublisherTests
{
    internal sealed class Fake : IReleaseIO, IDisposable
    {
        readonly PreparationTests.Repository preparation = new();
        readonly JsonArray reviews = [];
        JsonObject? release, annotation;
        bool tagged;
        byte[]? stored;
        internal string Fault = "";
        internal readonly List<string> Writes = [];

        public void Dispose() => preparation.Dispose();
        public string Git(params string[] args) => Fault == "checkout" ? TagObject : Sha;
        public Task<string> Commit(string branch, string expectedHead, string message, PreparationFiles files) =>
            throw new Exception("Publication must not create commits.");

        static JsonObject Record(long id) => new() { ["id"] = id };
        static JsonObject Login(string login) => new() { ["login"] = login };
        static JsonObject Target(string sha, string type) => new() { ["sha"] = sha, ["type"] = type };
        internal void Approve(string state = "approved") =>
            reviews.Add(new JsonObject { ["state"] = state, ["user"] = Record(7), ["environments"] = new JsonArray(
                new JsonObject { ["name"] = "release", ["id"] = 8L }) });

        JsonObject Asset() => new()
        {
            ["id"] = Fault == "asset" ? 6L : 5L, ["size"] = (long)stored!.Length, ["state"] = "uploaded",
            ["name"] = Publisher.AssetName, ["digest"] = Fault == "digest" ? "other" :
                "sha256:" + Convert.ToHexStringLower(SHA256.HashData(stored))
        };

        public Task<byte[]> Download(long assetId) => Task.FromResult(Fault == "download" ? new byte[5] : stored!);
        public Task<JsonNode?> Upload(long releaseId, string name, byte[] bytes)
        {
            Write("upload");
            stored = bytes;
            return Task.FromResult<JsonNode?>(Asset());
        }

        void Write(string operation)
        {
            if (Fault == operation)
                throw new InvalidOperationException("Injected failure.");
            Writes.Add(operation);
        }

        public Task<JsonNode?> Request(string method, string endpoint, JsonObject? body = null)
        {
            var path = endpoint[(Input.Root.Length + 1)..];
            return Task.FromResult(method == "GET" ? Read(path) : Save(method, path, body!));
        }

        JsonNode? Read(string path)
        {
            if (path.StartsWith("actions/runs/45/artifacts?name=" + Input.Artifact, StringComparison.Ordinal))
                return new JsonObject { ["total_count"] = 1, ["artifacts"] = new JsonArray(new JsonObject
                {
                    ["id"] = 100L, ["name"] = Input.Artifact, ["expired"] = Fault == "expired",
                    ["digest"] = "sha256:" + new string('0', 64),
                    ["workflow_run"] = new JsonObject { ["id"] = 45L, ["head_sha"] = Fault == "artifact" ? TagObject : Sha,
                        ["head_branch"] = "main", ["repository_id"] = 9L, ["head_repository_id"] = 9L }
                }) };
            if (path.StartsWith("actions/workflows/", StringComparison.Ordinal))
            {
                var code = path.Contains("codeql.yml", StringComparison.Ordinal);
                var run = code ? Workflow(46, "codeql", "push") : Workflow(47, "coverage", "workflow_run");
                if (!code)
                    run["display_title"] = Fault switch
                    {
                        "old-coverage" => "Coverage for Validation 45 / 1",
                        "promotion-title" => $"Coverage for promotion {Sha}",
                        _ => "Coverage for Validation 45 / 2"
                    };
                if (Fault == (code ? "dispatched-codeql" : "dispatched-coverage"))
                    run["event"] = "workflow_dispatch";
                if (Fault == (code ? "codeql" : "coverage"))
                    run["conclusion"] = "failure";
                return new JsonObject { ["workflow_runs"] = new JsonArray(run) };
            }
            switch (path)
            {
                case "actions/runs/45":
                    var run = Workflow(45, "validation", "push");
                    if (Fault == "attempt") run["run_attempt"] = 3;
                    return run;
                case "actions/runs/45/jobs?filter=latest&per_page=100":
                    return Jobs(45, "Verify delivery context", "Commit messages", "Supply chain security",
                        "Regression (core)", "Regression (native-settings)", "Regression (native-input)",
                        "Regression (native-popups)", "Regression (native-cards)", "build-test-package");
                case "actions/runs/46/jobs?filter=latest&per_page=100":
                    return Fault == "missing-job" ? Jobs(46, "CodeQL (actions)") : Jobs(46, "CodeQL (actions)", "CodeQL (csharp)");
                case "actions/runs/47/jobs?filter=latest&per_page=100":
                    return Jobs(47, "upload");
                case "actions/runs/101/approvals": return reviews;
                case "environments?per_page=100":
                    var user = new JsonObject { ["type"] = "User", ["reviewer"] = Record(Fault == "reviewer" ? 99 : 7) };
                    var rule = new JsonObject { ["type"] = "required_reviewers", ["reviewers"] = new JsonArray(user) };
                    return new JsonObject { ["environments"] = new JsonArray(new JsonObject
                    {
                        ["name"] = "release", ["id"] = Fault == "environment" ? 99L : 8L,
                        ["protection_rules"] = Fault == "disabled" ? new JsonArray() : new JsonArray(rule)
                    }) };
                case "git/ref/heads/main":
                    return new JsonObject { ["ref"] = "refs/heads/main", ["object"] = Target(Fault == "main" ? TagObject : Sha, "commit") };
                case "git/ref/tags/v1.5.1":
                    return tagged || Fault == "type" ? new JsonObject { ["ref"] = "refs/tags/v1.5.1",
                        ["object"] = Target(TagObject, Fault == "type" ? "commit" : "tag") } : null;
                case "git/tags/" + TagObject:
                    if (Fault == "moved") annotation!["object"] = Target(TagObject, "commit");
                    return annotation;
                case "releases/latest": return Baseline();
                case "releases?per_page=100&page=1":
                    var all = new JsonArray(Baseline());
                    if (release is not null && Fault != "deleted")
                    {
                        var entry = release.DeepClone();
                        if (Fault == "replace") entry["id"] = 88L;
                        if (Fault == "body") entry["body"] = "other notes";
                        all.Add(entry);
                    }
                    return all;
                case "releases/88" when Fault == "replace":
                    var replacement = release!.DeepClone();
                    replacement["id"] = 88L;
                    return replacement;
                case "releases/42": return release;
                case "releases/88/assets" when Fault == "replace":
                case "releases/42/assets":
                    return stored is null ? new JsonArray() : Fault == "extra" ? new JsonArray(Asset(), Asset()) : new JsonArray(Asset());
                default:
                    preparation.ModifiedFiles = Fault == "modified";
                    var node = preparation.Read("/" + path);
                    if (path == "pulls/143" && Fault == "wrong-pr") node!["merged"] = false;
                    if (path == "commits/" + Sha && Fault == "wrong-tree") node!["commit"]!["tree"]!["sha"] = TagObject;
                    return node;
            }
        }

        JsonObject Baseline() => new() { ["tag_name"] = "v1.5.0", ["id"] = Fault == "baseline" ? 91L : 31L,
            ["draft"] = false, ["prerelease"] = false };

        JsonNode Save(string method, string path, JsonObject body)
        {
            switch (method + " " + path)
            {
                case "POST releases/generate-notes":
                    SelfTest.Equal(Sha, Publisher.Text(body, "target_commitish"));
                    return new JsonObject { ["body"] = "" };
                case "POST releases":
                    Write("draft");
                    release = body;
                    release["id"] = 42L;
                    release["author"] = Login(PreparationInput.Bot);
                    release["created_at"] = "2027-01-01T12:00:00Z";
                    release["html_url"] = "https://github.com/owner/repo/releases/tag/untagged-1";
                    return release;
                case "POST git/tags":
                    Write("tag");
                    annotation = body;
                    annotation["sha"] = TagObject;
                    annotation["object"] = Target(Sha, "commit");
                    return annotation;
                case "POST git/refs":
                    Write("ref");
                    SelfTest.Equal("refs/tags/v1.5.1", Publisher.Text(body, "ref"));
                    SelfTest.Equal(TagObject, Publisher.Text(body, "sha"));
                    tagged = true;
                    return body;
                case "PATCH releases/42":
                    SelfTest.Equal(true, tagged);
                    SelfTest.Equal(false, Publisher.Flag(body, "draft"));
                    SelfTest.Equal("legacy", Publisher.Text(body, "make_latest"));
                    Write("publish");
                    release!["draft"] = false;
                    release["html_url"] = "https://github.com/owner/repo/releases/tag/v1.5.1";
                    return release;
                default: throw new Exception("Unexpected write " + path);
            }
        }
    }
}
