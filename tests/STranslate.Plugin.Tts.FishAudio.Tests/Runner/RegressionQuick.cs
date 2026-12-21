// Historical durations are a local feedback hint only. No past outcome counts as a current pass.
internal static class RegressionQuick
{
    private const long FastMilliseconds = 250;

    internal static void Include(IReadOnlyList<RegressionCase> registry, RegressionReport baseline,
        Dictionary<string, HashSet<string>> direct)
    {
        ValidateBaseline(baseline);
        var prior = baseline.Cases.ToDictionary(row => row.Id, StringComparer.Ordinal);
        foreach (var item in registry)
        {
            if (!prior.TryGetValue(item.Id, out var row))
                RegressionImpact.AddReason(direct, item.Id, "quick-new");
            else if (item.Partition != row.Partition)
                RegressionImpact.AddReason(direct, item.Id, "quick-moved");
            else if (item.Partition == "core" && row.ElapsedMilliseconds < FastMilliseconds)
                RegressionImpact.AddReason(direct, item.Id, "quick-fast");
        }
    }

    // Complete alone also describes a successful subset. Accept only the runner's
    // full invocations, including the unfiltered conservative path of a push check.
    private static void ValidateBaseline(RegressionReport baseline)
    {
        if (!baseline.Complete || baseline.FinishedUtc is null || baseline.Ci is not null ||
            baseline.QuickBaselineId is not null || baseline.PreviousRunId is not null ||
            baseline.SmokeIds is not null || baseline.Configuration != "Release" || baseline.Sdk != RegressionReport.BuildMetadata("RegressionBuildSdk") ||
            baseline.Cases.Count == 0 || baseline.Cases.Any(row => row.Outcome != "passed" ||
                row.ElapsedMilliseconds < 0 || row.InputBlock is not null || row.BlockedBy is not null ||
                !RegressionProcessProtocol.Partitions.Contains(row.Partition, StringComparer.Ordinal)) ||
            !FullInvocation(baseline))
            throw new RegressionSelectionException("quick-needs-full-release-report");
    }

    private static bool FullInvocation(RegressionReport baseline)
    {
        if (baseline.Invocation is null) return false;
        var args = baseline.Invocation;
        var affected = false;
        var all = false;
        var hasBase = false;
        var results = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--affected" when !affected: affected = true; break;
                case "--all" when !all: all = true; break;
                case "--base" when !hasBase && i + 1 < args.Length && args[i + 1] == "<ref>": hasBase = true; i++; break;
                case "--results" when !results && i + 1 < args.Length && args[i + 1] == "<results>": results = true; i++; break;
                default: return false;
            }
        }
        return affected
            ? !all && baseline.ConservativeAffectedFallback && baseline.RecommendedGroups is ["all"]
            : !hasBase && baseline.SelectionReasons is ["default-all"];
    }
}
