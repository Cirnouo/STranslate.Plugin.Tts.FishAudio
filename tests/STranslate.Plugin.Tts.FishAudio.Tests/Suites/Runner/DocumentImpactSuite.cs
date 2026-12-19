using static TestAssertions;

internal static class DocumentImpactSuite
{
    private const string Decision = "docs/adr/current/DD-046.md";
    private const string Release112 = "repository.contract/release112-metadata-is-complete";
    private const string Translations = "repository.presentation/translated-readmes-match-current-source-and-control-names";

    internal static void Verify()
    {
        var registry = RegressionCatalog.Create();
        RegressionImpactSelection Select(params RegressionChange[] changes) =>
            RegressionImpact.SelectChanges(registry, new(new string('a', 40), changes));

        var exempt = Select(Edit(".github/CONTRIBUTING.md"), Edit("docs/policies/csharp.md"),
            Edit("docs/specs/settings-and-model-policy.md"), Edit("docs/glossary.md"));
        AssertEqual(true, exempt.NoTestsSelected && exempt.Ids.Count == 0 && exempt.RuleIds.Length == 4,
            "Only a nonempty set of verified document edits is exempt");
        AssertEqual(true, Select(Edit("AGENTS.md")).NoTestsSelected, "Contributor instruction prose has no regression reader");
        foreach (var name in new[] { "README", "audio-formats", "engine-catalog", "preview-assets", "provider-changes-2026-12-02",
            "tts-fields", "tts-http", "tts-websocket", "voices-detail", "voices-list", "wallet-credit" })
        {
            var file = Edit($"docs/references/{name}.md");
            AssertEqual(true, Select(file).NoTestsSelected, "Reviewed provider prose can qualify for a local exemption");
            AssertEqual(true, Select(file, Edit(Decision)).Ids.SetEquals([Release112]), "Keep release obligations");
            AssertEqual(true, Select(file with { Status = '?' }).ConservativeFallback, "Untracked references remain unresolved");
        }
        foreach (var path in new[] { "docs/AGENTS.md", "agents.md", "docs/references/readme.md",
            "docs/references/unreviewed.md", "docs/references/archive/tts-http.md", "docs/evidences/tts-http.md" })
            AssertEqual(false, Select(Edit(path)).NoTestsSelected, "Review applies only to exact document paths");
        var affected = RegressionSelection.Parse(["--affected"]);
        AssertEqual(true, RegressionPlan.Create(registry, affected, null, [exempt], false).NoTestsSelected,
            "The affected-only invocation can consume an exemption");
        AssertEqual(false, Select().NoTestsSelected, "An empty diff is not a reviewed change");
        AssertEqual(true, Select(Edit("docs/glossary.md"), Edit(Decision)).Ids.SetEquals([Release112]),
            "A prose exemption cannot remove another document's contract");
        AssertEqual(true, Select(Edit("docs/glossary.md"), Edit("unknown-input")).ConservativeFallback,
            "Unclassified inputs cannot be hidden by an exemption");
        AssertEqual(false, Select(Edit("DOCS/glossary.md")).NoTestsSelected, "An alias by case is not approved");
        AssertEqual(true, Select(Edit("docs/glossary.md") with { Status = '?' }).ConservativeFallback,
            "An untracked file with a reviewed name cannot waive coverage");
        var pending = new RegressionReport { Cases = [new() { Id = Release112, Partition = "core", Outcome = "not-run" }] };
        var replay = RegressionPlan.Create(registry, affected, pending, [exempt], false);
        AssertEqual(true, replay.Cases is [{ Id: Release112 }], "Unfinished work survives exempt document changes");
        var explicitSelection = RegressionSelection.Parse(["--affected", "--case", Release112]);
        AssertEqual(true, RegressionPlan.Create(registry, explicitSelection, null, [exempt], false).Cases is [{ Id: Release112 }],
            "Explicit cases are never waived");
        RejectEmpty(affected, Select());
        RejectEmpty(affected, exempt, isCi: true);
        RejectEmpty(RegressionSelection.Parse(["--affected", "--partition", "core"]), exempt);
        void RejectEmpty(RegressionSelection options, RegressionImpactSelection impact, bool isCi = false)
        {
            try { RegressionPlan.Create(registry, options, null, [impact], false, isCi); }
            catch (RegressionSelectionException error) when (error.Message == "empty-selection") { return; }
            throw new InvalidOperationException("CI, empty diffs and partition filters cannot use an exemption.");
        }

        var decision = Select(Edit(Decision));
        AssertEqual(true, decision.Ids.SetEquals([Release112]), "The current DD-046 edit selects its exact metadata reader");
        var history = Select(Edit("CHANGELOG.md"), Edit(Decision));
        AssertEqual(true, history.Ids.SetEquals([Release112, "repository.contract/release111-metadata-is-complete",
            "repository.contract/release110-metadata-is-complete"]), "History retains every release consumer once");
        foreach (var readme in RepositoryContractSuite.ProjectReadmePaths)
            AssertEqual(true, Select(Edit(readme)).Ids.SetEquals([Translations, "repository.contract/release-build-uses-single-release-switch"]),
                "Each project overview has build and presentation consumers");
        AssertEqual(true, Select(Edit("docs/user-guide/README.ko.md")).Ids.SetEquals([Translations]),
            "The localized guide is read by presentation assertions");
        var incomplete = registry.Where(item => item.Id != Release112).ToArray();
        AssertEqual(true, RegressionImpact.SelectChanges(incomplete, new(new string('a', 40), [Edit(Decision), Edit("README.md")])).ConservativeFallback,
            "An unrelated document reader cannot mask a stale mapping");
        AssertEqual(true, Select(Edit("docs/not-reviewed.md")).Ids.SetEquals(registry.Where(item =>
            item.Id.StartsWith("repository.", StringComparison.Ordinal)).Select(item => item.Id)),
            "Unreviewed prose keeps the repository group");
        foreach (var file in new[] { Edit(Decision) with { Status = 'D' }, Edit(Decision) with { Status = 'A' },
            Edit(Decision) with { Status = '?' }, Edit(Decision) with { NewMode = "120000" }, Edit("global.json") })
            AssertEqual(true, Select(Edit("README.md"), file).ConservativeFallback, "Structural or shared changes prevent narrowing");
    }

    private static RegressionChange Edit(string path) => new(path, 'M', "100644", "100644");
}
