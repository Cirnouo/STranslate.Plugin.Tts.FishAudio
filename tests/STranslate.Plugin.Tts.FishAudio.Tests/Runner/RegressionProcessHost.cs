using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

internal sealed record RegressionProcessProfile(TimeSpan Warning, TimeSpan Hard, TimeSpan Startup, TimeSpan Diagnostics)
{
    internal static RegressionProcessProfile Default { get; } = new(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(10));
}

internal interface IRegressionChildProcess : IDisposable
{
    TextReader Output { get; }
    TextReader Error { get; }
    Task Exit { get; }
    int ExitCode { get; }
    void KillTree();
}

internal sealed class RegressionProcessHost : IDisposable
{
    private readonly Func<ProcessStartInfo, IRegressionChildProcess> _start;
    private readonly RegressionProcessProfile _profile;
    private readonly ProgressReporter? _progress;
    private readonly CancellationToken _cancellation;
    private readonly Func<Task<RegressionSourceIdentity>> _recapture;
    private readonly Func<RegressionFixture, RegressionFixtureLease> _openFixture;

    internal RegressionProcessHost(Func<ProcessStartInfo, IRegressionChildProcess>? start = null, RegressionProcessProfile? profile = null,
        TextWriter? progressOutput = null, Func<Task<RegressionSourceIdentity>>? recapture = null,
        Func<RegressionFixture, RegressionFixtureLease>? openFixture = null, CancellationToken cancellation = default)
    {
        _cancellation = cancellation;
        _start = start ?? (info => new SystemChildProcess(info));
        _profile = profile ?? RegressionProcessProfile.Default;
        _recapture = recapture ?? RecaptureAsync;
        _openFixture = openFixture ?? (input => input.Open(RegressionSource.FindSourceRoot(), AppContext.BaseDirectory));
        _progress = progressOutput is null ? null : new ProgressReporter(progressOutput);
        if (_profile.Warning <= TimeSpan.Zero || _profile.Hard <= _profile.Warning || _profile.Startup <= TimeSpan.Zero ||
            _profile.Diagnostics <= TimeSpan.Zero || _profile.Diagnostics > TimeSpan.FromSeconds(10))
            throw new ArgumentOutOfRangeException(nameof(profile));
    }

    internal async Task ExecuteAsync(IReadOnlyList<RegressionCase> selected, RegressionReport report, string reportPath)
    {
        if (selected.Any(item => !RegressionProcessProtocol.Partitions.Contains(item.Partition, StringComparer.Ordinal)))
            throw new RegressionSelectionException("unsupported-process-partition");
        if (report.SmokeIds is not null) RegressionSchedule.ValidateOwners(selected);
        if (report.SmokeIds is { } ids && (report.Ci is not null ||
            !ids.SequenceEqual(selected.Where(item => item.Smoke).Select(item => item.Id), StringComparer.Ordinal)))
            throw new RegressionSelectionException("invalid-smoke-selection");
        var stages = report.QuickStages;
        if (stages is not null && (report.Ci is not null || report.SmokeIds is not null || report.QuickBaselineId is null))
            throw new RegressionSelectionException("invalid-quick-selection");
        if (report.Parallel is true)
        {
            if (report.Ci is not null || report.SmokeIds is not null || stages is not null ||
                report.QuickBaselineId is not null || report.PreviousRunId is not null ||
                report.Configuration != RegressionReport.BuildMetadata("RegressionBuildConfiguration") || !report.Source.Available ||
                !selected.Select(item => (item.Id, item.Partition)).SequenceEqual(report.Cases.Select(row => (row.Id, row.Partition))) ||
                report.Cases.Any(row => row.Outcome != "not-run" || row.ChildRequestId is not null ||
                    row.InputBlock is not null || row.BlockedBy is not null))
                throw new RegressionSelectionException("invalid-parallel-selection");
            RegressionCaseGraph.Validate(selected);
            var pair = new RegressionParallelRun(report, _cancellation);
            await pair.ExecuteAsync(lane => ExecuteLaneAsync(selected, report, reportPath, lane, pair), _recapture);
            return;
        }
        if (stages is not null) selected = RegressionSchedule.QuickOrder(selected, stages);
        await ExecuteLaneAsync(selected, report, reportPath, RegressionSchedule.Partitions(stages is not null), null);
    }

