using System.Text.Json.Nodes;
using static FishAudioRelease.Publisher;

namespace FishAudioRelease;

internal sealed partial class PreparationPullRequest
{
    // Reproduce the two blobs from the original parent, even when the branch has been removed.
    internal static async Task VerifyMerge(ReleaseInput release, IPreparationIO io, string changelog, string baseline)
    {
        var pull = await io.Request("GET", $"{release.Root}/pulls/{release.Pull}");
        var parent = Text(pull?["base"], "sha");
        var head = Text(pull?["head"], "sha");
        var version = Protocol.Version(release.Tag);
        var heading = Protocol.Lines(changelog).Single(x => x.Level == 2 &&
            x.Heading.StartsWith($"[{version}] - ", StringComparison.Ordinal));
        var input = new PreparationInput(release.Repository, parent, version, heading.Heading[^10..]);
        input.Validate();
        Protocol.Require(pull?["number"]?.GetValue<int>() == release.Pull && Flag(pull, "merged") &&
            Text(pull, "merge_commit_sha") == release.Sha && Text(pull?["user"], "login") == PreparationInput.Bot &&
            Text(pull, "title") == input.Subject && Text(pull?["head"], "ref") == input.Branch &&
            Text(pull?["base"], "ref") == "main" && Text(pull?["head"]?["repo"], "full_name") == input.Repository &&
            Text(pull?["base"]?["repo"], "full_name") == input.Repository,
            "Expected the merged same-repository preparation PR.");
        var preparation = new PreparationPullRequest(input, io);
        var files = ReleasePreparation.Generate(version, input.Date, baseline, await preparation.ReadFiles(parent));
        var tree = await preparation.VerifyCommit(head, files);
        var squash = await preparation.ReadCommit(release.Sha);
        Protocol.Require(squash["parents"] is JsonArray { Count: 1 } parents && Text(parents[0], "sha") == parent &&
            Flag(squash["commit"]?["verification"], "verified") && Text(squash["commit"]?["tree"], "sha") == tree &&
            Text(squash["commit"], "message").Split('\n')[0].TrimEnd('\r') == $"{input.Subject} (#{release.Pull})",
            "Main must be the verified squash of the exact preparation tree and base.");
    }
}
