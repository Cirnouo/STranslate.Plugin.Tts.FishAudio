using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FishAudioRelease;

internal sealed record PreparationInput(string Repository, string Sha, string Version, string Date)
{
    internal const string MainRef = "refs/heads/main";
    internal const string WorkflowPath = ".github/workflows/dotnet.yml";
    internal const string Bot = "github-actions[bot]";

    internal string Tag => "v" + Version;
    internal string Branch => "chore/release-" + Tag;
    internal string Subject => "chore(release): prepare " + Tag;

    internal static PreparationInput Read(Func<string, string?> environment)
    {
        string Value(string name) => environment(name) ?? "";
        var input = new PreparationInput(Value("GITHUB_REPOSITORY"), Value("GITHUB_SHA"),
            Value("PREPARE_VERSION"), Value("PREPARE_DATE"));
        input.Validate();
        Protocol.Require(Value("GITHUB_EVENT_NAME") == "workflow_dispatch" && Value("GITHUB_JOB") == "prepare" &&
            Value("GITHUB_REF") == MainRef &&
            Value("GITHUB_WORKFLOW_REF") == $"{input.Repository}/{WorkflowPath}@{MainRef}",
            "Release preparation requires the Release workflow manually run from main.");
        return input;
    }

    internal void Validate()
    {
        Protocol.Require(Regex.IsMatch(Repository, @"\A[A-Za-z0-9_-][A-Za-z0-9_.-]*/[A-Za-z0-9_-][A-Za-z0-9_.-]*\z") &&
            Publisher.ObjectId(Sha), "Invalid repository or reviewed main SHA.");
        Protocol.Version(Tag);
        Protocol.ReleaseDate(Date);
    }
}

internal interface IPreparationIO : IGitHubRepository
{
    Task<string> Commit(string branch, string expectedHead, string message, PreparationFiles files);
}

internal sealed partial class PreparationPullRequest(PreparationInput input, IPreparationIO io)
{
    readonly string root = $"/repos/{input.Repository}";

    internal async Task<string> Open()
    {
        input.Validate();
        await VerifyMain();
        var baseline = await PublishedBaseline();

        async Task VerifyCandidate(string sha)
        {
            await VerifyMain();
            Protocol.Require(await PublishedBaseline() == baseline &&
                await Ref($"heads/{input.Branch}") == sha,
                "Published baseline or release branch changed during preparation.");
        }

        var files = ReleasePreparation.Generate(input.Version, input.Date, baseline.Tag, await ReadFiles(input.Sha));
        var head = await Ref($"heads/{input.Branch}");
        var existing = await FindPullRequest();
        if (existing is not null)
        {
            Protocol.Require(head is not null && head != input.Sha, "Existing release PR has no matching preparation commit.");
            await VerifyCommit(head!, files);
            await VerifyCandidate(head!);
            return PullUrl(existing, head!);
        }

        if (head is null)
        {
            await VerifyMain();
            var created = await io.Request("POST", $"{root}/git/refs", new JsonObject
            {
                ["ref"] = $"refs/heads/{input.Branch}",
                ["sha"] = input.Sha
            });
            Protocol.Require(RefSha(created, $"heads/{input.Branch}") == input.Sha,
                "Created release branch does not point to the reviewed base.");
            head = input.Sha;
        }

        if (head == input.Sha)
        {
            await VerifyMain();
            head = await io.Commit(input.Branch, input.Sha, input.Subject, files);
        }

        await VerifyCommit(head, files);
        await VerifyCandidate(head);

        var pull = await io.Request("POST", $"{root}/pulls", new JsonObject
        {
            ["head"] = input.Branch,
            ["base"] = "main",
            ["title"] = input.Subject,
            ["body"] = Body(baseline.Tag)
        });
        var url = PullUrl(pull, head);
        Protocol.Require(await Ref("heads/main") == input.Sha && await Ref($"heads/{input.Branch}") == head,
            $"Release refs changed after opening {url}. Review that PR before merging.");
        return url;
    }

