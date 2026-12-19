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
