using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace FishAudioRelease;

internal static class PreparationTests
{
    const string Base = "1111111111111111111111111111111111111111";
    const string Head = "2222222222222222222222222222222222222222";
    const string BaseTree = "3333333333333333333333333333333333333333";
    const string HeadTree = "4444444444444444444444444444444444444444";
    const string ManifestBlob = "5555555555555555555555555555555555555555";
    const string ChangelogBlob = "6666666666666666666666666666666666666666";
    const string UpdatedManifestBlob = "7777777777777777777777777777777777777777";
    const string UpdatedChangelogBlob = "8888888888888888888888888888888888888888";
    const string Baseline = "v1.5.0";
    const string PullUrl = "https://github.com/owner/repo/pull/143";
    const string Manifest = "{\r\n  \"Name\": \"鱼\", \"PluginID\": \"fish\", \"ExecuteFileName\": \"fish.dll\",\r\n  \"Version\" : \"1.5.0\",\r\n  \"Other\": { \"Version\": \"keep\" }\r\n}\r\n";
    const string Changelog = "# 更新日志\r\n\r\n## [Unreleased]\r\n\r\n### Fixed\r\n\r\n- 修复短句。\r\n\r\n## [1.5.0] - 2026-12-24\r\n\r\n### Added\r\n\r\n- 历史条目。\r\n";
    const string Archived = ChangelogPrefix + "## [1.5.1] - 2026-12-24\r\n\r\n### Fixed";
    const string ChangelogPrefix = "# 更新日志\r\n\r\n## [Unreleased]\r\n\r\n";
    static readonly PreparationInput Input = new("owner/repo", Base, "1.5.1", "2026-12-24");
    static readonly PreparationFiles Source = new(Encoding.UTF8.GetBytes(Manifest), Encoding.UTF8.GetBytes(Changelog));
    internal static readonly PreparationFiles Expected = new(Encoding.UTF8.GetBytes(Manifest.Replace("1.5.0", "1.5.1", StringComparison.Ordinal)),
        Encoding.UTF8.GetBytes(Changelog.Replace(ChangelogPrefix + "### Fixed", Archived, StringComparison.Ordinal)));

