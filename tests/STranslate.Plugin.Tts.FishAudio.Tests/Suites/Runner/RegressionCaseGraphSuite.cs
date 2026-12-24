using static TestAssertions;

internal static class RegressionCaseGraphSuite
{
    private static RegressionCase Case(string id, string partition = "core") =>
        new(id, partition, () => throw new InvalidOperationException("Planning ran an owner"));

    internal static void Selection()
    {
        var registry = RegressionCatalog.Create();
        var search = RegressionCaseAliases.Resolve("popup.search-adjustment/run-all", registry);
        const string keyboard = "popup.keyboard-state/run";
        var alone = Select(registry, keyboard);
        AssertEqual(true, alone is [{ Owner.Id: keyboard, After.Length: 0 }], "Keyboard does not depend on Search success");
        var together = Select(registry, keyboard, search[12]);
        AssertEqual(true, together.Length == 2 && together[0].Owner.Id == search[12] &&
            together[1].After.SequenceEqual([search[12]]), "Only co-selected Search owners precede keyboard first use");
        var all = Select(registry, [keyboard, .. search]);
        AssertEqual(true, all.Length == 61 && all[^1].After.SequenceEqual(search),
            "All native Search contexts are ordered when selected");
        var inkOwners = RegressionCaseAliases.Resolve("cards.ink/run", registry);
        var ink = inkOwners[0];
        AssertEqual(true, Select(registry, inkOwners[1]) is [{ After.Length: 0 }] &&
            Select(registry, inkOwners[1], ink)[1].After.SequenceEqual([ink]),
            "Only co-selected ink contexts follow the captured fractional DPI case");
        var compact = RegressionCaseAliases.Resolve("numeric.geometry/compact-numeric-geometry", registry)[0];
        var subset = Select(registry, "input.clear/run", compact, ink);
        AssertEqual(true, subset.Length == 3 && subset[1].After.SequenceEqual([ink]) &&
            subset[2].After.SequenceEqual([ink, compact]), "Omitting the glyph check retains other first-use constraints");

        RegressionCase[] graph =
        [
            Case("root"),
            Case("sibling") with { After = ["root"] },
            Case("left") with { Requires = ["root"] },
            Case("right") with { Requires = ["root"] },
            Case("finish") with { Requires = ["left", "right"], After = ["sibling"] },
            Case("unrelated", "native-input")
        ];
        var plan = Select(graph, "finish", "right");
        AssertEqual(true, plan.Select(step => step.Owner.Id).SequenceEqual(["root", "left", "right", "finish"]),
            "Required owners close transitively and run once in catalog order");
        AssertEqual(true, plan[0].RequiredBy.SequenceEqual(["left", "right"]) && plan[0].Reasons.Length == 0 &&
            plan[2].RequiredBy.SequenceEqual(["finish"]) && plan[2].Reasons.SequenceEqual(["explicit-selection"]),
            "Shared prerequisites retain direct and transitive explanations separately");
        AssertEqual(true, plan[3].After.Length == 0, "Order constraints never add a sibling");
        var filtered = RegressionCaseGraph.Project(graph, Roots("finish", "unrelated"), ["native-input"]);
        AssertEqual(true, filtered is [{ Owner.Id: "unrelated" }], "A filtered direct case cannot leak prerequisites");
    }

