internal sealed record RegressionImpactSelection(HashSet<string> Ids, bool ConservativeFallback, string[] RuleIds, string[] RecommendedGroups,
    bool NoTestsSelected = false)
{
    // Keep reasons attached to their own leaves. The aggregate rule list also contains
    // exemptions and obligations for other IDs, which must not be attributed to this one.
    internal Dictionary<string, HashSet<string>> CaseRules { get; init; } = new(StringComparer.Ordinal);

    internal IEnumerable<string> ReasonsFor(string id)
    {
        if (ConservativeFallback)
        {
            yield return "conservative-fallback";
            // All() records the cause first. Recovery can append additional obligations.
            if (RuleIds.Length > 0) yield return RuleIds[0];
        }
        if (CaseRules.TryGetValue(id, out var rules))
        {
            foreach (var rule in rules) yield return rule;
        }
        else if (!ConservativeFallback) yield return RuleIds.Length == 1 ? RuleIds[0] : "affected";
    }
}

internal static class RegressionImpact
{
    internal const string ScopeVersion = "impact-v21";

    internal static RegressionImpactSelection SelectPushChanges(IReadOnlyList<RegressionCase> registry, RegressionChanges? changes) =>
        changes is { Files.Length: 0 } ? All(registry, "empty-push-comparison") :
        changes?.Files.Any(file => file.Status == '?') == true ? All(registry, "untracked-push-input") :
        SelectChanges(registry, changes);

