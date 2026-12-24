// The build host supplies a fixed invocation from a clean push checkout.
// It is deliberately separate from the normal working-tree and CI selectors.
internal sealed record RegressionPush(string Head, string Tree, string Baseline, string? PreviousTip, string Report)
{
    internal static RegressionPush? Parse(string[] args)
    {
        if (args is not ["--check-push", ..]) return null;
        if (args is not [_, var head, var tree, var baseline, var remote, "--results", var report] ||
            head.Length is not (40 or 64) || !new[] { head, tree, baseline, remote }.All(id =>
                id.Length == head.Length && id.All(char.IsAsciiHexDigitLower)) || !Path.IsPathFullyQualified(report))
            throw new RegressionSelectionException("invalid-push-invocation");
        return new(head, tree, baseline, remote == baseline || remote.All(c => c == '0') ? null : remote, report);
    }

    internal void RequireInput(RegressionSourceIdentity source, RegressionChanges? changes, bool isCi)
    {
        if (isCi || RegressionReport.BuildMetadata("RegressionBuildConfiguration") != "Release" ||
            !RegressionSource.HasConsistentCleanIdentity(source) || source.Commit != Head || source.Tree != Tree ||
            changes?.BaseCommit != Baseline || changes.PushHead != Head || changes.PreviousTip != PreviousTip ||
            changes.Files.Any(file => file.Status == '?'))
            throw new RegressionSelectionException("push-checkout-mismatch");
    }

    internal void RequireCompletion(RegressionReport run, RegressionCase[] selected)
    {
        // The canonical JSON can lag its durable generations. Validate this execution,
        // never a report chosen by the caller for replay.
        if (!File.Exists(RegressionReport.GenerationPath(Report, run.RunId, run.Generation)))
            throw new RegressionSelectionException("push-generation-missing");
        var latest = RegressionReport.Read(Report);
        if (latest.Parallel is not null || latest.QuickBaselineId is not null || latest.SmokeIds is not null || latest.RunId != run.RunId || latest.Generation != run.Generation || !latest.Complete ||
            latest.FinishedUtc is null || latest.Source.Commit != Head || latest.Source.Tree != Tree ||
            !RegressionSource.HasConsistentCleanIdentity(latest.Source) || latest.Configuration != "Release" ||
            !latest.Cases.Select(c => (c.Id, c.Partition)).SequenceEqual(selected.Select(c => (c.Id, c.Partition))) ||
            latest.Cases.Any(c => c.Outcome != "passed" || c.BlockedBy is not null || c.InputBlock is not null))
            throw new RegressionSelectionException("push-check-incomplete");
    }
}
