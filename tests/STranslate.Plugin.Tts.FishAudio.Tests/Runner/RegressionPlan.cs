// Selection is metadata-only. Listing and execution consume the same ordered plan.
internal sealed record RegressionPlan(RegressionPlannedCase[] Steps, bool ConservativeFallback, string[] Reasons, string[] RecommendedGroups)
{
    internal RegressionCase[] Cases { get; } = Steps.Select(step => step.Owner).ToArray();
    internal bool NoTestsSelected => Steps.Length == 0;

    internal static RegressionPlan Create(IReadOnlyList<RegressionCase> registry, RegressionSelection options,
        RegressionReport? previous, IReadOnlyList<RegressionImpactSelection> impacts, bool changedBuild, bool isCi = false,
        RegressionReport? quick = null, RegressionReport? quickFailed = null)
    {
        if ((options.QuickPath is null) != (quick is null) || (options.QuickFailedPath is null) != (quickFailed is null) ||
            quick is not null && (isCi || previous is not null || impacts.Count != 0 || changedBuild))
            throw new RegressionSelectionException("invalid-quick-selection");
        if (isCi && options.Parallel) throw new RegressionSelectionException("invalid-parallel-selection");
        if (isCi && options.SmokeFirst) throw new RegressionSelectionException("invalid-smoke-selection");
        if (changedBuild) impacts = [.. impacts, RegressionImpact.ForBuildChange(registry)];
        var direct = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var id in options.ExplicitIds(registry))
            RegressionImpact.AddReason(direct, id, "explicit-selection");
        var reasons = new List<string>();
        if (options.Groups.Count != 0 || options.Cases.Count != 0) reasons.Add("explicit-selection");
        if (quick is not null)
        {
            RegressionQuick.Include(registry, quick, direct);
            reasons.Add("quick-feedback");
            if (quickFailed is not null)
            {
                if (quickFailed.Cases.All(item => item.Outcome == "passed"))
                    throw new RegressionSelectionException("quick-no-unfinished-cases");
                IncludeUnfinished(quickFailed, "quick-unfinished");
            }
        }
        if (previous is not null) IncludeUnfinished(previous, "replay-incomplete");

        void IncludeUnfinished(RegressionReport report, string reason)
        {
            reasons.Add(reason);
            foreach (var item in report.Cases.Where(item => item.Outcome != "passed"))
                foreach (var id in RegressionCaseAliases.Resolve(item.Id, registry, "replay-case-removed"))
                {
                    RegressionImpact.AddReason(direct, id, reason);
                    if (report == quickFailed && item.Outcome is "failed" or "timed-out")
                        RegressionImpact.AddReason(direct, id, "quick-failed");
                }
        }
        if (options.Partitions.Count != 0) reasons.Add("partition-filter");
        foreach (var impact in impacts)
        {
            foreach (var id in impact.Ids)
                foreach (var reason in impact.ReasonsFor(id))
                    RegressionImpact.AddReason(direct, id, reason);
            reasons.AddRange(impact.RuleIds);
        }
        if (options.Groups.Count == 0 && options.Cases.Count == 0 && !options.Affected && previous is null && quick is null)
        {
            foreach (var item in registry)
                RegressionImpact.AddReason(direct, item.Id, options.All ? "explicit-all" : "default-all");
            reasons.Add("default-all");
        }

        var selected = RegressionCaseGraph.Project(registry, direct, options.Partitions);
        // Only a positive exemption can authorize an empty local affected run. Never turn a
        // partition miss, empty diff, invalid explicit selector or empty replay into success.
        var exempt = !isCi && options.Affected && previous is null && !changedBuild && options.Partitions.Count == 0 &&
            options.Cases.Count == 0 && options.Groups.Count == 0 && impacts is [{ NoTestsSelected: true, ConservativeFallback: false }];
        if (selected.Length == 0 && !exempt) throw new RegressionSelectionException("empty-selection");
        var groups = impacts.SelectMany(impact => impact.RecommendedGroups).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return new(selected, impacts.Any(impact => impact.ConservativeFallback), reasons.ToArray(), groups);
    }
}