    internal static RegressionImpactSelection SelectChanges(IReadOnlyList<RegressionCase> registry, RegressionChanges? changes)
    {
        if (changes is null) return All(registry, "source-unavailable-or-changed");
        if (PlaybackFixtureReaders.ForContentEdits(registry, changes.Files) is { } fixtures) return Resolve(registry, fixtures);
        // Keep both comparisons, but never grant membership-based narrowing
        // to alternate spellings of the same Windows path.
        if (changes.Files.Any(file => file.IsRegularAddition || file.IsRegularDeletion || file.HasLocalProof))
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in changes.Files.Select(file => file.Path).Distinct(StringComparer.Ordinal))
                if (!names.Add(path)) return All(registry, "ambiguous-path-spelling");
        }
        var dependencies = new List<RegressionDependency>();
        foreach (var file in changes.Files)
        {
            if (!file.IsRegularEdit)
            {
                if (DocumentImpact.ForMembershipChange(file) is not { } membership) return All(registry, "file-identity-changed");
                dependencies.Add(membership);
                continue;
            }
            dependencies.Add(file.Path == ManifestImpact.FileName
                ? file.Content == RegressionContent.ManifestVersion
                    ? new RegressionDependency("manifest-version", [], ["repository.contract/manifest-version"])
                    : new RegressionDependency("manifest-change-unresolved", [], [])
                : LanguageImpact.ForEdit(file) ?? DocumentImpact.ForEdit(file.Path) ??
                  RepositorySuiteImpact.ForEdit(file) ?? RegressionDependency.Analyze(file.Path));
        }
        return Resolve(registry, dependencies);
    }

    internal static RegressionImpactSelection Select(IReadOnlyList<RegressionCase> registry, IReadOnlyList<string>? changedPaths)
    {
        if (changedPaths is null) return All(registry, "source-unavailable-or-changed");
        var dependencies = changedPaths.Select(path => RegressionDependency.Analyze(path.Replace('\\', '/')));
        return Resolve(registry, dependencies);
    }

    internal static RegressionImpactSelection Resolve(IReadOnlyList<RegressionCase> registry, IEnumerable<RegressionDependency> dependencies)
    {
        var ruleIds = new HashSet<string>(StringComparer.Ordinal);
        var groups = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var assignments = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var groupRules = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var nativeViews = false;
        foreach (var dependency in dependencies)
        {
            if (!dependency.Exempt && dependency.Groups.Length == 0 && dependency.RequiredIds.Length == 0)
                return All(registry, dependency.Rule);
            nativeViews |= dependency.RequiresNativeViews;
            foreach (var group in dependency.Groups)
                AddReason(groupRules, group, dependency.Rule);
            foreach (var id in dependency.RequiredIds)
                AddReason(assignments, id, dependency.Rule);
            groups.UnionWith(dependency.Groups);
            ids.UnionWith(dependency.RequiredIds);
            ruleIds.Add(dependency.Rule);
        }

        // Validate each obligation independently. A sibling group or a source reader cannot mask a stale mapping.
        if (!ids.IsSubsetOf(registry.Select(item => item.Id))) return All(registry, "unmatched-required-case");
        if ((ids.Contains(DocumentFixtureCase.Release) || ids.Contains(DocumentFixtureCase.Translations)) &&
            !DocumentFixtureCase.Matches(registry)) return All(registry, "unresolved-document-readers");
        if (nativeViews)
        {
            foreach (var partition in RegressionProcessProtocol.Partitions.Where(name => name != "core"))
            {
                var matches = registry.Where(item => item.Partition == partition).ToArray();
                if (matches.Length == 0) return All(registry, "unmatched-view-partition");
                foreach (var item in matches)
                    AddReason(assignments, item.Id, "compiled-settings-view");
                ids.UnionWith(matches.Select(item => item.Id));
            }
            ruleIds.Add("compiled-settings-view");
        }
        var exactGroups = ids.Select(id => id.Split('/')[0]).ToArray();
        foreach (var group in groups)
        {
            var matches = registry.Where(item => RegressionSelection.MatchesGroup(item.Id, group)).ToArray();
            if (matches.Length == 0) return All(registry, "unmatched-rule-category");
            foreach (var item in matches)
                foreach (var rule in groupRules[group])
                    AddReason(assignments, item.Id, rule);
            ids.UnionWith(matches.Select(item => item.Id));
        }
        groups.UnionWith(exactGroups);
        return new(ids, false, ruleIds.Order(StringComparer.Ordinal).ToArray(), groups.Order(StringComparer.Ordinal).ToArray(),
            NoTestsSelected: ids.Count == 0 && ruleIds.Count != 0) { CaseRules = assignments };
    }

    internal static RegressionImpactSelection Recover(IReadOnlyList<RegressionCase> registry, RegressionSourceIdentity previous,
        RegressionChanges? changes, string[]? verifiedDocumentEdits = null)
    {
        if (!previous.Available || changes is null || previous.Commit != changes.BaseCommit) return All(registry, "previous-source-baseline-unavailable");
        if (!previous.Dirty && !RegressionSource.HasConsistentCleanIdentity(previous))
            return All(registry, "previous-clean-identity-inconsistent");
        var current = SelectChanges(registry, changes);
        if (!previous.Dirty) return current;
        if (!previous.DirtyScopeRecorded || previous.DirtyRuleIds is not [ScopeVersion, ..])
            return All(registry, "previous-dirty-scope-unavailable");
        if (DocumentImpact.MatchesEmptyScope(previous, verifiedDocumentEdits))
            return current with { NoTestsSelected = false, RuleIds = [.. current.RuleIds, "previous-reviewed-documents"] };
        if (previous.DirtyAffectedIds is not { Length: > 0 } ||
            previous.DirtyAffectedIds.Any(id => !registry.Any(item => item.Id == id)))
            return All(registry, "previous-dirty-scope-unavailable");
        foreach (var id in previous.DirtyAffectedIds)
            AddReason(current.CaseRules, id, "previous-dirty-scope");
        current.Ids.UnionWith(previous.DirtyAffectedIds);
        // Derive displayed groups from current registered IDs, never from untrusted report prose.
        var previousGroups = previous.DirtyAffectedIds.Select(id => id.Split('/')[0]);
        return current with
        {
            NoTestsSelected = false,
            RuleIds = [.. current.RuleIds, "previous-dirty-scope"],
            RecommendedGroups = current.RecommendedGroups.Concat(previousGroups).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
        };
    }

    internal static void AddReason(Dictionary<string, HashSet<string>> reasons, string id, string reason)
    {
        if (!reasons.TryGetValue(id, out var labels))
            reasons.Add(id, labels = new(StringComparer.Ordinal));
        labels.Add(reason);
    }

    internal static RegressionImpactSelection ForBuildChange(IReadOnlyList<RegressionCase> registry) =>
        All(registry, "build-configuration-or-sdk-changed");

    private static RegressionImpactSelection All(IReadOnlyList<RegressionCase> registry, string reason) =>
        new(registry.Select(item => item.Id).ToHashSet(StringComparer.Ordinal), true, [reason], ["all"]);
}
