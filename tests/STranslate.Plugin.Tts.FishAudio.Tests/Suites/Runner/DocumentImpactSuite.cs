using static TestAssertions;

internal static class DocumentImpactSuite
{
    private const string Decision = "docs/adr/current/DD-046.md";
    private const string Release112 = "repository.contract/release112-metadata-is-complete";
    private const string Translations = "repository.presentation/translated-readmes-match-current-source-and-control-names";

    internal static void Verify()
    {
        var registry = RegressionCatalog.Create();
        LanguageCorpus(registry);
        AddedProviderUpdate(registry);
        RecoverReviewedEdits(registry);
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
        foreach (var readme in DocumentFixture.Overviews.Select(input => input.SourcePath))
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

    private static void RecoverReviewedEdits(IReadOnlyList<RegressionCase> registry)
    {
        const string glossary = "docs/glossary.md";
        const string guide = "docs/references/README.md";
        const string fields = "docs/references/tts-fields.md";
        const string managed = "repository.ci/managed-entrypoints";
        var previous = new RegressionSourceIdentity
        {
            Available = true, Dirty = true, DirtyScopeRecorded = true,
            Commit = new string('b', 40), Tree = new string('c', 40), Fingerprint = new string('a', 64),
            DirtyRuleIds = [RegressionImpact.ScopeVersion, "glossary-prose", "provider-reference-prose"]
        };
        string[] proof = [glossary, guide, fields];
        RegressionImpactSelection Repair(string[]? paths, params RegressionChange[] changes) =>
            RegressionImpact.Recover(registry, previous, new(previous.Commit!, changes), paths);

        var old = new RegressionReport
        {
            Source = previous,
            Cases = [new() { Id = managed, Partition = "core", Outcome = "passed" },
                     new() { Id = Translations, Partition = "core", Outcome = "not-run" }]
        };
        var replay = RegressionSelection.Parse(["--rerun-failed", "previous.json"]);
        foreach (var repair in new[] { Repair(proof), Repair(proof, Edit(glossary)) })
        {
            var plan = RegressionPlan.Create(registry, replay, old, [repair], false);
            AssertEqual(true, !repair.NoTestsSelected && !plan.ConservativeFallback && plan.Cases is [{ Id: Translations }],
                "Editing or reverting reviewed prose preserves unfinished cases without repeating unrelated checks");
        }
        var combined = RegressionPlan.Create(registry, RegressionSelection.Parse(["--case", managed, "--rerun-failed", "previous.json"]),
            old, [Repair(proof, Edit(Decision))], false);
        AssertEqual(true, combined.Cases.Select(item => item.Id).ToHashSet().SetEquals([Translations, Release112, managed]),
            "Recovery includes the final repair, explicit selection and earlier outstanding coverage");
        AssertEqual(true, Repair(proof, Edit("global.json")).ConservativeFallback, "A shared repair still requires every case");

        foreach (var invalid in new string[]?[] { null, [], [glossary], [guide, glossary], [glossary, guide, guide],
            [glossary, "docs/references/MISSING.md"], [glossary, guide, "global.json"] })
            AssertEqual(true, Repair(invalid).ConservativeFallback, "An empty scope requires matching reviewed edits");
        previous.DirtyRuleIds[0] = "impact-v1";
        AssertEqual(true, Repair(proof).ConservativeFallback, "A superseded scope cannot justify an empty repair");
        previous.DirtyRuleIds[0] = RegressionImpact.ScopeVersion;
        old.Cases[1].Outcome = "passed";
        try { RegressionPlan.Create(registry, replay, old, [Repair(proof)], false); }
        catch (RegressionSelectionException error) when (error.Message == "empty-selection") { return; }
        throw new InvalidOperationException("Reviewed edits cannot make an empty replay successful.");
    }

    private static void AddedProviderUpdate(IReadOnlyList<RegressionCase> registry)
    {
        const string note = "docs/references/provider-changes-2026-12-02.md";
        const string reader = "repository.ci/managed-entrypoints";
        var before = new string('a', 40);
        var zero = new string('0', 40);
        RegressionChange Added(string oldId, string newId, string mode = "100644", string path = note) =>
            RegressionChange.Parse(System.Text.Encoding.UTF8.GetBytes($":000000 {mode} {oldId} {newId} A\0{path}\0"), [])!.Single();
        var added = Added(zero, before);
        var batch = new RegressionChanges(before, [Edit("docs/references/README.md"), Edit("docs/references/tts-fields.md"),
            Edit("docs/references/tts-websocket.md"), Edit("docs/references/voices-list.md"), added]);
        var scope = RegressionImpact.SelectChanges(registry, batch);
        AssertEqual(true, !scope.NoTestsSelected && !scope.ConservativeFallback && scope.Ids.SetEquals([reader]),
            "An indexed provider update retains the consumer of new paths");
        var leap = Added(new string('0', 64), new string('c', 64), path: "docs/references/provider-changes-2028-02-29.md");
        AssertEqual(true, RegressionImpact.SelectChanges(registry, new(new string('d', 64), [leap])).Ids.SetEquals([reader]),
            "Recognize a new calendar date with full SHA-256 object IDs");
        var samePath = new RegressionChanges(new string('e', 40), [Edit(note)]);
        AssertEqual(true, RegressionImpact.SelectPushChanges(registry, batch.WithPrevious(samePath)).Ids.SetEquals([reader]),
            "A same-path prose modification on the other comparison cannot waive the addition");
        var remote = new RegressionChanges(new string('b', 40), [Edit(Decision)]);
        AssertEqual(true, RegressionImpact.SelectPushChanges(registry, remote.WithPrevious(batch)).Ids.SetEquals([reader, Release112]),
            "Adding a provider update cannot remove a remote release obligation");
        AssertEqual(true, RegressionImpact.SelectChanges(registry.Where(item => item.Id != reader).ToArray(), batch).ConservativeFallback,
            "A missing tooling reader forces all cases");
        foreach (var other in new[]
        {
            Added(before, before), Added(zero, zero), Added(zero, before, "100755"), Added(zero, before, "120000"),
            new RegressionChange(note, 'A', "000000", "100644"), added with { Status = '?' }, added with { Status = 'D' },
            added with { OldMode = "100644" }, added with { Path = note.Replace("2026-12-02", "2026-02-29") },
            added with { Path = note.Replace("docs/", "DOCS/") }, added with { Path = note.Replace("references/", "references/extra/") },
            added with { Path = "docs/references/new.md" }, added with { Path = "AGENTS.md" }, added with { Path = "global.json" }
        })
        {
            var changed = new RegressionChanges(before, [other]);
            AssertEqual(true, RegressionImpact.SelectPushChanges(registry, batch.WithPrevious(changed)).ConservativeFallback,
                "An addition cannot hide a deletion, alias, unsupported input or unresolved object");
        }
    }

    private static void LanguageCorpus(IReadOnlyList<RegressionCase> registry)
    {
        const string reader = "streaming.text/offline-language-model-recognizes-fixed-corpus";
        var corpus = Edit("docs/evidences/language-detection-2026-12-23/samples.txt");
        var changes = new RegressionChanges(new string('a', 40), [corpus]);
        var prose = new RegressionChanges(new string('b', 40), [Edit("docs/glossary.md")]);
        var previous = new RegressionSourceIdentity
        {
            Available = true, Dirty = true, DirtyScopeRecorded = true, Commit = changes.BaseCommit,
            Tree = new string('c', 40), Fingerprint = new string('d', 64),
            DirtyRuleIds = [RegressionImpact.ScopeVersion, "glossary-prose"]
        };
        foreach (var selection in new[] { RegressionImpact.SelectChanges(registry, changes),
            RegressionImpact.SelectPushChanges(registry, prose.WithPrevious(changes)),
            RegressionImpact.Recover(registry, previous, changes, ["docs/glossary.md"]) })
            AssertEqual(true, selection.Ids.SetEquals([reader]), "The language sample is a runtime input even under docs");
        AssertEqual(true, RegressionImpact.SelectChanges(registry.Where(item => item.Id != reader).ToArray(), changes)
            .ConservativeFallback, "A missing corpus reader cannot exempt the input");
    }

    private static RegressionChange Edit(string path) => new(path, 'M', "100644", "100644");
}
