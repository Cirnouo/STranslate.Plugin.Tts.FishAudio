using static TestAssertions;

internal static partial class RegressionProcessSuite
{
    private static readonly string FixtureBase = new('a', 40);
    private static RegressionChange FixtureEdit(PlaybackFixture input) => new(input.SourcePath, 'M', "100644", "100644");

    internal static void FixtureContent(PlaybackFixture input)
    {
        var registry = RegressionCatalog.Create();
        var change = new RegressionChanges(FixtureBase, [FixtureEdit(input)]);
        var selected = RegressionImpact.SelectChanges(registry, change);
        string[] expected = input == PlaybackFixture.Tone ? [Truncated, Backpressure] : [Variable];
        AssertEqual(false, selected.ConservativeFallback, "Recognized bytes with exact readers");
        var plan = RegressionPlan.Create(registry, RegressionSelection.Parse(["--affected"]), null, [selected], false);
        AssertEnumerableEqual(expected, plan.Cases.Select(item => item.Id), "Select the actual readers in catalog order");
        foreach (var step in plan.Steps)
            AssertEqual(input.Key + "-content", step.Reasons.Single(), "Explain only the input consumed");
        AssertEqual(true, RegressionImpact.Select(registry, [input.SourcePath]).ConservativeFallback,
            "The path alone cannot establish a regular edit");
    }

    internal static void FixturePushPair()
    {
        var registry = RegressionCatalog.Create();
        var a = new RegressionChanges(FixtureBase, [FixtureEdit(PlaybackFixture.Tone)]);
        var b = new RegressionChanges(new string('b', 40), [FixtureEdit(PlaybackFixture.Variable)]);
        var empty = new RegressionChanges(FixtureBase, []);
        var joined = RegressionImpact.SelectPushChanges(registry, a.WithPrevious(b));
        AssertEqual(true, joined.Ids.SetEquals([Truncated, Backpressure, Variable]), "Union both comparisons");
        AssertEqual("mp3-tone-content", joined.ReasonsFor(Backpressure).Single(), "Never attribute VBR to tone");
        AssertEqual("mp3-vbr-content", joined.ReasonsFor(Variable).Single(), "Never attribute tone to VBR");
        var duplicate = RegressionImpact.SelectPushChanges(registry, b.WithPrevious(b));
        AssertEqual(Variable, duplicate.Ids.Single(), "Repeated path has one owner");
        AssertEqual(1, duplicate.ReasonsFor(Variable).Count(), "Repeated paths share one explanation");
        foreach (var change in new[] { empty.WithPrevious(a), b.WithPrevious(empty) })
            AssertEqual(true, RegressionImpact.SelectPushChanges(registry, change).ConservativeFallback,
                "An empty comparison retains push protection");
    }

    internal static void FixtureShape()
    {
        var registry = RegressionCatalog.Create();
        var edit = FixtureEdit(PlaybackFixture.Tone);
        foreach (var other in new[]
        {
            edit with { Status = 'A', OldMode = "000000" }, edit with { Status = 'D', NewMode = "000000" },
            edit with { Status = '?' }, edit with { Status = 'T', NewMode = "120000" },
            edit with { NewMode = "100755" }, edit with { OldMode = "100755" },
            edit with { Path = edit.Path.ToUpperInvariant() }, edit with { Path = "unreviewed/" + PlaybackFixture.Tone.FileName },
            edit with { Path = "docs/policies/csharp.md" }, edit with { Path = "global.json" }
        })
            AssertEqual(true, RegressionImpact.SelectChanges(registry, new(FixtureBase, [FixtureEdit(PlaybackFixture.Variable), other]))
                .ConservativeFallback, "Only verified regular fixture edits can narrow this comparison");
    }

    internal static void FixtureOwnerDrift()
    {
        var registry = RegressionCatalog.Create();
        var tone = registry.Single(item => item.Id == Truncated);
        var vbr = registry.Single(item => item.Id == Variable);
        var rest = registry.Where(item => item.Id != Variable).ToArray();
        var edit = new RegressionChanges(FixtureBase, [FixtureEdit(PlaybackFixture.Tone)]);
        // Even a change to the other file requires a complete audited boundary.
        foreach (var candidates in new RegressionCase[][]
        {
            rest, [.. rest, vbr with { Run = tone.Run }], [.. rest, vbr with { Run = () => Task.CompletedTask }],
            [.. rest, vbr with { Partition = "native-input" }], [.. rest, vbr, vbr],
            [.. rest, vbr, tone with { Id = "playback.streaming/extra-reader" }],
            [.. rest, vbr with { Run = tone.Run + vbr.Run }],
            [.. rest, vbr, tone with { Id = "playback.streaming/hidden-reader", Run = tone.Run + new Func<Task>(() => Task.CompletedTask) }]
        })
        {
            var result = RegressionImpact.SelectChanges(candidates, edit);
            AssertEqual(true, result.ConservativeFallback, "Missing, extra, duplicate or rebound reader");
            AssertEqual("unverified-fixture-readers", result.RuleIds.Single(), "Explain the lost registration proof");
        }
    }

    internal static void FixtureRecovery()
    {
        var registry = RegressionCatalog.Create();
        var previous = new RegressionSourceIdentity
        {
            Available = true, Commit = FixtureBase, Dirty = true, DirtyScopeRecorded = true,
            DirtyRuleIds = [RegressionImpact.ScopeVersion, "mp3-tone-content"], DirtyAffectedIds = [Truncated, Backpressure]
        };
        var repair = new RegressionChanges(FixtureBase, [FixtureEdit(PlaybackFixture.Variable)]);
        var impact = RegressionImpact.Recover(registry, previous, repair);
        AssertEqual(true, impact.Ids.SetEquals([Truncated, Backpressure, Variable]), "Dirty scope survives a VBR repair");
        var report = new RegressionReport { Cases = [new() { Id = InlineHeader, Outcome = "not-run" }] };
        var plan = RegressionPlan.Create(registry, RegressionSelection.Parse(["--rerun-failed", "previous.json"]),
            report, [impact], false);
        AssertEqual(true, plan.Cases.Select(item => item.Id).ToHashSet(StringComparer.Ordinal)
            .SetEquals([Truncated, Backpressure, Variable, InlineHeader]), "Recovery also keeps unfinished independent checks");
        previous.DirtyRuleIds[0] = "impact-v14";
        AssertEqual(true, RegressionImpact.Recover(registry, previous, repair).ConservativeFallback, "Invalidate an older scope");
    }
}