    private async Task ExecuteLaneAsync(IReadOnlyList<RegressionCase> selected, RegressionReport report, string reportPath,
        IEnumerable<string> partitions, RegressionParallelRun? pair)
    {
        var stages = report.QuickStages;
        foreach (var partition in partitions)
        {
            pair?.Check();
            var prioritize = report.SmokeIds is { Length: > 0 } && partition == "core";
            var original = RegressionSchedule.Order(selected.Where(item => item.Partition == partition).ToArray(), prioritize);
            using var fixtures = new RegressionFixtureBatch();
            var cases = fixtures.Prepare(original, report, _openFixture);
            var filtered = cases.Length != original.Length;
            if (filtered) Publish(report, reportPath, pair);
            var continuing = false;
            while (cases.Length > 0)
            {
                pair?.Check();
                var request = CreateRequest(report, partition, cases.Select(item => item.Id).ToArray(), reportPath);
                request.Fixtures = fixtures.Proofs(cases);
                if (prioritize) request.SmokeFirst = true;
                if (stages is not null && partition == "core")
                    request.QuickStages = cases.ToDictionary(item => item.Id, item => stages[item.Id], StringComparer.Ordinal);
                if (continuing) request.ExpectedModule = typeof(RegressionChildHost).Module.ModuleVersionId;
                var boundary = await ExecutePartitionAsync(request, report, reportPath, pair);
                pair?.Check();
                if ((boundary is null && !continuing && !filtered) || report.ProjectionExceptionType is not null) break;
                cases = Remaining(request, original, cases, report, boundary);
                Publish(report, reportPath, pair);
                if (cases.Length == 0 || report.ProjectionExceptionType is not null) break;
                if (!RegressionProcessProtocol.SameSource(await _recapture(), report.Source))
                {
                    if (pair is not null) throw new RegressionSelectionException("parallel-source-changed");
                    break;
                }
                continuing = true;
            }
        }
    }

    private static async Task<RegressionSourceIdentity> RecaptureAsync()
    {
        var source = await RegressionSource.CaptureAsync();
        source.RecordDirtyScope(RegressionCatalog.Create());
        return source.Identity;
    }

    // Refresh earlier blocks even when the final child has no suffix. An
    // already blocked owner may have another prerequisite fail in a later child.
    private static RegressionCase[] Remaining(RegressionChildRequest request, RegressionCase[] original,
        RegressionCase[] cases, RegressionReport report, RegressionAssertionBoundary? boundary)
    {
        var rows = report.Cases.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var suffix = new HashSet<string>(StringComparer.Ordinal);
        if (boundary is not null)
        {
            if (boundary.RunId != report.RunId || boundary.RequestId != request.RequestId ||
                boundary.Partition != request.Partition || boundary.ConfirmedCount < 1 ||
                boundary.ConfirmedCount >= cases.Length || cases[boundary.ConfirmedCount - 1].Id != boundary.FailedId)
                throw new InvalidDataException("invalid-assertion-boundary");
            foreach (var item in cases.Skip(boundary.ConfirmedCount))
            {
                var row = rows[item.Id];
                if (row.Outcome != "not-run" || row.ChildRequestId != request.RequestId || row.BlockedBy is not null)
                    throw new InvalidDataException("invalid-assertion-suffix");
                suffix.Add(item.Id);
            }
        }

        // A pending prerequisite precedes its consumer in the next child. Only
        // confirmed suffix rows may join it, never a row from an earlier request.
        var pending = new List<RegressionCase>();
        foreach (var item in original)
        {
            var row = rows[item.Id];
            if (row.Outcome != "not-run") continue;
            var eligible = suffix.Contains(item.Id);
            if (!eligible && row.BlockedBy is null) continue;
            var blockers = item.Requires.Where(id =>
                rows[id].Outcome is "failed" or "timed-out" || rows[id].InputBlock is not null ||
                rows[id].BlockedBy is not null).ToArray();
            if (blockers.Length != 0) row.BlockedBy = blockers;
            else if (eligible) pending.Add(item);
        }
        return pending.ToArray();
    }

