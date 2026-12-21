using System.Text;
using static TestAssertions;

internal static class DocumentMembershipSuite
{
    private const string Managed = "repository.ci/managed-entrypoints";
    private const string Release = "repository.contract/release-build-uses-single-release-switch";
    private const string Translations = "repository.presentation/translated-readmes-match-current-source-and-control-names";
    private const string NewPath = "docs/future-format.unknown";
    private const string Overview = "docs/README.zh-TW.md";
    private const string Legacy = ".github/README.zh-TW.md";
    private static readonly string Commit = new('a', 40);

    internal static void NewFormats()
    {
        foreach (var path in new[] { NewPath, "docs/notes_2026.md", "docs/new.note", "docs/glossary.md" })
        {
            Exact(Select(Change(path, true)), Managed);
            Exact(Select(Change(path, false, 64)), Managed);
        }
    }

    internal static void Images()
    {
        Exact(Select(Change("docs/assets/icon.svg", false)), Managed);
        foreach (var locale in new[] { "en", "ja", "ko", "ru", "tr", "zh-CN", "zh-TW" })
        {
            var folder = $"docs/assets/{locale}/";
            Exact(Select(Change(folder + "voices-dark.png", true)), Managed);
            Exact(Select(Change(folder + "voices.svg", false)), Managed);
        }
    }

    internal static void Readmes()
    {
        foreach (var path in RepositoryContractSuite.ProjectReadmePaths.Where(path => path.StartsWith("docs/", StringComparison.Ordinal)))
        {
            Exact(Select(Change(path, true)), Managed, Release, Translations);
            Exact(Select(Change(path, false)), Managed, Release, Translations);
        }
        foreach (var locale in new[] { "en", "ja", "ko", "zh-TW" })
            Exact(Select(Change($".github/README.{locale}.md", false)), Managed, Release, Translations);
    }

    internal static void Guides()
    {
        foreach (var name in PresentationContractSuite.GuideLocales.Keys)
        {
            var path = "docs/user-guide/" + name;
            Exact(Select(Change(path, true)), Managed, Translations);
            Exact(Select(Change(path, false)), Managed, Translations);
        }
    }

    internal static void InvalidObjects()
    {
        var removed = Change(NewPath, false);
        var zero = new string('0', 40);
        foreach (var file in new[]
        {
            new RegressionChange(NewPath, 'D', "100644", "000000"),
            Parse(NewPath, $":100644 000000 {zero} {zero} D"),
            Parse(NewPath, $":100644 000000 {Commit} {Commit} D"),
            Parse(NewPath, $":000000 100644 {zero} {zero} A"),
            removed with { OldMode = "100755" }, removed with { OldMode = "120000" },
            removed with { NewMode = "100644" }, removed with { Status = '?' },
            removed with { Status = 'A', OldMode = "000000", NewMode = "100644" }
        })
            AssertEqual(true, Select(file).ConservativeFallback, "Require the complete change record");
    }

    internal static void UnknownRoles()
    {
        foreach (var path in new[] { "DOCS/new.md", "docs/../new.md", "docs/.input", "docs/x:stream.md", "docs/NUL.md",
            "docs/com2.note", "docs/INPUT~1.md", "docs/AGENTS.md", "docs/Page.xaml", "docs/new.cs",
            "docs/file.md ", "docs/README.ZH-TW.md", "docs/assets/en/../new.png", "docs/assets/en/voices.txt",
            "docs/assets/de/voices.svg", "docs/evidences/new.md", "docs/references/new.md", "docs/new.csproj",
            "docs/build.Props", "docs/build.targets", "docs/global.json", "docs/mise.toml", "global.json" })
        {
            AssertEqual(true, Select(Change(path, true)).ConservativeFallback, "Unproven addition");
            AssertEqual(true, Select(Change(path, false)).ConservativeFallback, "Unproven removal");
        }
        AssertEqual(true, Select(Change(Legacy, true)).ConservativeFallback, "Retired location only applies to removals");
    }