    internal static async Task Run()
    {
        var generated = ReleasePreparation.Generate(Input.Version, Input.Date, Baseline, Source);
        SelfTest.Equal(true, generated.Manifest.AsSpan().SequenceEqual(Expected.Manifest));
        SelfTest.Equal(true, generated.Changelog.AsSpan().SequenceEqual(Expected.Changelog));
        var withoutBlank = Changelog.Replace("## [Unreleased]\r\n\r\n", "## [Unreleased]\r\n", StringComparison.Ordinal);
        var compact = ReleasePreparation.Generate(Input.Version, Input.Date, Baseline,
            Source with { Changelog = Encoding.UTF8.GetBytes(withoutBlank) });
        SelfTest.Equal(true, compact.Changelog.AsSpan().SequenceEqual(Expected.Changelog));

        foreach (var text in new[]
        {
            Changelog.Replace("- 修复短句。", "", StringComparison.Ordinal),
            Changelog.Replace("- 修复短句。", "    - example code", StringComparison.Ordinal),
            Changelog.Replace("- 修复短句。", "~~~md\r\n- fake bullet\r\n~~~", StringComparison.Ordinal),
            Changelog.Replace("### Fixed", "## [Unreleased]\r\n\r\n### Fixed", StringComparison.Ordinal),
            Changelog.Replace("### Added", "## [1.5.1] - 2026-12-24\r\n\r\n### Added", StringComparison.Ordinal)
        })
            SelfTest.Reject(() => ReleasePreparation.Generate(Input.Version, Input.Date, Baseline,
                Source with { Changelog = Encoding.UTF8.GetBytes(text) }));

        SelfTest.Reject(() => ReleasePreparation.Generate("01.5.1", Input.Date, Baseline, Source));
        SelfTest.Reject(() => ReleasePreparation.Generate("1.5.0", Input.Date, Baseline, Source));
        SelfTest.Reject(() => ReleasePreparation.Generate(Input.Version, "2026-02-30", Baseline, Source));
        SelfTest.Reject(() => ReleasePreparation.Generate(Input.Version, "2026-12-23", Baseline, Source));
        SelfTest.Reject(() => ReleasePreparation.Generate(Input.Version, Input.Date, "v1.4.0", Source));
        Admission();

        using var state = new Repository();
        using var github = new GitHubIO(Input.Repository, "offline-token", "", state);
        var prepare = new PreparationPullRequest(Input, github);
        state.DivergentHistory = true;
        await Reject(async () => await prepare.Open());
        SelfTest.Equal(0, state.Writes.Count);
        state.DivergentHistory = false;
        state.FailCommit = true;
        await Reject(async () => await prepare.Open());
        SelfTest.Equal("branch", string.Join(',', state.Writes));

        state.LoseCommitResponse = true;
        await Reject(async () => await prepare.Open());
        SelfTest.Equal("branch,commit", string.Join(',', state.Writes));

        state.LosePullResponse = true;
        await Reject(async () => await prepare.Open());
        SelfTest.Equal("branch,commit,pull", string.Join(',', state.Writes));

        SelfTest.Equal(PullUrl, await prepare.Open());
        SelfTest.Equal("branch,commit,pull", string.Join(',', state.Writes));
        state.Closed = true;
        await Reject(async () => await prepare.Open());
        state.Closed = false;
        state.ModifiedFiles = true;
        await Reject(async () => await prepare.Open());
        state.ModifiedFiles = false;
        state.MainMoved = true;
        await Reject(async () => await prepare.Open());
        SelfTest.Equal("branch,commit,pull", string.Join(',', state.Writes));
        Console.WriteLine("Release preparation bytes, admission, write recovery and collision checks passed.");
    }

    static void Admission()
    {
        var values = new Dictionary<string, string>
        {
            ["GITHUB_REPOSITORY"] = Input.Repository,
            ["GITHUB_SHA"] = Base,
            ["PREPARE_VERSION"] = Input.Version,
            ["PREPARE_DATE"] = Input.Date,
            ["GITHUB_EVENT_NAME"] = "workflow_dispatch", ["GITHUB_JOB"] = "prepare",
            ["GITHUB_REF"] = PreparationInput.MainRef,
            ["GITHUB_WORKFLOW_REF"] = $"{Input.Repository}/{PreparationInput.WorkflowPath}@{PreparationInput.MainRef}"
        };
        SelfTest.Equal(Input, PreparationInput.Read(values.GetValueOrDefault));
        values["GITHUB_REF"] = "refs/heads/another-branch";
        SelfTest.Reject(() => PreparationInput.Read(values.GetValueOrDefault));
    }

    static async Task Reject(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (InvalidOperationException)
        {
            return;
        }

        throw new Exception("Expected preparation rejection.");
    }

    internal sealed class Repository : HttpMessageHandler
    {
        string? branch;
        bool pull;
        public readonly List<string> Writes = [];
        public bool FailCommit;
        public bool LoseCommitResponse;
        public bool LosePullResponse;
        public bool Closed;
        public bool DivergentHistory;
        public bool ModifiedFiles;
        public bool MainMoved;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            SelfTest.Equal("api.github.com", request.RequestUri!.Host);
            SelfTest.Equal("offline-token", request.Headers.Authorization?.Parameter);
            var path = request.RequestUri.PathAndQuery.Replace("/repos/owner/repo", "", StringComparison.Ordinal);
            if (request.Method == HttpMethod.Post)
            {
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
                return Write(path, body);
            }

            SelfTest.Equal(HttpMethod.Get, request.Method);
            var value = Read(path);
            return value is null ? new(HttpStatusCode.NotFound) : Reply(value);
        }

