using static TestAssertions;

internal static class PushScopeSuite
{
    internal static void Union()
    {
        var registry = RegressionCatalog.Create();
        var baseline = new string('a', 40);
        var remote = new string('b', 40);
        var doc = new RegressionChange("docs/glossary.md", 'M', "100644", "100644");
        var socket = doc with { Path = "STranslate.Plugin.Tts.FishAudio/Streaming/FishAudioSocket.cs" };
        var version = doc with { Path = ManifestImpact.FileName, Content = RegressionContent.ManifestVersion };
        var branch = new RegressionChanges(baseline, [doc]);
        var prior = new RegressionChanges(remote, [socket]);
        var merged = branch.WithPrevious(prior);
        AssertEqual(baseline, merged.BaseCommit, "Keep the branch baseline");
        AssertEqual(remote, merged.PreviousTip, "Keep the actual remote update baseline");
        var impact = RegressionImpact.SelectChanges(registry, merged);
        AssertEqual(true, impact.Ids.Contains("settings.proxy/retired-proxy-inputs-are-discarded-and-socket-uses-system-proxy"),
            "Reverting code on an otherwise documentation-only branch still exercises the socket");
        AssertEqual(false, impact.ConservativeFallback, "Both paths have known obligations");
        AssertEqual(true, RegressionImpact.SelectChanges(registry, branch.WithPrevious(new(remote, [doc]))).NoTestsSelected,
            "Both comparisons proved documentation content only");
        var versions = new RegressionChanges(baseline, [version]);
        var both = RegressionImpact.SelectPushChanges(registry, versions.WithPrevious(prior));
        AssertEqual(true, both.Ids.Contains("repository.contract/manifest-version") &&
            both.Ids.Contains("settings.proxy/retired-proxy-inputs-are-discarded-and-socket-uses-system-proxy"),
            "Keep distinct obligations from both comparisons");
        var unresolved = version with { Content = RegressionContent.Unknown };
        AssertEqual(true, RegressionImpact.SelectPushChanges(registry, new RegressionChanges(baseline, [unresolved])
            .WithPrevious(new(remote, [version]))).ConservativeFallback, "A remote proof cannot replace a branch proof");
        foreach (var changed in new[] { version with { Content = RegressionContent.Unknown }, doc with { Status = 'D' } })
            AssertEqual(true, RegressionImpact.SelectChanges(registry, versions.WithPrevious(new(remote, [changed]))).ConservativeFallback,
                "One proof cannot hide an unknown edit or a deletion relative to the remote tip");
        foreach (var empty in new[] { new RegressionChanges(baseline, []), branch.WithPrevious(new(remote, [])), new RegressionChanges(baseline, []).WithPrevious(prior) })
            AssertEqual(true, RegressionImpact.SelectPushChanges(registry, empty).ConservativeFallback, "Empty comparisons remain unresolved");
        var source = new RegressionSourceIdentity { Available = true, Commit = new string('c', 40), Tree = new string('d', 40), Fingerprint = "fixed" };
        AssertEqual(false, RegressionSource.MatchesSnapshot(source, merged, source, merged with { PreviousTip = null }),
            "Changing the previous remote tip invalidates content proofs");
    }

    internal static void Completion()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        var path = fixture.Repo.At("push.json");
        var head = new string('a', 40);
        var tree = new string('b', 40);
        var bytes = System.Text.Encoding.UTF8.GetBytes($"{head}\n{tree}\n");
        var source = new RegressionSourceIdentity
        {
            Available = true, Commit = head, Tree = tree,
            Fingerprint = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))
        };
        var push = new RegressionPush(head, tree, new string('c', 40), null, path);
        RegressionCase[] plan = [new("fixture/one", "core", () => Task.CompletedTask)];
        var report = new RegressionReport
        {
            Source = source, Configuration = "Release",
            Cases = [new() { Id = plan[0].Id, Partition = plan[0].Partition }]
        };
        var quickPath = fixture.Repo.At("quick.json");
        var quick = new RegressionReport
        {
            Source = source, Configuration = "Release", Complete = true, FinishedUtc = DateTimeOffset.UtcNow,
            QuickBaselineId = "baseline", Invocation = ["--quick", "<report>"],
            Cases = [new() { Id = plan[0].Id, Partition = plan[0].Partition, Outcome = "passed" }]
        };
        quick.Create(quickPath);
        Rejected(() => (push with { Report = quickPath }).RequireCompletion(quick, plan));
        var parallelPath = fixture.Repo.At("parallel.json");
        var parallel = new RegressionReport
        {
            Source = source, Configuration = "Release", Complete = true, FinishedUtc = DateTimeOffset.UtcNow,
            Parallel = true, Invocation = ["--all", "--parallel"],
            Cases = [new() { Id = plan[0].Id, Partition = plan[0].Partition, Outcome = "passed" }]
        };
        parallel.Create(parallelPath);
        Rejected(() => (push with { Report = parallelPath }).RequireCompletion(parallel, plan));
        report.Create(path);
        Rejected(() => push.RequireCompletion(report, plan));
        var original = File.ReadAllBytes(path);
        report.Cases[0].Outcome = "passed";
        report.Complete = true;
        report.FinishedUtc = DateTimeOffset.UtcNow;
        report.Write(path);
        var passed = File.ReadAllBytes(path);
        File.WriteAllBytes(path, original);
        push.RequireCompletion(report, plan);
        Rejected(() => (push with { Tree = head }).RequireCompletion(report, plan));
        Rejected(() => push.RequireCompletion(report, [plan[0] with { Id = "fixture/other" }]));
        report.Cases[0].Outcome = "failed";
        report.Complete = false;
        report.Write(path);
        File.WriteAllBytes(path, passed);
        Rejected(() => push.RequireCompletion(report, plan));
        File.Delete(RegressionReport.GenerationPath(path, report.RunId, report.Generation));
        Rejected(() => push.RequireCompletion(report, plan));

        static void Rejected(Action read)
        {
            try { read(); }
            catch (RegressionSelectionException) { return; }
            throw new InvalidOperationException("Unverified or incomplete push report accepted.");
        }
    }
}