    internal static async Task<int?> TryRunLegacyAsync(string[] args, RegressionProcessHost? host = null)
    {
        if (!LegacyRegressionSelectors.ContainsSelector(args)) return null;
        if (!LegacyRegressionSelectors.AreArgumentsValid(args)) return 2;
        var source = await RegressionSource.CaptureAsync();
        source.RecordDirtyScope(RegressionCatalog.Create());
        var id = RegressionProcessProtocol.LegacyId(args[0]);
        var report = new RegressionReport
        {
            Source = source.Identity, Invocation = [args[0], .. args.Skip(1).Select(_ => "<private-value>")],
            SelectionReasons = ["legacy-compatible-selector"],
            Cases = [new() { Id = id, Partition = "core" }]
        };
        var path = Path.Combine(source.Root ?? Environment.CurrentDirectory, ".scratch", "test-runs", report.RunId + ".json");
        report.Create(path);
        var request = CreateRequest(report, "core", [id], path);
        request.LegacyArguments = args;
        await (host ?? new RegressionProcessHost()).ExecutePartitionAsync(request, report, path);
        report.Complete = report.Cases.All(item => item.Outcome == "passed");
        report.FinishedUtc = DateTimeOffset.UtcNow;
        report.Write(path);
        return report.Complete ? 0 : 1;
    }

    internal static RegressionChildRequest CreateRequest(RegressionReport report, string partition, string[] ids, string reportPath) => new()
    {
        RunId = report.RunId, Partition = partition, CaseIds = ids, Source = report.Source,
        Configuration = report.Configuration, Sdk = report.Sdk, Ci = report.Ci,
        ManifestPath = Path.Combine(Path.GetDirectoryName(reportPath)!, report.RunId + "." + Guid.NewGuid().ToString("N") + ".child.json")
    };

