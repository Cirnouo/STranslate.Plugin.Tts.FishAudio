using System.Diagnostics;

internal static class RegressionRunner
{
    internal static async Task<int> RunAsync(string[] args, IReadOnlyList<RegressionCase> cases,
        Func<IReadOnlyList<RegressionCase>, RegressionReport, string, Task>? execute = null, RegressionCiIdentity? ci = null,
        string? localRoot = null)
    {
        try
        {
            if (cases.Count == 0 || cases.Any(item => item is null || !RegressionSelection.IsSafeId(item.Id) || !RegressionSelection.IsSafeId(item.Partition) || item.Run is null) ||
                cases.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != cases.Count)
                throw new RegressionSelectionException("invalid-registry");
            var push = RegressionPush.Parse(args);
            var automatic = args is ["--quick-auto", ..];
            var history = RegressionLocalHistory.IsLocal(localRoot, ci is not null, push is not null,
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), RegressionReport.BuildMetadata("RegressionBuildConfiguration"))
                ? new RegressionLocalHistory(new FishAudioBuild.RepositoryLayout(localRoot!)) : null;
            if (automatic && history is null) throw new RegressionSelectionException("invalid-quick-selection");
            var feedback = automatic ? history!.Select(args[1..], cases) : default;
            var options = feedback.Options ?? RegressionSelection.Parse(push is null ? args :
                ["--affected", "--base", push.Baseline, "--results", push.Report]);
            if (automatic && feedback.Baseline is null)
                SafeWriteLine(options.All
                    ? "No compatible local history. Running the full serial Release catalog in order. Push verification is still required."
                    : "No compatible local history. Running the requested targets only. Run mise run test to establish timings.");
            if (options.Parallel && (ci is not null || push is not null || execute is null ||
                RegressionReport.BuildMetadata("RegressionBuildConfiguration") != "Release" ||
                string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase)))
                throw new RegressionSelectionException("invalid-parallel-selection");
            if (options.SmokeFirst && (ci is not null || push is not null ||
                string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase)))
                throw new RegressionSelectionException("invalid-smoke-selection");
            if (options.QuickPath is not null && (ci is not null || push is not null ||
                string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase)))
                throw new RegressionSelectionException("invalid-quick-selection");
            if (options.QuickPath is not null && RegressionReport.BuildMetadata("RegressionBuildConfiguration") != "Release")
                throw new RegressionSelectionException("quick-requires-release");
            var quick = automatic ? feedback.Baseline : options.QuickPath is null ? null : RegressionQuick.Read(options.QuickPath);
            var quickFailed = automatic ? feedback.Failed : options.QuickFailedPath is null ? null : RegressionQuick.Read(options.QuickFailedPath, RegressionHistory.Unfinished);
            var previous = options.RerunPath is null ? null : RegressionReport.Read(options.RerunPath);
            var source = !options.List || options.Affected || previous is not null ? await RegressionSource.CaptureAsync() : null;
            source?.RecordDirtyScope(cases);
            var changedSource = previous is not null && (!previous.Source.Available || source is null || !source.Identity.Available || previous.Source.Fingerprint != source.Identity.Fingerprint);
            var changedBuild = previous is not null && (previous.Configuration != RegressionReport.BuildMetadata("RegressionBuildConfiguration") || previous.Sdk != RegressionReport.BuildMetadata("RegressionBuildSdk"));
            var impacts = new List<RegressionImpactSelection>();
            var changes = options.Affected ? await source!.ChangesAsync(options.BaseRef, push?.PreviousTip, push?.Head) : null;
            push?.RequireInput(source!.Identity, changes, ci is not null);
            if (push is not null) impacts.Add(RegressionImpact.SelectPushChanges(cases, changes));
            else if (options.Affected) impacts.Add(RegressionImpact.SelectChanges(cases, changes));
            RegressionChanges? repairs = null;
            if (changedSource)
            {
                repairs = await source!.ChangesSinceCommitAsync(previous!.Source.Commit);
                impacts.Add(RegressionImpact.Recover(cases, previous.Source, repairs, previous.VerifiedDocumentEdits));
            }

            var plan = RegressionPlan.Create(cases, options, previous, impacts, changedBuild, isCi: ci is not null, quick: quick, quickFailed: quickFailed);
            if (quick is not null) SafeWriteLine("Local quick feedback only. Push verification is still required.");
            var selected = plan.Cases;
            var stages = quick is null ? null : RegressionSchedule.QuickStages(plan);
            var dispatch = stages is not null ? RegressionSchedule.QuickOrder(selected, stages) :
                execute is null && options.SmokeFirst ? RegressionSchedule.Order(selected, true) : selected;
            if (impacts.Count != 0 || changedBuild)
            {
                SafeWriteLine($"Affected rules: {string.Join(", ", plan.Reasons)}; recommended groups: {string.Join(", ", plan.RecommendedGroups)}.");
                if (changedSource) SafeWriteLine("Source differs from the previous run; mapped recovery coverage was added.");
            }
            if (changes is { HasContentProof: true } or { HasLocalProof: true } &&
                !await source!.StillMatchesAsync(options.BaseRef, changes))
                throw new RegressionSelectionException("content-input-changed");
            if (repairs is { HasLocalProof: true } && !await source!.StillMatchesRepairAsync(repairs))
                throw new RegressionSelectionException("repair-input-changed");
            if (plan.NoTestsSelected)
            {
                if (changes is null || source is null ||
                    !await source.StillMatchesAsync(options.BaseRef, changes))
                    throw new RegressionSelectionException("unverified-exemption");
                SafeWriteLine("NoTestsSelected: reviewed documentation content only. No regression cases executed.");
            }
            if (options.List)
            {
                var positions = options.SmokeFirst && options.Explain ? RegressionSchedule.Positions(selected) : null;
                if (stages is not null && options.Explain)
                    positions = dispatch.Select((item, index) => (item.Id, Position: index + 1))
                        .ToDictionary(pair => pair.Id, pair => pair.Position, StringComparer.Ordinal);
                foreach (var step in plan.Steps)
                {
                    var details = options.Explain ? "\t" + step.Describe() : "";
                    if (positions is not null)
                    {
                        var stage = stages is not null ? stages[step.Owner.Id].ToString().ToLowerInvariant() :
                            step.Owner.Smoke ? "smoke" : "remaining";
                        details += $"\tstage={stage}\tdispatch={positions[step.Owner.Id]}";
                    }
                    SafeWriteLine($"{step.Owner.Id}\t{step.Owner.Partition}{details}");
                }
                SafeWriteLine($"Selected {selected.Length} case(s).");
                return 0;
            }
            var track = history is not null && (automatic || args is [] or ["--all"]);
            var id = Guid.NewGuid();
            var path = track ? history!.NewReportPath(id) : Path.GetFullPath(options.ResultsPath ?? Path.Combine(source!.Root ?? Environment.CurrentDirectory, ".scratch", "test-runs", $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}.json"));
            if (File.Exists(path)) throw new RegressionSelectionException("results-already-exist");
            if ((options.RerunPath ?? options.QuickFailedPath) is { } replayPath &&
                string.Equals(path, Path.GetFullPath(replayPath), StringComparison.OrdinalIgnoreCase))
                throw new RegressionSelectionException("results-overwrite-replay");
            if (plan.NoTestsSelected)
            {
                RegressionReport.WriteExemption(path, source!.Identity, changes!, plan.Reasons);
                return 0;
            }
            var report = new RegressionReport
            {
                RunId = id.ToString("N"), Source = source!.Identity, Ci = ci,
                DirtyDocumentEdits = await source.ReviewedDocumentEditsAsync(),
                Invocation = options.SafeInvocation.ToArray(),
                SmokeIds = options.SmokeFirst ? selected.Where(item => item.Smoke).Select(item => item.Id).ToArray() : null,
                Parallel = options.Parallel ? true : null,
                QuickBaselineId = quick?.RunId,
                QuickFailedId = quickFailed?.RunId,
                QuickStages = stages,
                PreviousRunId = previous?.RunId,
                SourceChangedSincePreviousRun = changedSource,
                BuildChangedSincePreviousRun = changedBuild,
                ConservativeAffectedFallback = plan.ConservativeFallback,
                SelectionReasons = plan.Reasons,
                RecommendedGroups = plan.RecommendedGroups,
                Cases = selected.Select(item => new RegressionCaseResult { Id = item.Id, Partition = item.Partition }).ToList()
            };
            var runClock = Stopwatch.StartNew();
            report.Create(path);
            var registered = track && Remember(completedFullRun: false);
            bool Remember(bool completedFullRun)
            {
                try { history!.Remember(id, completedFullRun); return true; }
                catch (Exception error) when (RegressionLocalHistory.Unavailable(error))
                {
                    if (automatic && !completedFullRun)
                        throw new RegressionSelectionException("cannot-record-quick-attempt");
                    SafeWriteLine("Local feedback history could not be updated. The run report remains available.", error: true);
                    return false;
                }
            }
            SafeWriteLine($"Running {selected.Length} case(s); report {report.RunId}.");
            if (options.Parallel) SafeWriteLine("Parallel local evaluation only. Push verification is still required.");
            var passed = 0;
            if (execute is not null)
            {
                await execute(selected, report, path);
                passed = report.Cases.Count(item => item.Outcome == "passed");
            }
            else
            for (var index = 0; index < selected.Length; index++)
            {
                var item = dispatch[index];
                var result = options.SmokeFirst || stages is not null ? report.Cases.Single(row => row.Id == item.Id) : report.Cases[index];
                result.Outcome = "running";
                report.ElapsedMilliseconds = runClock.ElapsedMilliseconds;
                report.Write(path);
                var caseClock = Stopwatch.StartNew();
                using var progress = new Timer(_ => SafeProgress(item.Id, caseClock), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
                try
                {
                    // The registered owner retains its existing RegressionExecution deadline.
                    // A catalog entry may contain many separately bounded actions; wrapping the
                    // aggregate in a new twenty-second guard would change that contract.
                    await item.Run();
                    result.Outcome = "passed";
                    passed++;
                }
                catch (Exception error)
                {
                    result.Outcome = error is TimeoutException ? "timed-out" : "failed";
                    result.ExceptionType = error.GetType().FullName ?? error.GetType().Name;
                    SafeWriteLine($"FAIL {item.Id}: {result.ExceptionType}", error: true);
                }
                finally
                {
                    result.ElapsedMilliseconds = caseClock.ElapsedMilliseconds;
                    report.ElapsedMilliseconds = runClock.ElapsedMilliseconds;
                }
                try { report.Write(path); }
                catch (Exception reportError) when (result.Outcome != "passed")
                {
                    SafeWriteLine($"Result persistence failed after {item.Id}: {reportError.GetType().FullName}; the original {result.ExceptionType} remains failed.", error: true);
                    return 1;
                }
                SafeWriteLine($"{result.Outcome} {item.Id} ({result.ElapsedMilliseconds} ms); {index + 1}/{selected.Length} observed.");
                if (result.Outcome != "passed") break;
            }
            report.Complete = passed == selected.Length;
            report.FinishedUtc = DateTimeOffset.UtcNow;
            report.ElapsedMilliseconds = runClock.ElapsedMilliseconds;
            WriteFinal(report, path);
            if (registered && quick is null && plan.Reasons is ["default-all"] && report.Complete && report.ProjectionExceptionType is null)
                Remember(completedFullRun: true);
            foreach (var item in report.Cases.Where(item => item.Outcome is "failed" or "timed-out"))
                SafeWriteLine($"FAIL {item.Id}: {item.ExceptionType}; stage={item.FailureStage ?? "case"}; action={item.ActionOrdinal}.", error: true);
            foreach (var item in report.Cases)
                if (item.InputBlock is { } input)
                    SafeWriteLine($"BLOCKED {item.Id} requires {input.Key} ({input.Reason}).", error: true);
            foreach (var item in report.Cases.Where(item => item.BlockedBy is not null))
                SafeWriteLine($"BLOCKED {item.Id} requires {string.Join(',', item.BlockedBy!)}.", error: true);
            SafeWriteLine($"{passed}/{selected.Length} passed; {report.Cases.Count(item => item.Outcome == "failed")} failed; {report.Cases.Count(item => item.Outcome == "timed-out")} timed out; {report.Cases.Count(item => item.Outcome == "not-run")} not run; {report.ElapsedMilliseconds} ms.");
            if (!automatic)
                foreach (var item in report.Cases.Where(item => item.Outcome != "not-run").OrderByDescending(item => item.ElapsedMilliseconds).Take(5))
                    SafeWriteLine($"Slow: {item.Id} {item.ElapsedMilliseconds} ms ({item.Outcome}).");
            if (report.Complete) push?.RequireCompletion(report, selected);
            return report.Complete ? 0 : 1;
        }
        catch (RegressionSelectionException error)
        {
            SafeWriteLine($"Runner selection error: {error.Message}.", error: true);
            return 2;
        }
        catch (Exception error)
        {
            // Transport/file/parser messages can contain private text or machine paths.
            SafeWriteLine($"Runner infrastructure failure: {error.GetType().FullName}.", error: true);
            return 2;
        }
    }

    internal static void WriteFinal(RegressionReport report, string path)
    {
        report.Write(path);
        if (report.Parallel is not true || report.ProjectionExceptionType is null) return;
        // A generation is durable before replacing the visible projection.
        // Retain every observed outcome but withdraw completion on publication failure.
        report.Complete = false;
        report.Write(path);
        throw new RegressionSelectionException("parallel-report-unavailable");
    }

    private static void SafeProgress(string id, Stopwatch clock)
    {
        SafeWriteLine($"Running {id}: {clock.ElapsedMilliseconds} ms elapsed.");
    }

    private static void SafeWriteLine(string value, bool error = false)
    {
        try { (error ? Console.Error : Console.Out).WriteLine(value); }
        catch { /* Diagnostics cannot replace the execution or persistence outcome. */ }
    }
}
