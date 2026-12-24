// Schedule only the already selected cases. An eligible smoke owner has no
// incoming edges, so moving it earlier cannot precede one of its prerequisites.
// A stable partition also commutes with removing a completed prefix or a block.
internal static class RegressionSchedule
{
    internal static void ValidateOwners(IEnumerable<RegressionCase> items)
    {
        foreach (var item in items.Where(item => item.Smoke))
            if (item.Partition != "core" || !item.Requires.IsEmpty || !item.After.IsEmpty ||
                RegressionFixture.InputsFor(item).Count != 0)
                throw new RegressionSelectionException("invalid-smoke-owner");
    }

    internal static RegressionCase[] Order(RegressionCase[] items, bool smokeFirst)
    {
        if (!smokeFirst) return items;
        ValidateOwners(items);
        return items.OrderByDescending(item => item.Smoke).ToArray();
    }

    // Keep the native partitions intact, including first-use owners. Every native
    // case in a quick plan was added for a reason other than historical speed.
    internal static IEnumerable<string> Partitions(bool quick) => quick
        ? RegressionProcessProtocol.Partitions.OrderBy(name => name == "core")
        : RegressionProcessProtocol.Partitions;

    internal static Dictionary<string, RegressionQuickStage> QuickStages(RegressionPlan plan)
    {
        var stages = plan.Steps.ToDictionary(step => step.Owner.Id, step =>
            step.Owner.Partition != "core" ? RegressionQuickStage.Native :
            step.Reasons.Any(reason => reason is "explicit-selection" or "quick-failed") ? RegressionQuickStage.Focus :
            step.Reasons.Any(reason => reason is "quick-new" or "quick-moved" or "quick-unfinished") ? RegressionQuickStage.Pending :
            RegressionQuickStage.Fast, StringComparer.Ordinal);

        // The graph only admits edges to earlier owners. Propagate priority
        // backwards once, including only order edges present in this plan.
        foreach (var step in plan.Steps.Reverse())
            foreach (var id in step.Owner.Requires.Concat(step.After))
                if (stages[id] > stages[step.Owner.Id]) stages[id] = stages[step.Owner.Id];
        return stages;
    }

    internal static RegressionCase[] QuickOrder(IReadOnlyList<RegressionCase> items,
        IReadOnlyDictionary<string, RegressionQuickStage> stages)
    {
        if (stages.Count != items.Count) throw new InvalidDataException("invalid-quick-schedule");
        foreach (var item in items)
        {
            if (!stages.TryGetValue(item.Id, out var stage) || !Enum.IsDefined(stage) ||
                (item.Partition == "core") == (stage == RegressionQuickStage.Native) ||
                item.Requires.Concat(item.After).Any(id => stages.TryGetValue(id, out var earlier) && earlier > stage))
                throw new InvalidDataException("invalid-quick-schedule");
        }
        return Partitions(true).SelectMany(partition => items.Where(item => item.Partition == partition)
            .OrderBy(item => stages[item.Id])).ToArray();
    }

    internal static Dictionary<string, int> Positions(RegressionCase[] selected)
    {
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var partition in RegressionProcessProtocol.Partitions)
            foreach (var item in Order(selected.Where(item => item.Partition == partition).ToArray(), true))
                positions.Add(item.Id, positions.Count + 1);
        return positions;
    }

    internal static bool Matches(RegressionChildRequest request, RegressionCase[] selected) =>
        selected.All(item => item.Partition == request.Partition) &&
        selected.Select(item => item.Id).SequenceEqual(request.CaseIds, StringComparer.Ordinal);
}

internal enum RegressionQuickStage { Native, Focus, Pending, Fast }