    internal static void Explanations()
    {
        RegressionCase[] registry =
        [
            Case("checks/setup"),
            Case("checks/a") with { Requires = ["checks/setup"] },
            Case("checks/b") with { After = ["checks/a"] },
            Case("other/c")
        ];
        var impact = RegressionImpact.Resolve(registry,
        [
            new("first-reader", [], ["checks/a"]),
            new("second-reader", ["checks/b"], ["other/c"]),
            new("ignored-document", [], [], Exempt: true)
        ]);
        var pending = new RegressionReport { Cases = [new() { Id = "checks/b", Outcome = "failed" }] };
        var options = RegressionSelection.Parse(["--list", "--explain", "--case", "checks/a", "--affected"]);
        var plan = RegressionPlan.Create(registry, options, pending, [impact], false);
        AssertEqual(true, options.List && options.Explain && plan.Cases.SequenceEqual(registry),
            "Explain uses the same closed selection as execution");
        AssertEqual("because=\trequires=\trequired-by=checks/a\tafter=", plan.Steps[0].Describe(),
            "A prerequisite names the owner that pulled it into the plan");
        AssertEqual("because=explicit-selection,first-reader\trequires=checks/setup\trequired-by=\tafter=",
            plan.Steps[1].Describe(), "An exact leaf sees only its own reasons");
        AssertEqual("because=replay-incomplete,second-reader\trequires=\trequired-by=\tafter=checks/a",
            plan.Steps[2].Describe(), "An ordered leaf retains replay and group provenance");
        AssertEqual(true, plan.Steps[3].Reasons.SequenceEqual(["second-reader"]),
            "A positive exemption cannot explain a sibling case");
        var fallback = RegressionImpact.Resolve(registry, [new("unknown-input", [], [])]);
        var broad = RegressionPlan.Create(registry, RegressionSelection.Parse(["--affected"]), null, [fallback], false);
        AssertEqual(true, broad.Steps.All(item => item.Reasons.SequenceEqual(["conservative-fallback", "unknown-input"])),
            "Every expanded leaf explains the reason for full coverage");

        var rebuild = RegressionPlan.Create(registry, RegressionSelection.Parse(["--rerun-failed", "old.json"]),
            new RegressionReport(), [], changedBuild: true);
        AssertEqual(true, rebuild.ConservativeFallback && rebuild.Cases.Length == registry.Length &&
            rebuild.Steps.All(item => item.Reasons.SequenceEqual(["build-configuration-or-sdk-changed", "conservative-fallback"])) &&
            !rebuild.Reasons.Contains("source-unavailable-or-changed"),
            "A build-only change explains every leaf without blaming the unchanged source");

        try { RegressionSelection.Parse(["--explain", "--all"]); }
        catch (RegressionSelectionException error) when (error.Message == "explain-without-list") { return; }
        throw new InvalidOperationException("Explain alone could launch regressions");
    }

    internal static void InvalidRelations()
    {
        var a = Case("a");
        var b = Case("b");
        Reject([a, a], "invalid-registry");
        Reject([a, b with { After = ["missing"] }]);
        Reject([a, b with { Requires = ["A"] }]);
        Reject([a, b with { Requires = ["a", "a"] }]);
        Reject([a, b with { After = ["a"], Requires = ["a"] }]);
        Reject([a, b with { Requires = ["b"] }]);
        Reject([a with { Requires = ["b"] }, b]);
        Reject([a with { After = ["b"] }, b with { After = ["a"] }]);
        Reject([a with { Requires = ["b"] }, b with { Requires = ["a"] }]);
        Reject([a with { Requires = ["b"] }, b with { After = ["a"] }]);
        Reject([a, b with { Partition = "native-settings", Requires = ["a"] }]);
        Reject([a, b with { Partition = "native-input", After = ["a"] }]);

        static void Reject(RegressionCase[] graph, string expected = "invalid-case-dependency")
        {
            try { Select(graph, "a"); }
            catch (RegressionSelectionException error) when (error.Message == expected) { return; }
            throw new InvalidOperationException("An invalid relation was accepted");
        }
    }

    private static RegressionPlannedCase[] Select(IReadOnlyList<RegressionCase> graph, params string[] ids) =>
        RegressionCaseGraph.Project(graph, Roots(ids), []);

    private static Dictionary<string, HashSet<string>> Roots(params string[] ids) =>
        ids.ToDictionary(id => id, _ => new HashSet<string>(StringComparer.Ordinal) { "explicit-selection" }, StringComparer.Ordinal);
}
