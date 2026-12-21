using System.Text.Json;

// These are two questions about the same frozen catalog. Positive observations
// are incomplete. Neither difference authorizes skipping or dispatching a case.
internal static class SelectionComparison
{
    // A path declaration can survive in both historical catalogs even after the
    // running catalog retired its owner. Preserve each matching endpoint.
    internal static ReaderBinding[] MatchPaths(BindingEvidence? evidence, IReadOnlyDictionary<string, RegressionTreeChange> changes)
    {
        if (evidence?.Manifest is not { } manifest) return [];
        // Windows absence checks follow case-insensitive membership. A case-only
        // rename produces two distinct rows whose net existence is unchanged.
        var membership = changes.Values.Where(change => change.Before?.Kind == "file")
            .Select(change => change.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        membership.SymmetricExceptWith(changes.Values.Where(change => change.After?.Kind == "file")
            .Select(change => change.Path));
        return manifest.Readers.Where(reader =>
        {
            if (reader.Kind != "path") return false;
            if (reader.Read == "must-be-absent") return membership.Contains(reader.Subject);
            if (!changes.TryGetValue(reader.Subject, out var change)) return false;
            var left = change.Before is { Kind: "file" } ? change.Before.ObjectId : null;
            var right = change.After is { Kind: "file" } ? change.After.ObjectId : null;
            return reader.Read switch
            {
                FlagInputs.DiskRead or FlagInputs.EmbeddedRead or PlaybackFixtureReaders.Read or
                    RegressionInputObservation.DocumentRead or "committed-sdk-pin" =>
                    left != right,
                _ => false
            };
        }).ToArray();
    }

    internal static object Describe(IReadOnlyList<RegressionCase> registry, RegressionChanges changes,
        IEnumerable<string> readers, BindingDelta? bindings, MethodImpact? methods,
        ReaderBinding[]? baselineReads = null, ReaderBinding[]? targetReads = null)
    {
        RegressionCaseGraph.Validate(registry);
        var impact = RegressionImpact.SelectChanges(registry, changes);
        var plan = changes.Files.Length == 0 ? null : RegressionPlan.Create(registry,
            RegressionSelection.Parse(["--affected"]), null, [impact], changedBuild: false);
        var selected = plan?.Steps ?? [];
        var direct = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Observe(IEnumerable<string> ids, string reason)
        {
            foreach (var id in ids) RegressionImpact.AddReason(direct, id, reason);
        }
        Observe(readers, "current-reader");
        Observe((baselineReads ?? []).Select(item => item.CaseId), "baseline-path-reader");
        Observe((targetReads ?? []).Select(item => item.CaseId), "target-path-reader");
        Observe((methods?.Files ?? []).SelectMany(file => file.CandidateIds ?? []), "direct-method");
        Observe((bindings?.AddedReads ?? []).Select(item => item.CaseId), "added-reader");
        Observe((bindings?.RemovedReads ?? []).Select(item => item.CaseId), "removed-reader");
        Observe((bindings?.AddedCases ?? []).Select(item => item.Id), "added-case");
        Observe((bindings?.RemovedCases ?? []).Select(item => item.Id), "removed-case");
        Observe(bindings?.ChangedCases ?? [], "changed-registration");

        var catalog = registry.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var observed = RegressionCaseGraph.Project(registry, direct, []);
        var current = selected.Select(item => item.Owner.Id).ToHashSet(StringComparer.Ordinal);
        var positive = observed.Select(item => item.Owner.Id).ToHashSet(StringComparer.Ordinal);
        var orderedOwners = registry.Select(item => new
        {
            item.Id, item.Partition, item.Requires, item.After, item.Smoke, Input = PlaybackFixture.For(item)?.Key
        });
        return new
        {
            Scope = "running-catalog-only", RuleVersion = RegressionImpact.ScopeVersion,
            Module = typeof(SelectionComparison).Module.ModuleVersionId,
            Configuration = RegressionReport.BuildMetadata("RegressionBuildConfiguration"),
            Sdk = RegressionReport.BuildMetadata("RegressionBuildSdk"),
            CatalogCount = registry.Count, CatalogDigest = ProjectInputManifest.Digest(JsonSerializer.SerializeToUtf8Bytes(orderedOwners)),
            Status = plan is null ? "empty-comparison" : plan.ConservativeFallback ? "full-fallback" :
                plan.NoTestsSelected ? "exempt" : "selected",
            Rules = plan?.Reasons ?? [],
            ContentProofs = changes.Files.Where(file => file.Content != RegressionContent.Unknown)
                .Select(file => new { file.Path, Proof = file.Content.ToString() }),
            BaselinePathReads = baselineReads ?? [], TargetPathReads = targetReads ?? [],
            RuleSelection = selected.Select(DescribeStep),
            Observed = observed.Select(DescribeStep),
            RuleOnly = selected.Select(item => item.Owner.Id).Where(id => !positive.Contains(id)),
            ObservedOnly = observed.Select(item => item.Owner.Id).Where(id => !current.Contains(id)),
            OutsideCatalog = direct.Keys.Where(id => !catalog.Contains(id)).Order(StringComparer.Ordinal)
                .Select(id => new { Id = id, Reasons = direct[id].Order(StringComparer.Ordinal) })
        };

        static object DescribeStep(RegressionPlannedCase step) => new
        {
            step.Owner.Id, step.Reasons, step.RequiredBy, step.After
        };
    }
}