    internal async Task<RegressionAssertionBoundary?> ExecutePartitionAsync(RegressionChildRequest request, RegressionReport report,
        string reportPath, RegressionParallelRun? pair = null)
    {
        RegressionProcessProtocol.ValidateRequest(request);
        var requestPath = request.ManifestPath + ".request.json";
        RegressionProcessProtocol.WriteNew(requestPath, request);
        var targets = request.CaseIds.Select(id => report.Cases.Single(item => item.Id == id && item.Partition == request.Partition)).ToArray();
        foreach (var target in targets) target.ChildRequestId = request.RequestId;
        var started = Stopwatch.GetTimestamp();
        var watchdog = new RegressionProcessWatchdog(request, started, warning: _profile.Warning, hard: _profile.Hard, startup: _profile.Startup);
        var channel = Channel.CreateBounded<RegressionProcessEvent>(new BoundedChannelOptions(4096) { SingleReader = true, SingleWriter = true });
        var stdout = new BoundedChildOutput();
        var stderr = new BoundedChildOutput();
        IRegressionChildProcess? child = null;
        Task? outputDrain = null;
        Task? errorDrain = null;
        var infrastructureStage = "child-startup";
        var hardExpired = false;
        long? diagnosticStarted = null;
        var warningsObserved = 0;
        var confirmedCaseCount = 0;
        var onlyChildResults = true;
        RegressionChildManifest? observedFailure = null;
        RegressionChildManifest? observedFinal = null;
        var progressTimestamp = started;
        void LatchHardFailure()
        {
            if (watchdog.FailureStage is null) return;
            hardExpired = true;
            diagnosticStarted ??= Stopwatch.GetTimestamp();
        }
        void PublishWarnings()
        {
            if (watchdog.WarningCount == warningsObserved) return;
            var target = targets.FirstOrDefault(item => item.Id == watchdog.CurrentCaseId);
            if (target is not null)
            {
                target.SlowActionWarnings += watchdog.WarningCount - warningsObserved;
                target.ActionOrdinal = watchdog.CurrentOrdinal;
                target.QueueToEntryMilliseconds = watchdog.EntryElapsedMilliseconds;
                Publish(report, reportPath, pair);
                _progress?.Publish($"WARN {target.Id}: {watchdog.Stage} guard {target.ActionOrdinal} passed {_profile.Warning.TotalSeconds:0.###}s.");
            }
            warningsObserved = watchdog.WarningCount;
        }
        try
        {
            pair?.Check();
            child = _start(CreateStartInfo("--regression-child", requestPath));
            // Start both independent drains before observing exit or waiting on any
            // event. Neither drain invokes Console, a writer supplied by a suite,
            // report persistence, or any other potentially blocking diagnostic sink.
            var output = child.Output;
            var errorOutput = child.Error;
            Task ReadOutput() => DrainAsync(output, stdout, record => channel.Writer.TryWrite(record));
            Task ReadError() => DrainAsync(errorOutput, stderr, null);
            outputDrain = pair is null ? ReadOutput() : Task.Run(ReadOutput);
            errorDrain = pair is null ? ReadError() : Task.Run(ReadError);
            while (true)
            {
                pair?.Check();
                while (channel.Reader.TryRead(out var record))
                {
                    pair?.Check();
                    infrastructureStage = "child-event";
                    if (observedFailure is not null && record.Kind != "final")
                        throw new InvalidDataException("invalid-child-event-order");
                    watchdog.Observe(record);
                    LatchHardFailure();
                    PublishWarnings();
                    if (watchdog.FailureStage is not null) break;
                    var target = targets.FirstOrDefault(item => item.Id == record.CaseId);
                    if (target is not null)
                    {
                        if (record.Kind == "case-start" && target.Outcome == "not-run")
                        {
                            target.Outcome = "running";
                            Publish(report, reportPath, pair);
                        }
                        if (record.Kind == "queued") target.ActionOrdinal = record.Ordinal;
                        if (record.Kind == "entered") target.QueueToEntryMilliseconds = watchdog.EntryElapsedMilliseconds;
                    }
                    if (record.Kind is "case-finished" or "final")
                    {
                        infrastructureStage = "child-evidence";
                        var expectedSnapshot = record.Kind == "final" ? request.CaseIds.Length + 1 : Array.IndexOf(request.CaseIds, record.CaseId) + 1;
                        if (record.Snapshot != expectedSnapshot || expectedSnapshot <= 0) throw new InvalidDataException("invalid-child-snapshot");
                        if (record.Kind == "final" && watchdog.CompletedCaseCount != confirmedCaseCount)
                            throw new InvalidDataException("incomplete-child-case-events");
                        var observed = MergeManifest(request, targets, requireFinal: record.Kind == "final", snapshot: expectedSnapshot,
                            maximumPassedCases: record.Kind == "case-finished" ? expectedSnapshot : confirmedCaseCount,
                            incompleteRoot: record.Kind == "case-finished" && watchdog.CaseFinishedWithIncompleteRoot);
                        if (record.Kind == "case-finished")
                        {
                            onlyChildResults &= RegressionAssertionBoundary.HasOnlyChildResults(observed);
                            confirmedCaseCount = expectedSnapshot;
                            if (observed.Cases[expectedSnapshot - 1].Outcome != "passed") observedFailure = observed;
                        }
                        else observedFinal = observed;
                        Publish(report, reportPath, pair);
                        if (record.Kind == "case-finished" && target is not null &&
                            (target.Outcome != "passed" || report.QuickStages?.GetValueOrDefault(target.Id) != RegressionQuickStage.Fast))
                            _progress?.Publish($"{target.Outcome} {target.Id} ({target.ElapsedMilliseconds} ms).");
                        // Allow the other supervisor to run without advancing this
                        // watchdog past the timestamps of already queued events.
                        if (pair is not null) await Task.Yield();
                    }
                }
                if (stdout.ProtocolFault || stderr.ProtocolFault)
                {
                    infrastructureStage = "child-protocol";
                    throw new InvalidDataException("invalid-child-protocol");
                }
                watchdog.Tick(Stopwatch.GetTimestamp());
                LatchHardFailure();
                PublishWarnings();
                if (watchdog.FailureStage is not null)
                {
                    infrastructureStage = watchdog.FailureStage;
                    // Completed immutable snapshots already establish the prefix.
                    // Never open the child's replaceable manifest while it is alive.
                    break;
                }
                if (watchdog.Final) break;
                if (child.Exit.IsCompleted && outputDrain.IsCompleted && !channel.Reader.TryPeek(out _)) break;
                if (Stopwatch.GetElapsedTime(progressTimestamp) >= TimeSpan.FromSeconds(15))
                {
                    _progress?.Publish($"Running {watchdog.CurrentCaseId ?? request.Partition}: {watchdog.Stage}; {(long)Stopwatch.GetElapsedTime(started).TotalMilliseconds} ms in child.");
                    progressTimestamp = Stopwatch.GetTimestamp();
                }
                await Task.WhenAny(child.Exit.IsCompleted ? Task.Delay(25) : child.Exit, Task.Delay(25));
            }
            if (hardExpired)
            {
                infrastructureStage = "child-kill";
                child.KillTree();
            }
            // A final event is still followed by bounded exit and stream closure.
            // Descendants inheriting pipes cannot keep the parent alive forever.
            diagnosticStarted ??= Stopwatch.GetTimestamp();
            TimeSpan RemainingDiagnostics()
            {
                var remaining = _profile.Diagnostics - Stopwatch.GetElapsedTime(diagnosticStarted.Value);
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.FromTicks(1);
            }
            infrastructureStage = "child-exit";
            await child.Exit.WaitAsync(RemainingDiagnostics());
            infrastructureStage = "child-drain";
            await Task.WhenAll(outputDrain, errorDrain).WaitAsync(RemainingDiagnostics());
            while (channel.Reader.TryRead(out var record))
            {
                watchdog.Observe(record);
                LatchHardFailure();
            }
            if (stdout.ProtocolFault || stderr.ProtocolFault)
            {
                infrastructureStage = "child-protocol";
                throw new InvalidDataException("invalid-child-protocol");
            }
            if (hardExpired)
            {
                TryMergePartial(request, targets, confirmedCaseCount);
                MarkFailure(targets, watchdog.FailureCaseId, typeof(RegressionExecutionTimeoutException).FullName!, watchdog.FailureStage!, timedOut: true);
            }
            else
            {
                infrastructureStage = "child-evidence";
                var manifest = MergeManifest(request, targets, requireFinal: true, maximumPassedCases: confirmedCaseCount);
                var finalSnapshot = RegressionProcessProtocol.Read<RegressionChildManifest>(RegressionProcessProtocol.SnapshotPath(request, request.CaseIds.Length + 1));
                RegressionProcessProtocol.ValidateManifest(finalSnapshot, request);
                if (!finalSnapshot.Final || JsonSerializer.Serialize(manifest, RegressionProcessProtocol.Options) != JsonSerializer.Serialize(finalSnapshot, RegressionProcessProtocol.Options))
                    throw new InvalidDataException("invalid-final-child-snapshot");
                if (!watchdog.Ready || !watchdog.Final || child.ExitCode != (manifest.Complete ? 0 : 1))
                    throw new InvalidDataException("incomplete-child-exit");
                if (!onlyChildResults) return null;
                return RegressionAssertionBoundary.Confirm(request, watchdog, confirmedCaseCount, observedFailure,
                    observedFinal, manifest);
            }
        }
        catch (Exception error)
        {
            // Observe can latch hard expiry before another protocol/report/cleanup
            // fault throws. Promote that ownership before any late evidence merge.
            LatchHardFailure();
            var sharedStop = pair is not null && (error is OperationCanceledException || pair.Owns(error));
            var secondaryStage = infrastructureStage;
            int? exitCode = null;
            try { exitCode = child?.ExitCode; } catch { }
            try { child?.KillTree(); }
            catch { /* The evidence/guard failure owns the outcome. */ }
            if (child is null) pair?.Stop(error);
            if (child is not null)
            {
                diagnosticStarted ??= Stopwatch.GetTimestamp();
                var remaining = _profile.Diagnostics - Stopwatch.GetElapsedTime(diagnosticStarted.Value);
                try { await child.Exit.WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.FromTicks(1)); }
                catch { /* Bounded cleanup cannot replace the original failure. */ }
                if (pair is not null)
                {
                    if (!child.Exit.IsCompletedSuccessfully) pair.Stop(error);
                    if (outputDrain is not null && errorDrain is not null)
                    {
                        var budget = _profile.Diagnostics - Stopwatch.GetElapsedTime(diagnosticStarted.Value);
                        try { await Task.WhenAll(outputDrain, errorDrain).WaitAsync(budget > TimeSpan.Zero ? budget : TimeSpan.FromTicks(1)); }
                        catch { pair.Stop(error); }
                    }
                }
                if (child.Exit.IsCompletedSuccessfully) TryMergePartial(request, targets, confirmedCaseCount);
            }
            // A common stop cannot turn an untouched or confirmed owner into a
            // failing test. Keep the partial evidence and fail the parent instead.
            if (sharedStop && !hardExpired)
            {
                pair!.Stop(error);
                return null;
            }
            var failure = MarkFailure(targets, hardExpired ? watchdog.FailureCaseId : watchdog.CurrentCaseId, hardExpired ? typeof(RegressionExecutionTimeoutException).FullName! : error.GetType().FullName!,
                hardExpired ? watchdog.FailureStage ?? infrastructureStage : infrastructureStage, hardExpired);
            if (hardExpired) RecordSecondaryFailure(failure, error.GetType().FullName!, secondaryStage);
            foreach (var target in targets.Where(item => item.Outcome is "failed" or "timed-out")) target.ChildExitCode = exitCode;
            foreach (var target in targets.Where(item => item.Outcome is "failed" or "timed-out")) target.ChildInfrastructureExceptionType = stderr.SafeProgramFailureType();
            if (error is InvalidDataException && error.Message is "invalid-child-event" or "invalid-child-event-order" or "unknown-child-event" or
                "invalid-child-manifest" or "invalid-child-case-order" or "missing-final-child-manifest" or "incomplete-child-exit" or "invalid-child-protocol" or "child-pass-reverted" or "invalid-child-snapshot" or "invalid-final-child-snapshot" or "incomplete-child-root" or "incomplete-child-case-events")
                failure.InfrastructureCode = error.Message;
        }
        finally
        {
            // Child raw output remains a bounded private memory buffer; only fixed
            // stage/type/timing metadata enters durable parent reports.
            try
            {
                if (pair is null) report.ElapsedMilliseconds += (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Publish(report, reportPath, pair);
            }
            finally { child?.Dispose(); }
        }
        return null;
    }