    internal static void PushPair()
    {
        var registry = RegressionCatalog.Create();
        var added = new RegressionChanges(Commit, [Change(NewPath, true)]);
        var removed = new RegressionChanges(new string('b', 40), [Change(Legacy, false)]);
        foreach (var pair in new[] { added.WithPrevious(removed), removed.WithPrevious(added) })
        {
            var result = RegressionImpact.SelectPushChanges(registry, pair);
            Exact(result, Managed, Release, Translations);
            AssertEqual(false, result.ReasonsFor(Translations).Contains("document-membership"),
                "An unrelated name does not explain a translated README check");
            foreach (var id in result.Ids)
                AssertEqual(true, RegressionImpact.SelectPushChanges(registry.Where(item => item.Id != id).ToArray(), pair)
                    .ConservativeFallback, "Require every reader from both comparisons");
        }
        Exact(Select(Change(Overview, false), Change(NewPath, true)), Managed, Release, Translations);
        AssertEqual(true, Select(Change(NewPath, true), new("global.json", 'M', "100644", "100644")).ConservativeFallback,
            "A known membership change cannot conceal a shared input");
    }

    internal static void AmbiguousNames()
    {
        var registry = RegressionCatalog.Create();
        var original = new RegressionChanges(Commit, [Change(NewPath, true)]);
        var alias = new RegressionChanges(new string('b', 40), [Change("docs/Future-format.unknown", false)]);
        AssertEqual(true, RegressionImpact.SelectPushChanges(registry, original.WithPrevious(alias)).ConservativeFallback,
            "Do not collapse alternative spellings across push comparisons");
        Exact(RegressionImpact.SelectPushChanges(registry, original.WithPrevious(original)), Managed);
        var removed = new RegressionChanges(Commit, [Change("docs/glossary.md", false)]);
        var prose = new RegressionChanges(new string('c', 40), [new("docs/glossary.md", 'M', "100644", "100644")]);
        Exact(RegressionImpact.SelectPushChanges(registry, prose.WithPrevious(removed)), Managed);
    }

    internal static void Bindings()
    {
        var blob = new RegressionTreeEntry("100644", Commit);
        var other = new RegressionTreeEntry("100644", new string('b', 40));
        var tree = RegressionTree.Parse(Commit, other.ObjectId, []);
        var manifest = BindingManifest.Create(tree, Commit, "Release", "10.0.405", new string('c', 64), RegressionCatalog.Create());
        var evidence = new BindingEvidence(new string('d', 64), "recorded", manifest);
        foreach (var path in RepositoryContractSuite.ProjectReadmePaths)
            Verify(path, Release, Translations);
        foreach (var name in PresentationContractSuite.GuideLocales.Keys)
            Verify("docs/user-guide/" + name, Translations);
        Verify(Legacy);

        void Verify(string path, params string[] ids)
        {
            foreach (var change in new RegressionTreeChange[] { new(path, blob, null), new(path, null, other), new(path, blob, other) })
            {
                var map = new Dictionary<string, RegressionTreeChange>(StringComparer.Ordinal) { [path] = change };
                var matched = SelectionComparison.MatchPaths(evidence, map);
                AssertEnumerableEqual(ids, matched.Select(row => row.CaseId), "Replay only declared readers of this path");
                var readers = RegressionInputObservation.Readers(change).Where(row => row.Read == RegressionInputObservation.DocumentRead);
                AssertEnumerableEqual(ids, readers.Select(reader => reader.CaseId), "The current reader set agrees with its export");
            }
            var unchanged = new RegressionTreeChange(path, blob, blob);
            AssertEqual(false, RegressionInputObservation.Readers(unchanged).Any(), "The same blob is not a content change");
        }
    }

    private static RegressionChange Change(string path, bool add, int length = 40)
    {
        var blob = new string('b', length);
        var zero = new string('0', length);
        return Parse(path, add ? $":000000 100644 {zero} {blob} A" : $":100644 000000 {blob} {zero} D");
    }

    private static RegressionChange Parse(string path, string header) =>
        RegressionChange.Parse(Encoding.UTF8.GetBytes($"{header}\0{path}\0"), [])!.Single();

    private static RegressionImpactSelection Select(params RegressionChange[] files) =>
        RegressionImpact.SelectChanges(RegressionCatalog.Create(), new(Commit, files));

    private static void Exact(RegressionImpactSelection scope, params string[] ids) =>
        AssertEqual(true, !scope.NoTestsSelected && !scope.ConservativeFallback && scope.Ids.SetEquals(ids),
            "Keep only the consumers of the changed paths");
}
