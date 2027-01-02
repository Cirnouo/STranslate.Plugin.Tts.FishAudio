using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static FishAudioRelease.Publisher;

namespace FishAudioRelease;

internal sealed class ReleaseChecks(ReleaseInput input, IGitHubRepository io)
{
    async Task<JsonNode?> Get(string path) => await io.Request("GET", $"{input.Root}/{path}");

    internal async Task Main()
    {
        var branch = await Get("git/ref/heads/main");
        Protocol.Require(Text(branch, "ref") == PreparationInput.MainRef && Text(branch?["object"], "type") == "commit" &&
            Text(branch?["object"], "sha") == input.Sha, "Main moved away from the release candidate.");
    }

    internal async Task<long> Verify(bool wait)
    {
        await Main();
        var source = await Get($"actions/runs/{input.Validation}");
        Context.CheckRun(input, source, Context.ValidationPath, "push");
        var records = await Get($"actions/runs/{input.Validation}/artifacts?name={input.Artifact}");
        var artifact = records?["artifacts"] is JsonArray { Count: 1 } list ? list[0] : null;
        var origin = artifact?["workflow_run"];
        var repository = Id(source?["head_repository"]);
        Protocol.Require(records?["total_count"]?.GetValue<int>() == 1 &&
            Text(artifact, "name") == input.Artifact && !Flag(artifact, "expired") &&
            Regex.IsMatch(Text(artifact, "digest"), @"\Asha256:[a-f0-9]{64}\z") &&
            Id(origin) == input.Validation && Text(origin, "head_sha") == input.Sha && Text(origin, "head_branch") == "main" &&
            origin?["repository_id"]?.GetValue<long>() == repository && origin?["head_repository_id"]?.GetValue<long>() == repository,
            "Missing or ambiguous validated package artifact.");
        await RequireJobs(source!, ["build-test-package", "Supply chain security", "Commit messages", "Verify delivery context",
            "Regression (core)", "Regression (native-settings)", "Regression (native-input)", "Regression (native-cards)", "Regression (native-popups)"]);

        // Coverage starts on the same Validation completion. CodeQL can finish on either side of it.
        for (var poll = 0; ; poll++)
        {
            if (await Completed("codeql.yml", "push", ["CodeQL (csharp)", "CodeQL (actions)"]) &&
                await Completed("coverage.yml", "workflow_run", ["upload"]))
                break;
            Protocol.Require(wait && poll < 120, "Main validation reports are incomplete.");
            await Task.Delay(TimeSpan.FromSeconds(15));
        }
        await Main();
        return Id(artifact);
    }

    async Task<bool> Completed(string workflow, string trigger, string[] expected)
    {
        var page = await Get($"actions/workflows/{workflow}/runs?head_sha={input.Sha}&event={trigger}&branch=main&per_page=100");
        var runs = page?["workflow_runs"] as JsonArray ?? throw new InvalidOperationException("Missing main checks.");
        var run = runs.Where(item => workflow != "coverage.yml" ||
            Text(item, "display_title") == $"Coverage for Validation {input.Validation} / {input.Attempt}")
            .OrderByDescending(Id).FirstOrDefault();
        if (run is null || Text(run, "status") != "completed")
            return false;
        Context.CheckRun(input, run, ".github/workflows/" + workflow, trigger);
        await RequireJobs(run, expected);
        return true;
    }

    async Task RequireJobs(JsonNode run, string[] expected)
    {
        // The default jobs view includes successful prerequisites retained by a failed-jobs rerun.
        var page = await Get($"actions/runs/{Id(run)}/jobs?filter=latest&per_page=100");
        var jobs = page?["jobs"] as JsonArray ?? throw new InvalidOperationException("Missing validation jobs.");
        Protocol.Require(jobs.Count == expected.Length &&
            jobs.All(job => Text(job, "head_sha") == input.Sha && Text(job, "conclusion") == "success" &&
                job?["run_id"]?.GetValue<long>() == Id(run)) &&
            expected.ToHashSet(StringComparer.Ordinal).SetEquals(jobs.Select(job => Text(job, "name"))),
            "A required main job is missing, skipped or failed.");
    }

    internal async Task<(long EnvironmentId, long[] Reviewers, JsonArray Reviews)> ReviewState()
    {
        var page = await Get("environments?per_page=100");
        var environment = page?["environments"]?.AsArray().SingleOrDefault(item => Text(item, "name") == "release");
        var rule = environment?["protection_rules"]?.AsArray().SingleOrDefault(item => Text(item, "type") == "required_reviewers");
        var reviewers = rule?["reviewers"]?.AsArray().Where(item => Text(item, "type") == "User")
            .Select(item => Id(item?["reviewer"])).Order().ToArray();
        Protocol.Require(reviewers is { Length: > 0 }, "Draft retained. Configure required user reviewers on the release environment, then rerun.");
        var reviews = await Get($"actions/runs/{input.Run}/approvals") as JsonArray
            ?? throw new InvalidOperationException("Review history unavailable.");
        return (Id(environment), reviewers!, reviews);
    }
}