    async Task VerifyMain() => Protocol.Require(await Ref("heads/main") == input.Sha,
        "Remote main changed. Review the new base and start another run.");

    async Task<(string Tag, long Id)> PublishedBaseline()
    {
        var release = await io.Request("GET", $"{root}/releases/latest");
        Protocol.Require(release is not null && IsPublishedStable(release),
            "Cannot verify a published stable release baseline.");
        var tag = Publisher.Text(release, "tag_name");
        Protocol.Version(tag);
        Protocol.Require(Publisher.Text(release, "html_url") == $"https://github.com/{input.Repository}/releases/tag/{tag}",
            "Published baseline URL does not match the repository and tag.");
        var id = Publisher.Id(release);
        var releases = await Publisher.Releases(io, root);
        Protocol.Require(releases.All(entry => Publisher.Text(entry, "tag_name") != input.Tag) &&
            await Ref($"tags/{input.Tag}") is null, "Target tag or release already exists.");

        var stable = releases.Where(IsPublishedStable).ToArray();
        var version = Version.Parse(Protocol.Version(tag));
        Protocol.Require(stable.Count(entry => Publisher.Id(entry) == id &&
            Publisher.Text(entry, "tag_name") == tag) == 1 &&
            stable.All(entry => Version.Parse(Protocol.Version(Publisher.Text(entry, "tag_name"))) <= version),
            "Latest stable release disagrees with the published version history.");
        return (tag, id);
    }

    static bool IsPublishedStable(JsonNode release) =>
        !Publisher.Flag(release, "draft") && !Publisher.Flag(release, "prerelease") &&
        DateTimeOffset.TryParse(release["published_at"]?.GetValue<string>(), out _);

    async Task<string?> Ref(string reference)
    {
        var value = await io.Request("GET", $"{root}/git/ref/{reference}");
        return value is null ? null : RefSha(value, reference);
    }

    static string RefSha(JsonNode? value, string reference)
    {
        var sha = Publisher.Text(value?["object"], "sha");
        Protocol.Require(Publisher.Text(value, "ref") == "refs/" + reference && Publisher.ObjectId(sha),
            "GitHub ref identity mismatch.");
        if (reference.StartsWith("heads/", StringComparison.Ordinal))
            Protocol.Require(Publisher.Text(value?["object"], "type") == "commit", "Branch does not point to a commit.");
        return sha;
    }

    async Task<JsonNode> ReadCommit(string sha)
    {
        Protocol.Require(Publisher.ObjectId(sha), "Invalid preparation commit SHA.");
        var commit = await io.Request("GET", $"{root}/commits/{sha}");
        Protocol.Require(Publisher.Text(commit, "sha") == sha, "GitHub commit identity mismatch.");
        return commit!;
    }

    async Task<PreparationFiles> ReadFiles(string sha, JsonNode? commit = null)
    {
        commit ??= await ReadCommit(sha);
        var treeSha = Publisher.Text(commit["commit"]?["tree"], "sha");
        Protocol.Require(Publisher.ObjectId(treeSha), "Invalid preparation tree SHA.");
        var tree = await io.Request("GET", $"{root}/git/trees/{treeSha}?recursive=1");
        Protocol.Require(Publisher.Text(tree, "sha") == treeSha && !Publisher.Flag(tree, "truncated") &&
            tree?["tree"] is JsonArray, "GitHub returned an incomplete preparation tree.");

        async Task<byte[]> ReadFile(string path)
        {
            var entries = tree!["tree"]!.AsArray().Where(entry => Publisher.Text(entry, "path") == path).ToArray();
            Protocol.Require(entries.Length == 1 && Publisher.Text(entries[0], "type") == "blob" &&
                Publisher.Text(entries[0], "mode") == "100644", "Preparation source must be an ordinary tracked file.");
            var blob = Publisher.Text(entries[0], "sha");
            Protocol.Require(Publisher.ObjectId(blob), "Invalid preparation blob identity.");
            var value = await io.Request("GET", $"{root}/git/blobs/{blob}");
            Protocol.Require(Publisher.Text(value, "sha") == blob && Publisher.Text(value, "encoding") == "base64",
                "GitHub preparation blob identity or encoding mismatch.");
            return Convert.FromBase64String(Publisher.Text(value, "content"));
        }

        return new(await ReadFile(PreparationFiles.ManifestPath), await ReadFile(PreparationFiles.ChangelogPath));
    }

