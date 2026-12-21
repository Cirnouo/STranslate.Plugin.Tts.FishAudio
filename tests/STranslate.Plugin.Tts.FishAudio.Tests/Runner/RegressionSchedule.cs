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
