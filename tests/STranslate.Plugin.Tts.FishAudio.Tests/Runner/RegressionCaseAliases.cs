internal static class RegressionCaseAliases
{
    // Only exact former aggregate IDs expand. Default registration contains leaves.
    private static readonly IReadOnlyDictionary<string, string> Prefixes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["playback.streaming/run-all"] = "playback.streaming/",
        ["cards.like/run-all"] = "cards.like/presentation/",
        ["cards.avatar/run-all"] = "cards.avatar/",
        ["cards.description/run"] = "cards.description/",
        ["input.cursor/run"] = "input.cursor/",
        ["input.settings/run-all"] = "input.settings/native/",
        ["numeric.geometry/compact-numeric-geometry"] = "numeric.geometry/compact/",
        ["cards.ink/run"] = "cards.ink/",
        ["popup.search-adjustment/run-all"] = "popup.search-adjustment/native/",
        ["popup.language-tags/run-all"] = "popup.language-tags/",
        ["preview.search-retention/run-all"] = "preview.search-retention/",
        ["preview.accepted-continuity/run-all"] = "preview.accepted-continuity/",
    };

    private static readonly IReadOnlyDictionary<string, string> Renamed = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["settings.credit/manual-credit-refresh-success-shows-balance-and-latency"] = "settings.credit/manual-credit-refresh-shows-balance-and-success",
        ["repository.presentation/settings-view-removes-api-key-validation-ui-and-uses-latency-bars"] = "repository.presentation/account-validation-card",
        ["repository.contract/package-reference-uses-sdk1015"] = "repository.contract/plugin-sdk-version",
    };

    // These former cases cover specific leaves within a larger suite.
    private static readonly IReadOnlyDictionary<string, string[]> Splits = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["playback.streaming/mp3-truncation-and-oversized-metadata"] =
            ["playback.streaming/mp3-truncated-final-frame", "playback.streaming/mp3-oversized-id3-metadata"],
    };

    internal static bool Contains(string id) => Renamed.ContainsKey(id) || Prefixes.ContainsKey(id) || Splits.ContainsKey(id);

    internal static string[] Resolve(string id, IReadOnlyList<RegressionCase> registry, string unknownCode = "unknown-case")
    {
        if (registry.Any(item => item.Id == id)) return [id];
        if (Renamed.TryGetValue(id, out var current) && registry.Any(item => item.Id == current))
            return [current];
        if (Splits.TryGetValue(id, out var targets))
        {
            if (targets.Any(target => !registry.Any(item => item.Id == target)))
                throw new RegressionSelectionException(unknownCode);
            return [.. targets];
        }
        if (!Prefixes.TryGetValue(id, out var prefix))
            throw new RegressionSelectionException(unknownCode);
        var leaves = registry.Where(item => item.Id != id && item.Id.StartsWith(prefix, StringComparison.Ordinal)).Select(item => item.Id).ToArray();
        if (leaves.Length == 0) throw new RegressionSelectionException("empty-case-alias");
        return leaves;
    }
}