    async Task<string> VerifyCommit(string sha, PreparationFiles expected)
    {
        var commit = await ReadCommit(sha);
        Protocol.Require(commit["parents"] is JsonArray { Count: 1 } parents &&
            Publisher.Text(parents[0], "sha") == input.Sha &&
            Publisher.Text(commit["author"], "login") == PreparationInput.Bot &&
            Publisher.Text(commit["commit"], "message") == input.Subject &&
            Publisher.Flag(commit["commit"]?["verification"], "verified"),
            "Release branch is not the verified bot commit on the reviewed base.");
        var changed = commit["files"] as JsonArray;
        Protocol.Require(changed is { Count: 2 } &&
            changed.All(file => Publisher.Text(file, "status") == "modified") &&
            changed.Select(file => Publisher.Text(file, "filename")).ToHashSet(StringComparer.Ordinal)
                .SetEquals([PreparationFiles.ManifestPath, PreparationFiles.ChangelogPath]),
            "Release commit must modify exactly the manifest and changelog.");

        var actual = await ReadFiles(sha, commit);
        Protocol.Require(actual.Manifest.AsSpan().SequenceEqual(expected.Manifest) &&
            actual.Changelog.AsSpan().SequenceEqual(expected.Changelog),
            "Bot commit files differ from the generated release candidate.");
        return Publisher.Text(commit["commit"]?["tree"], "sha");
    }

    async Task<JsonNode?> FindPullRequest()
    {
        var owner = input.Repository.Split('/')[0];
        var head = Uri.EscapeDataString($"{owner}:{input.Branch}");
        var pulls = await io.Request("GET", $"{root}/pulls?state=all&head={head}&per_page=100") as JsonArray;
        Protocol.Require(pulls is not null && pulls.Count <= 1, "Ambiguous release pull requests.");
        return pulls!.Count == 0 ? null :
            pulls[0] ?? throw new InvalidOperationException("GitHub returned an invalid release pull request.");
    }

    string PullUrl(JsonNode? pull, string sha)
    {
        var number = pull?["number"]?.GetValue<int>() ?? 0;
        var url = $"https://github.com/{input.Repository}/pull/{number}";
        bool MatchesRef(string side, string branch, string commit) =>
            Publisher.Text(pull?[side], "ref") == branch && Publisher.Text(pull?[side], "sha") == commit &&
            Publisher.Text(pull?[side]?["repo"], "full_name") == input.Repository;

        Protocol.Require(number > 0 && Publisher.Text(pull, "html_url") == url,
            "GitHub returned an invalid pull request URL.");
        Protocol.Require(Publisher.Text(pull, "state") == "open" && Publisher.Text(pull?["user"], "login") == PreparationInput.Bot &&
            Publisher.Text(pull, "title") == input.Subject && !Publisher.Flag(pull, "draft") &&
            MatchesRef("head", input.Branch, sha) && MatchesRef("base", "main", input.Sha),
            $"Release PR identity mismatch or a conflicting PR already exists at {url}.");
        return url;
    }

    string Body(string baseline) => $"""
        ## Problem

        Prepare {input.Tag} from the curated Unreleased changelog.

        ## Resulting behavior

        Archive the existing entries under the {input.Date} release heading and set the package manifest version to {input.Version}.

        ## Verification

        - Published stable baseline [{baseline}](https://github.com/{input.Repository}/releases/tag/{baseline}).
        - Reviewed main base {input.Sha}.
        - Preserve the curated categories and compare the two generated files with the committed bytes.
        - Package, regression and CodeQL results are recorded by the PR checks after a maintainer approves the workflows.

        ## Documentation

        The dated changelog carries the already-reviewed cumulative changes.
        After the squash and main checks, inspect the draft and test the attached package before approving the release deployment.
        """;
}