    private static void Publish(RegressionReport report, string path, RegressionParallelRun? pair)
    {
        if (pair is null) report.Write(path);
        else pair.Publish(path);
    }

    internal Task ProgressCompletion => _progress?.Completion ?? Task.CompletedTask;

    public void Dispose() => _progress?.Dispose();

    private static RegressionChildManifest MergeManifest(RegressionChildRequest request, RegressionCaseResult[] targets, bool requireFinal,
        int snapshot = 0, int maximumPassedCases = 0, bool incompleteRoot = false)
    {
        var manifest = RegressionProcessProtocol.Read<RegressionChildManifest>(snapshot > 0 ? RegressionProcessProtocol.SnapshotPath(request, snapshot) : request.ManifestPath);
        RegressionProcessProtocol.ValidateManifest(manifest, request);
        if (requireFinal && !manifest.Final) throw new InvalidDataException("missing-final-child-manifest");
        if (requireFinal && manifest.Complete && maximumPassedCases != targets.Length)
            throw new InvalidDataException("incomplete-child-case-events");
        if (snapshot > 0 && snapshot <= targets.Length && (manifest.Final ||
            manifest.Cases[snapshot - 1].Outcome is not ("passed" or "failed" or "timed-out") ||
            manifest.Cases.Take(snapshot - 1).Any(item => item.Outcome != "passed") || manifest.Cases.Skip(snapshot).Any(item => item.Outcome != "not-run")))
            throw new InvalidDataException("invalid-child-snapshot");
        if (incompleteRoot && manifest.Cases[snapshot - 1].Outcome == "passed")
            throw new InvalidDataException("incomplete-child-root");
        // A later snapshot, even one read during cleanup, cannot erase or
        // revise a previously confirmed result. Check before copying any row.
        for (var index = 0; index < targets.Length; index++)
        {
            var prior = targets[index];
            if (prior.Outcome is not ("passed" or "failed" or "timed-out")) continue;
            var next = manifest.Cases[index];
            if (prior.Outcome == "passed" && next.Outcome != "passed") throw new InvalidDataException("child-pass-reverted");
            if (prior.Outcome != next.Outcome || prior.ExceptionType != next.ExceptionType ||
                prior.FailureStage != next.FailureStage || prior.ElapsedMilliseconds != next.ElapsedMilliseconds)
                throw new InvalidDataException("invalid-child-snapshot");
        }
        for (var index = 0; index < targets.Length; index++)
        {
            var child = manifest.Cases[index];
            var target = targets[index];
            if (child.Outcome == "running") continue;
            // A canonical file can advance ahead of typed completion evidence.
            // It can recover a failed owner after exit, but cannot prove new passes.
            if (child.Outcome == "passed" && index >= maximumPassedCases) continue;
            target.Outcome = child.Outcome;
            target.ExceptionType = child.ExceptionType;
            target.FailureStage = child.FailureStage;
            target.ElapsedMilliseconds = child.ElapsedMilliseconds;
        }
        return manifest;
    }

