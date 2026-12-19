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
}
