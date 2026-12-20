internal sealed record RegressionPlannedCase(RegressionCase Owner, string[] Reasons, string[] RequiredBy, string[] After)
{
    internal string Describe() =>
        $"because={string.Join(',', Reasons)}\trequires={string.Join(',', Owner.Requires)}" +
        $"\trequired-by={string.Join(',', RequiredBy)}\tafter={string.Join(',', After)}" +
        (PlaybackFixture.For(Owner) is { } input ? $"\tinput={input.Key}" : "");
}

internal static class RegressionCaseGraph
{
    // Each child consumes one partition in catalog order. Requiring every edge to point
    // backward in that order proves acyclicity for hard, ordering and mixed paths alike.
    internal static void Validate(IReadOnlyList<RegressionCase> registry)
    {
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in registry)
        {
            if (item is null || string.IsNullOrEmpty(item.Id) || string.IsNullOrEmpty(item.Partition) ||
                !RegressionSelection.IsSafeId(item.Id) || !RegressionSelection.IsSafeId(item.Partition) ||
                item.Run is null || item.Requires.IsDefault || item.After.IsDefault || owners.ContainsKey(item.Id))
                throw new RegressionSelectionException("invalid-registry");
            if (!item.Requires.IsEmpty || !item.After.IsEmpty)
            {
                var predecessors = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in item.Requires.Concat(item.After))
                {
                    if (string.IsNullOrEmpty(id) || !predecessors.Add(id) || !owners.TryGetValue(id, out var partition) ||
                        partition != item.Partition)
                        throw new RegressionSelectionException("invalid-case-dependency");
                }
            }
            owners.Add(item.Id, item.Partition);
        }
    }

    internal static RegressionPlannedCase[] Project(IReadOnlyList<RegressionCase> registry,
        IReadOnlyDictionary<string, HashSet<string>> direct, IReadOnlyCollection<string> partitions)
    {
        Validate(registry);
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var requiredBy = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        // All dependent owners have been visited when their predecessor is reached.
        for (var index = registry.Count - 1; index >= 0; index--)
        {
            var item = registry[index];
            if (partitions.Count != 0 && !partitions.Contains(item.Partition, StringComparer.Ordinal)) continue;
            if (!direct.ContainsKey(item.Id) && !requiredBy.ContainsKey(item.Id)) continue;
            selected.Add(item.Id);
            foreach (var predecessor in item.Requires)
            {
                if (!requiredBy.TryGetValue(predecessor, out var children))
                    requiredBy.Add(predecessor, children = []);
                children.Add(item.Id);
            }
        }

        return registry.Where(item => selected.Contains(item.Id)).Select(item => new RegressionPlannedCase(
            item,
            direct.TryGetValue(item.Id, out var reasons) ? reasons.Order(StringComparer.Ordinal).ToArray() : [],
            requiredBy.TryGetValue(item.Id, out var children) ? children.AsEnumerable().Reverse().ToArray() : [],
            item.After.Where(selected.Contains).ToArray())).ToArray();
    }
}
