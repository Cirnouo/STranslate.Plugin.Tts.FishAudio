// Selection is metadata-only. Listing and execution consume the same ordered plan.
internal sealed record RegressionPlan(RegressionCase[] Cases, bool ConservativeFallback, string[] Reasons, string[] RecommendedGroups)
{
    internal bool NoTestsSelected => Cases.Length == 0;

    internal static RegressionPlan Create(IReadOnlyList<RegressionCase> registry, RegressionSelection options,
        RegressionReport? previous, IReadOnlyList<RegressionImpactSelection> impacts, bool changedBuild, bool isCi = false)
    {
        var ids = options.ExplicitIds(registry);
        var reasons = new List<string>();
        if (options.Groups.Count != 0 || options.Cases.Count != 0) reasons.Add("explicit-selection");
        if (previous is not null)
        {
            reasons.Add("replay-incomplete");
            foreach (var item in previous.Cases.Where(item => item.Outcome != "passed"))
                ids.UnionWith(RegressionCaseAliases.Resolve(item.Id, registry, "replay-case-removed"));
        }
        if (options.Partitions.Count != 0) reasons.Add("partition-filter");
        foreach (var impact in impacts)
        {
            ids.UnionWith(impact.Ids);
            reasons.AddRange(impact.RuleIds);
        }
        if (changedBuild) reasons.Add("build-configuration-or-sdk-changed");
        if (options.Groups.Count == 0 && options.Cases.Count == 0 && !options.Affected && previous is null)
        {
            ids.UnionWith(registry.Select(item => item.Id));
            reasons.Add("default-all");
        }

        var selected = registry.Where(item => ids.Contains(item.Id) &&
            (options.Partitions.Count == 0 || options.Partitions.Contains(item.Partition, StringComparer.Ordinal))).ToArray();
        // Only a positive exemption can authorize an empty local affected run. Never turn a
        // partition miss, empty diff, invalid explicit selector or empty replay into success.
        var exempt = !isCi && options.Affected && previous is null && !changedBuild && options.Partitions.Count == 0 &&
            options.Cases.Count == 0 && options.Groups.Count == 0 && impacts is [{ NoTestsSelected: true, ConservativeFallback: false }];
        if (selected.Length == 0 && !exempt) throw new RegressionSelectionException("empty-selection");
        var groups = impacts.SelectMany(impact => impact.RecommendedGroups).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return new(selected, impacts.Any(impact => impact.ConservativeFallback), reasons.ToArray(), groups);
    }
}
