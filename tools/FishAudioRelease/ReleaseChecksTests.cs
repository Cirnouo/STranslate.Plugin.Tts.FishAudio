using System.Text.Json.Nodes;
using static FishAudioRelease.PublisherTests;

namespace FishAudioRelease;

internal static class ReleaseChecksTests
{
    internal static JsonObject Workflow(long id, string file, string trigger) => new()
    {
        ["id"] = id, ["path"] = $".github/workflows/{file}.yml", ["head_branch"] = "main",
        ["head_sha"] = Sha, ["run_attempt"] = 2, ["event"] = trigger, ["status"] = "completed", ["conclusion"] = "success",
        ["head_commit"] = new JsonObject { ["id"] = Sha, ["message"] = "chore(release): prepare v1.5.1 (#143)" },
        ["head_repository"] = new JsonObject { ["id"] = 9L, ["full_name"] = "owner/repo" }
    };

    internal static JsonObject Jobs(long run, params string[] names) => new()
    {
        ["jobs"] = new JsonArray(names.Select(name => new JsonObject
        {
            ["name"] = name, ["head_sha"] = Sha, ["conclusion"] = "success", ["run_id"] = run
        }).ToArray())
    };

    internal static async Task Run()
    {
        var env = new Dictionary<string, string>
        {
            ["GITHUB_ACTIONS"] = "true", ["GITHUB_EVENT_NAME"] = "workflow_run", ["GITHUB_REF"] = "refs/heads/main",
            ["GITHUB_JOB"] = "draft", ["GITHUB_WORKFLOW_REF"] = "owner/repo/.github/workflows/dotnet.yml@refs/heads/main",
            ["GITHUB_WORKFLOW_SHA"] = Sha, ["GITHUB_SHA"] = Sha, ["GITHUB_REPOSITORY"] = "owner/repo",
            ["GITHUB_REPOSITORY_ID"] = "9", ["GITHUB_RUN_ID"] = "101", ["GITHUB_RUN_ATTEMPT"] = "1"
        };
        var data = new JsonObject
        {
            ["action"] = "completed", ["repository"] = new JsonObject { ["id"] = 9L, ["full_name"] = "owner/repo" },
            ["workflow_run"] = Workflow(45, "validation", "push")
        };
        SelfTest.Equal(Input, Context.Read(env.GetValueOrDefault, data, false));
        SelfTest.Reject(() => Context.Read(env.GetValueOrDefault, data, true));
        foreach (var (key, value) in new[] { ("GITHUB_REF", "refs/tags/v1.5.1"), ("GITHUB_WORKFLOW_SHA", TagObject),
            ("GITHUB_EVENT_NAME", "workflow_dispatch"), ("GITHUB_REPOSITORY_ID", "10"), ("GITHUB_WORKFLOW_REF", "other") })
            SelfTest.Reject(() => Context.Read(name => key == name ? value : env.GetValueOrDefault(name), data, false));

        foreach (var (key, value) in new[] { ("path", "wrong.yml"), ("event", "pull_request"), ("head_sha", TagObject),
            ("head_branch", "dev"), ("conclusion", "failure"), ("status", "in_progress") })
        {
            var changed = data.DeepClone();
            changed["workflow_run"]![key] = value;
            SelfTest.Reject(() => Context.Read(env.GetValueOrDefault, changed, false));
        }
        foreach (var bad in new[] { "attempt", "missing-job", "codeql", "coverage", "old-coverage", "expired", "main", "artifact",
            "dispatched-codeql", "dispatched-coverage", "promotion-title" })
        {
            using var fake = new Fake { Fault = bad };
            await Reject(() => new ReleaseChecks(Input, fake).Verify(false));
            SelfTest.Equal(0, fake.Writes.Count);
        }
        Console.WriteLine("Release source, validation attempts, artifact, main and CodeQL gates passed.");
    }
}
