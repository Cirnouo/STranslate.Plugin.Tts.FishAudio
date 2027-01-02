using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using iNKORE.UI.WPF.Modern;
using iNKORE.UI.WPF.Modern.Controls;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static StaTestHost;
using static TestAssertions;

internal static class SearchAdjustmentControlSuite
{
    internal static async Task RunAllAsync(string? group = null, string? proofDirectory = null)
    {
        if (group is "geometry")
        {
            await RunGeometryAsync(proofDirectory);
            return;
        }
        if (group is "intent")
        {
            await RunOnStaThreadAsync(PendingRefreshKeepsLatestSelectionAsync);
            return;
        }
        if (group is "drafts")
        {
            await RunOnStaThreadAsync(LanguageChangesStayLocalAsync);
            return;
        }
        if (group is "proof")
        {
            var contexts = new List<(string, bool)> { ("en", false), ("en", true), ("ru", true) };
            if (!string.IsNullOrEmpty(proofDirectory)) contexts.AddRange([("zh-cn", false), ("zh-cn", true)]);
            foreach (var (locale, dark) in contexts)
                await ObserveMatrixActionAsync($"proof/{locale}/{dark}", stage => GeometryAndFlags(locale, dark, 1.25, stage, proofDirectory));
            await RunOnStaThreadAsync(() => ShortViewportScrollsWithPage(proofDirectory));
            return;
        }
        if (group is "lifetime")
        {
            await RunOnStaThreadAsync(InlineLifetime);
            await RunOnStaThreadAsync(WindowAndScrollLifetime);
            foreach (var testCase in VoiceProfileMaterialSuite.CreateMaterialCases()) await testCase.Run();
            return;
        }
        if (group is "material")
        {
            foreach (var testCase in VoiceProfileMaterialSuite.CreateMaterialCases()) await testCase.Run();
            return;
        }
        if (group is "radio")
        {
            foreach (var dark in new[] { false, true }) await RunOnStaThreadAsync(() => SortSegmentsReflectSelection(dark));
            return;
        }
        if (group is "edges")
        {
            await RunOnStaThreadAsync(() => ShortViewportScrollsWithPage(proofDirectory));
            await ObserveViewportActionAsync(ResultsFollowInlineOptions);
            return;
        }
        if (group is "titles")
        {
            await RunOnStaThreadAsync(CaptionsAndKeyboardRefreshAsync);
            return;
        }
        foreach (var testCase in CreateCases(proofDirectory))
            await testCase.Run();
    }

    internal static IReadOnlyList<(string Id, Func<Task> Run)> CreateCases(string? proofDirectory = null)
    {
        var cases = new List<(string Id, Func<Task> Run)>
        {
            ("popup.search-adjustment/native/captions-keyboard-apply", () => RunOnStaThreadAsync(CaptionsAndKeyboardRefreshAsync)),
        };
        foreach (var dark in new[] { false, true })
            cases.Add(($"popup.search-adjustment/native/radio/{(dark ? "dark" : "light")}", () => RunOnStaThreadAsync(() => SortSegmentsReflectSelection(dark))));
        cases.AddRange(new (string Id, Func<Task> Run)[]
        {
            ("popup.search-adjustment/native/drafts-apply-tile-input", () => RunOnStaThreadAsync(LanguageChangesStayLocalAsync)),
            ("popup.search-adjustment/native/clear-and-focus", () => RunOnStaThreadAsync(ClearRestoresFocusAsync)),
            ("popup.search-adjustment/native/by-id-progress", () => RunOnStaThreadAsync(ByIdProgressAsync)),
            ("popup.search-adjustment/native/tag-chips", () => RunOnStaThreadAsync(TagChipsAreIndependentAsync)),
            ("popup.search-adjustment/native/removable-chips", () => RunOnStaThreadAsync(ChipsAndResultsAreIndependentAsync)),
            ("popup.search-adjustment/native/held-apply-reopens-intent", () => RunOnStaThreadAsync(PendingRefreshKeepsLatestSelectionAsync)),
            ("popup.search-adjustment/native/overlay-ownership", () => RunOnStaThreadAsync(InlineLifetime)),
            ("popup.search-adjustment/native/window-scroll-lifetime", () => RunOnStaThreadAsync(WindowAndScrollLifetime)),
            ("popup.search-adjustment/native/short-viewport", () => RunOnStaThreadAsync(() => ShortViewportScrollsWithPage(proofDirectory))),
            ("popup.search-adjustment/native/viewport-lifecycle", () => ObserveViewportActionAsync(ResultsFollowInlineOptions)),
        });
        cases.AddRange(VoiceProfileMaterialSuite.CreateMaterialCases());
        cases.AddRange(CreateGeometryCases(proofDirectory));
        return cases;
    }

    private static async Task RunGeometryAsync(string? proofDirectory)
    {
        foreach (var testCase in CreateGeometryCases(proofDirectory))
            await testCase.Run();
    }

    private static IReadOnlyList<(string Id, Func<Task> Run)> CreateGeometryCases(string? proofDirectory)
    {
        var cases = new List<(string Id, Func<Task> Run)>();
        foreach (var locale in UiLocales.All)
        foreach (var dark in new[] { false, true })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        {
            var scale = dpi switch { 1 => "1", 1.25 => "1-25", _ => "1-5" };
            cases.Add(($"popup.search-adjustment/native/geometry/{locale}/{(dark ? "dark" : "light")}/dpi-{scale}",
                () => ObserveMatrixActionAsync($"{locale}/{(dark ? "dark" : "light")}/{dpi * 100:0}%",
                    stage => GeometryAndFlags(locale, dark, dpi, stage, proofDirectory))));
        }
        return cases;
    }

    internal static async Task ObserveMatrixActionAsync(string name, Action<Action<string>> action,
        Func<Action, TimeSpan, Task>? dispatch = null, Func<Task, Task>? observe = null, Action<string>? write = null, TimeProvider? observationTimeProvider = null,
        string prefix = "search-adjustment", string details = "320/400/480/640 DIP.", TimeSpan? executionTimeout = null)
    {
        var actionTimeout = executionTimeout ?? RegressionExecution.Timeout;
        var elapsed = Stopwatch.StartNew();
        var phases = new ConcurrentQueue<string>();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? actionFailure = null;
        long enteredAt = -1;
        var phaseAttempts = 0;
        void Stage(string phase)
        {
            if (Interlocked.Increment(ref phaseAttempts) <= 256)
                phases.Enqueue($"{elapsed.ElapsedMilliseconds}ms thread={Environment.CurrentManagedThreadId}: {phase}");
        }
        Task ReportAsync(bool failed, bool observeCompletion) => RegressionDiagnostics.RunAsync(async retired =>
        {
            if (observeCompletion)
            {
                try
                {
                    await (observe ?? (pending => pending))(completion.Task).ConfigureAwait(false);
                    Stage("same action observation completed; original deadline remains failed");
                }
                catch (Exception error) { Stage($"same action observation ended ({error.GetType().Name}); original deadline remains failed"); }
            }
            if (failed)
            {
                foreach (var phase in phases)
                {
                    if (retired()) break;
                    try { (write ?? Console.WriteLine)($"[{prefix}/{name}] {phase}"); } catch { }
                }
            }
            else if (!retired())
            {
                try { (write ?? Console.WriteLine)($"[{prefix}/{name}] completed in {elapsed.ElapsedMilliseconds}ms; entry={Volatile.Read(ref enteredAt)}ms; phases={phases.Count}; deadline={actionTimeout.TotalSeconds}s; {details}"); } catch { }
            }
        }, observationTimeProvider);
        Stage(FormattableString.Invariant($"queued with {(executionTimeout is null ? "shared" : "explicit")} {actionTimeout.TotalSeconds}s action deadline"));
        try
        {
            await (dispatch ?? ((callback, timeout) => RunOnStaThreadAsync(callback, timeout)))(() =>
            {
                Interlocked.Exchange(ref enteredAt, elapsed.ElapsedMilliseconds);
                Stage("entered");
                try { action(Stage); }
                catch (Exception error) { Volatile.Write(ref actionFailure, error); Stage($"action failed ({error.GetType().Name})"); throw; }
                finally { Stage("action completed"); completion.TrySetResult(); }
            }, actionTimeout);
            await ReportAsync(false, false).ConfigureAwait(false);
        }
        catch (RegressionExecutionTimeoutException error) when (!ReferenceEquals(error, Volatile.Read(ref actionFailure)))
        {
            Stage(Volatile.Read(ref enteredAt) < 0 ? "outer deadline before entry; observing same action off STA for at most 10s" : "outer deadline after entry; observing same action off STA for at most 10s");
            await ReportAsync(true, true).ConfigureAwait(false);
            throw;
        }
        catch
        {
            await ReportAsync(true, false).ConfigureAwait(false);
            throw;
        }
    }

    private static Task BoundMatrixObservation(Task observation, TimeProvider? timeProvider = null) =>
        RegressionDiagnostics.BoundAsync(observation, timeProvider);

    internal static async Task MatrixDiagnosticsPreserveFailuresWithoutRetryAsync()
    {
        var outer = new RegressionExecutionTimeoutException();
        Action? queued = null;
        var runs = 0;
        var observations = 0;
        Exception? caught = null;
        var output = new List<string>();
        TimeSpan? explicitBudget = null;
        try
        {
            await ObserveMatrixActionAsync("queued-fixture", stage => { runs++; stage("action body"); },
                dispatch: (callback, timeout) => { explicitBudget = timeout; queued = callback; throw outer; },
                observe: async completion => { observations++; queued!(); await completion; }, write: output.Add, executionTimeout: TimeSpan.FromSeconds(20));
        }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(outer, caught), "Observing a queued action must preserve the original outer deadline exception");
        AssertEqual(1, observations, "An outer deadline must observe only its same queued action once");
        AssertEqual(1, runs, "Observation must execute that queued action once, without a replacement or retry");
        AssertEqual(true, output.Any(line => line.Contains("before entry", StringComparison.Ordinal)), "A pre-entry deadline must report its queue boundary");
        AssertEqual(true, output.Any(line => line.Contains("action body", StringComparison.Ordinal)), "Failure output must retain the recorded phases");
        AssertEqual<TimeSpan?>(TimeSpan.FromSeconds(20), explicitBudget, "The explicit action budget must reach the dispatch boundary");
        AssertEqual(true, output.Any(line => line.Contains("queued with explicit 20s action deadline", StringComparison.Ordinal)), "The queued diagnostic must describe the budget passed to dispatch");

