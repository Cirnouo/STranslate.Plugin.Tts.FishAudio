using FishAudioBuild;

// Only the local command line publishes hints. Never search for reports or read paths supplied by a pointer.
internal sealed class RegressionLocalHistory(RepositoryLayout repo)
{
    private const string Folder = ".scratch/test-runs/";
    private const string Timings = "last-full";
    private const string Attempt = "last-attempt";

    internal static bool IsLocal(string? root, bool ci, bool push, string? actions, string configuration) =>
        root is not null && !ci && !push && configuration == "Release" &&
        !string.Equals(actions, "true", StringComparison.OrdinalIgnoreCase);

    internal string NewReportPath(Guid id) => repo.OwnedPath(Folder + id.ToString("N") + ".json");

    // Starting a new attempt does not invalidate the last passing full run. An interrupted
    // attempt is recoverable from its immutable generations, even with a stale projection.
    internal void Remember(Guid id, bool completedFullRun)
    {
        var path = repo.OwnedPath(Folder + (completedFullRun ? Timings : Attempt));
        var temporary = repo.OwnedPath(Folder + Guid.NewGuid().ToString("N") + ".tmp");
        var created = false;
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                file.Write(id.ToByteArray());
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (created) File.Delete(temporary); }
    }

    internal (RegressionSelection Options, RegressionReport? Baseline, RegressionReport? Failed)
        Select(string[] targets, IReadOnlyList<RegressionCase> cases)
    {
        for (var i = 0; i < targets.Length; i += 2)
            if (targets[i] is not ("--case" or "--group"))
                throw new RegressionSelectionException("invalid-quick-selection");
        // Validate targets before considering an initial full run.
        var requested = RegressionSelection.Parse(targets);
        requested.ExplicitIds(cases);
        try
        {
            var (path, baseline) = Read(Timings, RegressionHistory.Timings);
            RegressionQuick.ValidateBaseline(baseline);
            var (attempt, latest) = Read(Attempt, RegressionHistory.Unfinished);
            var failed = latest.Cases.Any(row => row.Outcome != "passed") ? latest : null;
            if (failed is not null)
                foreach (var row in failed.Cases.Where(row => row.Outcome != "passed"))
                    RegressionCaseAliases.Resolve(row.Id, cases);
            string[] extra = failed is null ? [] : ["--quick-failed", attempt];
            return (RegressionSelection.Parse(["--quick", path, .. extra, .. targets]), baseline, failed);
        }
        catch (Exception error) when (Unavailable(error))
        {
            return (targets.Length == 0 ? RegressionSelection.Parse(["--all"]) : requested, null, null);
        }
    }

    private (string Path, RegressionReport Report) Read(string name, RegressionHistory kind)
    {
        var pointer = repo.OwnedPath(Folder + name);
        Span<byte> bytes = stackalloc byte[16];
        using (var stream = new FileStream(pointer, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            RegressionFile.VerifyHandle(new FileInfo(pointer), stream);
            if (stream.Length != 16) throw new InvalidDataException();
            stream.ReadExactly(bytes);
        }
        var id = new Guid(bytes);
        var path = NewReportPath(id);
        var owner = repo.OwnedPath($"{Folder}{id:N}.json.generations/{id:N}");
        if (!Directory.Exists(owner) || !File.Exists(RegressionReport.GenerationPath(path, id.ToString("N"), 0)))
            throw new InvalidDataException();
        var report = RegressionReport.Read(path, kind, id.ToString("N"));
        var now = DateTimeOffset.UtcNow;
        if (report.RunId != id.ToString("N") || report.Ci is not null || report.Parallel is not null ||
            report.Configuration != "Release" || report.Sdk != RegressionReport.BuildMetadata("RegressionBuildSdk") ||
            report.StartedUtc > now || report.StartedUtc < now.AddDays(-30) ||
            report.FinishedUtc is { } end && (end < report.StartedUtc || end > now))
            throw new InvalidDataException();
        return (path, report);
    }

    internal static bool Unavailable(Exception error) => error is IOException or InvalidDataException or
        UnauthorizedAccessException or InvalidOperationException or RegressionSelectionException or ArgumentException or
        System.Text.Json.JsonException or NotSupportedException;
}