    private static void TryMergePartial(RegressionChildRequest request, RegressionCaseResult[] targets, int confirmedCaseCount)
    {
        try { MergeManifest(request, targets, requireFinal: false, maximumPassedCases: confirmedCaseCount); }
        catch { /* Invalid evidence cannot confirm a new pass or hide the primary failure. */ }
        // An owned failure is durable before its completion event or final
        // canonical publication can fail. Recover only that next incomplete
        // owner's failed metadata after confirmed exit, never an untyped pass.
        var index = Array.FindIndex(targets, item => item.Outcome != "passed");
        if (index < 0) return;
        try
        {
            var snapshot = RegressionProcessProtocol.Read<RegressionChildManifest>(RegressionProcessProtocol.SnapshotPath(request, index + 1));
            RegressionProcessProtocol.ValidateManifest(snapshot, request);
            if (snapshot.Cases[index].Outcome is not ("failed" or "timed-out")) return;
            MergeManifest(request, targets, requireFinal: false, snapshot: index + 1, maximumPassedCases: confirmedCaseCount);
        }
        catch { /* Missing or malformed snapshots cannot replace the original failure. */ }
    }

    private static RegressionCaseResult MarkFailure(RegressionCaseResult[] targets, string? currentId, string exceptionType, string stage, bool timedOut)
    {
        var target = targets.FirstOrDefault(item => item.Id == currentId && (timedOut || item.Outcome != "passed"))
            ?? targets.FirstOrDefault(item => item.Outcome != "passed") ?? targets[^1];
        // A failed partition cannot supply coverage after its first unconfirmed
        // owner, even when an ahead-of-events canonical file claims later passes.
        var failedIndex = Array.IndexOf(targets, target);
        foreach (var later in targets.Skip(failedIndex + 1))
        {
            later.Outcome = "not-run";
            later.ExceptionType = later.FailureStage = later.InfrastructureCode = null;
            later.SecondaryExceptionType = later.SecondaryFailureStage = null;
            later.ElapsedMilliseconds = later.SlowActionWarnings = later.ActionOrdinal = 0;
            later.QueueToEntryMilliseconds = null;
        }
        if (target.Outcome is "failed" or "timed-out" && target.ExceptionType is not null)
        {
            if (!timedOut)
            {
                RecordSecondaryFailure(target, exceptionType, stage);
                return target;
            }
            if (target.ExceptionType != exceptionType || target.FailureStage != stage)
                RecordSecondaryFailure(target, target.ExceptionType, target.FailureStage ?? "case");
        }
        // A missing final manifest/exit can invalidate the terminal apparent pass,
        // while earlier durably confirmed successes remain reusable.
        target.Outcome = timedOut ? "timed-out" : "failed";
        target.ExceptionType = exceptionType;
        target.FailureStage = stage;
        return target;
    }