        var inner = new TimeoutException("Synthetic action timeout");
        runs = 0; observations = 0; caught = null; output.Clear();
        try
        {
            await ObserveMatrixActionAsync("inner-fixture", _ => { runs++; throw inner; },
                dispatch: (callback, _) => { callback(); return Task.CompletedTask; },
                observe: _ => { observations++; return Task.CompletedTask; }, write: output.Add);
        }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(inner, caught), "An action-owned timeout must remain the original failure");
        AssertEqual(0, observations, "An action-owned timeout must not be observed as an outer deadline");
        AssertEqual(1, runs, "An action-owned timeout must not run the action again");

        // Inspect the real helper's Task directly so an early expiry cannot hide
        // behind scheduling of the outer async catch/continuation.
        var exactClock = new ManualStreamingTimeProvider();
        var incomplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exactBound = BoundMatrixObservation(incomplete.Task, exactClock);
        exactClock.Advance(TimeSpan.FromMilliseconds(9999));
        AssertEqual(false, exactBound.IsCompleted, "The real observation bound stays incomplete at 9999ms");
        exactClock.Advance(TimeSpan.FromMilliseconds(1));
        AssertEqual(true, exactBound.IsCompleted, "The real observation bound expires at exactly 10000ms");
        try { await exactBound; throw new InvalidOperationException("The observation did not expire"); }
        catch (TimeoutException) { }
        AssertEqual(false, incomplete.Task.IsCompleted, "The bound never cancels or replaces its incomplete observation");
        incomplete.SetResult();

        caught = null; observations = 0; runs = 0; output.Clear();
        var dispatches = 0;
        var clock = new ManualStreamingTimeProvider();
        var observing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? sameCompletion = null;
        var bounded = ObserveMatrixActionAsync("observation-fixture", _ => runs++,
            dispatch: (callback, _) => { dispatches++; queued = callback; throw outer; },
            observe: completion => { sameCompletion = completion; observations++; observing.TrySetResult(); return completion; },
            write: output.Add, observationTimeProvider: clock);
        await observing.Task.WaitAsync(RegressionExecution.Timeout);
        clock.Advance(TimeSpan.FromMilliseconds(9999));
        AssertEqual(false, bounded.IsCompleted, "The real diagnostic observation remains pending at 9999ms");
        AssertEqual(false, sameCompletion!.IsCompleted, "The same queued action is still incomplete before expiration");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        try { await bounded.WaitAsync(RegressionExecution.Timeout); }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(outer, caught), "The real 10000ms observation deadline must preserve original outer-error identity");
        AssertEqual(1, observations, "An incomplete action gets exactly one bounded observation");
        AssertEqual(1, dispatches, "Expiration never dispatches a replacement or retry");
        AssertEqual(0, runs, "Expiration does not execute or replace the queued action");
        AssertEqual(false, sameCompletion.IsCompleted, "Expiration does not cancel the original action/completion");
        AssertEqual(0, output.Count, "An expired observation may leave output absent rather than grant writing another allowance");
        queued!();
        await sameCompletion.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, runs, "The original action can still complete exactly once after diagnostic expiration");

        output.Clear();
        TimeSpan? defaultBudget = null;
        await ObserveMatrixActionAsync("success-fixture", stage => stage("buffered private phase"),
            dispatch: (callback, timeout) => { defaultBudget = timeout; callback(); return Task.CompletedTask; }, write: output.Add);
        AssertEqual(1, output.Count, "A successful action emits one compact line");
        AssertEqual(false, output[0].Contains("buffered private phase", StringComparison.Ordinal), "Successful output keeps the detailed phase buffer private");
        AssertEqual<TimeSpan?>(TimeSpan.FromSeconds(120), defaultBudget, "An omitted action budget must use the shared execution dispatch boundary");
        AssertEqual(true, output[0].Contains("deadline=120s", StringComparison.Ordinal), "Matrix success diagnostics describe the actual shared dispatch guard");
    }

    private static async Task ObserveViewportActionAsync(Func<Action<string>, Task> action,
        Func<Func<Task>, TimeSpan, Task>? dispatch = null, Func<Task, Task>? observe = null,
        Action<string>? write = null, TimeProvider? observationTimeProvider = null, Func<Action, Task>? scheduleReport = null)
    {
        var executionTimeout = RegressionExecution.Timeout;
        var elapsed = Stopwatch.StartNew();
        var phases = new ConcurrentQueue<string>();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? actionFailure = null;
        long enteredAt = -1;
        var phaseAttempts = 0;
        void Stage(string phase)
        {
            try
            {
                if (Interlocked.Increment(ref phaseAttempts) <= 256)
                    phases.Enqueue($"{elapsed.ElapsedMilliseconds}ms thread={Environment.CurrentManagedThreadId}: {phase}");
            }
            catch { /* Phase reporting cannot replace the action outcome. */ }
        }
        void Write(string text) { try { (write ?? Console.WriteLine)(text); } catch { /* Preserve the primary outcome. */ } }
        Task ReportAsync(bool failed, bool observeCompletion)
        {
            return RegressionDiagnostics.RunAsync(async retired =>
            {
                try
                {
                    if (observeCompletion)
                    {
                        try
                        {
                            await (observe ?? (pending => pending))(completion.Task).ConfigureAwait(false);
                            var eventual = Volatile.Read(ref actionFailure);
                            Stage(eventual is null ? "same action completed after cleanup; original deadline remains failed" : $"same action failed after cleanup ({eventual.GetType().Name}); original deadline remains failed");
                        }
                        catch (Exception observationFailure) { Stage($"same action observation ended ({observationFailure.GetType().Name}); original deadline remains failed"); }
                    }
                    if (retired()) return;
                    await (scheduleReport ?? (report => Task.Run(report)))(() =>
                    {
                        if (failed)
                        {
                            foreach (var phase in phases)
                            {
                                if (retired()) break;
                                Write($"[search-viewport] {phase}");
                            }
                        }
                        else if (!retired())
                            Write(FormattableString.Invariant($"[search-viewport] completed in {elapsed.ElapsedMilliseconds}ms; entry={Volatile.Read(ref enteredAt)}ms; phases={phases.Count}; execution={executionTimeout.TotalSeconds}s; complete same-source viewport chain."));
                    }).ConfigureAwait(false);
                }
                catch { /* Best-effort diagnostics cannot replace the original outcome. */ }
            }, observationTimeProvider);
        }
        Stage(FormattableString.Invariant($"queued with shared {executionTimeout.TotalSeconds}s async action deadline"));
        Func<Task> callback = async () =>
        {
            Interlocked.Exchange(ref enteredAt, elapsed.ElapsedMilliseconds);
            Stage("entered");
            try { await action(Stage); }
            catch (Exception error) { Volatile.Write(ref actionFailure, error); Stage($"action failed ({error.GetType().Name})"); throw; }
            finally
            {
                Stage("action completed after original source and VM cleanup/unwind");
                completion.TrySetResult();
            }
        };
        try
        {
            await (dispatch ?? ((body, timeout) => RunOnStaThreadAsync(body, timeout)))(callback, executionTimeout).ConfigureAwait(false);
            await ReportAsync(false, observeCompletion: false).ConfigureAwait(false);
        }
        catch (RegressionExecutionTimeoutException error) when (!ReferenceEquals(error, Volatile.Read(ref actionFailure)))
        {
            Stage(Volatile.Read(ref enteredAt) < 0 ? "outer deadline before entry; observing same action off STA for at most 10s" : "outer deadline after entry; observing same action off STA for at most 10s");
            await ReportAsync(true, observeCompletion: true).ConfigureAwait(false);
            throw;
        }
        catch
        {
            await ReportAsync(true, observeCompletion: false).ConfigureAwait(false);
            throw;
        }
    }

    internal static async Task ViewportDiagnosticsPreserveAsyncCompletionAndFailuresAsync()
    {
        var output = new List<string>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TimeSpan? budget = null;
        var runs = 0;
        var cleanup = false;
        var pending = ObserveViewportActionAsync(async stage =>
        {
            runs++; stage("private held phase"); entered.SetResult();
            try { await release.Task; }
            finally { cleanup = true; }
        }, dispatch: (callback, timeout) => { budget = timeout; return callback(); }, write: output.Add);
        await entered.Task.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(false, pending.IsCompleted, "The async viewport observer cannot accept an action before its await completes");
        AssertEqual(0, output.Count, "An incomplete action cannot publish a success summary");
        release.SetResult();
        await pending.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, cleanup, "Successful completion follows the complete action's cleanup");
        AssertEqual(1, runs, "An async action executes exactly once");
        AssertEqual<TimeSpan?>(TimeSpan.FromSeconds(120), budget, "The shared execution budget reaches injected async dispatch");
        AssertEqual(1, output.Count, "Success emits one compact summary");
        AssertEqual(true, output[0].Contains("execution=120s", StringComparison.Ordinal), "Success diagnostics use the same dispatched duration");
        AssertEqual(false, output[0].Contains("private held phase", StringComparison.Ordinal), "Success does not dump buffered private phases");

        var inner = new TimeoutException("Synthetic action-owned timeout");
        var outer = new RegressionExecutionTimeoutException();
        Exception? caught = null;
        var observations = 0;
        output.Clear();
        try
        {
            await ObserveViewportActionAsync(async _ => { await Task.Yield(); throw inner; },
                dispatch: (callback, _) => callback(), observe: _ => { observations++; return Task.CompletedTask; }, write: _ => throw new IOException("Synthetic reporting failure"));
        }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(inner, caught), "An async action-owned timeout retains identity even if failure reporting throws");
        AssertEqual(0, observations, "An action-owned timeout must bypass outer-deadline observation");

        Func<Task>? queued = null;
        var dispatches = 0;
        runs = 0; observations = 0; caught = null; cleanup = false; output.Clear();
        var cleanupObserved = false;
        try
        {
            await ObserveViewportActionAsync(async stage => { runs++; try { await Task.Yield(); stage("late original action"); } finally { cleanup = true; } },
                dispatch: (callback, timeout) => { dispatches++; budget = timeout; queued = callback; throw outer; },
                observe: async completion => { observations++; await queued!(); await completion; cleanupObserved = cleanup; }, write: output.Add);
        }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(outer, caught), "Late original completion cannot turn an outer deadline into success");
        AssertEqual(true, cleanupObserved, "Same-action completion is published after cleanup");
        AssertEqual(1, dispatches, "Late completion must not dispatch replacement work");
        AssertEqual(1, runs, "Only the same queued callback may run");
        AssertEqual(1, observations, "An outer timeout observes its one original completion");
        AssertEqual<TimeSpan?>(TimeSpan.FromSeconds(120), budget, "Failure dispatch receives the shared execution budget");
        AssertEqual(true, output.Any(line => line.Contains("queued with shared 120s async action deadline", StringComparison.Ordinal)), "Failure diagnostics describe the dispatched duration");

        var secondary = new IOException("Synthetic observation failure");
        caught = null; observations = 0; output.Clear();
        try
        {
            await ObserveViewportActionAsync(_ => Task.CompletedTask,
                dispatch: (callback, _) => { queued = callback; throw outer; },
                observe: _ => { observations++; throw secondary; }, write: output.Add);
        }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(outer, caught), "A secondary observation fault cannot replace the primary deadline");
        AssertEqual(1, observations, "A secondary failure does not retry observation");
        AssertEqual(true, output.Any(line => line.Contains("observation ended (IOException)", StringComparison.Ordinal)), "A finite observation fault is reported while diagnostic time remains");
        await queued!();

        var clock = new ObservationRegistrationClock();
        var observing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? sameCompletion = null;
        dispatches = 0; runs = 0; observations = 0; caught = null; output.Clear();
        var bounded = ObserveViewportActionAsync(_ => { runs++; return Task.CompletedTask; },
            dispatch: (callback, _) => { dispatches++; queued = callback; throw outer; },
            observe: completion => { sameCompletion = completion; observations++; observing.SetResult(); return completion; },
            write: output.Add, observationTimeProvider: clock);
        await observing.Task.WaitAsync(RegressionExecution.Timeout);
        await clock.TimerCreated.Task.WaitAsync(RegressionExecution.Timeout);
        clock.Advance(TimeSpan.FromMilliseconds(9999));
        AssertEqual(false, bounded.IsCompleted, "The same-action observer cannot expire before 10000ms");
        AssertEqual(false, sameCompletion!.IsCompleted, "The original callback is still incomplete at 9999ms");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        try { await bounded.WaitAsync(RegressionExecution.Timeout); }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(outer, caught), "Observation expiry preserves the original deadline identity");
        AssertEqual(1, dispatches, "Observation expiry must not dispatch a replacement or retry");
        AssertEqual(1, observations, "Observation expires after its single bounded attempt");
        AssertEqual(0, runs, "Expiry does not run queued replacement work");
        AssertEqual(false, sameCompletion.IsCompleted, "Observation expiry cannot cancel or complete the original action");
        AssertEqual(1, clock.TimerCount, "Observation and best-effort output share exactly one diagnostic deadline");
        await queued!();
        await sameCompletion.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, runs, "Only the original action completes after expiry");

        await ViewportReportingSharesOneBoundedAllowanceAsync();
    }

    private static async Task ViewportReportingSharesOneBoundedAllowanceAsync()
    {
        foreach (var scenario in new[] { "owned-writer", "outer-partial-observation", "successful-summary" })
        {
            var clock = new ObservationRegistrationClock();
            var primary = new IOException("Synthetic held-reporter action fault");
            var outer = new RegressionExecutionTimeoutException();
            var actionRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var observing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reporterEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reportCreated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reporterRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var writerRelease = new ManualResetEventSlim();
            Task actionTask = Task.CompletedTask;
            Task reportTask = Task.CompletedTask;
            var runs = 0;
            var writes = 0;
            Exception? caught = null;
            var pending = ObserveViewportActionAsync(async _ =>
            {
                runs++;
                if (scenario == "owned-writer") { await Task.Yield(); throw primary; }
                if (scenario == "outer-partial-observation") await actionRelease.Task;
            }, dispatch: (callback, _) =>
            {
                actionTask = callback();
                if (scenario == "outer-partial-observation") throw outer;
                return actionTask;
            }, observe: completion => { observing.SetResult(); return completion; },
                write: _ =>
                {
                    Interlocked.Increment(ref writes);
                    if (scenario == "owned-writer") { reporterEntered.SetResult(); writerRelease.Wait(); }
                }, observationTimeProvider: clock, scheduleReport: report =>
                {
                    reportTask = scenario == "owned-writer" ? Task.Run(report) : Task.Run(async () =>
                    {
                        reporterEntered.SetResult();
                        await reporterRelease.Task;
                        report();
                    });
                    reportCreated.SetResult();
                    return reportTask;
                });
            try
            {
                await clock.TimerCreated.Task.WaitAsync(RegressionExecution.Timeout);
                if (scenario == "outer-partial-observation")
                {
                    await observing.Task.WaitAsync(RegressionExecution.Timeout);
                    clock.Advance(TimeSpan.FromSeconds(7));
                    actionRelease.SetResult();
                }
                await reporterEntered.Task.WaitAsync(RegressionExecution.Timeout);
                await reportCreated.Task.WaitAsync(RegressionExecution.Timeout);
                AssertEqual(1, clock.ActiveTimers, "Reporting retains the original active guard after observation/scheduling");
                AssertEqual(1, clock.TimerCount, "Reporting cannot renew the diagnostic allowance after partial observation");
                clock.Advance(TimeSpan.FromMilliseconds(scenario == "outer-partial-observation" ? 2999 : 9999));
                AssertEqual(false, pending.IsCompleted, "Held reporting remains incomplete at total 9999ms");
                clock.Advance(TimeSpan.FromMilliseconds(1));
                try { await pending.WaitAsync(RegressionExecution.Timeout); }
                catch (Exception error) { caught = error; }
                AssertEqual(true, scenario == "successful-summary" ? caught is null : ReferenceEquals(scenario == "owned-writer" ? primary : outer, caught),
                    "At total 10000ms auxiliary reporting preserves the exact original success or failure");
                AssertEqual(1, runs, "Held reporting never retries or replaces the original action");
                AssertEqual(false, reportTask.IsCompleted, "The outcome returns while the external writer or reporter is still held");
                AssertEqual(scenario == "owned-writer" ? 1 : 0, writes, "Held scheduling cannot emit a success or failure before release");
            }
            finally
            {
                actionRelease.TrySetResult();
                reporterRelease.TrySetResult();
                writerRelease.Set();
                try { await actionTask.WaitAsync(RegressionExecution.Timeout); } catch (IOException error) when (ReferenceEquals(error, primary)) { }
                await reportTask.WaitAsync(RegressionExecution.Timeout);
                try { await pending.WaitAsync(RegressionExecution.Timeout); }
                catch (Exception error) when (ReferenceEquals(error, primary) || ReferenceEquals(error, outer)) { }
            }
            AssertEqual(scenario == "owned-writer" ? 1 : 0, writes, "Retirement suppresses later buffered output after the allowance expires");
        }
    }

    private sealed class ObservationRegistrationClock : TimeProvider
    {
        private readonly ManualStreamingTimeProvider _clock = new();
        internal TaskCompletionSource TimerCreated { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int TimerCount;
        internal int ActiveTimers;
        public override long TimestampFrequency => _clock.TimestampFrequency;
        public override long GetTimestamp() => _clock.GetTimestamp();
        public override DateTimeOffset GetUtcNow() => _clock.GetUtcNow();
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = _clock.CreateTimer(callback, state, dueTime, period);
            Interlocked.Increment(ref TimerCount);
            Interlocked.Increment(ref ActiveTimers);
            TimerCreated.TrySetResult();
            return new TrackedTimer(this, timer);
        }
        internal void Advance(TimeSpan elapsed) => _clock.Advance(elapsed);
        private sealed class TrackedTimer(ObservationRegistrationClock owner, ITimer timer) : ITimer
        {
            private int _disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);
            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                { timer.Dispose(); Interlocked.Decrement(ref owner.ActiveTimers); }
            }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private static FrameworkElement Control(SettingsView view)
    {
        var control = view.FindName("SearchAdjustments") as FrameworkElement;
        AssertNotNull(control, "Search options belong to the compiled settings view");
        return control!;
    }

    private static T Part<T>(FrameworkElement control, string name) where T : class => (T)control.FindName(name);
    private static Button Trigger(FrameworkElement control) =>
        Part<Button>(AncestorsAndSelf(control).OfType<SettingsView>().Single(), "AdjustmentButton");
    private static void ToggleOptions(FrameworkElement control)
    {
        Trigger(control).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Drain();
    }
    private static bool IsOpen(FrameworkElement control) => control.IsVisible;

    private static void AssertAdjustmentState(Button trigger, bool expanded, bool adjusted)
    {
        var icon = (Grid)trigger.Content;
        var ink = trigger.FindResource(expanded ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
        var strokes = icon.Children.OfType<System.Windows.Shapes.Shape>().Where(shape => shape.Stroke is not null).ToArray();
        AssertEqual(3, strokes.Length, "The lines and both knobs have visible strokes");
        foreach (var stroke in strokes)
            AssertEqual(ink, stroke.Stroke, "The sliders reflect expansion independently of the applied filters");
        var indicator = icon.Children.OfType<System.Windows.Shapes.Ellipse>().Single(shape => shape.Fill is not null);
        AssertEqual(adjusted, indicator.IsVisible, "The dot reflects nondefault criteria independently of expansion");
    }

    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    private static HwndSource Attach(FrameworkElement view, int width = 480)
    {
        var screenDpi = VisualTreeHelper.GetDpi(new DrawingVisual());
        var source = new HwndSource(new HwndSourceParameters("Fish Audio search adjustment fixture")
        {
            Width = (int)Math.Ceiling(width * screenDpi.DpiScaleX),
            Height = (int)Math.Ceiling(1600 * screenDpi.DpiScaleY),
            WindowStyle = unchecked((int)0x80000000), PositionX = 120, PositionY = 120,
        });
        source.RootVisual = view;
        SettingsLayoutSuite.Layout(view, width);
        return source;
    }

    private static async Task ByIdProgressAsync()
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings);
        vm.SwitchToByIdCommand.Execute(null);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var source = Attach(view, 320);
        var submit = Visuals(view).OfType<Button>().Single(button => button.Command == vm.SubmitVoiceIdCommand);
        var input = Part<TextBox>(view, "VoiceIdInputBox");
        input.Text = "11111111111111111111111111111111";
        Drain();
        var size = submit.RenderSize;
        var idleName = AutomationProperties.GetName(submit);
        var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => first.Task;
        var pending = vm.SubmitVoiceIdCommand.ExecuteAsync(null);
        try
        {
            Drain();
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_InProgress"), AutomationProperties.GetName(submit),
                "By-ID announces a pending lookup");
            var spinner = Visuals(submit).OfType<Grid>().Single(grid => grid.RenderTransform is RotateTransform);
            var magnifier = Visuals(submit).OfType<FontIcon>().Single();
            var search = Part<Grid>(view, "SearchProgress");
            bool Animated() => ((RotateTransform)spinner.RenderTransform).HasAnimatedProperties;
            AssertEqual(true, spinner.IsVisible && Animated() && !magnifier.IsVisible && submit.RenderSize == size
                && spinner.Style == search.Style && ((FrameworkElement)spinner.Children[0]).Style == ((FrameworkElement)search.Children[0]).Style,
                "By-ID replaces the magnifier in place with the same animated ring as Search");

            input.Text = "22222222222222222222222222222222";
            Drain();
            AssertEqual(true, !spinner.IsVisible && !Animated() && magnifier.IsVisible,
                "Editing the ID retires the animation before the old request completes");
            http.GetAsyncHandler = (_, _, _) => second.Task;
            var current = vm.SubmitVoiceIdCommand.ExecuteAsync(null);
            first.SetResult("""{"_id":"11111111111111111111111111111111","title":"Old"}""");
            await pending.WaitAsync(RegressionExecution.Timeout);
            Drain();
            AssertEqual(true, spinner.IsVisible && Animated() && !magnifier.IsVisible, "A stale response cannot stop a newer lookup's animation");
            second.SetResult("""{"_id":"22222222222222222222222222222222","title":"New"}""");
            await current.WaitAsync(RegressionExecution.Timeout);
            Drain();
            AssertEqual(true, !spinner.IsVisible && !Animated() && magnifier.IsVisible && submit.RenderSize == size
                && AutomationProperties.GetName(submit) == idleName && vm.ByIdResults.Count == 1,
                "Publishing the new result restores the idle icon and accessible name");
        }
        finally
        {
            first.TrySetCanceled();
            second.TrySetCanceled();
        }
    }

    private static async Task CaptionsAndKeyboardRefreshAsync()
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":0,"items":[]}""";
        var clock = new ManualStreamingTimeProvider();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings,
            null, null, discoveryTimeProvider: clock);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var source = Attach(view);
        var control = Control(view);
        ToggleOptions(control);
        AssertEqual("Relevance first", Part<RadioButton>(control, "RelevanceRadio").Content as string,
            "Each native sort choice presents only its readable title without helper descriptions");
        AssertEqual("Most used first", Part<RadioButton>(control, "PopularityRadio").Content as string, "Popularity retains its rich title");
        AssertEqual("Newest first", Part<RadioButton>(control, "CreationRadio").Content as string, "Creation order retains its rich title");
        AssertNotNull(control.FindName("LanguageTiles"), "The language toggle group must be present");
        var requests = 0;
        var tile = Tiles(control).Single(item => (string)item.Tag == "en");
        foreach (var key in new[] { Key.Enter, Key.Space })
        {
            var phases = new List<string>();
            string State() => $"checked={tile.IsChecked}; focused={tile.IsKeyboardFocused}; pressed={tile.IsPressed}; captured={tile.IsMouseCaptured}";
            phases.Add($"{key}/before-focus: {State()}");
            tile.Focus();
            phases.Add($"{key}/after-focus: {State()}");
            var previous = tile.IsChecked;
            LocalKey(tile, key, phase => phases.Add($"{key}/{phase}: {State()}")); Drain();
            phases.Add($"{key}/after-drain: {State()}");
            try { AssertEqual(previous != true, tile.IsChecked, "Enter and Space keep native local toggle behavior"); }
            catch { foreach (var phase in phases) Console.WriteLine($"[search-keyboard] {phase}"); throw; }
            AssertEqual(true, IsOpen(control), "Tile keyboard activation preserves the panel");
            AssertEqual(requests, http.GetCallCount, "A keyboard language toggle is local just like a click");
            AdvanceLanguageClock(clock, 250);
            AssertEqual(requests, http.GetCallCount, "A keyboard toggle only edits the draft");
        }
        foreach (var (name, key) in new[] { ("CreationRadio", Key.Space), ("PopularityRadio", Key.Enter) })
        {
            var choice = Part<RadioButton>(control, name);
            choice.Focus();
            LocalKey(choice, key, _ =>
            {
                var surface = (Border)choice.Template.FindName("SegmentSurface", choice);
                AssertEqual(true, surface.BorderBrush is SolidColorBrush { Color.A: 0 }, "Keyboard activation keeps the sort border transparent");
            });
            Drain();
            AssertEqual(true, choice.IsChecked, "Native keyboard activation selects the focused segment");
            AssertEqual(true, IsOpen(control), "Radio activation keeps the panel open");
            AssertEqual(requests, http.GetCallCount, "Keyboard sorting only edits the draft");
        }
        AssertEqual("task_count", vm.SearchSort, "The last keyboard selection is active immediately");
        AssertEqual(true, Escape(Part<RadioButton>(control, "PopularityRadio")).Handled, "Escape collapses options from a radio");
        AssertEqual(false, IsOpen(control), "Escape collapses the inline options");
        AssertEqual(requests, http.GetCallCount, "Collapsing never submits the options again");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(requests + 1, http.GetCallCount, "Explicit Search remains available with the new filters");
    }

    // This hidden HWND cannot acquire OS keyboard focus. Exercise native class
    // handlers with an explicit focus-state fixture; physical Tab is host acceptance.
    private static void LocalKey(FrameworkElement target, Key key, Action<string>? observe = null)
    {
        var focusKey = (DependencyPropertyKey)typeof(UIElement).GetField("IsKeyboardFocusedPropertyKey", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var previous = target.IsKeyboardFocused;
        target.SetValue(focusKey, true);
        try
        {
            if (key == Key.Space)
                NativeKeyboardStateFixture.Run((HwndSource)PresentationSource.FromVisual(target)!, RaiseEvents);
            else RaiseEvents();

            void RaiseEvents()
            {
                foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent, Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent })
                {
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, Environment.TickCount, key)
                    { RoutedEvent = routed, Source = target };
                    target.RaiseEvent(args);
                    observe?.Invoke($"{routed.Name}/handled={args.Handled}");
                }
            }
        }
        finally { target.SetValue(focusKey, previous); }
    }

    private static ToggleButton[] Tiles(FrameworkElement control) => Part<Panel>(control, "LanguageTiles").Children.OfType<ToggleButton>().ToArray();

    private static void Toggle(FrameworkElement control, string code)
    {
        var tile = Tiles(control).Single(item => (string)item.Tag == code);
        var peer = UIElementAutomationPeer.CreatePeerForElement(tile)!;
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        Drain();
    }
    private static string[] Selected(FrameworkElement control) => Tiles(control).Where(tile => tile.IsChecked == true).Select(tile => (string)tile.Tag).ToArray();

    private static void AdvanceLanguageClock(ManualStreamingTimeProvider clock, int milliseconds)
    {
        clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
        // Let a posted delay continuation run at normal priority before observing the GET.
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
    }

    private static async Task LanguageChangesStayLocalAsync()
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":24,"items":[]}""";
        var clock = new ManualStreamingTimeProvider();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings,
            null, null, discoveryTimeProvider: clock);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        // The hidden STA has no application accent palette.
        var accent = new SolidColorBrush(Color.FromRgb(0, 95, 184));
        view.Resources["AccentTextFillColorPrimaryBrush"] = accent;
        view.Resources["AccentFillColorDefaultBrush"] = accent;
        using var source = Attach(view);
        var control = Control(view);
        AssertAdjustmentState(Trigger(control), expanded: false, adjusted: false);
        ToggleOptions(control);
        AssertEqual(true, IsOpen(control), "The embedded action expands the inline options");
        AssertAdjustmentState(Trigger(control), expanded: true, adjusted: false);
        AssertEqual(SearchAdjustmentSuite.ExpectedLanguages.Count + 1, Tiles(control).Length, "All and every preset share the toggle group");
        AssertEnumerableEqual(new[] { "" }, Selected(control), "All alone is the default");
        AssertEqual(0, http.GetCallCount, "Opening only restores the current filters");
        AssertEqual(false, Visuals(control).OfType<Button>().Any(), "Inline options have no flyout actions");
        var requests = 0;
        void ChangeLanguage(string language)
        {
            Toggle(control, language);
            AssertEqual(requests, http.GetCallCount, "All and specific languages are draft choices");
            AssertEqual(true, IsOpen(control), "Multi-selection keeps the panel open");
            AssertEnumerableEqual(Selected(control).Where(code => code.Length > 0), vm.SearchLanguages, "Visible filters are active immediately");
        }

        Toggle(control, "");
        AssertEqual(0, http.GetCallCount, "Reselecting All without changing the filter does not search");
        ChangeLanguage("ja");
        AdvanceLanguageClock(clock, 249);
        ChangeLanguage("en");
        AdvanceLanguageClock(clock, 249);
        AssertEqual(0, http.GetCallCount, "Changing a second language is local");
        AdvanceLanguageClock(clock, 1);
        AssertEqual(requests, http.GetCallCount, "No delayed search follows option edits");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(++requests, http.GetCallCount, "Explicit Search sends both language choices once");
        AssertEqual(true, http.LastGetUrl!.EndsWith("&language=en&language=ja", StringComparison.Ordinal),
            "The combined request uses canonical language order");
        AssertEnumerableEqual(new[] { "en", "ja" }, Selected(control), "Specific languages toggle independently and exclude All");
        ChangeLanguage("en"); ChangeLanguage("ja");
        AssertEnumerableEqual(new[] { "" }, Selected(control), "Clearing the final specific restores All");
        AssertEqual(false, vm.HasSearchAdjustments, "The default language and sort clear the indicator");
        var input = (TextBox)view.FindName("VoiceSearchInput");
        input.Text = "all";
        ChangeLanguage("");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        requests++;
        AssertEqual(true, http.LastGetUrl!.EndsWith("&title=all", StringComparison.Ordinal),
            "Search with All captures the latest query");
        AdvanceLanguageClock(clock, 250);
        AssertEqual(requests, http.GetCallCount, "All never schedules a second search");
        foreach (var code in SearchAdjustmentSuite.ExpectedLanguages) ChangeLanguage(code);
        AssertEnumerableEqual(SearchAdjustmentSuite.ExpectedLanguages, Selected(control), "Selecting every specific stays filtered");
        AssertEqual(false, Tiles(control)[0].IsChecked, "Selecting every preset leaves All unchecked");
        ChangeLanguage("");
        AssertEnumerableEqual(new[] { "" }, Selected(control), "All clears every specific");
        AdvanceLanguageClock(clock, 250);
        AssertEqual(requests, http.GetCallCount, "Clearing multiple selections stays local");
        ChangeLanguage("ja");
        input.Text = "visible & query";
        Drain();
        ChangeLanguage("en");
        Part<RadioButton>(control, "PopularityRadio").IsChecked = true;
        AssertEqual(requests, http.GetCallCount, "Changing sort cannot submit the draft");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(++requests, http.GetCallCount, "Search submits the complete set exactly once");
        AssertEqual("https://api.fish.audio/model?page_size=6&page_number=1&sort_by=task_count&title=visible%20%26%20query&language=en&language=ja", http.LastGetUrl, "The new sort captures visible text and canonical language order");
        ToggleOptions(control);
        AssertEqual(false, IsOpen(control), "The input button collapses the options");
        AssertAdjustmentState(Trigger(control), expanded: false, adjusted: true);
        ToggleOptions(control);
        AssertEnumerableEqual(new[] { "en", "ja" }, Selected(control), "Reopening restores the latest selections");
        AdvanceLanguageClock(clock, 250);
        AssertEqual(requests, http.GetCallCount, "Reopening does not submit the sort or languages");
        ChangeLanguage("ru");
        AssertEqual(true, Escape(Tiles(control)[1]).Handled, "Escape is consumed inside the options");
        AssertEqual(false, IsOpen(control), "Escape closes adjustments directly");
        AssertAdjustmentState(Trigger(control), expanded: false, adjusted: true);
        AssertEqual(true, Trigger(control).IsKeyboardFocused, "Escape returns focus to the embedded trigger");
        ToggleOptions(control);
        AssertEnumerableEqual(new[] { "en", "ja", "ru" }, Selected(control), "Escape keeps the last selection");
        ToggleOptions(control);
        input.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent)); Drain();
        AssertEqual(requests, http.GetCallCount, "Escape, trigger dismissal and blur do not flush a pending request");
        AdvanceLanguageClock(clock, 250);
        AssertEqual(requests, http.GetCallCount, "No delayed request follows dismissal");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(++requests, http.GetCallCount, "A submission after dismissal uses the latest language set");
        AssertEqual(true, http.LastGetUrl!.EndsWith("&language=en&language=ja&language=ru", StringComparison.Ordinal),
            "Dismissal keeps the captured language set");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(requests + 1, http.GetCallCount, "The public Search command remains usable with applied options");
    }

    private static string ResultCaption(TextBlock count)
    {
        // Read the displayed Run values, including the localized suffix, after binding updates.
        var parts = count.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text.Trim())
            .Where(text => text.Length > 0).ToArray();
        AssertEqual(2, parts.Length, "Only the result number and its localized suffix are visible");
        return string.Join(" ", parts);
    }

    private static ContentControl[] InlineFilters(SearchFilterChips chips) =>
        Part<StackPanel>(chips, "Chips").Children.OfType<ContentControl>()
            .Where(chip => chip.IsVisible && chip.Content is SearchFilterOption).ToArray();

    private static Button RemoveAction(ContentControl chip) => (Button)chip.Template.FindName("RemoveFilter", chip);

    private static void CheckRemovalTarget(ContentControl chip)
    {
        var remove = RemoveAction(chip);
        var label = Visuals(chip).OfType<TextBlock>().Single(text => text.Name == "Label");
        bool HitsRemove(FrameworkElement part)
        {
            var center = part.TranslatePoint(new Point(part.ActualWidth / 2, part.ActualHeight / 2), chip);
            var hit = chip.InputHitTest(center) as DependencyObject;
            AssertEqual(true, hit is not null, "The target is present in the native visual tree");
            return SettingsOverlayOwnership.IsWithin(hit!, remove);
        }
        AssertEqual(true, chip is not Button && !chip.Focusable && !HitsRemove(label),
            "The caption and capsule cannot invoke removal");
        foreach (var flag in Visuals(chip).OfType<LanguageFlagImage>().Where(flag => flag.IsVisible))
            AssertEqual(false, HitsRemove(flag), "The flag cannot invoke removal");
        AssertEqual(true, remove.Focusable && HitsRemove(remove) && remove.ActualWidth >= 16,
            "Only the trailing cross has a mouse and keyboard action");
    }

    private static void CheckCompactSummary(SettingsView view, SettingsViewModel vm)
    {
        var summary = Part<Grid>(view, "SearchSummary");
        var actions = Part<DockPanel>(view, "SearchResultActions");
        var chips = Part<SearchFilterChips>(view, "SearchChips");
        var more = Part<LanguageMoreButton>(chips, "MoreFilters");
        var indicator = Part<ContentControl>(chips, "FilterIndicator");
        var surface = Part<Border>(chips, "PopupSurface");
        var popup = Part<Popup>(chips, "FilterPopup");
        var remaining = Part<TextBlock>(chips, "RemainingCount");
        Button[] Overflow() => Part<Panel>(chips, "PopupPanel").Children.OfType<ContentControl>().Select(RemoveAction).ToArray();
        static void Invoke(Button button)
        {
            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(button)!.GetPattern(PatternInterface.Invoke)!).Invoke();
            Drain();
        }

        var clear = Part<Button>(view, "SearchResultsClearButton");
        var count = Part<TextBlock>(view, "SearchCount");
        var info = Part<ToggleButton>(view, "SearchCountInfo");
        var hint = Part<Border>(view, "SearchCountHint");
        var bubble = Part<Popup>(view, "SearchCountPopup");
        var clock = new ManualStreamingTimeProvider();
        view.CountPopover.Clock = clock;
        var body = Part<FrameworkElement>(view, "VoiceSearchResultsBody");
        var cards = vm.SearchResults;
        static void Activate(ToggleButton button)
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(button)!;
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
            Drain();
        }

        var clearLabel = Part<TextBlock>(view, "SearchResultsClearLabel");
        AssertEqual(true, clearLabel.IsVisible && clearLabel.FontSize == 10.5 && clearLabel.FontSize < count.FontSize
            && clear.ActualHeight is >= 21 and <= 23 && clearLabel.ActualHeight <= clear.ActualHeight,
            "The compact Clear caption fits in a shorter button and is smaller than the total");
        AssertEqual(true, info.IsVisible && !hint.IsVisible && count.TranslatePoint(default, summary).X
            < info.TranslatePoint(default, summary).X && info.TranslatePoint(default, summary).X < clear.TranslatePoint(default, summary).X,
            "Only a small information action separates an uncertain total and Clear");
        var before = body.TranslatePoint(default, view).Y;
        Activate(info);
        var popupBrush = (SolidColorBrush)view.FindResource("SolidBackgroundFillColorBaseBrush");
        AssertEqual(new CornerRadius(10), hint.CornerRadius, "Search count help matches the guide corners");
        AssertEqual(true, view.SearchCountPointer.IsVisible, "The count tip fits inside its shadow margin");
        AssertEqual(new Rect(0, 0, 16, 8), view.SearchCountPointer.Data.Bounds, "The count tip matches the guide pointer");
        var tipY = view.SearchCountPointer.PointToScreen(new Point(8, 0)).Y;
        var triggerTop = info.PointToScreen(default).Y;
        var triggerBottom = info.PointToScreen(new Point(0, info.ActualHeight)).Y;
        var clearance = Math.Max(triggerTop - tipY, tipY - triggerBottom) / PopupViewport.ScreenScale(info).DpiScaleY;
        AssertEqual(true, Math.Abs(clearance - 1) <= 1.5, $"The shadow gutter must not double the tip clearance ({clearance:F2} DIP)");
        AssertEqual(popupBrush, hint.Background, "The count explanation uses the menu base");
        AssertEqual(popupBrush, view.SearchCountPointer.Fill, "The count pointer matches its surface");
        AssertEqual(true, hint is MenuSurface && hint.BorderBrush is SolidColorBrush { Color.A: > 0 } hintOutline
            && view.SearchCountPointer.Stroke is SolidColorBrush stroke && stroke.Color == hintOutline.Color
            && view.MenuPointer.Stroke is SolidColorBrush menuStroke && menuStroke.Color == stroke.Color,
            "The count tip and menu pointers share a visible outline");
        AssertEqual(true, bubble.IsOpen && hint.IsVisible && ReferenceEquals(bubble.PlacementTarget, info)
            && PresentationSource.FromVisual(hint) != PresentationSource.FromVisual(view)
            && Math.Abs(body.TranslatePoint(default, view).Y - before) <= 1,
            "The anchored estimate floats over the results without moving them");
        AssertEqual(AutomationProperties.GetHelpText(info), ((TextBlock)hint.Child).Text, "The same explanation is accessible without sight");
        Activate(info);
        AssertEqual(true, !bubble.IsOpen && info.IsChecked == false, "A second click closes the explanation");
        Activate(info);
        clock.Advance(TimeSpan.FromSeconds(5));
        Drain();
        AssertEqual(true, bubble.IsOpen, "The explanation remains available for reading");
        clock.Advance(TimeSpan.FromSeconds(1));
        Drain();
        AssertEqual(true, !bubble.IsOpen && info.IsChecked == false, "The explanation closes after six seconds");

        Activate(info);
        clock.Advance(TimeSpan.FromSeconds(6));
        info.IsChecked = false;
        info.IsChecked = true;
        Drain();
        AssertEqual(true, bubble.IsOpen, "A queued timeout cannot close a newer explanation");
        InputManager.Current.ProcessInput(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = summary });
        Drain();
        AssertEqual(false, bubble.IsOpen, "A press outside dismisses the count explanation");

        SetLocale(view, "zh-cn");
        vm.EditSearchOptions(["zh", "ko", "ru", "pt", "hi", "id", "tr"], "task_count");
        // Narrower font metrics can leave room for all three labels at 440 DIP.
        // Use the rendered ends of the wide row as an independent fit measurement.
        double[] prefixWidths = [];
        foreach (var width in new[] { 670, 440, 320 })
        {
            view.Width = width;
            SettingsLayoutSuite.Layout(view, width);
            Drain();
            var visible = InlineFilters(chips);
            if (width == 670)
            {
                AssertEqual(3, visible.Length, "The widest view still reserves the rest behind +N");
                prefixWidths = visible.Select(chip =>
                    chip.TranslatePoint(new Point(chip.ActualWidth, 0), summary).X + 4).ToArray();
            }
            var gap = summary.ActualWidth <= 350 ? 3 : 7;
            var room = actions.TranslatePoint(default, summary).X - gap - more.ActualWidth;
            AssertEqual(prefixWidths.Count(end => end <= room + .01), visible.Length,
                $"Show the longest complete prefix beside the overflow button and actions at {width} DIP");
            AssertEqual(true, visible.All(button => button.Height == 20.5 && button.FontSize == 11
                && ((Border)button.Template.FindName("Surface", button)).CornerRadius == new CornerRadius(10.25)),
                "Inline removal actions use the voice language capsule dimensions");
            AssertEqual(true, more.IsVisible && ((TextBlock)more.Content).Text == $"+{8 - visible.Length}",
                "Only complete chips count toward the visible prefix");
            AssertEqual(true, AutomationProperties.GetName(more).Contains((8 - visible.Length).ToString(), StringComparison.Ordinal),
                "The localized overflow name includes the remaining count");
            AssertEqual(true, Math.Abs(actions.TranslatePoint(new Point(0, actions.ActualHeight / 2), summary).Y
                    - chips.TranslatePoint(new Point(0, chips.ActualHeight / 2), summary).Y) <= 1
                && more.TranslatePoint(new Point(more.ActualWidth, 0), summary).X <= actions.TranslatePoint(default, summary).X,
                "The single row leaves count and actions unobstructed");
            AssertEqual("1002 个结果", ResultCaption(count), "The number stays beside its localized suffix while resizing");

            if (width != 670) continue;
            // Exercise both transitions even when two fixed viewports fit the same prefix.
            foreach (var length in new[] { 2, 1 })
            {
                summary.Width = prefixWidths[length - 1] + more.ActualWidth + actions.DesiredSize.Width + 8;
                Drain();
                AssertEqual(length, InlineFilters(chips).Length, "Shrinking the row moves one more full chip into overflow");
                AssertEqual($"+{8 - length}", ((TextBlock)more.Content).Text, "The overflow count follows the fitted prefix");
            }
            summary.ClearValue(FrameworkElement.WidthProperty);
        }

        // Leave less than the width of the trigger after the natural action row.
        summary.Width = actions.DesiredSize.Width + 25;
        Drain();
        AssertEqual(true, InlineFilters(chips).Length == 0 && more.IsVisible && more.ActualWidth >= more.MinWidth
            && more.TranslatePoint(new Point(more.ActualWidth, 0), chips).X <= chips.ActualWidth + .01
            && more.TranslatePoint(new Point(more.ActualWidth, 0), summary).X <= actions.TranslatePoint(default, summary).X,
            "Even a long result caption leaves the indicator and entire overflow action accessible");
        summary.ClearValue(FrameworkElement.WidthProperty);
        Drain();
        AssertEqual("已选条件", AutomationProperties.GetName(indicator), "The filter icon identifies the draft");
        AssertEqual("已选条件", indicator.ToolTip as string, "The icon has a matching localized tooltip");
        var rowHeight = summary.ActualHeight;
        var resultY = body.TranslatePoint(default, view).Y;
        var inline = InlineFilters(chips).Length;
        var peer = UIElementAutomationPeer.CreatePeerForElement(more)!;
        var provider = (IExpandCollapseProvider)peer.GetPattern(PatternInterface.ExpandCollapse)!;
        // Automation can move focus directly into the separate popup HWND.
        var page = Part<TextBox>(view, "PageInputBox");
        page.Focus();
        page.SetCurrentValue(TextBox.TextProperty, "3");
        page.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        AssertEqual("3", vm.PageInput, "A valid page draft exists before opening the hidden conditions");
        provider.Expand();
        Drain();
        AssertEqual(true, view.MenuPointer.IsVisible && !view.MenuPointer.IsHitTestVisible,
            "The overflow pointer is visible without intercepting clicks");
        AssertEqual(true, surface is MenuSurface && surface.BorderBrush is SolidColorBrush { Color.A: > 0 } edge
            && view.MenuPointer.Stroke is SolidColorBrush pointerStroke && edge.Color == pointerStroke.Color,
            "Selected filters and their pointer resolve the same theme outline");
        AssertEqual(true, ReferenceEquals(surface, view.MenuPointer.Tag), "The tip tracks only the current menu material");
        var original = surface.Background;
        try
        {
            surface.Background = Brushes.Transparent;
            Drain();
            AssertEqual(true, view.MenuPointer.Fill is DrawingBrush, "Only an accepted backdrop uses a shaded pointer");
            var menuBase = (SolidColorBrush)view.FindResource("SolidBackgroundFillColorBaseBrush");
            var theme = menuBase.Color;
            var flyout = (SolidColorBrush)view.FindResource("FlyoutPresenterBackground");
            var fill = new DrawingVisual();
            using (var dc = fill.RenderOpen())
                dc.DrawRectangle(view.MenuPointer.Fill, null, new Rect(0, 0, 16, 8));
            var sample = new RenderTargetBitmap(16, 8, 96, 96, PixelFormats.Pbgra32);
            sample.Render(fill);
            var pixels = new byte[16 * 8 * 4];
            sample.CopyPixels(pixels, 16 * 4, 0);
            const int top = 8 * 4, bottom = (7 * 16 + 8) * 4;
            AssertEqual(true, pixels[top + 3] == 255 && pixels[bottom + 3] == 255
                && Math.Abs(pixels[top + 2] - theme.R) <= 3
                && Math.Abs(pixels[bottom + 2] - (theme.R + flyout.Color.R) / 2) <= 3,
                "The tip uses the theme base and eases toward the flyout under the shadow");
            surface.Background = menuBase;
            Drain();
            AssertEqual(surface.Background, view.MenuPointer.Fill, "The opaque fallback and its pointer use the same fill");
        }
        finally { surface.Background = original; }
        AssertEqual(new CornerRadius(10), surface.CornerRadius, "Filter overflow matches the guide corners");
        var tip = view.MenuPointer.TranslatePoint(new Point(8, 0), view);
        var center = more.TranslatePoint(new Point(more.ActualWidth / 2, 0), view);
        AssertEqual(true, Math.Abs(tip.X - center.X) < 2, "The pointer follows the overflow trigger");
        AssertEqual(vm.SearchPage.ToString(), vm.PageInput, "Entering the popup discards the page draft without a request");
        AssertEqual(true, popup.IsOpen && more.IsExpanded && provider.ExpandCollapseState == ExpandCollapseState.Expanded,
            "The overflow has the same native expand/collapse behavior as voice languages");
        AssertEqual(true, PresentationSource.FromVisual(surface) is HwndSource source
            && !ReferenceEquals(source, PresentationSource.FromVisual(view)), "Overflow lives in its own popup source");
        AssertEqual(true, summary.ActualHeight == rowHeight && Math.Abs(body.TranslatePoint(default, view).Y - resultY) <= 1,
            "Opening hidden choices never displaces results or the count");
        AssertEqual("已选条件", Part<DockPanel>(chips, "PopupHeader").Children.OfType<TextBlock>()
            .Single(block => block != remaining).Text, "The popup names the selected conditions");
        AssertEqual((8 - inline).ToString(), remaining.Text, "The heading counts only hidden filters");
        const string prefix = "STranslate_Plugin_Tts_FishAudio_Search_";
        var remove = (string)view.FindResource(prefix + "Remove");
        var expected = vm.SearchLanguages.Skip(inline).Select(code => VoiceLanguagePresentation.Describe(code, "zh-cn").Name)
            .Append((string)view.FindResource(prefix + "Popularity")).Select(label => string.Format(remove, label));
        AssertEnumerableEqual(expected, Overflow().Select(button => AutomationProperties.GetName(button)),
            "Only omitted languages and sort appear, in draft order, with removal names");
        var firstClose = Overflow()[0];
        AssertEqual(true, firstClose.IsKeyboardFocused, "Opening puts keyboard focus on the first hidden choice");
        var hitArea = (Border)firstClose.Template.FindName("HitArea", firstClose);
        AssertEqual(new Thickness(0), hitArea.BorderThickness, "Opening the menu does not circle the first close glyph");
        AssertNotNull(firstClose.FocusVisualStyle, "Tab navigation retains its independent focus cue");
        CheckRemovalTarget((ContentControl)Overflow()[0].TemplatedParent);
        Invoke(Overflow()[^1]);
        AssertEqual("score", vm.SearchSort, "Removing the hidden sort restores relevance");
        AssertEqual(7, vm.SearchLanguages.Count, "Removing sort leaves every language intact");
        AssertEqual(true, popup.IsOpen && Overflow()[^1].IsKeyboardFocused, "The last surviving neighbor takes focus");
        Invoke(Overflow()[^1]);
        AssertEqual(false, vm.SearchLanguages.Contains("tr"), "An overflow action removes only its own draft language");
        AssertEqual((6 - inline).ToString(), remaining.Text, "An open popup updates its hidden count");
        AssertEqual(6 - inline, Overflow().Length, "The remaining choices stay available in place");
        AssertEqual(true, PopupEscape(surface).Handled && more.IsKeyboardFocused && !popup.IsOpen
            && !view.MenuPointer.IsVisible && view.MenuPointer.Tag is null,
            "Escape returns focus to the collapsed +N button");
        Invoke(more);
        AssertEqual(true, popup.IsOpen, "The same trigger reopens the list");
        InputManager.Current.ProcessInput(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = summary });
        AssertEqual(false, popup.IsOpen, "An outside press dismisses the overflow");
        Invoke(more);
        Activate(info);
        AssertEqual(true, bubble.IsOpen && !popup.IsOpen, "The count takes overlay ownership from the filter list");
        Invoke(more);
        AssertEqual(true, popup.IsOpen && !bubble.IsOpen, "The filter list dismisses the count bubble");
        var clearLeft = clear.TranslatePoint(default, summary).X;
        ToggleOptions(Control(view));
        AssertEqual(true, !popup.IsOpen && !chips.IsVisible && actions.IsVisible && count.IsVisible,
            "The full editor dismisses overflow and replaces only the chips");
        AssertEqual(true, Math.Abs(count.TranslatePoint(default, summary).X) < 1
            && Math.Abs(count.TranslatePoint(new Point(count.ActualWidth, 0), summary).X
                - info.TranslatePoint(default, summary).X) <= 2
            && Math.Abs(clearLeft - clear.TranslatePoint(default, summary).X) < 1,
            "Expanded search options keep the count and information together on the left, and Clear on the right");
        Activate(info);
        AssertEqual(true, bubble.IsOpen && hint.IsVisible, "The same popover can open on the left");
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(info)!, Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent, Source = info });
        Drain();
        AssertEqual(true, !bubble.IsOpen && Control(view).IsVisible, "Escape closes just the bubble before the options");
        ToggleOptions(Control(view));
        AssertEqual(true, chips.IsVisible && !chips.IsExpanded && ReferenceEquals(cards, vm.SearchResults),
            "Closing the editor restores the compact draft and the same published cards");
        AssertEqual(true, count.TranslatePoint(default, summary).X >= chips.TranslatePoint(new Point(chips.ActualWidth, 0), summary).X,
            "Closing options returns the count to the right of the chips");

        // Reopen after a narrow presentation. The limit belongs to this popup,
        // independent of the 290-DIP read-only language menu on a voice card.
        view.Width = 670;
        vm.EditSearchOptions(["zh", "ko", "ru", "pt", "hi", "tr", "vi"], "score");
        SettingsLayoutSuite.Layout(view, 670);
        Drain();
        Invoke(more);
        var overflow = Overflow();
        AssertEqual(312d, surface.ActualWidth, "Widening the viewport restores the search popup width");
        AssertEqual(4, overflow.Length, "Only the four hidden languages appear");
        var panel = Part<LanguageWrapPanel>(chips, "PopupPanel");
        var fullRow = panel.Children.Cast<ContentControl>().Sum(chip => chip.DesiredSize.Width)
            + (overflow.Length - 1) * panel.HorizontalGap;
        var fitsAll = fullRow <= panel.ActualWidth;
        try
        {
            if (fitsAll)
            {
                AssertEqual(1, overflow.Select(button => button.TranslatePoint(default, surface).Y).Distinct().Count(),
                    "All four filters share a row when their complete labels fit");
                // Keep exercising the three-plus-one boundary even with narrow fallback glyphs.
                panel.Width = Math.Floor(fullRow) - 1;
                Drain();
            }
            var rows = overflow.Select(button => button.TranslatePoint(default, surface).Y).ToArray();
            AssertEqual(true, rows[0] == rows[1] && rows[1] == rows[2] && rows[3] > rows[2],
                "Portuguese, Hindi and Turkish fit on the first row, followed by Vietnamese");
        }
        finally
        {
            if (fitsAll) panel.ClearValue(FrameworkElement.WidthProperty);
        }
        provider.Collapse();
        Drain();

        vm.EditSearchOptions(["de"], "score");
        SetLocale(view, "en");
        view.Width = double.NaN;
        SettingsLayoutSuite.Layout(view, 670);
        Activate(info);
    }

    private static async Task ClearRestoresFocusAsync()
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":1002,"total_is_exact":false,"max_offset":1000,"has_more":true,"items":[{"_id":"11111111111111111111111111111111","title":"Voice"}]}""";
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings) { SearchQuery = "kept" };
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        // This STA has no host Application to supply the focused TextBox palette.
        foreach (var suffix in new[] { "", "Dark1", "Dark2", "Dark3", "Light1", "Light2", "Light3" })
            view.Resources["SystemAccentColor" + suffix] = Color.FromRgb(0x00, 0x78, 0xD4);
        view.Resources["TextControlBorderBrushFocused"] = Brushes.DodgerBlue;
        view.Resources["TextControlSelectionHighlightColor"] = Colors.DodgerBlue;
        view.Resources["AccentFillColorDefaultBrush"] = Brushes.DodgerBlue;
        using var source = Attach(view, 670);
        var control = Control(view);
        var clear = Part<Button>(view, "SearchResultsClearButton");
        var page = Part<TextBox>(view, "PageInputBox");
        var count = Part<TextBlock>(view, "SearchCount");
        var fold = Part<ToggleButton>(view, "VoiceSearchResultsToggle");
        var input = Part<TextBox>(view, "VoiceSearchInput");
        var summary = Part<Grid>(view, "SearchSummary");
        var inputRow = Part<DockPanel>(view, "VoiceSearchInputRow");
        var indicator = Part<ContentControl>(Part<SearchFilterChips>(view, "SearchChips"), "FilterIndicator");
        double CenterBelowInput() => indicator.TranslatePoint(new Point(0, indicator.ActualHeight / 2), inputRow).Y
            - inputRow.ActualHeight;
        vm.EditSearchOptions(["de"], "score");
        Drain();
        var initialCenter = CenterBelowInput();
        AssertEqual(true, indicator.IsVisible && initialCenter > 0, "The draft appears below the input before searching");
        vm.EditSearchOptions(null, "score");
        var progress = Part<Grid>(view, "SearchProgress");
        var magnifier = Part<Grid>(view, "SearchMagnifier");
        var submit = Part<Button>(view, "SearchSubmitButton");
        Drain();
        var buttonSize = submit.RenderSize;
        AssertEqual(true, magnifier.IsVisible && !progress.IsVisible, "Only the magnifier is visible before submission");
        var info = Part<ToggleButton>(view, "SearchCountInfo");
        var empty = Part<TextBlock>(view, "SearchEmptyMessage");
        var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => first.Task;
        var search = vm.SearchVoicesCommand.ExecuteAsync(null);
        Drain();
        AssertEqual(true, !summary.IsVisible && progress.IsVisible && !empty.IsVisible && !count.IsVisible
            && !info.IsVisible && !clear.IsVisible && !fold.IsVisible, "The first search needs no extra status row");
        AssertEqual(true, !magnifier.IsVisible && ((RotateTransform)progress.RenderTransform).HasAnimatedProperties
            && submit.IsAncestorOf(progress) && buttonSize == submit.RenderSize, "A spinner replaces the magnifier in place");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_InProgress"), AutomationProperties.GetName(submit),
            "Search progress remains accessible without a text label");
        first.SetResult(http.GetResponseJson);
        await search.WaitAsync(RegressionExecution.Timeout);
        http.GetAsyncHandler = null;
        Drain();
        AssertEqual(true, !progress.IsVisible && magnifier.IsVisible && count.IsVisible && info.IsVisible
            && !((RotateTransform)progress.RenderTransform).HasAnimatedProperties && submit.RenderSize == buttonSize,
            "Completion restores the magnifier, total and help without leaving an animation behind");
        AssertEqual(true, ResultCaption(count) == "1002 results" && vm.SearchHasUncertainExtent,
            "The visible count stays numeric while the separate hint explains provider limits");
        var clearWithoutFilters = clear.TranslatePoint(default, summary).X;
        AssertEqual(true, !Part<SearchFilterChips>(view, "SearchChips").IsVisible && !control.IsVisible
            && Math.Abs(count.TranslatePoint(default, summary).X) <= 1
            && Math.Abs(count.TranslatePoint(new Point(count.ActualWidth, 0), summary).X
                - info.TranslatePoint(default, summary).X) <= 2,
            "With no applied filters, the count and its information button start at the left edge");
        ToggleOptions(control);
        Toggle(control, "de");
        ToggleOptions(control);
        AssertEqual(true, count.TranslatePoint(default, summary).X < clear.TranslatePoint(default, summary).X
            && Math.Abs(clearWithoutFilters - clear.TranslatePoint(default, summary).X) <= 1
            && clear.TranslatePoint(default, summary).X < fold.TranslatePoint(default, summary).X,
            "Adding a filter moves the count without shifting Clear and Fold");
        AssertEqual(true, Math.Abs(initialCenter - CenterBelowInput()) < .5,
            "Result actions keep the filter row centered at the same distance below the input");
        CheckCompactSummary(view, vm);
        AssertEqual(1, http.GetCallCount, "Resizing, help, filter disclosure and removal never submit a search");
        page.Focus();
        page.SetCurrentValue(TextBox.TextProperty, "3");
        page.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        AssertEqual("3", vm.PageInput, "A different page draft exists before focus transfer");
        page.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, page, clear)
            { RoutedEvent = Keyboard.PreviewLostKeyboardFocusEvent });
        page.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(clear)!.GetPattern(PatternInterface.Invoke)!).Invoke();
        Drain();
        AssertEqual(1, http.GetCallCount, "Clearing a page draft does not submit it on blur");
        AssertEqual(true, input.IsKeyboardFocused && input.Text == "kept", "Clear restores the surviving input without editing it");
        AssertEqual(false, Part<Popup>(view, "SearchCountPopup").IsOpen, "Clearing the results retires the bubble");
        AssertEqual(false, count.IsVisible || fold.IsVisible || clear.IsVisible || page.IsVisible,
            "Clear removes all four result controls");
        AssertEqual(true, summary.IsVisible && Part<SearchFilterChips>(view, "SearchChips").IsVisible,
            "Draft chips retain their own header space");
        AssertEqual(true, Math.Abs(initialCenter - CenterBelowInput()) < .5,
            "Clearing results keeps the filter row at the same distance below the input");
        vm.SwitchToByIdCommand.Execute(null);
        vm.SwitchToSearchCommand.Execute(null);
        Drain();
        AssertEqual(false, clear.IsVisible || count.IsVisible || page.IsVisible, "Switching tabs cannot revive results");
        vm.EditSearchOptions(null, "score");
        Drain();
        AssertEqual(0d, summary.DesiredSize.Height, "An empty row takes no space");

        http.GetResponseJson = """{"total":0,"items":[]}""";
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        Drain();
        AssertEqual(true, ResultCaption(count) == "0 results" && clear.IsVisible, "Zero results can be cleared");
        AssertEqual(false, Part<ToggleButton>(view, "SearchCountInfo").IsVisible || Part<Border>(view, "SearchCountHint").IsVisible,
            "The exact count needs no help and cannot restore a previous estimate notice");
        var retry = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => retry.Task;
        var repeatedSearch = vm.SearchVoicesCommand.ExecuteAsync(null);
        Drain();
        AssertEqual(true, progress.IsVisible && !empty.IsVisible && !count.IsVisible && clear.IsVisible,
            "A repeat search replaces an old zero without reporting an empty page too early");
        retry.SetResult(http.GetResponseJson);
        await repeatedSearch.WaitAsync(RegressionExecution.Timeout);
        http.GetAsyncHandler = null;
        Drain();
        AssertEqual(true, empty.IsVisible && count.IsVisible && !progress.IsVisible, "Only a completed empty search shows no matches");
        fold.IsChecked = false;
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(clear)!.GetPattern(PatternInterface.Invoke)!).Invoke();
        Drain();
        AssertEqual(true, !summary.IsVisible && fold.IsChecked == true, "Clearing a folded empty result resets the next list");
        AssertEqual(3, http.GetCallCount, "Two searches and the retry issue no synthetic navigation on clear");

        http.GetResponseJson = """{"total":12,"has_more":true,"items":[{"_id":"11111111111111111111111111111111","title":"Kept"}]}""";
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        vm.EditSearchOptions(["de"], "score");
        Drain();
        var previous = vm.SearchResults.Single();
        var body = Part<FrameworkElement>(view, "VoiceSearchResultsBody");
        var rowTop = body.TranslatePoint(default, view).Y;
        var next = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => next.Task;
        var pageRequest = vm.NextPageCommand.ExecuteAsync(null);
        Drain();
        AssertEqual(true, progress.IsVisible && !count.IsVisible && !info.IsVisible && clear.IsVisible && fold.IsVisible
            && indicator.IsVisible && ReferenceEquals(previous, vm.SearchResults.Single()),
            "Paging hides the count while retaining the old card, filters and actions");
        AssertEqual(true, Math.Abs(rowTop - body.TranslatePoint(default, view).Y) < .5, "Progress keeps the first card in place");
        vm.ClearSearchResultsCommand.Execute(null);
        Drain();
        AssertEqual(false, progress.IsVisible || count.IsVisible || clear.IsVisible, "Clear retires the pending page immediately");
        next.SetResult(http.GetResponseJson);
        await pageRequest.WaitAsync(RegressionExecution.Timeout);
        Drain();
        AssertEqual(false, progress.IsVisible || vm.HasSearched || count.IsVisible, "The retired page cannot restore its row");
    }

    private static async Task TagChipsAreIndependentAsync()
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":0,"items":[]}""";
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var source = Attach(view, 440);
        var control = Control(view);
        var panel = Part<SearchFilterChips>(view, "SearchChips");
        ContentControl[] Chips() => InlineFilters(panel);
        void Select(string name)
        {
            var choice = Part<RadioButton>(control, name);
            var peer = UIElementAutomationPeer.CreatePeerForElement(choice)!;
            ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)!).Select();
            Drain();
            AssertEqual(true, choice.IsChecked, "Tag selection has native radio semantics");
        }
        void Remove(int index)
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(RemoveAction(Chips()[index]))!;
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            Drain();
        }

        ToggleOptions(control);
        AssertEqual(true, Part<RadioButton>(control, "AllTagsRadio").IsChecked, "The default tag is All");
        Toggle(control, "ja");
        Select("CreationRadio");
        Select("MaleRadio");
        Select("FemaleRadio");
        AssertEqual(false, Part<RadioButton>(control, "MaleRadio").IsChecked, "Tag selection is exclusive");
        AssertEqual(true, Part<RadioButton>(control, "CreationRadio").IsChecked, "Tag selection leaves sort checked");
        ToggleOptions(control);
        var options = Chips().Select(button => (SearchFilterOption)button.Content).ToArray();
        AssertEqual(3, options.Length, "A language, a tag and a sort produce independent chips");
        AssertEqual("ja", options[0].Code, "Languages precede the tag");
        AssertEqual("female", options[1].VoiceTag, "The tag is the second choice");
        AssertEqual("Newest first", options[2].Name, "Sort follows the tag");
        foreach (var chip in Chips()) CheckRemovalTarget(chip);
        var icon = Visuals(Chips()[1]).OfType<VoiceTagIcon>().Single();
        AssertEqual(true, icon.IsVisible && !icon.IsHitTestVisible, "The tag icon is decorative");
        Remove(1);
        AssertEqual<string?>(null, vm.SearchTag, "Removing the tag restores All");
        AssertEqual(("ja", "created_at"), (vm.SearchLanguages.Single(), vm.SearchSort), "The other choices survive");
        ToggleOptions(control);
        AssertEqual(true, Part<RadioButton>(control, "AllTagsRadio").IsChecked, "Reopening reflects chip removal");
        Select("MaleRadio");
        ToggleOptions(control);
        Remove(0);
        Remove(1);
        AssertEqual("male", vm.SearchTag, "Removing the other two options keeps the tag");
        AssertEqual(0, http.GetCallCount, "Tag and chip actions stay local");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        Drain();
        AssertEqual(true, http.LastGetUrl!.EndsWith("&tag=male", StringComparison.Ordinal), "The draft is sent on explicit search");
        vm.ClearSearchResultsCommand.Execute(null);
        Drain();
        AssertEqual(true, panel.IsVisible && Chips().Length == 1, "One tag chip survives clearing a zero-result search");
        ToggleOptions(control);
        Select("AllTagsRadio");
        ToggleOptions(control);
        AssertEqual(Visibility.Collapsed, Part<Grid>(view, "SearchSummary").Visibility, "All reclaims the empty summary");
        AssertEqual(1, http.GetCallCount, "Resetting the final tag cannot reissue the request");
    }

    private static async Task ChipsAndResultsAreIndependentAsync()
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":24,"items":[{"_id":"11111111111111111111111111111111","title":"Voice"}]}""";
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var source = Attach(view, 440);
        var control = Control(view);
        var summary = Part<Grid>(view, "SearchSummary");
        var count = Part<TextBlock>(view, "SearchCount");
        var panel = Part<SearchFilterChips>(view, "SearchChips");
        ContentControl[] Chips() => InlineFilters(panel);
        void RemoveAt(int index)
        {
            var button = RemoveAction(Chips()[index]);
            AssertEqual(button.ToolTip as string, AutomationProperties.GetName(button), "Removal has the same name for hover and automation");
            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(button)!.GetPattern(PatternInterface.Invoke)!).Invoke();
            Drain();
        }

        AssertEqual(Visibility.Collapsed, summary.Visibility, "No header space before editing or searching");
        ToggleOptions(control);
        Toggle(control, "ja");
        Toggle(control, "en");
        Part<RadioButton>(control, "PopularityRadio").IsChecked = true;
        ToggleOptions(control);
        AssertEqual(true, panel.IsVisible && !count.IsVisible, "Collapsed draft chips are independent of any results");
        AssertEqual(3, Chips().Length, "Two languages and a nondefault sort have separate actions");
        RemoveAt(0);
        AssertEqual("ja", vm.SearchLanguages.Single(), "Chips follow preset order regardless of edit order");
        AssertEqual(true, RemoveAction(Chips()[0]).IsKeyboardFocused, "Removing an option focuses the next chip");
        RemoveAt(1);
        AssertEqual("score", vm.SearchSort, "Removing sort restores relevance");
        RemoveAt(0);
        AssertEqual(Visibility.Collapsed, summary.Visibility, "Removing the final chip reclaims the whole row");
        AssertEqual(true, Trigger(control).IsKeyboardFocused, "The last removal returns keyboard focus to Adjust");
        AssertEqual(0, http.GetCallCount, "Chip removals never submit a query");

        var input = Part<TextBox>(view, "VoiceSearchInput");
        input.Text = "draft";
        Drain();
        var submit = Part<Button>(view, "SearchSubmitButton");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_Submit"), AutomationProperties.GetName(submit),
            "The magnifier describes how to submit changed criteria");
        var enter = input.InputBindings.OfType<KeyBinding>().Single(binding => binding.Key == Key.Enter);
        AssertEqual(true, ReferenceEquals(enter.Command, submit.Command), "The input and magnifier share the explicit search action");
        enter.Command!.Execute(null);
        Drain();
        AssertEqual(1, http.GetCallCount, "Enter dispatches once");
        AssertEqual(true, count.IsVisible && ResultCaption(count) == "24 results", "Published count is visible");
        view.FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI");
        Drain();
        AssertEqual(view.FontFamily.Source, count.FontFamily.Source, "The count follows the host settings typeface");
        AssertEqual(true, count.Inlines.OfType<System.Windows.Documents.Run>().All(run => run.FontFamily.Source == view.FontFamily.Source),
            "Digits and the localized suffix share one proportional typeface");
        AssertEqual(11d, count.FontSize, "Keep the existing compact count size");
        var original = (ResultCaption(count), count.Foreground);
        var submittedBrushes = (submit.Foreground, submit.Background);
        var cards = vm.SearchResults;
        var fold = Part<ToggleButton>(view, "VoiceSearchResultsToggle");
        fold.IsChecked = false;
        ToggleOptions(control);
        Toggle(control, "en");
        ToggleOptions(control);
        AssertEqual(true, ReferenceEquals(cards, vm.SearchResults) && !Part<FrameworkElement>(view, "VoiceSearchResultsBody").IsVisible,
            "Changing a folded search retains its exact objects and expansion");
        AssertEqual(original, (ResultCaption(count), count.Foreground), "Criteria do not change the text or brush of a folded result count");
        AssertEqual(true, vm.HasUnsubmittedSearch, "The current filters differ from those submitted");
        AssertEqual(submittedBrushes, (submit.Foreground, submit.Background), "Draft changes preserve the magnifier and its background");
        AssertEqual(1, http.GetCallCount, "Editing a folded search stays local");
        http.GetException = new TimeoutException();
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        Drain();
        AssertEqual(original, (ResultCaption(count), count.Foreground), "Failed submissions leave the original count untouched");
        RemoveAt(0);
        AssertEqual(true, count.IsVisible && !panel.IsVisible && !Part<ContentControl>(panel, "FilterIndicator").IsVisible
            && Math.Abs(count.TranslatePoint(default, summary).X) <= 1,
            "Removing the final filter returns the surviving count to the left edge");
        AssertEqual(2, http.GetCallCount, "Editing after failure does not retry it");
    }

    private static async Task PendingRefreshKeepsLatestSelectionAsync()
    {
        const string response = """{"total":24,"items":[{"_id":"11111111111111111111111111111111","title":"Voice"}]}""";
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = response;
        var clock = new ManualStreamingTimeProvider();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings,
            null, null, discoveryTimeProvider: clock);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var source = Attach(view);
        var control = Control(view);
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        await vm.NextPageCommand.ExecuteAsync(null);
        var cards = vm.SearchResults;
        var held = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.SearchResults)) published.TrySetResult();
        };
        CancellationToken first = default;
        http.GetAsyncHandler = (_, _, token) => { first = token; return held.Task; };
        try
        {
            ToggleOptions(control); Toggle(control, "en");
            AssertEqual(2, http.GetCallCount, "Drafting preserves the old page");
            AdvanceLanguageClock(clock, 250);
            var pending = vm.SearchVoicesCommand.ExecuteAsync(null);
            AssertEqual(3, http.GetCallCount, "Explicit Search starts a page-one request");
            AssertEqual(true, IsOpen(control), "The panel stays open while results are pending");
            AssertEqual(true, vm.HasSearchAdjustments, "The indicator reflects pending intent");
            AssertEqual(true, ReferenceEquals(cards, vm.SearchResults), "Pending refresh retains successful result identities");
            AssertEqual(2, vm.SearchPage, "Pending refresh retains successful navigation");
            ToggleOptions(control); ToggleOptions(control);
            AssertEnumerableEqual(new[] { "en" }, Selected(control), "A pending selection survives reopening");
            AssertEqual(false, first.IsCancellationRequested, "Dismissal does not cancel an accepted refresh");
            http.GetAsyncHandler = null;
            http.GetResponseJson = response.Replace("Voice", "Latest");
            Part<RadioButton>(control, "CreationRadio").IsChecked = true;
            AssertEqual(false, first.IsCancellationRequested, "Changing sort preserves the held request");
            AssertEqual(3, http.GetCallCount, "A draft has no request of its own");
            await vm.SearchVoicesCommand.ExecuteAsync(null);
            AssertEqual(true, first.IsCancellationRequested, "Explicit Search replaces the held request");
            AssertEqual(4, http.GetCallCount, "Exactly one replacement runs for the new sort");
            await published.Task.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(1, vm.SearchPage, "A successful filter change resets pagination");
            await Task.Run(() => held.SetResult(response));
            await pending.WaitAsync(RegressionExecution.Timeout);
            Drain();
            AssertEqual("Latest", vm.SearchResults.Single().Title, "An older response cannot replace the new results");
            AssertEqual(true, IsOpen(control), "Publishing results keeps the panel open");
            http.GetAsyncHandler = (_, _, _) => Task.FromException<string>(new TimeoutException());
            Toggle(control, "de");
            AdvanceLanguageClock(clock, 250);
            AssertEqual(4, http.GetCallCount, "A changed language cannot trigger the failing endpoint");
            await vm.SearchVoicesCommand.ExecuteAsync(null);
            AssertEqual(5, http.GetCallCount, "A failed refresh is never retried");
            AssertEqual("Latest", vm.SearchResults.Single().Title, "A failed refresh retains the previous successful results");
            ToggleOptions(control); ToggleOptions(control);
            AssertEnumerableEqual(new[] { "en", "de" }, Selected(control), "Failed refresh retains the selected languages");
            AssertEqual(true, Part<RadioButton>(control, "CreationRadio").IsChecked, "Reopen retains the selected sort");
            AssertEqual(5, http.GetCallCount, "Reopening does not retry a failed refresh");
            ToggleOptions(control);
        }
        finally { held.TrySetResult(response); vm.Dispose(); Drain(); }
    }

    private static void InlineLifetime()
    {
        var settings = new Settings { VoiceId = AppliedKey, CachedVoice = new() { Title = "Voice", Languages = new[] { "en", "zh", "de", "ja", "fr", "es", "ko", "ar", "ru", "pt" } } };
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var source = Attach(view, 400);
        var control = Control(view);
        AssertEqual(Visibility.Collapsed, control.Visibility, "Options occupy no space at startup");
        ToggleOptions(control);
        var tags = Visuals(view).OfType<VoiceLanguageTags>().First();
        tags.OpenPopup();
        AssertEqual(true, tags.IsPopupOpen && IsOpen(control), "Language overflow and inline options can coexist");
        tags.ClosePopup();
        var outside = (TextBox)view.FindName("VoiceSearchInput");
        InputManager.Current.ProcessInput(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = outside });
        AssertEqual(true, IsOpen(control), "Editing the query leaves filters visible");
        vm.BrowseMode = VoiceBrowseMode.ById; Drain();
        AssertEqual(false, IsOpen(control), "Other browse modes have no search options");
        vm.BrowseMode = VoiceBrowseMode.Search; Drain();
        AssertEqual(Visibility.Collapsed, control.Visibility, "Returning to Search starts collapsed");
        ToggleOptions(control);
        control.DataContext = new object();
        AssertEqual(false, IsOpen(control), "Rebinding hides the previous service's options");
        control.DataContext = vm;
        ToggleOptions(control);
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        AssertEqual(false, IsOpen(control), "Unloading collapses the options");
    }

    private static void WindowAndScrollLifetime()
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        var scroll = new ScrollViewer { Content = view, Height = 320 };
        var window = new Window { Content = scroll, Width = 620, Height = 340, Left = 120, Top = 120, Opacity = 0,
            ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
        try
        {
            window.Show(); Drain();
            var control = Control(view);
            Trigger(control).BringIntoView(); Drain();
            ToggleOptions(control);
            AssertInline(view, control);
            var wideHeight = control.ActualHeight;
            window.Left += 10; window.Width = 340; Drain();
            AssertInline(view, control);
            AssertEqual(true, control.ActualHeight > wideHeight, "Narrowing the window wraps options in place");
            scroll.ScrollToTop(); Drain();
            var top = control.TranslatePoint(new Point(), scroll).Y;
            scroll.ScrollToVerticalOffset(50); Drain();
            AssertEqual(true, scroll.VerticalOffset > 0 && Math.Abs(control.TranslatePoint(new Point(), scroll).Y + scroll.VerticalOffset - top) <= 1,
                "Options scroll together with the rest of the page");
            AssertInline(view, control);
            typeof(Window).GetMethod("OnDeactivated", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [EventArgs.Empty]);
            AssertEqual(true, IsOpen(control), "Window deactivation leaves the inline layout intact");
            window.Hide(); Drain();
            AssertEqual(false, IsOpen(control), "Hiding the owner hides the search section");
        }
        finally { window.Close(); }
    }

    private static void ShortViewportScrollsWithPage(string? proofDirectory = null)
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        var scroll = new ScrollViewer { Content = view, Height = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        using var source = Attach(scroll, 340);
        var control = Control(view);
        Trigger(control).BringIntoView(); Drain();
        var previousExtent = scroll.ExtentHeight;
        ToggleOptions(control);
        AssertInline(view, control);
        AssertEqual(true, scroll.ExtentHeight >= previousExtent + control.ActualHeight - 1,
            "Expanding contributes the whole panel to page layout even in a short viewport");
        AssertEqual(false, Visuals(control).OfType<ScrollViewer>().Any(), "The filters do not create a second scroll region");
        foreach (var target in new FrameworkElement[] { Part<RadioButton>(control, "CreationRadio"), Tiles(control)[0] })
        {
            target.BringIntoView(); Drain();
            var bounds = target.TransformToAncestor(scroll).TransformBounds(new Rect(target.RenderSize));
            AssertEqual(true, bounds.Top >= -1 && bounds.Bottom <= scroll.ActualHeight + 1, "Page scrolling can reach both ends of the filter panel");
            AssertInline(view, control);
        }
        if (proofDirectory is not null) SaveInlineProof(control, "inline-short-viewport", proofDirectory);
        ToggleOptions(control);
        AssertEqual(true, Math.Abs(previousExtent - scroll.ExtentHeight) <= 1, "Collapsing restores the original page extent");
    }

    internal static void AssertScrollbarExclusion(ScrollViewer viewer, IEnumerable<FrameworkElement> content, string context)
    {
        viewer.ApplyTemplate();
        var bar = (ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar", viewer);
        AssertEqual(true, VisualStateManager.GoToState(viewer, "MouseIndicator", false), "The real native viewer exposes its mouse-indicator state");
        AssertEqual(true, VisualStateManager.GoToState(bar, "Expanded", false), "The real native scrollbar expands through its installed template");
        viewer.UpdateLayout();
        AssertEqual(Visibility.Visible, bar.Visibility, $"{context}: real overflow exposes the native scrollbar part");
        var bounds = bar.TransformToAncestor(viewer).TransformBounds(new Rect(bar.RenderSize));
        AssertEqual(true, bounds.Left >= 0 && bounds.Right <= viewer.ActualWidth + .1, $"{context}: native scrollbar stays in the viewer");
        foreach (var item in content)
        {
            var itemBounds = item.TransformToAncestor(viewer).TransformBounds(new Rect(item.RenderSize));
            AssertEqual(true, itemBounds.Right <= bounds.Left - 3.9,
                $"{context}: selectable/read-only content ends four DIP before the ACTUAL expanded scrollbar ({itemBounds.Right:0.##} <= {bounds.Left - 4:0.##}; part width {bounds.Width:0.##})");
        }
        var laneHit = viewer.InputHitTest(new Point(bounds.Left - 2, viewer.ActualHeight / 2)) as DependencyObject;
        AssertEqual(false, laneHit is not null && AncestorsAndSelf(laneHit).OfType<ToggleButton>().Any(),
            $"{context}: the exclusion lane has no selectable tile behind it");
    }

    private static IEnumerable<DependencyObject> AncestorsAndSelf(DependencyObject item)
    {
        for (DependencyObject? current = item; current is not null; current = VisualTreeHelper.GetParent(current)) yield return current;
    }

    private static void AssertInline(SettingsView view, FrameworkElement control)
    {
        var row = Part<FrameworkElement>(view, "VoiceSearchInputRow");
        AssertEqual(true, IsOpen(control) && control.ActualHeight > 0, "Search options have a visible layout slot");
        AssertEqual(true, ReferenceEquals(VisualTreeHelper.GetParent(row), VisualTreeHelper.GetParent(control)),
            "Options and input occupy the same layout panel");
        AssertEqual(true, ReferenceEquals(PresentationSource.FromVisual(row), PresentationSource.FromVisual(Tiles(control)[0])),
            "Language choices share the input's native window");
        var offset = control.TranslatePoint(new Point(), row);
        AssertEqual(true, Math.Abs(offset.X) <= 1 && Math.Abs(offset.Y - row.ActualHeight - 8) <= 1
            && Math.Abs(row.ActualWidth - control.ActualWidth) <= 1, $"Options fill the row immediately below the input ({offset}, {row.RenderSize}, {control.RenderSize})");
    }

    private static async Task ResultsFollowInlineOptions(Action<string> stage)
    {
        stage("fake search setup begin");
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":24,"items":[{"_id":"0123456789abcdef0123456789abcdef","title":"Retained voice","type":"tts","samples":[]}]}""";
        stage("viewmodel construction begin");
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings);
        stage("viewmodel construction end");
        vm.SearchQuery = "retained query";
        stage("fake search apply begin");
        vm.EditSearchOptions(["en"], "task_count");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        stage("fake search apply end");
        var successfulResults = vm.SearchResults;
        var requestCount = http.GetCallCount;
        stage("successful search baselines captured");
        stage("compiled view construction begin");
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        stage("compiled view construction end");
        var scroll = new ScrollViewer { Content = view, Height = 180 };
        stage("native source construction begin");
        using var source = new HwndSource(new HwndSourceParameters("Fish Audio centered short popup fixture")
        { Width = 400, Height = 300, WindowStyle = unchecked((int)0x80000000), PositionX = 120, PositionY = 120 });
        stage("native source construction end");
        stage("source attach begin");
        source.RootVisual = scroll;
        stage("source attach end");
        stage("initial source layout begin");
        SettingsLayoutSuite.Layout(scroll, 400);
        stage("initial source layout end");
        var control = Control(view);
        var results = Part<FrameworkElement>(view, "VoiceSearchResultsToggle");
        foreach (var width in new[] { 400, 320, 400 })
        {
            stage($"width={width}: checking results before and after expansion");
            scroll.Width = width;
            SettingsLayoutSuite.Layout(scroll, 400); Drain();
            AssertEqual(true, results.IsVisible, "The completed search exposes its result header");
            double Top() => results.TranslatePoint(new Point(), view).Y;
            var before = Top();
            var summaryTop = Part<Grid>(view, "SearchSummary").TranslatePoint(new Point(), view).Y;
            ToggleOptions(control);
            AssertInline(view, control);
            var bounds = control.TransformToAncestor(view).TransformBounds(new Rect(control.RenderSize));
            AssertEqual(true, Top() >= bounds.Bottom && Top() - summaryTop >= bounds.Height - 1,
                "The expanded filters occupy the space before the results, replacing any chip rows");
            AssertEnumerableEqual(new[] { "en" }, Selected(control), "Resizing preserves applied languages");
            AssertEqual(true, Part<RadioButton>(control, "PopularityRadio").IsChecked, "Resizing preserves the sort order");
            ToggleOptions(control);
            AssertEqual(true, Math.Abs(Top() - before) <= 1, "Collapsing restores the results without a gap");
            if (width == 320)
            {
                SetLocale(view, "ru");
                view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = ApplicationTheme.Dark;
                ThemeManager.SetRequestedTheme(view, ElementTheme.Dark);
                Drain();
            }
        }
        AssertEqual(requestCount, http.GetCallCount, "Resizing, opening and closing never repeat the search");
        AssertEqual(true, ReferenceEquals(successfulResults, vm.SearchResults), "The previous results keep their identity");

        stage("language control construction begin");
        var tags = new VoiceLanguageTags { Languages = new[] { "en", "zh", "de", "ja", "fr", "es", "ko", "ar", "ru", "pt", "it", "nl" } };
        tags.Resources.MergedDictionaries.Add(view.Resources);
        stage("language construction and original resource attachment end");
        stage("same-source scroll content replacement begin");
        // Keep the width boundary independent of the Russian heading's wrapped height.
        // The narrow language fixture needs its original 280-DIP vertical viewport.
        scroll.Height = 280;
        scroll.Content = tags;
        stage("same-source scroll content replacement end");
        scroll.Width = 150;
        stage("language initial layout-drain-open begin");
        SettingsLayoutSuite.Layout(scroll, 400); Drain(); tags.OpenPopup(); Drain();
        stage("language initial layout-drain-open end");
        AssertEqual(true, tags.IsPopupOpen, "Language overflow opens at its own narrow width");
        var languageSurface = (Border)tags.FindName("PopupSurface");
        var count = (TextBlock)tags.FindName("RemainingCount");
        var languageMinimum = count.ActualWidth + count.Margin.Left + languageSurface.Padding.Left + languageSurface.Padding.Right
            + languageSurface.BorderThickness.Left + languageSurface.BorderThickness.Right;
        var languagePresenter = Visuals(scroll).OfType<ScrollContentPresenter>().First();
        var languageOverhead = scroll.ActualWidth - languagePresenter.ActualWidth + 16;
        stage("language own-count width measurements complete");
        stage("language insufficient width begin");
        scroll.Width = languageMinimum - 2 + languageOverhead;
        stage("language narrow layout-drain begin");
        SettingsLayoutSuite.Layout(scroll, 400); Drain();
        stage("language narrow layout-drain end");
        var rejectedLanguageWidth = (languagePresenter.PointToScreen(new Point(languagePresenter.ActualWidth, 0)).X - languagePresenter.PointToScreen(new Point()).X)
            / PopupViewport.ScreenScale(tags).DpiScaleX - 16;
        AssertEqual(false, tags.IsPopupOpen, "Language overflow closes when its own fixed count cannot fit");
        AssertEqual(IntPtr.Zero, tags.Material.Handle, "Language width retirement releases its exact source");
        AssertEqual(false, tags.Overflow.HasOwnership,
            "Language width retirement detaches input");
        AssertEqual(0d, ((ScrollViewer)tags.FindName("PopupScroll")).Padding.Right, "Language width retirement restores scrollbar padding");
        AssertEqual(false, PopupEscape(scroll).Handled, "Retired language input cannot consume Escape");
        stage("language material input padding and Escape retirement complete");
        stage("language insufficient reopen begin");
        tags.OpenPopup(); Drain();
        stage("language insufficient reopen end");
        AssertEqual(false, tags.IsPopupOpen, "Language overflow refuses a still insufficient width");
        stage("language sufficient width restore begin");
        scroll.Width = languageMinimum + 2 + languageOverhead;
        stage("language restored layout-drain-open begin");
        SettingsLayoutSuite.Layout(scroll, 400); Drain(); tags.OpenPopup(); Drain();
        stage("language restored layout-drain-open end");
        AssertEqual(true, tags.IsPopupOpen, "Language overflow reopens at its own sufficient width");
        var countBounds = count.TransformToAncestor(languageSurface).TransformBounds(new Rect(count.RenderSize));
        AssertEqual(true, countBounds.Left >= 0 && countBounds.Right <= languageSurface.ActualWidth, "The reopened fixed count remains fully visible");
        stage("language restored full count assertion complete");
        Console.WriteLine($"[popup-horizontal/languages/ru] native required={languageMinimum:0.###} DIP; rejected requested={languageMinimum - 2:0.###}/actual={rejectedLanguageWidth:0.###}; reopened={languageSurface.ActualWidth:0.###}; count={count.Text}");
        stage("language close begin");
        tags.ClosePopup();
        stage("language close end");
        AssertEqual(requestCount, http.GetCallCount, "Language width transitions issue no GET");
        stage("all body assertions complete; original source then VM disposals pending");
    }

    private static KeyEventArgs PopupEscape(FrameworkElement root)
    {
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(root)!, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        InputManager.Current.ProcessInput(key); return key;
    }

    private static void SaveInlineProof(FrameworkElement surface, string name, string? proofDirectory = null)
    {
        var directory = proofDirectory ?? Path.Combine(RegressionSource.FindSourceRoot() ?? throw new DirectoryNotFoundException("Missing regression checkout."), ".superpowers", "sdd", "2026-10-24-voice-search-and-controls", "task-13-candidate-proofs");
        Directory.CreateDirectory(directory);
        WriteProofAssembly(directory);
        SaveBitmap(RenderGlyph(surface, surface), Path.Combine(directory, name + ".png"));
    }

    internal static void WriteProofAssembly(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = typeof(SearchAdjustmentControl).Assembly.Location;
        File.WriteAllText(Path.Combine(directory, "proof-assembly.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            path,
            sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))),
            note = "Compiled fixture layout/composition only; native desktop blur is not represented by RenderTargetBitmap."
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    // Incorrect inset/padding/DPI conversion or missing/mismatched tile flags must
    // fail against the actual themed TextBox viewport and inline layout.
    private static void GeometryAndFlags(string locale, bool dark, double dpi, Action<string> stage, string? proofDirectory = null)
    {
        stage("ViewModel construction begin");
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":0,"items":[]}""";
        var clock = new ManualStreamingTimeProvider();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings,
            null, null, discoveryTimeProvider: clock);
        stage("ViewModel ready; compiled view construction begin");
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        stage("compiled view ready; locale/theme setup begin");
        SetLocale(view, locale);
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        // Headless STA has no Application/OS accent initialization. Supply a labeled
        // palette state, retaining the production DynamicResource and native metrics.
        var accentPalette = new SolidColorBrush(dark ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8));
        view.Resources["AccentFillColorDefaultBrush"] = accentPalette;
        view.Resources["AccentTextFillColorPrimaryBrush"] = accentPalette;
        stage("locale/theme ready (concrete accent fixture); source attach/layout begin");
        var source = Attach(view, 640);
        stage("source attach/layout ready");
        try
        {
            var control = Control(view);
            var input = (TextBox)view.FindName("VoiceSearchInput");
            input.Text = new string('W', 160); input.CaretIndex = input.Text.Length;
            // Hidden participates in the existing layout without opening the filters.
            // Attach their lazy templates before setting the fixture DPI so they receive
            // the same DPI change as the input, even on a 100% desktop.
            stage("native text materialization begin");
            AssertEqual(Visibility.Collapsed, control.Visibility, "Search options start collapsed");
            control.Visibility = Visibility.Hidden;
            try
            {
                SettingsLayoutSuite.Layout(view, 480);
                _ = input.GetRectFromCharacterIndex(input.Text.Length);
                AssertEqual(true, Tiles(control)[0].IsDescendantOf(view) && Visuals(control).OfType<LanguageFlagImage>().Any(),
                    "The option templates belong to the visual tree before setting DPI");
                stage("native text ready; root DPI setup begin");
                VisualTreeHelper.SetRootDpi(view, new DpiScale(dpi, dpi));
            }
            finally
            {
                control.Visibility = Visibility.Collapsed;
            }
            stage("root DPI setup ready");
            foreach (var width in new[] { 320d, 400d, 480d, 640d })
            {
                stage($"width={width}: layout begin");
                SettingsLayoutSuite.Layout(view, width); Drain();
                stage($"width={width}: layout/drain ready");
                input.CaretIndex = input.Text.Length;
                input.ScrollToHorizontalOffset(double.MaxValue); Drain();
                AssertEqual(dpi, VisualTreeHelper.GetDpi(input).DpiScaleX, "The native input receives the requested actual DPI");
                var button = Trigger(control);
                AssertAdjustmentState(button, expanded: false, adjusted: false);
                AssertEqual(28d, button.ActualWidth, "Embedded action keeps a 28-DIP hit target");
                AssertEqual(28d, button.ActualHeight, "Embedded action keeps a 28-DIP hit target");
                var buttonBounds = button.TransformToAncestor(view).TransformBounds(new Rect(button.RenderSize));
                var inputBounds = input.TransformToAncestor(view).TransformBounds(new Rect(input.RenderSize));
                AssertEqual(true, Math.Abs(inputBounds.Right - buttonBounds.Right - 4) <= 1 / dpi, "The action has a four-DIP right inset");
                var textView = Visuals(input).OfType<FrameworkElement>().Single(item => item.GetType().Name == "TextBoxView");
                var viewport = textView.TransformToAncestor(view).TransformBounds(new Rect(textView.RenderSize));
                var clear = (Button)view.FindName("SearchQueryClearButton");
                var clearBounds = clear.TransformToAncestor(view).TransformBounds(new Rect(clear.RenderSize));
                AssertEqual(true, clearBounds.Right <= buttonBounds.Left && clearBounds.Left >= inputBounds.Left, "Clear precedes Adjust inside the native input");
                AssertEqual(true, viewport.Right <= buttonBounds.Left - 3, "The native text viewport reserves room for the embedded action");
                AssertEqual(true, viewport.Right <= clearBounds.Left - 3, "The native text viewport also reserves room for clear");
                var caret = input.GetRectFromCharacterIndex(input.Text.Length);
                AssertEqual(true, caret.Right <= input.ActualWidth - 34, $"The final caret remains within the reserved text viewport ({locale}/{dpi}/{width}: {caret.Right}/{input.ActualWidth}, offset {input.HorizontalOffset})");
                AssertEqual(true, caret.Right <= clear.TranslatePoint(new Point(), input).X, "The terminal native caret ends before clear");
                var requests = http.GetCallCount;
                stage($"width={width}: inline options begin");
                ToggleOptions(control);
                stage($"width={width}: inline options open/drain ready");
                AssertAdjustmentState(button, expanded: true, adjusted: false);
                var surface = control;
                AssertInline(view, control);
                var tiles = Tiles(control);
                foreach (var element in Visuals(control).OfType<FrameworkElement>())
                {
                    if (element is not (ToggleButton or TextBlock or LanguageFlagImage)) continue;
                    var actual = VisualTreeHelper.GetDpi(element);
                    AssertEqual((dpi, dpi), (actual.DpiScaleX, actual.DpiScaleY),
                        $"The inline {element.GetType().Name} shares the input DPI");
                }
                AssertEnumerableEqual(SearchAdjustmentSuite.ExpectedLanguages.Prepend(""), tiles.Select(tile => (string)tile.Tag), "Preset tiles keep their approved order");
                AssertOptionLayout(view, control, tiles);
                var panel = Part<Panel>(control, "LanguageTiles");
                Rect Bounds(ToggleButton tile) => tile.TransformToAncestor(panel).TransformBounds(new Rect(tile.RenderSize));
                var beforeSelection = tiles.Select(Bounds).ToArray();
                AssertEqual(true, beforeSelection.All(rect => rect.Height == 28), "Each supported caption fits a compact single-line target");
                if (locale == "zh-cn")
                {
                    var rows = beforeSelection.GroupBy(rect => rect.Top).Select(row => row.Count()).ToArray();
                    AssertEqual(true, rows[0] >= 3, "Even a constrained Chinese layout fits more than two filters on its first row");
                    if (width == 640)
                    {
                        AssertEqual(3, rows.Length, "Chinese filters wrap to three rows at normal width");
                        AssertEqual(true, rows[0] >= 7 && rows.Sum() == tiles.Length, "Show all presets without a narrow floating column");
                    }
                }
                AssertEqual(SearchAdjustmentSuite.ExpectedLanguages.Count,
                    Visuals(panel).OfType<LanguageFlagImage>().Count(item => item.Visibility == Visibility.Visible),
                    "Every specific language has an embedded flag while All has none");
                foreach (var tile in tiles)
                {
                    AssertEqual(true, tile.Focusable && KeyboardNavigation.GetIsTabStop(tile), "Every native toggle remains keyboard reachable");
                    var name = AutomationProperties.GetName(tile);
                    AssertEqual(true, !string.IsNullOrWhiteSpace(name), "Every tile exposes its full localized name");
                    AssertEqual(name, tile.ToolTip as string, "Tooltip retains the full accessible name");
                    if (tile == tiles[0]) continue;
                    var flag = Visuals(tile).OfType<LanguageFlagImage>().Single();
                    AssertEqual(new Size(16, 12), flag.RenderSize, "The compact flag retains its aspect ratio");
                    AssertEqual(true, ReferenceEquals(VoiceLanguagePresentation.Describe((string)tile.Tag, locale).Flag, flag.Source), "Each tile reuses the matching embedded atlas flag");
                }
                var capture = dpi == 1.25 && (locale == "en" || (locale == "ru" && width == 320)
                    || (locale == "zh-cn" && !string.IsNullOrEmpty(proofDirectory)));
                if (capture)
                    SaveInlineProof(surface, $"{locale}-{(dark ? "dark" : "light")}-{width:0}-all-accentfixture-inline125", proofDirectory);
                Toggle(control, "en"); Toggle(control, "zh");
                AssertEnumerableEqual(beforeSelection, tiles.Select(Bounds), "Changing selection cannot move or resize any pill");
                foreach (var tile in tiles)
                {
                    var selected = tile.IsChecked == true;
                    var border = (Border)tile.Template.FindName("TileBorder", tile);
                    AssertEqual(true, ReferenceEquals(tile.BorderBrush, border.BorderBrush), "Selected border resolves through the template binding");
                    if (selected)
                        AssertEqual(true, ReferenceEquals(view.FindResource("AccentFillColorDefaultBrush"), border.BorderBrush), "Selected tiles resolve the current native accent resource");
                    var label = Visuals(tile).OfType<TextBlock>().Single();
                    var ink = selected ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush";
                    AssertEqual(true, ReferenceEquals(view.FindResource(ink), label.Foreground), "Checked and unchecked labels follow the current palette");
                    AssertEqual(true, ReferenceEquals(border.Background, tile.Background), "The actual surface follows its selection");
                    if (selected)
                        AssertEqual(view.FindResource("AccentFillColorDefaultBrush"), border.Background,
                            "Selected languages use a solid accent fill");
                    else if (!tile.IsMouseOver)
                        AssertEqual(true, border.Background is SolidColorBrush { Color.A: 0 }, "Unselected languages only have a thin outline");
                    AssertEqual(false, Visuals(tile).OfType<System.Windows.Shapes.Path>().Any(), "Flags and labels need no checkmark lane");
                }
                if (capture)
                    SaveInlineProof(surface, $"{locale}-{(dark ? "dark" : "light")}-{width:0}-multiple-accentfixture-inline125", proofDirectory);
                foreach (var next in UiLocales.All)
                {
                    stage($"width={width}: locale={next} begin");
                    SetLocale(view, next); Drain();
                    stage($"width={width}: locale={next} replacement/drain ready");
                    AssertEnumerableEqual(new[] { "en", "zh" }, Selected(control), "Live locale replacement preserves the entire selection");
                    AssertEqual(true, IsOpen(control), "Live locale replacement updates the expanded options");
                    AssertLocalizedOptions(view, control);
                    foreach (var tile in tiles)
                    {
                        var code = (string)tile.Tag;
                        var expected = code.Length == 0 ? (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_AllLanguages") : VoiceLanguagePresentation.Describe(code, next).Name;
                        AssertEqual(expected, AutomationProperties.GetName(tile), "Each live locale supplies the full tile caption");
                        AssertEqual(expected, tile.ToolTip as string, "Locale changes refresh full tooltips");
                    }
                }
                SetLocale(view, locale); Drain();
                view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Light : ApplicationTheme.Dark;
                ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Light : ElementTheme.Dark); Drain();
                AssertEqual(true, IsOpen(control), "A live theme change preserves selections and the expanded panel");
                AssertAdjustmentState(button, expanded: true, adjusted: true);
                AssertOptionLayout(view, control, tiles);
                view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
                ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light); Drain();
                var relevance = Part<RadioButton>(control, "RelevanceRadio").Content as string;
                AssertEqual(locale == "zh-cn" ? "相关优先" : locale == "en" ? "Relevance first" : (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_Relevance"), relevance, "Score uses the approved localized relevance-first label");
                AssertEqual(requests, http.GetCallCount, "Theme and locale changes never flush a pending selection");
                AdvanceLanguageClock(clock, 250);
                AssertEqual(requests, http.GetCallCount, "Neither selection starts a search");
                Toggle(control, "");
                stage($"width={width}: inline cleanup begin");
                ToggleOptions(control);
                AssertEqual(requests, http.GetCallCount, "Clearing the filters remains local at every width");
                stage($"width={width}: inline cleanup ready open={IsOpen(control)}");
            }
        }
        finally
        {
            stage("HwndSource cleanup begin");
            source.Dispose();
            stage($"HwndSource cleanup ready");
        }
    }


    private static void AssertLocalizedOptions(FrameworkElement view, FrameworkElement control)
    {
        string Caption(string key) => (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_" + key);
        var panel = Part<Panel>(control, "LanguageTiles");
        AssertEqual(Caption("Language"), AutomationProperties.GetName(panel), "Localized accessible language group");
        foreach (var tile in Tiles(control))
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(tile)!;
            AssertEqual(Caption((string)tile.Tag == "" ? "Language" : "Multiple"), peer.GetHelpText(),
                "Each language exposes the localized selection hint to assistive technology");
        }
        AssertEqual(Caption("Tag"), AutomationProperties.GetName(Part<UniformGrid>(control, "TagSegments")), "Localized tag group");
        foreach (var (name, key) in new[] { ("AllTagsRadio", "AllLanguages"), ("MaleRadio", "Male"), ("FemaleRadio", "Female") })
        {
            var choice = Part<RadioButton>(control, name);
            var peer = UIElementAutomationPeer.CreatePeerForElement(choice)!;
            AssertEqual(Caption(key), peer.GetName(), "The native tag choice uses its localized name");
            AssertEqual(Caption("Tag"), peer.GetHelpText(), "The choice identifies the tag group");
            AssertEqual(Caption(key), ((TextBlock)choice.Template.FindName("SegmentLabel", choice)).Text, "Visible tag caption follows locale");
        }
        AssertEqual(Caption("Sort"), AutomationProperties.GetName(Part<UniformGrid>(control, "SortSegments")), "Localized sort group");
        foreach (var (name, key) in new[] { ("RelevanceRadio", "Relevance"), ("PopularityRadio", "Popularity"), ("CreationRadio", "CreationTime") })
        {
            var choice = Part<RadioButton>(control, name);
            var label = (TextBlock)choice.Template.FindName("SegmentLabel", choice);
            var expected = Caption(key);
            AssertEqual(expected, choice.Content as string, "Changing locale updates the sort option");
            AssertEqual(expected, label.Text, "The visible segment uses the complete localized title");
            var peer = UIElementAutomationPeer.CreatePeerForElement(choice)!;
            AssertEqual(expected, peer.GetName(), "Each radio exposes its full localized title");
            AssertEqual(Caption("Sort"), peer.GetHelpText(), "Each radio identifies the sort group to assistive technology");
        }
    }

    private static void AssertLanguagePills(FrameworkElement control, ToggleButton[] tiles)
    {
        var panel = Part<Panel>(control, "LanguageTiles");
        AssertEqual(true, Math.Abs(panel.TranslatePoint(new Point(), control).Y) <= 1,
            "The first language row aligns with its heading");
        var nextLeft = 0d;
        var rowTop = 0d;
        var rowBottom = 0d;
        foreach (var tile in tiles)
        {
            var bounds = tile.TransformToAncestor(panel).TransformBounds(new Rect(tile.RenderSize));
            if (nextLeft + bounds.Width > panel.ActualWidth)
            {
                nextLeft = 0;
                rowTop = rowBottom + 6;
            }
            AssertEqual(true, Math.Abs(bounds.Left - nextLeft) <= .1 && Math.Abs(bounds.Top - rowTop) <= .1
                && bounds.Right <= panel.ActualWidth + .1 && bounds.Bottom <= panel.ActualHeight + .1,
                $"Pills fill each row in reading order with four-DIP gaps and six DIP between rows ({tile.Tag}, {bounds}, width {panel.ActualWidth})");
            var label = Visuals(tile).OfType<TextBlock>().Single();
            AssertCompleteLabel(label, tile, AutomationProperties.GetName(tile));
            AssertEqual(12d, label.FontSize, "The compact caption retains the hint's readable size");
            AssertEqual(true, bounds.Height >= 28, "Wrapped names can grow beyond the minimum target height");
            nextLeft = bounds.Right + 4;
            rowBottom = Math.Max(rowBottom, bounds.Bottom);
        }
    }

    private static void AssertOptionLayout(FrameworkElement view, FrameworkElement control, ToggleButton[] tiles)
    {
        AssertLocalizedOptions(view, control);
        AssertLanguagePills(control, tiles);
        var segments = Part<UniformGrid>(control, "SortSegments");
        var position = segments.TranslatePoint(default, control);
        var languages = Part<Panel>(control, "LanguageTiles");
        AssertEqual(true, Math.Abs(position.X - languages.TranslatePoint(default, control).X) < 1
            && position.X + segments.ActualWidth <= control.ActualWidth + 1, "Language and sort options start in one column");
        var tags = Part<UniformGrid>(control, "TagSegments");
        var tagOrigin = tags.TranslatePoint(default, control);
        AssertEqual(true, Math.Abs(position.X - tagOrigin.X) < 1 && tagOrigin.X + tags.ActualWidth <= control.ActualWidth + 1
            && languages.TranslatePoint(new Point(0, languages.ActualHeight), control).Y <= tagOrigin.Y
            && tagOrigin.Y + tags.ActualHeight <= position.Y, "The tag row sits between languages and sort in one column");
        var tagChoices = tags.Children.OfType<RadioButton>().ToArray();
        AssertEnumerableEqual(new[] { "AllTagsRadio", "MaleRadio", "FemaleRadio" }, tagChoices.Select(choice => choice.Name),
            "The native tag choices keep the approved order");
        foreach (var choice in tagChoices)
        {
            var label = (TextBlock)choice.Template.FindName("SegmentLabel", choice);
            AssertCompleteLabel(label, choice, (string)choice.Content);
            var icon = Visuals(choice).OfType<VoiceTagIcon>().Single();
            AssertEqual(choice != tagChoices[0], icon.IsVisible, "Only explicit tags show a vector");
            AssertEqual(false, icon.IsHitTestVisible, "The tag option owns its entire hit target");
        }
        foreach (var group in new[] { "Language", "Tag", "Sort" })
        {
            var heading = Part<DockPanel>(control, group + "Heading");
            var title = heading.Children.OfType<TextBlock>().Single();
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_" + group), title.Text, "Headings use the active locale");
            AssertEqual(true, heading.Children.OfType<System.Windows.Shapes.Path>().Single().IsVisible
                && title.ActualWidth > 0 && heading.TranslatePoint(new Point(heading.ActualWidth, 0), control).X < position.X,
                "The icon and heading have their own column before the controls");
        }
        var choices = segments.Children.OfType<RadioButton>().ToArray();
        AssertEnumerableEqual(new[] { "RelevanceRadio", "PopularityRadio", "CreationRadio" }, choices.Select(item => item.Name),
            "The three native radio choices retain the established reading order");
        var edge = 0d;
        foreach (var choice in choices)
        {
            var bounds = choice.TransformToAncestor(segments).TransformBounds(new Rect(choice.RenderSize));
            AssertEqual(true, bounds.Left >= edge - .1 && bounds.Right <= segments.ActualWidth + .1 && bounds.Height >= 32
                && Math.Abs(bounds.Top) < .1 && Math.Abs(bounds.Bottom - segments.ActualHeight) < .1,
                "The three sort targets share one nonoverlapping row");
            AssertEqual(true, Math.Abs(bounds.Width - choices[0].ActualWidth) <= 1, "Every sort target receives equal width");
            edge = bounds.Right;
            AssertEqual(true, string.IsNullOrEmpty(choice.GroupName) && ReferenceEquals(choice.Parent, segments),
                "The sort group belongs to this service's panel");
            AssertEqual(true, choice.Focusable && KeyboardNavigation.GetIsTabStop(choice), "Native radio choices stay keyboard reachable");
            var label = (TextBlock)choice.Template.FindName("SegmentLabel", choice);
            AssertCompleteLabel(label, choice, (string)choice.Content);
        }
    }

    private static void AssertCompleteLabel(TextBlock label, FrameworkElement cell, string expected)
    {
        AssertEqual(expected, label.Text, "The caption keeps its complete localized text");
        AssertEqual(TextWrapping.Wrap, label.TextWrapping, "Long localized captions can grow vertically");
        AssertEqual(TextTrimming.None, label.TextTrimming, "The complete caption remains readable");
        var full = new TextBlock
        {
            Text = expected, TextWrapping = TextWrapping.Wrap, FontFamily = label.FontFamily, FontSize = label.FontSize,
            FontWeight = label.FontWeight, FontStyle = label.FontStyle, FontStretch = label.FontStretch, Language = label.Language,
        };
        VisualTreeHelper.SetRootDpi(full, VisualTreeHelper.GetDpi(label));
        TextOptions.SetTextFormattingMode(full, TextOptions.GetTextFormattingMode(label));
        full.Measure(new Size(label.ActualWidth + .01, double.PositiveInfinity));
        var bounds = label.TransformToAncestor(cell).TransformBounds(new Rect(label.RenderSize));
        AssertEqual(true, bounds.Left >= -.1 && bounds.Top >= -.1 && bounds.Right <= cell.ActualWidth + .1
            && bounds.Bottom <= cell.ActualHeight + .1 && bounds.Width > 0 && bounds.Height + 1 >= full.DesiredSize.Height,
            $"The native caption fits its cell with all wrapped lines visible ({expected})");
    }

    private static void AssertOptionFocus(SettingsView view, ButtonBase target)
    {
        // Opening the panel and clicking a control can both set IsKeyboardFocused.
        // The template must keep the same pixels, including the selected pill's single outline.
        var previous = target.IsKeyboardFocused;
        try
        {
            SettingsInputInteractionSuite.SetNativeState(target, "IsKeyboardFocusedPropertyKey", false, typeof(UIElement));
            target.UpdateLayout();
            var idle = Pixels(RenderGlyph(target));
            SettingsInputInteractionSuite.SetNativeState(target, "IsKeyboardFocusedPropertyKey", true, typeof(UIElement));
            target.UpdateLayout();
            AssertEqual(true, idle.SequenceEqual(Pixels(RenderGlyph(target))),
                $"Focus must not repaint the surface of {AutomationProperties.GetName(target)}");
        }
        finally { SettingsInputInteractionSuite.SetNativeState(target, "IsKeyboardFocusedPropertyKey", previous, typeof(UIElement)); }

        // Render the keyboard-only adorner independently of the hidden HWND's OS focus.
        AssertNotNull(target.FocusVisualStyle, "The panel retains a keyboard navigation cue");
        var cue = new Control { Style = target.FocusVisualStyle, Resources = view.Resources };
        cue.Measure(target.RenderSize);
        cue.Arrange(new Rect(target.RenderSize));
        var bitmap = RenderGlyph(cue);
        var pixels = Pixels(bitmap);
        var ink = Enumerable.Range(0, pixels.Length).Where(i => (pixels[i] >> 24) != 0).ToArray();
        AssertEqual(true, ink.Length > 0, "The keyboard cue must be visible");
        if (target is RadioButton)
        {
            AssertEqual(true, ink.Any(i => i / bitmap.PixelWidth < bitmap.PixelHeight / 4)
                && ink.Any(i => i / bitmap.PixelWidth > bitmap.PixelHeight * .75),
                "The sort focus outline remains distinct from the selection underline");
        }
        else
        {
            AssertEqual(true, ink.All(i => Math.Abs(i % bitmap.PixelWidth - bitmap.PixelWidth / 2) < bitmap.PixelWidth / 3 &&
                i / bitmap.PixelWidth >= bitmap.PixelHeight * .75 && i / bitmap.PixelWidth < bitmap.PixelHeight - 1),
                "Keyboard ink stays below the label and clear of the selection outline");
        }

        static int[] Pixels(BitmapSource image)
        {
            var pixels = new int[image.PixelWidth * image.PixelHeight];
            image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            return pixels;
        }
    }

    private static void SortSegmentsReflectSelection(bool dark)
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":0,"items":[]}""";
        var clock = new ManualStreamingTimeProvider();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings,
            null, null, discoveryTimeProvider: clock);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        // The headless STA has no OS accent palette. All other brushes come from the active SDK theme.
        var accent = new SolidColorBrush(dark ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8));
        view.Resources["AccentTextFillColorPrimaryBrush"] = accent;
        view.Resources["AccentFillColorDefaultBrush"] = accent;
        var otherSettings = new Settings();
        using var otherVm = new SettingsViewModel(CreateContext(settings: otherSettings), otherSettings);
        var otherView = SettingsLayoutSuite.CreateThemedView(otherVm);
        using var source = Attach(new StackPanel { Children = { view, otherView } });
        var other = Control(otherView);
        ToggleOptions(other);
        var control = Control(view);
        ToggleOptions(control);
        try
        {
            var segments = Part<UniformGrid>(control, "SortSegments");
            var choices = segments.Children.OfType<RadioButton>().ToArray();
            AssertEqual(true, ReferenceEquals(source, PresentationSource.FromVisual(segments)),
                "The segment template uses the same window as the search input");
            var tiles = Tiles(control);
            foreach (var option in new ButtonBase[] { tiles[0], tiles[1], choices[0], choices[1] })
                AssertOptionFocus(view, option);
            Toggle(control, "en");
            var requests = 0;
            AssertEqual(requests, http.GetCallCount, "Language selection is local");
            AssertEqual(true, segments.ActualWidth < control.ActualWidth - 32, "The sort group keeps its natural width on a wide row");
            var initialWidths = choices.Select(choice => choice.ActualWidth).ToArray();
            foreach (var selected in new[] { 1, 2, 0 })
            {
                var target = choices[selected];
                var peer = UIElementAutomationPeer.CreatePeerForElement(target)!;
                AssertEqual(AutomationControlType.RadioButton, peer.GetAutomationControlType(), "Each segment retains native radio automation");
                var provider = (ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)!;
                provider.Select();
                Drain();
                AssertEqual(true, provider.IsSelected && IsOpen(control), "Selecting a segment leaves the panel open");
                AssertEqual(true, Part<RadioButton>(other, "RelevanceRadio").IsChecked,
                    "Selecting a sort leaves the other service's radio checked in a shared window");
                AssertEnumerableEqual(new[] { "en" }, Selected(control), "Changing sort retains the language selection");
                AssertEqual(requests, http.GetCallCount, "Selecting one native segment leaves results untouched");
                AssertOptionLayout(view, control, Tiles(control));
                AssertEnumerableEqual(initialWidths, choices.Select(choice => choice.ActualWidth), "Sort selection preserves every hit target");
                foreach (var choice in choices)
                {
                    var active = choice == target;
                    AssertEqual(active, choice.IsChecked, "Exactly one segment is selected");
                    var surface = (Border)choice.Template.FindName("SegmentSurface", choice);
                    var label = (TextBlock)choice.Template.FindName("SegmentLabel", choice);
                    var ink = active ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush";
                    AssertEqual(view.FindResource(ink), label.Foreground, "Sort text follows the themed selection color");
                    var marker = (Border)choice.Template.FindName("SortIndicator", choice);
                    AssertEqual(active, marker.IsVisible, "Only the active choice has an underline");
                    AssertEqual(view.FindResource("AccentFillColorDefaultBrush"), marker.Background, "The underline follows the current accent");
                    if (active)
                    {
                        var line = marker.TransformToAncestor(choice).TransformBounds(new Rect(marker.RenderSize));
                        var caption = label.TransformToAncestor(choice).TransformBounds(new Rect(label.RenderSize));
                        AssertEqual(true, line.Width == 16 && line.Height == 2 && line.Top >= caption.Bottom
                            && Math.Abs(line.Left + line.Width / 2 - choice.ActualWidth / 2) <= 1,
                            "The short underline sits centered below the selected caption");
                    }
                    if (!choice.IsMouseOver)
                        AssertEqual(true, surface.Background is SolidColorBrush { Color.A: 0 }, "Unhovered sort choices have no background fill");

                    foreach (var x in new[] { 2d, choice.ActualWidth / 2, choice.ActualWidth - 2 })
                    {
                        var point = choice.TranslatePoint(new Point(x, choice.ActualHeight / 2), segments);
                        var hit = (DependencyObject)segments.InputHitTest(point)!;
                        AssertEqual(choice, AncestorsAndSelf(hit).OfType<RadioButton>().FirstOrDefault(),
                            "The label and both padded edges hit the same radio");
                    }

                    // An opaque segment would hide the page surface behind the label.
                    var bitmap = RenderGlyph(surface);
                    var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                    bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                    var painted = 0;
                    for (var alpha = 3; alpha < pixels.Length; alpha += 4)
                        if (pixels[alpha] != 0) painted++;
                    var coverage = (double)painted / (bitmap.PixelWidth * bitmap.PixelHeight);
                    AssertEqual(true, choice.IsMouseOver || coverage is > 0 and < .65,
                        "Labels and the selection marker render on transparency");
                }
            }
        }
        finally { ToggleOptions(control); }
    }

    private static RenderTargetBitmap RenderGlyph(FrameworkElement glyph, FrameworkElement? resourceOwner = null)
    {
        var dpi = VisualTreeHelper.GetDpi(glyph);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(glyph.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(glyph.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            if (resourceOwner is not null)
                dc.DrawRectangle((Brush)resourceOwner.FindResource("FlyoutPresenterBackground"), null, new Rect(glyph.RenderSize));
            dc.DrawRectangle(new VisualBrush(glyph)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(glyph.RenderSize),
                Stretch = Stretch.Fill,
            }, null, new Rect(glyph.RenderSize));
        }
        bitmap.Render(drawing);
        return bitmap;
    }
    private static void SaveBitmap(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path); encoder.Save(stream);
    }
    private static KeyEventArgs Escape(FrameworkElement root)
    {
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(root)!, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent };
        root.RaiseEvent(key); return key;
    }
    private static void SetLocale(FrameworkElement view, string locale)
    {
        var previous = view.Resources.MergedDictionaries.SingleOrDefault(item => item.Source?.LocalPath.Replace('\\', '/').Contains("/Languages/", StringComparison.Ordinal) == true);
        if (previous is not null) view.Resources.MergedDictionaries.Remove(previous);
        view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"), UriKind.Absolute) });
    }
    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index); yield return child;
            foreach (var descendant in Visuals(child)) yield return descendant;
        }
    }
}
