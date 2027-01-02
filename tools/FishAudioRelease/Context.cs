using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static FishAudioRelease.Publisher;

namespace FishAudioRelease;

internal sealed record ReleaseInput(string Repository, string Sha, string Tag, int Pull, long Validation, int Attempt, long Run, int Round)
{
    internal string Root => $"/repos/{Repository}";
    internal string Artifact => $"verified-package-{Sha}-{Validation}-{Attempt}";
}

internal static class Context
{
    internal const string ValidationPath = ".github/workflows/validation.yml";

    internal static ReleaseInput Read(Func<string, string?> read, JsonNode? source, bool publish)
    {
        string Get(string key) => read(key) ?? "";
        static long Number(string text) =>
            long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
                ? n : throw new InvalidOperationException("Invalid workflow identity.");

        var repo = Get("GITHUB_REPOSITORY");
        var sha = Get("GITHUB_SHA");
        Protocol.Require(Get("GITHUB_ACTIONS") == "true" && Get("GITHUB_EVENT_NAME") == "workflow_run" &&
            Get("GITHUB_REF") == PreparationInput.MainRef && Get("GITHUB_JOB") == (publish ? "publish" : "draft") &&
            Get("GITHUB_WORKFLOW_REF") == $"{repo}/{PreparationInput.WorkflowPath}@{PreparationInput.MainRef}" &&
            Get("GITHUB_WORKFLOW_SHA") == sha && ObjectId(sha) &&
            Regex.IsMatch(repo, @"\A[A-Za-z0-9_-][A-Za-z0-9_.-]*/[A-Za-z0-9_-][A-Za-z0-9_.-]*\z") &&
            Text(source, "action") == "completed" && Text(source?["repository"], "full_name") == repo &&
            Id(source?["repository"]) == Number(Get("GITHUB_REPOSITORY_ID")), "Unexpected release event or workflow.");
        var run = source!["workflow_run"];
        var commit = run?["head_commit"];
        var match = Regex.Match(Text(commit, "message").Split('\n')[0].TrimEnd('\r'),
            @"\Achore\(release\): prepare (v[0-9.]+) \(#([1-9][0-9]*)\)\z");
        Protocol.Require(match.Success && Text(commit, "id") == sha &&
            Id(run?["head_repository"]) == Id(source["repository"]), "Unexpected release squash commit.");
        var tag = match.Groups[1].Value;
        Protocol.Version(tag);
        var input = new ReleaseInput(repo, sha, tag, checked((int)Number(match.Groups[2].Value)), Id(run),
            checked((int)Number(TextNumber(run, "run_attempt"))), Number(Get("GITHUB_RUN_ID")),
            checked((int)Number(Get("GITHUB_RUN_ATTEMPT"))));
        CheckRun(input, run, ValidationPath, "push");
        return input;
    }

    internal static string TextNumber(JsonNode? node, string field) =>
        node?[field]?.GetValue<int>().ToString(CultureInfo.InvariantCulture) ?? "";

    internal static void CheckRun(ReleaseInput input, JsonNode? run, string path, string trigger)
    {
        Protocol.Require(Text(run, "event") == trigger && Text(run, "path") == path && Text(run, "head_branch") == "main" &&
            Text(run, "head_sha") == input.Sha && Text(run?["head_repository"], "full_name") == input.Repository &&
            Text(run, "status") == "completed" && Text(run, "conclusion") == "success" &&
            (path != ValidationPath || (Id(run) == input.Validation && run?["run_attempt"]?.GetValue<int>() == input.Attempt)),
            "Expected a successful current workflow for this main commit and attempt.");
    }
}