    private static void RecordSecondaryFailure(RegressionCaseResult target, string exceptionType, string stage)
    {
        target.SecondaryExceptionType ??= exceptionType;
        target.SecondaryFailureStage ??= stage;
    }

    internal static ProcessStartInfo CreateStartInfo(string mode, string? requestPath = null)
    {
        var assembly = typeof(RegressionProcessHost).Assembly.Location;
        var apphost = Path.ChangeExtension(assembly, OperatingSystem.IsWindows() ? ".exe" : null);
        var info = new ProcessStartInfo
        {
            FileName = File.Exists(apphost) ? apphost : (Environment.ProcessPath is { } process && Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? process : "dotnet"),
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        if (!File.Exists(apphost)) info.ArgumentList.Add(assembly);
        info.ArgumentList.Add(mode);
        if (requestPath is not null) info.ArgumentList.Add(requestPath);
        return info;
    }

    private static async Task DrainAsync(TextReader reader, BoundedChildOutput output, Func<RegressionProcessEvent, bool>? publish)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        var discardedLine = false;
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory())) != 0)
            {
                output.Append(buffer.AsSpan(0, read));
                if (publish is null) continue;
                for (var index = 0; index < read; index++)
                {
                    var character = buffer[index];
                    if (character == '\n')
                    {
                        if (!discardedLine && line.ToString().StartsWith(RegressionProcessProtocol.Prefix, StringComparison.Ordinal))
                        {
                            try
                            {
                                var record = JsonSerializer.Deserialize<RegressionProcessEvent>(line.ToString()[RegressionProcessProtocol.Prefix.Length..], RegressionProcessProtocol.Options);
                                if (record is null || !publish(record)) output.ProtocolFault = true;
                            }
                            catch { output.ProtocolFault = true; }
                        }
                        line.Clear();
                        discardedLine = false;
                    }
                    else if (!discardedLine)
                    {
                        if (line.Length == RegressionProcessProtocol.MaximumRecordCharacters)
                        {
                            if (line.ToString().StartsWith(RegressionProcessProtocol.Prefix, StringComparison.Ordinal)) output.ProtocolFault = true;
                            line.Clear();
                            discardedLine = true;
                        }
                        else if (character != '\r') line.Append(character);
                    }
                }
            }
            if (publish is not null && line.ToString().StartsWith(RegressionProcessProtocol.Prefix, StringComparison.Ordinal)) output.ProtocolFault = true;
        }
        catch { output.ProtocolFault = true; }
    }

    private sealed class BoundedChildOutput
    {
        private readonly char[] _tail = new char[64 * 1024];
        private int _position;
        internal volatile bool ProtocolFault;
        internal void Append(ReadOnlySpan<char> value)
        {
            foreach (var character in value) { _tail[_position] = character; _position = (_position + 1) % _tail.Length; }
        }
        internal string? SafeProgramFailureType()
        {
            var value = new string(_tail[_position..]) + new string(_tail[.._position]);
            const string prefix = "Regression execution failed (";
            var start = value.LastIndexOf(prefix, StringComparison.Ordinal);
            if (start < 0) return null;
            start += prefix.Length;
            var end = value.IndexOf(").", start, StringComparison.Ordinal);
            if (end < 0 || end - start > 200) return null;
            var type = value[start..end];
            return type.Length > 0 && type.All(character => char.IsAsciiLetterOrDigit(character) || character == '.') ? type : null;
        }
    }

    private sealed class SystemChildProcess : IRegressionChildProcess
    {
        private readonly Process _process;
        internal SystemChildProcess(ProcessStartInfo info)
        {
            _process = Process.Start(info) ?? throw new IOException("child-start-failed");
            Exit = _process.WaitForExitAsync();
        }
        public TextReader Output => _process.StandardOutput;
        public TextReader Error => _process.StandardError;
        public Task Exit { get; }
        public int ExitCode => _process.ExitCode;
        public void KillTree()
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        }
        public void Dispose() => _process.Dispose();
    }

    private sealed class ProgressReporter : IDisposable
    {
        private readonly Channel<string> _messages = Channel.CreateBounded<string>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        private int _retired;
        private readonly Task _completion;
        internal Task Completion => _completion;
        internal ProgressReporter(TextWriter writer)
        {
            _completion = Task.Run(async () =>
            {
                await foreach (var message in _messages.Reader.ReadAllAsync())
                {
                    if (Volatile.Read(ref _retired) != 0) break;
                    try { writer.WriteLine(message); } catch { }
                }
            });
        }
        internal void Publish(string message)
        {
            if (Volatile.Read(ref _retired) == 0) _messages.Writer.TryWrite(message);
        }
        public void Dispose()
        {
            Interlocked.Exchange(ref _retired, 1);
            _messages.Writer.TryComplete();
        }
    }
}