        internal JsonNode? Read(string path)
        {
            if (path == "/pulls/143")
            {
                var record = Pull();
                record["merged"] = true;
                record["merge_commit_sha"] = PublisherTests.Sha;
                return record;
            }
            if (path == "/commits/" + PublisherTests.Sha)
            {
                var squash = Commit(PublisherTests.Sha, HeadTree);
                squash["commit"]!["message"] = Input.Subject + " (#143)";
                return squash;
            }
            return path switch
            {
                "/git/ref/heads/main" => Ref("main", MainMoved ? Head : Base),
                "/git/ref/heads/chore/release-v1.5.1" => branch is null ? null : Ref(Input.Branch, branch),
                "/git/ref/tags/v1.5.1" => null,
                "/releases/latest" => Release(),
                "/releases?per_page=100&page=1" => DivergentHistory ? new JsonArray(Release(), Release("v1.5.2", 52)) : new JsonArray(Release()),
                "/commits/" + Base => Commit(Base, BaseTree),
                "/commits/" + Head => Commit(Head, HeadTree),
                "/git/trees/" + BaseTree + "?recursive=1" => Tree(BaseTree, ManifestBlob, ChangelogBlob),
                "/git/trees/" + HeadTree + "?recursive=1" => Tree(HeadTree, UpdatedManifestBlob, UpdatedChangelogBlob),
                "/git/blobs/" + ManifestBlob => Blob(ManifestBlob, Source.Manifest),
                "/git/blobs/" + ChangelogBlob => Blob(ChangelogBlob, Source.Changelog),
                "/git/blobs/" + UpdatedManifestBlob => Blob(UpdatedManifestBlob, Expected.Manifest),
                "/git/blobs/" + UpdatedChangelogBlob => Blob(UpdatedChangelogBlob, ModifiedFiles ? Source.Changelog : Expected.Changelog),
                "/pulls?state=all&head=owner%3Achore%2Frelease-v1.5.1&per_page=100" => pull ? new JsonArray(Pull()) : new JsonArray(),
                _ => throw new Exception("Unexpected preparation request " + path)
            };
        }

        HttpResponseMessage Write(string path, JsonNode body)
        {
            switch (path)
            {
                case "/git/refs":
                    SelfTest.Equal("refs/heads/" + Input.Branch, Publisher.Text(body, "ref"));
                    SelfTest.Equal(Base, Publisher.Text(body, "sha"));
                    SelfTest.Equal<string?>(null, branch);
                    branch = Base;
                    Writes.Add("branch");
                    return Reply(Ref(Input.Branch, Base));
                case "/graphql":
                    var mutation = body["variables"]!["input"]!;
                    SelfTest.Equal(Input.Branch, Publisher.Text(mutation["branch"], "branchName"));
                    SelfTest.Equal(Input.Repository, Publisher.Text(mutation["branch"], "repositoryNameWithOwner"));
                    SelfTest.Equal(branch, Publisher.Text(mutation, "expectedHeadOid"));
                    SelfTest.Equal(Input.Subject, Publisher.Text(mutation["message"], "headline"));
                    var additions = mutation["fileChanges"]!["additions"]!.AsArray();
                    SelfTest.Equal(2, additions.Count);
                    SelfTest.Equal(PreparationFiles.ManifestPath, Publisher.Text(additions[0], "path"));
                    SelfTest.Equal(Convert.ToBase64String(Expected.Manifest), Publisher.Text(additions[0], "contents"));
                    SelfTest.Equal(PreparationFiles.ChangelogPath, Publisher.Text(additions[1], "path"));
                    SelfTest.Equal(Convert.ToBase64String(Expected.Changelog), Publisher.Text(additions[1], "contents"));
                    if (FailCommit)
                    {
                        FailCommit = false;
                        return Reply(JsonNode.Parse("""{"data":null,"errors":[{"message":"rejected"}]}""")!);
                    }

                    SelfTest.Equal(Base, branch);
                    branch = Head;
                    Writes.Add("commit");
                    if (LoseCommitResponse)
                        return new(HttpStatusCode.ServiceUnavailable);
                    return Reply(new JsonObject
                    {
                        ["data"] = new JsonObject { ["createCommitOnBranch"] = new JsonObject { ["commit"] = new JsonObject { ["oid"] = Head } } }
                    });
                case "/pulls":
                    SelfTest.Equal(Head, branch);
                    SelfTest.Equal(Input.Branch, Publisher.Text(body, "head"));
                    SelfTest.Equal("main", Publisher.Text(body, "base"));
                    SelfTest.Equal(Input.Subject, Publisher.Text(body, "title"));
                    SelfTest.Equal(true, Publisher.Text(body, "body").Contains("/releases/tag/" + Baseline, StringComparison.Ordinal));
                    SelfTest.Equal(false, pull);
                    pull = true;
                    Writes.Add("pull");
                    return LosePullResponse ? new(HttpStatusCode.ServiceUnavailable) : Reply(Pull());
                default:
                    throw new Exception("Unexpected preparation write " + path);
            }
        }

