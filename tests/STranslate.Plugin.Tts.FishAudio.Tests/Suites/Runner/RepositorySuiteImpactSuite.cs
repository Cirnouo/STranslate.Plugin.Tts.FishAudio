using static TestAssertions;

internal static class RepositorySuiteImpactSuite
{
    private const string Suites = "tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/";

    internal static void Verify()
    {
        var registry = RegressionCatalog.Create();
        const string folder = Suites + "Repository/";
        const string readme = "repository.presentation/translated-readmes-match-current-source-and-control-names";
        const string tooling = "repository.ci/managed-entrypoints";
        var expected = registry.Where(item => RegressionSelection.MatchesGroup(item.Id, "repository") ||
            RegressionSelection.MatchesGroup(item.Id, "runner")).Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var prose = Edit("docs/glossary.md");
        foreach (var (suite, group) in new[] { ("Architecture", "repository.architecture"),
            ("Presentation", "repository.presentation"), ("Repository", "repository.contract") })
        {
            var change = Edit(folder + suite + "ContractSuite.cs");
            var audit = RepositorySuiteImpact.ForEdit(change);
            var obligations = expected.Where(id => RegressionSelection.MatchesGroup(id, group))
                .Concat([tooling, "runner.contracts/impact", "runner.contracts/catalog", "runner.contracts/repository-suite-impact"])
                .ToHashSet(StringComparer.Ordinal);
            if (suite == "Repository") obligations.UnionWith([readme, "runner.contracts/document-impact"]);
            AssertEqual(true, audit is not null && obligations.SetEquals(audit.RequiredIds), "Track suite registrations and cross-suite readers");
            var changes = new RegressionChanges(new string('a', 40), [change]);
            var previous = new RegressionChanges(new string('b', 40), [prose]);
            foreach (var impact in new[] { RegressionImpact.SelectChanges(registry, changes),
                RegressionImpact.SelectPushChanges(registry, previous.WithPrevious(changes)) })
                AssertEqual(true, !impact.ConservativeFallback && !impact.NoTestsSelected && impact.Ids.SetEquals(expected),
                    "Suite edits retain complete repository and runner groups on both comparisons");
            const string socket = "STranslate.Plugin.Tts.FishAudio/Streaming/FishAudioSocket.cs";
            var mixed = RegressionImpact.SelectChanges(registry, changes with { Files = [change, Edit(socket)] });
            var product = RegressionImpact.Select(registry, [socket]);
            AssertEqual(true, !mixed.ConservativeFallback && mixed.Ids.SetEquals(expected.Union(product.Ids)),
                "Product edits retain their own responsibilities alongside repository contracts");
            foreach (var id in obligations)
                AssertEqual(true, RegressionImpact.SelectChanges(registry.Where(item => item.Id != id).ToArray(),
                    changes).ConservativeFallback, "A sibling contract cannot replace a missing registration or reader");
            foreach (var unknown in new[] { change with { Status = 'D' }, change with { Status = '?' },
                change with { Status = 'A' }, change with { NewMode = "100755" }, Edit(folder + "Nested/" + suite + "ContractSuite.cs"),
                Edit(change.Path.ToLowerInvariant()), Edit(folder + "ManagedBuildSuite.cs"), Edit(folder + "ToolingContractSuite.cs") })
                AssertEqual(true, RegressionImpact.SelectChanges(registry, changes with { Files = [prose, unknown] }).ConservativeFallback,
                    "An unverified suite edit must widen mixed changes");
            AssertEqual(true, RegressionImpact.Select(registry, [change.Path]).ConservativeFallback,
                "A path without Git status cannot establish a regular contract edit");
        }

        static RegressionChange Edit(string path) => new(path, 'M', "100644", "100644");
    }
}