        static JsonObject Ref(string name, string sha) => new()
        {
            ["ref"] = "refs/heads/" + name,
            ["object"] = new JsonObject { ["type"] = "commit", ["sha"] = sha }
        };

        static JsonObject Release(string tag = Baseline, int id = 50) => new()
        {
            ["id"] = id, ["tag_name"] = tag, ["draft"] = false, ["prerelease"] = false,
            ["published_at"] = "2026-12-24T04:30:57Z",
            ["html_url"] = "https://github.com/owner/repo/releases/tag/" + tag
        };

        static JsonObject Commit(string sha, string tree) => new()
        {
            ["sha"] = sha,
            ["author"] = new JsonObject { ["login"] = PreparationInput.Bot },
            ["commit"] = new JsonObject
            {
                ["tree"] = new JsonObject { ["sha"] = tree },
                ["message"] = Input.Subject,
                ["verification"] = new JsonObject { ["verified"] = true }
            },
            ["parents"] = new JsonArray(new JsonObject { ["sha"] = Base }),
            ["files"] = new JsonArray(Modified(PreparationFiles.ManifestPath), Modified(PreparationFiles.ChangelogPath))
        };

        static JsonObject Modified(string path) => new() { ["filename"] = path, ["status"] = "modified" };

        static JsonObject Tree(string sha, string manifest, string changelog) => new()
        {
            ["sha"] = sha, ["truncated"] = false,
            ["tree"] = new JsonArray(Entry(PreparationFiles.ManifestPath, manifest), Entry(PreparationFiles.ChangelogPath, changelog))
        };

        static JsonObject Entry(string path, string sha) => new()
        {
            ["path"] = path, ["sha"] = sha, ["mode"] = "100644", ["type"] = "blob"
        };

        static JsonObject Blob(string sha, byte[] bytes) => new()
        {
            ["sha"] = sha, ["encoding"] = "base64", ["content"] = Convert.ToBase64String(bytes)
        };

        JsonObject Pull() => new()
        {
            ["number"] = 143, ["html_url"] = PullUrl, ["state"] = Closed ? "closed" : "open",
            ["title"] = Input.Subject, ["draft"] = false,
            ["user"] = new JsonObject { ["login"] = PreparationInput.Bot },
            ["head"] = Side(Input.Branch, Head), ["base"] = Side("main", Base)
        };

        static JsonObject Side(string branch, string sha) => new()
        {
            ["ref"] = branch, ["sha"] = sha,
            ["repo"] = new JsonObject { ["full_name"] = Input.Repository }
        };

        static HttpResponseMessage Reply(JsonNode value) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(value.ToJsonString(), Encoding.UTF8, "application/json")
        };
    }
}
