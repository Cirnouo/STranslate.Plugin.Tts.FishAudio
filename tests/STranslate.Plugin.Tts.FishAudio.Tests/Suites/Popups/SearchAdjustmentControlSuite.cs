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
            await RunOnStaThreadAsync(LanguageChangesCoalesceAsync);
            return;
        }
        if (group is "proof")
        {
            var contexts = new List<(string, bool)> { ("en", false), ("en", true), ("ru", true) };
            if (!string.IsNullOrEmpty(proofDirectory)) contexts.AddRange([("zh-cn", false), ("zh-cn", true)]);
            foreach (var (locale, dark) in contexts)
            {
                var scenario = new GeometryScenario(new(locale, dark, 1.25), proofDirectory);
                await ObserveMatrixActionAsync($"proof/{locale}/{dark}", scenario.RunStage);
            }
            await RunOnStaThreadAsync(() => ShortViewportKeepsPopupInsideVisibleArea(proofDirectory));
            return;
        }
        if (group is "lifetime")
        {
            await RunOnStaThreadAsync(OverlayOwnershipAndLifetime);
            await RunOnStaThreadAsync(WindowAndScrollLifetime);
            await RunOnStaThreadAsync(PopupMaterialUsesItsOwnNonlayeredSource);
            await RunMaterialFallbackAsync();
            return;
        }
        if (group is "material")
        {
            await RunOnStaThreadAsync(PopupMaterialUsesItsOwnNonlayeredSource);
            await RunMaterialFallbackAsync();
            return;
        }
        if (group is "radio")
        {
            foreach (var dark in new[] { false, true }) await RunOnStaThreadAsync(() => SortSegmentsReflectSelection(dark));
            return;
        }
        if (group is "edges")
        {
            await RunOnStaThreadAsync(() => ShortViewportKeepsPopupInsideVisibleArea(proofDirectory));
            await ObserveViewportActionAsync(ViewportClampsAcrossTriggerOrRefuses);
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
            ("popup.search-adjustment/native/drafts-apply-tile-input", () => RunOnStaThreadAsync(LanguageChangesCoalesceAsync)),
            ("popup.search-adjustment/native/held-apply-reopens-intent", () => RunOnStaThreadAsync(PendingRefreshKeepsLatestSelectionAsync)),
            ("popup.search-adjustment/native/overlay-ownership", () => RunOnStaThreadAsync(OverlayOwnershipAndLifetime)),
            ("popup.search-adjustment/native/window-scroll-lifetime", () => RunOnStaThreadAsync(WindowAndScrollLifetime)),
            ("popup.search-adjustment/native/short-viewport", () => RunOnStaThreadAsync(() => ShortViewportKeepsPopupInsideVisibleArea(proofDirectory))),
            ("popup.search-adjustment/native/viewport-lifecycle", () => ObserveViewportActionAsync(ViewportClampsAcrossTriggerOrRefuses)),
            ("popup.search-adjustment/native/material-own-source", () => RunOnStaThreadAsync(PopupMaterialUsesItsOwnNonlayeredSource)),
        });
        cases.AddRange(CreateMaterialFallbackCases());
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
            var scenario = new GeometryScenario(new(locale, dark, dpi), proofDirectory);
            cases.Add(($"popup.search-adjustment/native/geometry/{locale}/{(dark ? "dark" : "light")}/dpi-{scale}",
                scenario.RunAsync));
        }
        return cases;
    }

    private sealed class GeometryScenario(MatrixInputs inputs, string? proofDirectory) : IMatrixRegistration
    {
        private static readonly Action<GeometryScenario, Action<string>, string?> Execute = GeometryAndFlags;
        public MatrixInputs Inputs { get; } = inputs;
        internal IReadOnlyList<(double Width, bool Chinese, Action<double, int[]>? FullLayout)> Widths { get; } =
            GeometryWidths(inputs).ToArray();
        public MethodInfo Body => Execute.Method;
        public IEnumerable<(double Width, MethodInfo? Check)> Steps =>
            Widths.Select(step => (step.Width, step.FullLayout?.Method));

        internal void RunStage(Action<string> stage) => Execute(this, stage, proofDirectory);
        public Task RunAsync() =>
            ObserveMatrixActionAsync($"{Inputs.Locale}/{(Inputs.Dark ? "dark" : "light")}/{Inputs.Dpi * 100:0}%",
                RunStage);
    }

    // Width changes within a single native scenario. Only the initial locale
    // controls these assertions, even though the view later switches language.
    private static IEnumerable<(double Width, bool Chinese, Action<double, int[]>? FullLayout)> GeometryWidths(MatrixInputs inputs)
    {
        var chinese = inputs.Locale == "zh-cn";
        foreach (var width in new[] { 320d, 400d, 480d, 640d })
            yield return (width, chinese, chinese && width == 640 ? AssertFullChineseLayout : null);
    }

    private static void AssertFullChineseLayout(double actualWidth, int[] rows)
    {
        AssertEqual(324d, actualWidth, "The full popup keeps its original width");
        AssertEnumerableEqual(new[] { 4, 4, 3 }, rows, "The full Chinese popup fits eleven captions in three rows, starting with All");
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
        AssertNotNull(control, "The compiled search row must embed the search adjustment action");
        return control!;
    }

    private static void PopupMaterialUsesItsOwnNonlayeredSource()
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var ownerSource = Attach(view);
        var control = Control(view);
        Open(control);
        try
        {
            var surface = Part<Border>(control, "PopupSurface");
            var popupSource = (HwndSource)PresentationSource.FromVisual(surface);
            AssertEqual(false, ReferenceEquals(ownerSource, popupSource), "Material must target the exact Popup source, never the host source");
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
                AssertEqual(false, popupSource.UsesPerPixelOpacity, "The supported Mica compatibility path must create a nonlayered Popup before applying DWM material");
            var material = ((SearchAdjustmentControl)control).Material;
            Console.WriteLine($"[popup-material/search] hwnd=0x{popupSource.Handle:X}; owner=0x{ownerSource.Handle:X}; layered={popupSource.UsesPerPixelOpacity}; frameHR=0x{material.Result.FrameHResult:X8}; readHR=0x{material.Result.ReadbackHResult:X8}; type={material.Result.BackdropType}; accepted={material.AttributeAccepted}; visibleMaterial=UNVERIFIED");
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && material.Failure is null && material.Result.FrameHResult >= 0 && material.Result.ReadbackHResult >= 0)
                AssertEqual(2, material.Result.BackdropType, "The existing toolkit request must read back the host Mica family, never Desktop Acrylic");
            AssertEqual(material.AttributeAccepted, surface.Background is SolidColorBrush { Color.A: 0 }, "Only a successful exact-HWND frame/readback enables a transparent WPF surface");
            Click(control, "CloseButton");
            AssertEqual(IntPtr.Zero, material.Handle, "Close retires the owned popup source");
        }
        finally { Part<Popup>(control, "AdjustmentPopup").IsOpen = false; Drain(); }
    }

    private static async Task RunMaterialFallbackAsync()
    {
        foreach (var testCase in CreateMaterialFallbackCases())
            await testCase.Run();
    }

    private static IReadOnlyList<(string Id, Func<Task> Run)> CreateMaterialFallbackCases()
    {
        var cases = new List<(string Id, Func<Task> Run)>();
        foreach (var supported in new[] { false, true })
        foreach (var (name, result) in new[]
        {
            ("mica", new PopupBackdropResult(0, 0, 2)),
            ("acrylic", new PopupBackdropResult(0, 0, 3)),
            ("readback-failure", new PopupBackdropResult(0, unchecked((int)0x80004005), 2)),
            ("frame-failure", new PopupBackdropResult(unchecked((int)0x80004005), 0, 2)),
        })
            cases.Add(($"popup.search-adjustment/native/material-fallback/{(supported ? "supported" : "unsupported")}/{name}",
                () => RunOnStaThreadAsync(() => PopupMaterialFallbackAndSourceLifetimes(supported, result))));
        return cases;
    }

    private static void PopupMaterialFallbackAndSourceLifetimes(bool supported, PopupBackdropResult result)
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var ownerSource = Attach(view);
        var surface = new Border { Width = 140, Height = 100, CornerRadius = new CornerRadius(8) };
        var popup = new Popup { PlacementTarget = Control(view), Child = surface, StaysOpen = true };
        var api = new TestPopupBackdropApi { IsSupported = supported, Result = result };
        var material = new PopupMaterial(popup, surface, api);
        try
        {
            material.Begin(); popup.IsOpen = true; Drain();
            var first = (HwndSource)PresentationSource.FromVisual(surface);
            var accepted = supported && result == new PopupBackdropResult(0, 0, 2);
            AssertEqual(!supported, first.UsesPerPixelOpacity, "Capability selects the source configuration before creation");
            AssertEqual(accepted, material.AttributeAccepted, "Only successful frame/readback Mica type 2 enables transparent material; Acrylic type 3 is rejected");
            AssertEqual(accepted ? (byte)0 : (byte)255, ((SolidColorBrush)surface.Background).Color.A, "Accepted Mica clears the shell; every fallback stays explicitly opaque");
            AssertEqual(supported ? 1 : 0, api.Applied.Count, "Unsupported platforms never attempt native material");
            AssertEqual(false, api.Applied.Contains(ownerSource.Handle), "No fallback or application may target the owner HWND");
            surface.Resources["FlyoutPresenterBackground"] = Brushes.Black; Drain();
            AssertEqual(accepted ? (byte)0 : (byte)255, ((SolidColorBrush)surface.Background).Color.A, "Live theme replacement preserves the accepted/opaque decision");
            if (supported) AssertEqual((first.Handle, true), api.Chrome[^1], "Theme updates target only the live popup source with the new dark state");
            popup.IsOpen = false; Drain();
            AssertEqual(IntPtr.Zero, material.Handle, "Closed popup retires material ownership");
            var calls = api.Chrome.Count;
            surface.Resources["FlyoutPresenterBackground"] = Brushes.Red; Drain();
            AssertEqual(calls, api.Chrome.Count, "Retired theme callbacks cannot update stale sources");
            material.Begin(); popup.IsOpen = true; Drain();
            var second = (HwndSource)PresentationSource.FromVisual(surface);
            AssertEqual(false, ReferenceEquals(first, second), "Reopen reacquires the newly created Popup source");
            AssertEqual(accepted, material.AttributeAccepted, "Reopen evaluates the new source independently");
            surface.Resources["FlyoutPresenterBackground"] = Brushes.White; Drain();
            if (supported) AssertEqual((second.Handle, false), api.Chrome[^1], "Reopened theme changes target the new live source only");
            AssertEqual(false, api.Chrome.Any(call => call.Handle == ownerSource.Handle), "Native theme updates never target the owner HWND");
        }
        finally { popup.IsOpen = false; material.End(); Drain(); }
    }

    internal static Task FallbackBrushLifetimeAsync(bool language) => RunOnStaThreadAsync(() =>
    {
        const string brushKey = "FlyoutPresenterBackground";
        var api = new TestPopupBackdropApi
        {
            IsSupported = true,
            Result = new PopupBackdropResult(unchecked((int)0x80263001), 0, 2), // DWM_E_COMPOSITIONDISABLED
        };
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var owner = new Canvas { Width = 480, Height = 580, DataContext = vm };
        SettingsLayoutSuite.ApplyTheme(owner);
        FrameworkElement control = language
            ? new VoiceLanguageTags(api) { Width = 160, Languages = ["en", "zh", "de", "ja", "fr", "es", "ko", "ru"] }
            : new SearchAdjustmentControl(api);
        Canvas.SetLeft(control, language ? 120 : 400);
        Canvas.SetTop(control, 12);
        owner.Children.Add(control);
        using var ownerSource = Attach(owner);
        var surface = Part<Border>(control, "PopupSurface");
        var popup = Part<Popup>(control, language ? "LanguagePopup" : "AdjustmentPopup");
        var trigger = language ? "MoreButton" : "AdjustmentButton";
        var brush = new SolidColorBrush(Colors.Black);
        surface.Resources[brushKey] = brush;
        try
        {
            AssertEqual(false, brush.IsFrozen, "First use must not inherit a previously frozen theme brush");
            Click(control, trigger);
            Drain();
            AssertEqual(true, popup.IsOpen, "Failed frame extension must leave the compiled popup open");
            var source = (HwndSource)PresentationSource.FromVisual(surface);
            AssertEqual(source.Handle, api.Applied.Single(), "The fallback belongs to the popup HWND");
            AssertEqual(brush, surface.Background, "Opaque fallback must retain the theme brush");

            // The language pill template freezes the resource during creation.
            // Search can receive the same notification while the popup is open.
            if (!brush.IsFrozen) brush.Freeze();
            AssertEqual(brush.Color, source.CompositionTarget.BackgroundColor, "Freezing preserves the opaque composition background");
            var replacement = new SolidColorBrush(Colors.White);
            surface.Resources[brushKey] = replacement;
            AssertEqual(replacement, surface.Background, "A live theme replacement must reach the fallback surface");
            AssertEqual(replacement.Color, source.CompositionTarget.BackgroundColor, "The native source tracks the replacement brush");
            AssertEqual((source.Handle, false), api.Chrome[^1], "The new light palette updates the live chrome");
            Click(control, trigger);
            Drain();
            AssertEqual(false, popup.IsOpen, "The same trigger closes the popup after a brush change");
            var calls = api.Chrome.Count;
            surface.Resources[brushKey] = Brushes.Red;
            AssertEqual(Brushes.Red, surface.Background, "Closing restores the shell's dynamic background");
            AssertEqual(calls, api.Chrome.Count, "A retired source receives no theme changes");
        }
        finally { popup.IsOpen = false; Drain(); }
    });

    private sealed class TestPopupBackdropApi : IPopupBackdropApi
    {
        public bool IsSupported { get; init; }
        internal PopupBackdropResult Result { get; init; }
        internal List<IntPtr> Applied { get; } = [];
        public PopupBackdropResult Apply(IntPtr handle, bool dark) { Applied.Add(handle); return Result; }
        internal List<(IntPtr Handle, bool Dark)> Chrome { get; } = [];
        public void UpdateChrome(IntPtr handle, bool dark) { Chrome.Add((handle, dark)); }
        public void Remove(IntPtr handle) { }
    }
    private static T Part<T>(FrameworkElement control, string name) where T : class => (T)control.FindName(name);
    private static void Click(FrameworkElement control, string name) => Part<Button>(control, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Open(FrameworkElement control) { Click(control, "AdjustmentButton"); Drain(); }
    private static bool IsOpen(FrameworkElement control) => Part<Popup>(control, "AdjustmentPopup").IsOpen;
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
        Open(control);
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
            AssertEqual(true, IsOpen(control), "Tile keyboard activation preserves the popup");
            AssertEqual(requests, http.GetCallCount, "A keyboard language toggle waits just like a click");
            AdvanceLanguageClock(clock, 250);
            AssertEqual(++requests, http.GetCallCount, "Each isolated keyboard toggle starts exactly one search");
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
            AssertEqual(true, IsOpen(control), "Radio activation keeps the popup open");
            AssertEqual(++requests, http.GetCallCount, "Each keyboard sort change starts exactly one search");
        }
        AssertEqual("task_count", vm.SearchSort, "The last keyboard selection is active immediately");
        var close = Part<Button>(control, "CloseButton");
        close.Focus(); LocalKey(close, Key.Enter); Drain();
        AssertEqual(false, IsOpen(control), "Keyboard Close dismisses the popup");
        AssertEqual(requests, http.GetCallCount, "Keyboard Close never submits the options again");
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
    private static IEnumerable<FrameworkElement> SearchOptions(FrameworkElement control) =>
        Tiles(control).Concat<FrameworkElement>(Part<UniformGrid>(control, "SortSegments").Children.OfType<RadioButton>());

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

    private static async Task LanguageChangesCoalesceAsync()
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":24,"items":[]}""";
        var clock = new ManualStreamingTimeProvider();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings,
            null, null, discoveryTimeProvider: clock);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var source = Attach(view);
        var control = Control(view);
        Open(control);
        AssertEqual(true, IsOpen(control), "The embedded action opens a native popup");
        AssertEqual(11, Tiles(control).Length, "All and ten approved languages share the toggle group");
        AssertEnumerableEqual(new[] { "" }, Selected(control), "All alone is the default");
        AssertEqual(0, http.GetCallCount, "Opening only restores the current filters");
        AssertEqual(null, control.FindName("PopupFooter"), "No footer remains below the sort choices");
        var requests = 0;
        void ChangeLanguage(string language)
        {
            Toggle(control, language);
            if (language.Length == 0) requests++;
            AssertEqual(requests, http.GetCallCount, "Only an explicit All selection submits immediately");
            AssertEqual(true, IsOpen(control), "Multi-selection keeps the popup open");
            AssertEnumerableEqual(Selected(control).Where(code => code.Length > 0), vm.SearchLanguages, "Visible filters are active immediately");
        }

        Toggle(control, "");
        AssertEqual(0, http.GetCallCount, "Reselecting All without changing the filter does not search");
        ChangeLanguage("ja");
        AdvanceLanguageClock(clock, 249);
        ChangeLanguage("en");
        AdvanceLanguageClock(clock, 249);
        AssertEqual(0, http.GetCallCount, "Changing a second language restarts the full quiet period");
        AdvanceLanguageClock(clock, 1);
        AssertEqual(++requests, http.GetCallCount, "The final language set submits once after 250 ms");
        AssertEqual(true, http.LastGetUrl!.EndsWith("&language=en&language=ja", StringComparison.Ordinal),
            "The combined request uses canonical language order");
        AssertEnumerableEqual(new[] { "en", "ja" }, Selected(control), "Specific languages toggle independently and exclude All");
        ChangeLanguage("en"); ChangeLanguage("ja");
        AssertEnumerableEqual(new[] { "" }, Selected(control), "Clearing the final specific restores All");
        AssertEqual(false, vm.HasSearchAdjustments, "The default language and sort clear the indicator");
        var input = (TextBox)view.FindName("VoiceSearchInput");
        input.Text = "all";
        ChangeLanguage("");
        AssertEqual(true, http.LastGetUrl!.EndsWith("&title=all", StringComparison.Ordinal),
            "An explicit All click captures current text even while the last deselection waits");
        AdvanceLanguageClock(clock, 250);
        AssertEqual(requests, http.GetCallCount, "Clicking automatic All flushes its pending search only once");
        foreach (var code in new[] { "en", "zh", "de", "ja", "fr", "es", "ko", "ar", "ru", "pt" }) ChangeLanguage(code);
        AssertEqual(10, Selected(control).Length, "Selecting all ten specifics remains filtered");
        AssertEqual(false, Tiles(control)[0].IsChecked, "All ten does not select All");
        ChangeLanguage("");
        AssertEnumerableEqual(new[] { "" }, Selected(control), "All clears every specific");
        AdvanceLanguageClock(clock, 250);
        AssertEqual(requests, http.GetCallCount, "All cancels the delayed multi-selection");
        ChangeLanguage("ja");
        input.Text = "visible & query";
        Drain();
        ChangeLanguage("en");
        Part<RadioButton>(control, "PopularityRadio").IsChecked = true;
        AssertEqual(++requests, http.GetCallCount, "Changing sort submits the complete set exactly once");
        AssertEqual("https://api.fish.audio/model?page_size=6&page_number=1&sort_by=task_count&title=visible%20%26%20query&language=en&language=ja", http.LastGetUrl, "The new sort captures visible text and canonical language order");
        Click(control, "CloseButton");
        AssertEqual(false, IsOpen(control), "Close dismisses the popup");
        Open(control);
        AssertEnumerableEqual(new[] { "en", "ja" }, Selected(control), "Reopening restores the latest selections");
        var surface = Part<Border>(control, "PopupSurface");
        Part<ScrollViewer>(control, "PopupScroll").ScrollToVerticalOffset(50); Drain();
        AssertEqual(true, IsOpen(control), "Internal scrolling preserves the popup");
        AdvanceLanguageClock(clock, 250);
        AssertEqual(requests, http.GetCallCount, "The new sort supersedes the pending language request across reopening");
        ChangeLanguage("ru");
        AssertEqual(true, Escape(surface).Handled, "Escape is consumed by the adjustment overlay");
        AssertEqual(false, IsOpen(control), "Escape closes adjustments directly");
        AssertEqual(true, Part<Button>(control, "AdjustmentButton").IsKeyboardFocused, "Escape returns focus to the embedded trigger");
        Open(control);
        AssertEnumerableEqual(new[] { "en", "ja", "ru" }, Selected(control), "Escape keeps the last selection");
        Click(control, "AdjustmentButton");
        input.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent)); Drain();
        AssertEqual(requests, http.GetCallCount, "Escape, trigger dismissal and blur do not flush a pending request");
        AdvanceLanguageClock(clock, 250);
        AssertEqual(++requests, http.GetCallCount, "The accepted language change still runs once after dismissal");
        AssertEqual(true, http.LastGetUrl!.EndsWith("&language=en&language=ja&language=ru", StringComparison.Ordinal),
            "Dismissal keeps the captured language set");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual(requests + 1, http.GetCallCount, "The public Search command remains usable with applied options");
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
            Open(control); Toggle(control, "en");
            AssertEqual(2, http.GetCallCount, "The old page stays usable throughout the quiet period");
            AdvanceLanguageClock(clock, 250);
            AssertEqual(3, http.GetCallCount, "The settled filter starts a page-one search");
            AssertEqual(true, IsOpen(control), "The popup stays open while results are pending");
            AssertEqual(true, vm.HasSearchAdjustments, "The indicator reflects pending intent");
            AssertEqual(true, ReferenceEquals(cards, vm.SearchResults), "Pending refresh retains successful result identities");
            AssertEqual(2, vm.SearchPage, "Pending refresh retains successful navigation");
            Click(control, "CloseButton"); Open(control);
            AssertEnumerableEqual(new[] { "en" }, Selected(control), "A pending selection survives reopening");
            AssertEqual(false, first.IsCancellationRequested, "Dismissal does not cancel an accepted refresh");
            http.GetAsyncHandler = null;
            http.GetResponseJson = response.Replace("Voice", "Latest");
            Part<RadioButton>(control, "CreationRadio").IsChecked = true;
            AssertEqual(true, first.IsCancellationRequested, "Changing sort replaces the held request");
            AssertEqual(4, http.GetCallCount, "Exactly one replacement runs for the new sort");
            await published.Task.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(1, vm.SearchPage, "A successful filter change resets pagination");
            await Task.Run(() => held.SetResult(response));
            Drain();
            AssertEqual("Latest", vm.SearchResults.Single().Title, "An older response cannot replace the new results");
            AssertEqual(true, IsOpen(control), "Publishing results keeps the popup open");
            http.GetAsyncHandler = (_, _, _) => Task.FromException<string>(new TimeoutException());
            Toggle(control, "de");
            AdvanceLanguageClock(clock, 250);
            AssertEqual(5, http.GetCallCount, "A failed refresh is never retried");
            AssertEqual("Latest", vm.SearchResults.Single().Title, "A failed refresh retains the previous successful results");
            Click(control, "CloseButton"); Open(control);
            AssertEnumerableEqual(new[] { "en", "de" }, Selected(control), "Failed refresh retains the selected languages");
            AssertEqual(true, Part<RadioButton>(control, "CreationRadio").IsChecked, "Reopen retains the selected sort");
            AssertEqual(5, http.GetCallCount, "Reopening does not retry a failed refresh");
            Click(control, "CloseButton");
        }
        finally { held.TrySetResult(response); vm.Dispose(); Drain(); }
    }

    // The per-view token prevents competing overlays, stale releases and leaked
    // input subscriptions after tab/rebind/unload/ancestor-scroll retirement.
    private static void OverlayOwnershipAndLifetime()
    {
        var settings = new Settings { VoiceId = AppliedKey, CachedVoice = new() { Title = "Voice", Languages = new[] { "en", "zh", "de", "ja", "fr", "es", "ko", "ar", "ru", "pt" } } };
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var source = Attach(view, 400);
        var control = Control(view);
        var tags = Visuals(view).OfType<VoiceLanguageTags>().First();
        tags.OpenPopup();
        AssertEqual(true, tags.IsPopupOpen, "The selected card supplies a real overflow overlay");
        Open(control);
        AssertEqual(false, tags.IsPopupOpen, "Search adjustments retire language overflow");
        tags.OpenPopup();
        AssertEqual(false, IsOpen(control), "Language overflow retires search adjustments");
        tags.ClosePopup();
        Open(control);
        vm.BrowseMode = VoiceBrowseMode.ById; Drain();
        AssertEqual(false, IsOpen(control), "Changing browse tabs closes the search overlay");
        vm.BrowseMode = VoiceBrowseMode.Search; Drain();
        Open(control);
        control.DataContext = new object();
        AssertEqual(false, IsOpen(control), "Rebinding closes the overlay and retires subscriptions");
        control.DataContext = vm;
        Open(control);
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        AssertEqual(false, IsOpen(control), "Unloading closes the overlay");
        Open(control);
        var outside = (TextBox)view.FindName("VoiceSearchInput");
        InputManager.Current.ProcessInput(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = outside });
        AssertEqual(false, IsOpen(control), "Outside presses close the overlay");
    }

    private static void WindowAndScrollLifetime()
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        var scroll = new ScrollViewer { Content = view, Height = 320 };
        var window = new Window { Content = scroll, Width = 480, Height = 340, Left = 120, Top = 120, Opacity = 0,
            ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
        try
        {
            window.Show(); Drain();
            var control = Control(view);
            control.BringIntoView(); Drain();
            Open(control);
            AssertEqual(true, IsOpen(control), "A compiled Window owns the adjustment popup");
            window.Left += 10; window.Width = 400; Drain();
            AssertEqual(true, IsOpen(control), "Moving/resizing the native owner repositions without dropping ownership");
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 50); Drain();
            AssertEqual(false, IsOpen(control), "Ancestor page scrolling retires the overlay");
            control.BringIntoView(); Drain(); Open(control);
            window.Hide(); Drain();
            AssertEqual(false, IsOpen(control), "Hiding the owner closes the popup");
            window.Show(); Drain(); Open(control);
            typeof(Window).GetMethod("OnDeactivated", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [EventArgs.Empty]);
            AssertEqual(false, IsOpen(control), "Window deactivation retires input subscriptions and the native child");
        }
        finally { window.Close(); }
    }

    // Monitor-only Y clamping lets an options popup extend below a short host
    // window. Both anchor edges must fit the actually visible ancestor viewport.
    private static void ShortViewportKeepsPopupInsideVisibleArea(string? proofDirectory = null)
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        // Same labeled headless accent fixture as the locale matrix; the host
        // supplies these native resources in actual installed-window acceptance.
        view.Resources["AccentFillColorDefaultBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x5F, 0xB8));
        view.Resources["AccentTextFillColorPrimaryBrush"] = view.Resources["AccentFillColorDefaultBrush"];
        var scroll = new ScrollViewer { Content = view, Height = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var dpi = VisualTreeHelper.GetDpi(new DrawingVisual());
        using var source = new HwndSource(new HwndSourceParameters("Fish Audio short visible popup viewport fixture")
        { Width = (int)(400 * dpi.DpiScaleX), Height = (int)(240 * dpi.DpiScaleY), WindowStyle = unchecked((int)0x80000000), PositionX = 120, PositionY = 120 });
        source.RootVisual = scroll;
        SettingsLayoutSuite.Layout(scroll, 400);
        var control = Control(view);
        var naturalTop = control.TransformToAncestor(view).Transform(new Point()).Y;
        foreach (var nearBottom in new[] { true, false })
        {
            scroll.ScrollToVerticalOffset(Math.Max(0, naturalTop - (nearBottom ? 190 : 12)));
            Drain(); Open(control);
            var surface = Part<Border>(control, "PopupSurface");
            var presenter = Visuals(scroll).OfType<ScrollContentPresenter>().First();
            var viewportTop = presenter.PointToScreen(new Point()).Y;
            var viewportBottom = presenter.PointToScreen(new Point(0, presenter.ActualHeight)).Y;
            var popupTop = surface.PointToScreen(new Point()).Y;
            var popupBottom = surface.PointToScreen(new Point(0, surface.ActualHeight)).Y;
            AssertEqual(true, popupTop >= viewportTop + 7 * dpi.DpiScaleY - 1 && popupBottom <= viewportBottom - 7 * dpi.DpiScaleY + 1,
                $"The popup remains inside the short visible viewport at both anchor edges ({nearBottom}: popup {popupTop}..{popupBottom}; viewport {viewportTop}..{viewportBottom})");
            var trigger = Part<Button>(control, "AdjustmentButton");
            var triggerTop = trigger.PointToScreen(new Point()).Y;
            var triggerBottom = trigger.PointToScreen(new Point(0, trigger.ActualHeight)).Y;
            AssertEqual(true, nearBottom ? popupBottom <= triggerTop - 7 * dpi.DpiScaleY + 1 : popupTop >= triggerBottom + 7 * dpi.DpiScaleY - 1,
                "A short viewport chooses the available side of the trigger with a visible gap");
            var contentScroll = Part<ScrollViewer>(control, "PopupScroll");
            AssertEqual(true, contentScroll.ExtentHeight > contentScroll.ViewportHeight, "A popup taller than available space scrolls internally");
            AssertScrollbarExclusion(contentScroll, SearchOptions(control), "search language tiles");
            AssertFixedActions(control, surface);
            Tiles(control).Last().BringIntoView(); Drain();
            AssertEqual(true, IsOpen(control), "Bringing a clipped tile into view scrolls only the internal body");
            AssertEqual(true, contentScroll.VerticalOffset > 0, "Keyboard/focus BringIntoView can reach the final language row");
            var oldBar = (ScrollBar)contentScroll.Template.FindName("PART_VerticalScrollBar", contentScroll);
            var oldLane = contentScroll.Padding.Right;
            oldBar.Width = oldBar.ActualWidth + 8; Drain();
            AssertScrollbarExclusion(contentScroll, SearchOptions(control), "expanded replacement width");
            AssertEqual(true, contentScroll.Padding.Right > oldLane, "A wider actual scrollbar increases the owned lane");
            var template = contentScroll.Template;
            contentScroll.Template = null; contentScroll.UpdateLayout();
            contentScroll.Template = template; contentScroll.UpdateLayout(); Drain();
            AssertEqual(false, ReferenceEquals(oldBar, contentScroll.Template.FindName("PART_VerticalScrollBar", contentScroll)), "Template replacement realizes a new scrollbar part");
            AssertScrollbarExclusion(contentScroll, SearchOptions(control), "replacement native template");
            SavePopupProof(surface, $"short-viewport-{(nearBottom ? "above" : "below")}-native{dpi.DpiScaleX * 100:0}", proofDirectory);
            Click(control, "CloseButton");
            AssertEqual(0d, contentScroll.Padding.Right, "Close detaches and restores the viewer's original padding");
        }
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

    private static async Task ViewportClampsAcrossTriggerOrRefuses(Action<string> stage)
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
        await vm.ApplySearchOptionsAsync(["en"], "task_count");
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
        stage("initial scroll and original drain begin");
        scroll.ScrollToVerticalOffset(control.TransformToAncestor(view).Transform(new Point()).Y - 76); Drain();
        stage("initial scroll and original drain end");
        stage("search/centered vertical open" + " begin");
        Open(control);
        stage("search/centered vertical open" + " end");
        AssertEqual(true, IsOpen(control), "A centered trigger can use the complete visible viewport when neither side fits fixed chrome and an option");
        var surface = Part<Border>(control, "PopupSurface");
        var trigger = Part<Button>(control, "AdjustmentButton");
        AssertEqual(true, surface.PointToScreen(new Point()).Y < trigger.PointToScreen(new Point()).Y
            && surface.PointToScreen(new Point(0, surface.ActualHeight)).Y > trigger.PointToScreen(new Point(0, trigger.ActualHeight)).Y,
            "The useful constrained popup can clamp across the trigger");
        stage("search/setup" + "/fixed actions begin");
        AssertFixedActions(control, surface);
        stage("search/setup" + "/fixed actions end");
        stage("search/setup close" + " begin");
        Click(control, "CloseButton");
        stage("search/setup close" + " end");
        stage("height refusal layout and drain begin");
        scroll.Height = 70; SettingsLayoutSuite.Layout(scroll, 400); Drain();
        stage("height refusal layout and drain end");
        stage("search/height refusal open" + " begin");
        Open(control);
        stage("search/height refusal open" + " end");
        AssertEqual(false, IsOpen(control), "A viewport smaller than measured fixed chrome coherently refuses the popup");
        AssertEqual(false, (bool)control.GetType().GetField("_ownsInput", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(control)!,
            "Refusal retires input and overlay ownership");

        scroll.Height = 280;
        stage("height refusal assertions complete");
        foreach (var (locale, dark) in new[] { ("en", false), ("ru", true) })
        {
            stage("search/" + locale + "/locale-theme begin");
            scroll.Width = 400;
            stage("search/" + locale + "/dictionary replace begin");
            SetLocale(view, locale);
            view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
            ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
            stage("search/" + locale + "/locale-theme replacement end");
            stage("search/" + locale + "/locale wide layout-drain" + " begin");
            SettingsLayoutSuite.Layout(scroll, 400); Drain();
            stage("search/" + locale + "/locale wide layout-drain" + " end");
            stage("search/" + locale + "/locale wide open" + " begin");
            Open(control);
            stage("search/" + locale + "/locale wide open" + " end");
            AssertEqual(true, IsOpen(control), "A sufficiently wide viewport opens with native localized actions");
            stage("search/" + locale + "/locale wide" + "/fixed actions begin");
            AssertFixedActions(control, surface);
            stage("search/" + locale + "/locale wide" + "/fixed actions end");
            stage("search/" + locale + "/locale wide" + "/fixed captions begin");
            AssertFixedCaptions(control, surface);
            stage("search/" + locale + "/locale wide" + "/fixed captions end");
            var heading = Part<DockPanel>(control, "PopupHeader").Children.OfType<TextBlock>().Single();
            var close = Part<Button>(control, "CloseButton");
            var requiredWidth = heading.DesiredSize.Width + close.ActualWidth + close.Margin.Left
                + surface.Padding.Left + surface.Padding.Right + surface.BorderThickness.Left + surface.BorderThickness.Right;
            var presenter = Visuals(scroll).OfType<ScrollContentPresenter>().First();
            var viewportOverhead = scroll.ActualWidth - presenter.ActualWidth + 16;
            stage("search/" + locale + "/narrow begin");
            scroll.Width = requiredWidth - 2 + viewportOverhead;
            stage("search/" + locale + "/locale narrow layout-drain" + " begin");
            SettingsLayoutSuite.Layout(scroll, 400); Drain();
            stage("search/" + locale + "/locale narrow layout-drain" + " end");
            var rejectedWidth = (presenter.PointToScreen(new Point(presenter.ActualWidth, 0)).X - presenter.PointToScreen(new Point()).X)
                / PopupViewport.ScreenScale(control).DpiScaleX - 16;
            AssertEqual(false, IsOpen(control), "Narrowing an open viewport below its complete native header width closes the popup");
            stage("search/" + locale + "/locale narrow retirement" + " begin");
            AssertHorizontalRetirement(control, view);
            stage("search/" + locale + "/locale narrow retirement" + " complete");
            stage("search/" + locale + "/locale narrow open" + " begin");
            Open(control);
            stage("search/" + locale + "/locale narrow open" + " end");
            AssertEqual(false, IsOpen(control), "A tall viewport narrower than localized fixed actions refuses reopening");
            stage("search/" + locale + "/locale narrow retirement" + " begin");
            AssertHorizontalRetirement(control, view);
            stage("search/" + locale + "/locale narrow retirement" + " complete");
            if (locale == "ru")
            {
                stage("search/ru/original 150 width begin");
                scroll.Width = 150;
                stage("search/ru refusal layout-drain" + " begin");
                SettingsLayoutSuite.Layout(scroll, 400); Drain();
                stage("search/ru refusal layout-drain" + " end");
                foreach (var attempt in new[] { 1, 2 })
                {
                    stage("search/ru/refusal attempt " + attempt + "/open" + " begin");
                    Open(control);
                    stage("search/ru/refusal attempt " + attempt + "/open" + " end");
                    AssertEqual(false, IsOpen(control), $"The original 150-DIP Russian narrow viewport refuses open {attempt}");
                    stage("search/ru/original refusal retirement" + " begin");
                    AssertHorizontalRetirement(control, view);
                    stage("search/ru/original refusal retirement" + " complete");
                }
            }
            stage("search/" + locale + "/width retirement invariants begin");
            AssertEqual(requestCount, http.GetCallCount, "Width retirement and refused reopening issue no GET");
            AssertEqual(true, ReferenceEquals(successfulResults, vm.SearchResults), "Width refusal retains successful result objects");
            AssertEnumerableEqual(new[] { "en" }, vm.SearchLanguages, "Width retirement preserves the active languages");
            AssertEqual("task_count", vm.SearchSort, "Width retirement preserves the active sort");
            AssertEqual(1, vm.SearchPage, "Width retirement preserves successful pagination");
            stage("search/" + locale + "/width retirement invariants complete");

            stage("search/" + locale + "/sufficient width restore begin");
            scroll.Width = requiredWidth + 2 + viewportOverhead;
            stage("search/" + locale + "/locale restored layout-drain-open" + " begin");
            SettingsLayoutSuite.Layout(scroll, 400); Drain(); Open(control);
            stage("search/" + locale + "/locale restored layout-drain-open" + " end");
            AssertEqual(true, IsOpen(control), "Restoring enough width reopens without a forced maximum-width floor");
            stage("search/" + locale + "/locale restored" + "/fixed actions begin");
            AssertFixedActions(control, surface);
            stage("search/" + locale + "/locale restored" + "/fixed actions end");
            stage("search/" + locale + "/locale restored" + "/fixed captions begin");
            AssertFixedCaptions(control, surface);
            stage("search/" + locale + "/locale restored" + "/fixed captions end");
            AssertLanguagePills(control, Tiles(control));
            AssertEnumerableEqual(new[] { "en" }, Selected(control), "Reopen restores successful languages after width retirement");
            AssertEqual(true, Part<RadioButton>(control, "PopularityRadio").IsChecked, "Reopen restores successful sort");
            var top = surface.PointToScreen(new Point());
            var bottom = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
            var visibleTop = presenter.PointToScreen(new Point());
            var visibleBottom = presenter.PointToScreen(new Point(presenter.ActualWidth, presenter.ActualHeight));
            AssertEqual(true, top.X >= visibleTop.X && bottom.X <= visibleBottom.X + 1 && top.Y >= visibleTop.Y && bottom.Y <= visibleBottom.Y + 1,
                "The reopened shell remains inside the complete visible viewport on both axes");
            Console.WriteLine($"[popup-horizontal/{locale}/{(dark ? "dark" : "light")}] rendered boundary={requiredWidth:0.###} DIP; rejected requested={requiredWidth - 2:0.###}/actual={rejectedWidth:0.###}; reopened shell={surface.ActualWidth:0.###}; viewport={presenter.ActualWidth:0.###}x{presenter.ActualHeight:0.###}; sourceDpi={PopupViewport.ScreenScale(control).DpiScaleX:0.##}; popupDpi={VisualTreeHelper.GetDpi(surface).DpiScaleX:0.##}; captions complete; selection/noGET/cleanup preserved");
            stage("search/" + locale + "/close" + " begin");
            Click(control, "CloseButton");
            stage("search/" + locale + "/close" + " end");
            stage("search/" + locale + "/locale restored retirement" + " begin");
            AssertHorizontalRetirement(control, view);
            stage("search/" + locale + "/locale restored retirement" + " complete");
        }
        stage("search/original 400 restore begin");
        scroll.Width = 400;
        stage("search/400 restored layout-drain-open" + " begin");
        SettingsLayoutSuite.Layout(scroll, 400); Drain(); Open(control);
        stage("search/400 restored layout-drain-open" + " end");
        AssertEqual(true, IsOpen(control), "Restoring the original 400-DIP viewport reopens after repeated narrow refusal");
        stage("search/400 restored" + "/fixed actions begin");
        AssertFixedActions(control, surface);
        stage("search/400 restored" + "/fixed actions end");
        stage("search/400 restored" + "/fixed captions begin");
        AssertFixedCaptions(control, surface);
        stage("search/400 restored" + "/fixed captions end");
        stage("search/400 restored close" + " begin");
        Click(control, "CloseButton");
        stage("search/400 restored close" + " end");
        stage("search/400 restored retirement" + " begin");
        AssertHorizontalRetirement(control, view);
        stage("search/400 restored retirement" + " complete");
        AssertEqual(requestCount, http.GetCallCount, "All width-only transitions leave the last successful request untouched");
        stage("search original 400 restoration and no-GET complete");

        // The shared helper must use this shell's own fixed count, not impose the
        // search header's larger width on read-only language overflow.
        stage("language control construction begin");
        var tags = new VoiceLanguageTags { Languages = new[] { "en", "zh", "de", "ja", "fr", "es", "ko", "ar", "ru", "pt", "it", "nl" } };
        tags.Resources.MergedDictionaries.Add(view.Resources);
        stage("language construction and original resource attachment end");
        stage("same-source scroll content replacement begin");
        scroll.Content = tags;
        stage("same-source scroll content replacement end");
        scroll.Width = 150;
        stage("language initial layout-drain-open begin");
        SettingsLayoutSuite.Layout(scroll, 400); Drain(); tags.OpenPopup(); Drain();
        stage("language initial layout-drain-open end");
        AssertEqual(true, tags.IsPopupOpen, "Language overflow can open below the search header's width requirement");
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
        AssertEqual(false, (bool)typeof(VoiceLanguageTags).GetField("_ownsPopupInput", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tags)!,
            "Language width retirement detaches input");
        AssertEqual(0d, ((ScrollViewer)tags.FindName("PopupScroll")).Padding.Right, "Language width retirement restores scrollbar padding");
        AssertEqual(false, Escape(scroll).Handled, "Retired language input cannot consume Escape");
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

    private static void AssertHorizontalRetirement(FrameworkElement control, FrameworkElement root)
    {
        object? Field(string name) => control.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(control);
        AssertEqual(false, (bool)Field("_ownsInput")!, "Horizontal retirement detaches input");
        AssertEqual<object?>(null, Field("_owner"), "Horizontal retirement releases the overlay owner");
        AssertEqual<object?>(null, Field("_window"), "Horizontal retirement releases window subscriptions");
        AssertEqual(0, ((System.Collections.ICollection)Field("_scrollOwners")!).Count, "Horizontal retirement releases ancestor subscriptions");
        AssertEqual(IntPtr.Zero, ((SearchAdjustmentControl)control).Material.Handle, "Horizontal retirement releases material/source ownership");
        AssertEqual(0d, Part<ScrollViewer>(control, "PopupScroll").Padding.Right, "Horizontal retirement restores original scrollbar padding");
        AssertEqual(false, Escape(root).Handled, "Retired input handlers cannot consume subsequent Escape");
    }

    private static void AssertFixedCaptions(FrameworkElement control, Border surface)
    {
        var heading = Part<DockPanel>(control, "PopupHeader").Children.OfType<TextBlock>().Single();
        var close = Part<Button>(control, "CloseButton");
        var title = heading.TransformToAncestor(surface).TransformBounds(new Rect(heading.RenderSize));
        var button = close.TransformToAncestor(surface).TransformBounds(new Rect(close.RenderSize));
        AssertEqual(true, title.Left >= 0 && title.Right <= button.Left - close.Margin.Left + .1
            && title.Top >= 0 && title.Bottom <= surface.ActualHeight + .1 && title.Width + .1 >= heading.DesiredSize.Width,
            "The localized header stays visible without overlapping Close");
    }

    private static void AssertFixedActions(FrameworkElement control, Border surface)
    {
        var button = Part<Button>(control, "CloseButton");
        var bounds = button.TransformToAncestor(surface).TransformBounds(new Rect(button.RenderSize));
        AssertEqual(true, bounds.Top >= 0 && bounds.Bottom <= surface.ActualHeight + .1 && bounds.Left >= 0 && bounds.Right <= surface.ActualWidth + .1,
            "Close remains fully inside the constrained shell");
    }

    private static void SavePopupProof(FrameworkElement surface, string name, string? proofDirectory = null)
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
    // fail against the actual themed TextBox viewport and popup presentation source.
    private static void GeometryAndFlags(GeometryScenario scenario, Action<string> stage, string? proofDirectory)
    {
        var (locale, dark, dpi) = scenario.Inputs;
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
        FrameworkElement? diagnosticControl = null;
        try
        {
            var control = Control(view);
            diagnosticControl = control;
            var input = (TextBox)view.FindName("VoiceSearchInput");
            input.Text = new string('W', 160); input.CaretIndex = input.Text.Length;
            // Materialize lazy native text views before actual root DPI, preserving
            // the runner's established voice-card first-use ordering.
            stage("native text materialization begin");
            SettingsLayoutSuite.Layout(view, 480);
            _ = input.GetRectFromCharacterIndex(input.Text.Length);
            stage("native text ready; root DPI setup begin");
            VisualTreeHelper.SetRootDpi(view, new DpiScale(dpi, dpi));
            stage("root DPI setup ready");
            foreach (var step in scenario.Widths)
            {
                var width = step.Width;
                stage($"width={width}: layout begin");
                SettingsLayoutSuite.Layout(view, width); Drain();
                stage($"width={width}: layout/drain ready");
                input.CaretIndex = input.Text.Length;
                input.ScrollToHorizontalOffset(double.MaxValue); Drain();
                AssertEqual(dpi, VisualTreeHelper.GetDpi(input).DpiScaleX, "The native input receives the requested actual DPI");
                var button = Part<Button>(control, "AdjustmentButton");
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
                stage($"width={width}: main popup begin");
                Open(control);
                stage($"width={width}: main popup open/drain ready");
                var surface = Part<Border>(control, "PopupSurface");
                AssertEqual(true, surface.ActualWidth <= 324 && surface.ActualWidth >= 280, "Popup body is 324 DIP or clamped to the narrow viewport");
                var left = surface.PointToScreen(new Point()).X;
                var right = surface.PointToScreen(new Point(surface.ActualWidth, 0)).X;
                var ownerLeft = view.PointToScreen(new Point()).X;
                var ownerRight = view.PointToScreen(new Point(view.ActualWidth, 0)).X;
                // Explicit visual-root DPI exercises text/layout. The separate native
                // HWND still uses its monitor's screen transform, not that injection.
                var screenScale = (ownerRight - ownerLeft) / view.ActualWidth;
                AssertEqual(true, left >= ownerLeft + 7 * screenScale - 1 && right <= ownerRight - 7 * screenScale + 1, $"Device-pixel placement contains the native Popup in the settings viewport ({locale}/{dpi}/{width}: {left}..{right} owner {ownerLeft}..{ownerRight}, popupDpi={VisualTreeHelper.GetDpi(surface).DpiScaleX}, viewDpi={VisualTreeHelper.GetDpi(view).DpiScaleX})");
                AssertEqual(true, ((SearchAdjustmentControl)control).Material.AttributeAccepted
                    ? surface.Background is SolidColorBrush { Color.A: 0 }
                    : surface.Background is SolidColorBrush { Color.A: 255 }, "Surface uses accepted native material or explicit native opaque fallback");
                var tiles = Tiles(control);
                var contentViewer = Part<ScrollViewer>(control, "PopupScroll");
                Console.WriteLine($"[popup-dpi] ownerRequested={dpi:0.##}; ownerActual={VisualTreeHelper.GetDpi(view).DpiScaleX:0.##}; popupActual={VisualTreeHelper.GetDpi(surface).DpiScaleX:0.##}; tileActual={VisualTreeHelper.GetDpi(tiles[0]).DpiScaleX:0.##}; OSdisplay=UNCHANGED");
                if (contentViewer.ScrollableHeight > 0)
                {
                    AssertScrollbarExclusion(contentViewer, SearchOptions(control), $"{locale}/{dark}/{dpi}/{width} tiles");
                    AssertFixedActions(control, surface);
                    Part<RadioButton>(control, "CreationRadio").BringIntoView(); Drain();
                    var finalBounds = Part<RadioButton>(control, "CreationRadio").TransformToAncestor(contentViewer).TransformBounds(new Rect(Part<RadioButton>(control, "CreationRadio").RenderSize));
                    AssertEqual(true, finalBounds.Top >= -.1 && finalBounds.Bottom <= contentViewer.ActualHeight + .1, "BringIntoView reaches the final native sort choice");
                    AssertFixedActions(control, surface);
                    contentViewer.ScrollToTop(); Drain();
                }
                AssertEnumerableEqual(new[] { "", "en", "zh", "de", "ja", "fr", "es", "ko", "ar", "ru", "pt" }, tiles.Select(tile => (string)tile.Tag), "Preset tiles keep their approved order");
                AssertOptionLayout(view, control, tiles);
                var panel = Part<Panel>(control, "LanguageTiles");
                Rect Bounds(ToggleButton tile) => tile.TransformToAncestor(panel).TransformBounds(new Rect(tile.RenderSize));
                var beforeSelection = tiles.Select(Bounds).ToArray();
                AssertEqual(true, beforeSelection.All(rect => rect.Height == 28), "Each supported caption fits a compact single-line target");
                if (step.Chinese)
                {
                    var rows = beforeSelection.GroupBy(rect => rect.Top).Select(row => row.Count()).ToArray();
                    AssertEqual(true, rows[0] >= 3, "Even a constrained Chinese popup fits more than two filters on its first row");
                    step.FullLayout?.Invoke(surface.ActualWidth, rows);
                }
                AssertEqual(10, Visuals(panel).OfType<LanguageFlagImage>().Count(item => item.Visibility == Visibility.Visible), "Ten specifics have embedded flags while All has none");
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
                    SavePopupProof(surface, $"{locale}-{(dark ? "dark" : "light")}-{width:0}-all-accentfixture-owner125-popup{VisualTreeHelper.GetDpi(surface).DpiScaleX * 100:0}", proofDirectory);
                Toggle(control, "en"); Toggle(control, "zh");
                AssertEnumerableEqual(beforeSelection, tiles.Select(Bounds), "Showing and hiding checks cannot move or resize any pill");
                foreach (var tile in tiles)
                {
                    var selected = tile.IsChecked == true;
                    var border = (Border)tile.Template.FindName("TileBorder", tile);
                    AssertEqual(true, ReferenceEquals(tile.BorderBrush, border.BorderBrush), "Selected border resolves through the template binding");
                    if (selected)
                        AssertEqual(true, ReferenceEquals(view.FindResource("AccentFillColorDefaultBrush"), border.BorderBrush), "Selected tiles resolve the current native accent resource");
                    var label = Visuals(tile).OfType<TextBlock>().Single();
                    var ink = selected ? "AccentTextFillColorPrimaryBrush" : "TextFillColorPrimaryBrush";
                    AssertEqual(true, ReferenceEquals(view.FindResource(ink), label.Foreground), "Checked and unchecked labels follow the current palette");
                    var check = Visuals(tile).OfType<System.Windows.Shapes.Path>().Single();
                    AssertEqual(selected ? Visibility.Visible : Visibility.Hidden, check.Visibility, "Only selected tiles show the decorative check");
                    AssertEqual(false, check.Focusable, "The check adds no separate focus target");
                }
                if (capture)
                    SavePopupProof(surface, $"{locale}-{(dark ? "dark" : "light")}-{width:0}-multiple-accentfixture-owner125-popup{VisualTreeHelper.GetDpi(surface).DpiScaleX * 100:0}", proofDirectory);
                foreach (var next in UiLocales.All)
                {
                    stage($"width={width}: locale={next} begin");
                    SetLocale(view, next); Drain();
                    stage($"width={width}: locale={next} replacement/drain ready");
                    AssertEnumerableEqual(new[] { "en", "zh" }, Selected(control), "Live locale replacement preserves the entire selection");
                    AssertEqual(true, IsOpen(control), "Live locale replacement updates the same open popup");
                    AssertLocalizedOptions(view, control);
                    if (contentViewer.ScrollableHeight > 0) AssertScrollbarExclusion(contentViewer, SearchOptions(control), $"live {next} tiles");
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
                AssertEqual(true, IsOpen(control), "A live theme change preserves selections and the same popup lifetime");
                AssertOptionLayout(view, control, tiles);
                if (contentViewer.ScrollableHeight > 0) AssertScrollbarExclusion(contentViewer, SearchOptions(control), "live theme replacement");
                view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
                ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light); Drain();
                var relevance = Part<RadioButton>(control, "RelevanceRadio").Content as string;
                AssertEqual(locale == "zh-cn" ? "相关优先" : locale == "en" ? "Relevance first" : (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_Relevance"), relevance, "Score uses the approved localized relevance-first label");
                AssertEqual(requests, http.GetCallCount, "Theme and locale changes never flush a pending selection");
                AdvanceLanguageClock(clock, 250);
                AssertEqual(requests + 1, http.GetCallCount, "Both selections refresh together");
                Toggle(control, "");
                stage($"width={width}: popup cleanup begin");
                Click(control, "CloseButton");
                AssertEqual(requests + 2, http.GetCallCount, "Clearing the filters issues exactly one search before the next width");
                stage($"width={width}: popup cleanup ready open={IsOpen(control)} inputOwned={control.GetType().GetField("_ownsInput", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(control)}");
            }
        }
        finally
        {
            stage("HwndSource cleanup begin");
            source.Dispose();
            stage($"HwndSource cleanup ready inputOwned={diagnosticControl?.GetType().GetField("_ownsInput", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(diagnosticControl)}");
        }
    }


    private static void AssertLocalizedOptions(FrameworkElement view, FrameworkElement control)
    {
        string Caption(string key) => (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Search_" + key);
        var heading = Part<WrapPanel>(control, "LanguageHeading");
        AssertEnumerableEqual(new[] { Caption("Language"), Caption("Multiple") }, heading.Children.OfType<TextBlock>().Select(label => label.Text),
            "The language heading and multi-select hint follow the current locale independently");
        foreach (var (name, key) in new[] { ("RelevanceRadio", "Relevance"), ("PopularityRadio", "Popularity"), ("CreationRadio", "CreationTime") })
        {
            var choice = Part<RadioButton>(control, name);
            var label = (TextBlock)choice.Template.FindName("SegmentLabel", choice);
            var expected = Caption(key);
            AssertEqual(expected, choice.Content as string, "Changing locale updates the sort option");
            AssertEqual(expected, label.Text, "The visible segment uses the complete localized title");
            AssertEqual(expected, AutomationProperties.GetName(choice), "Each radio exposes its full localized title");
        }
    }

    private static void AssertLanguagePills(FrameworkElement control, ToggleButton[] tiles)
    {
        var panel = Part<Panel>(control, "LanguageTiles");
        var heading = Part<WrapPanel>(control, "LanguageHeading");
        var headingEnd = heading.TranslatePoint(new Point(0, heading.ActualHeight), panel);
        AssertEqual(true, Math.Abs(headingEnd.X) <= .1 && Math.Abs(headingEnd.Y + 6) <= .1,
            "The language heading and hint sit above the first row of pills");
        foreach (var label in heading.Children.OfType<TextBlock>()) AssertCompleteLabel(label, heading, label.Text);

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
            AssertEqual("SearchSort", choice.GroupName, "The three segments remain one native radio group");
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

    private static void AssertPopupFocus(SettingsView view, ButtonBase target)
    {
        // Opening the popup and clicking a control can both set IsKeyboardFocused.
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
        AssertNotNull(target.FocusVisualStyle, "The popup retains a keyboard navigation cue");
        var cue = new Control { Style = target.FocusVisualStyle, Resources = view.Resources };
        cue.Measure(target.RenderSize);
        cue.Arrange(new Rect(target.RenderSize));
        var bitmap = RenderGlyph(cue);
        var pixels = Pixels(bitmap);
        var ink = Enumerable.Range(0, pixels.Length).Where(i => (pixels[i] >> 24) != 0).ToArray();
        AssertEqual(true, ink.Length > 0, "The keyboard cue must be visible");
        AssertEqual(true, ink.All(i => Math.Abs(i % bitmap.PixelWidth - bitmap.PixelWidth / 2) < bitmap.PixelWidth / 3 &&
            i / bitmap.PixelWidth >= bitmap.PixelHeight * .75 && i / bitmap.PixelWidth < bitmap.PixelHeight - 1),
            "Keyboard ink stays below the label and clear of the selection outline");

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
        using var source = Attach(view);
        var control = Control(view);
        Open(control);
        try
        {
            var segments = Part<UniformGrid>(control, "SortSegments");
            var choices = segments.Children.OfType<RadioButton>().ToArray();
            AssertEqual(true, PresentationSource.FromVisual(segments) is HwndSource popup && popup != source,
                "The segment template is rendered in the native popup source");
            var tiles = Tiles(control);
            foreach (var option in new ButtonBase[] { tiles[0], tiles[1], choices[0], choices[1], Part<Button>(control, "CloseButton") })
                AssertPopupFocus(view, option);
            Toggle(control, "en");
            var requests = 0;
            AssertEqual(requests, http.GetCallCount, "The language request waits for further changes");
            foreach (var selected in new[] { 1, 2, 0 })
            {
                var target = choices[selected];
                var peer = UIElementAutomationPeer.CreatePeerForElement(target)!;
                AssertEqual(AutomationControlType.RadioButton, peer.GetAutomationControlType(), "Each segment retains native radio automation");
                var provider = (ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)!;
                provider.Select();
                Drain();
                AssertEqual(true, provider.IsSelected && IsOpen(control), "Selecting a segment leaves the popup open");
                AssertEnumerableEqual(new[] { "en" }, Selected(control), "Changing sort retains the language selection");
                AssertEqual(++requests, http.GetCallCount, "Selecting one native segment refreshes once");
                AssertOptionLayout(view, control, Tiles(control));
                foreach (var choice in choices)
                {
                    var active = choice == target;
                    AssertEqual(active, choice.IsChecked, "Exactly one segment is selected");
                    var surface = (Border)choice.Template.FindName("SegmentSurface", choice);
                    var label = (TextBlock)choice.Template.FindName("SegmentLabel", choice);
                    var ink = active ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush";
                    AssertEqual(view.FindResource(ink), label.Foreground, "Sort text follows the themed selection color");
                    if (active)
                        AssertEqual(view.FindResource("CardBackgroundFillColorDefaultBrush"), surface.Background, "The selected segment uses the themed card fill");
                    else if (!choice.IsMouseOver)
                        AssertEqual(true, surface.Background is SolidColorBrush { Color.A: 0 }, "Idle segments are transparent");

                    foreach (var x in new[] { 2d, choice.ActualWidth / 2, choice.ActualWidth - 2 })
                    {
                        var point = choice.TranslatePoint(new Point(x, choice.ActualHeight / 2), segments);
                        var hit = (DependencyObject)segments.InputHitTest(point)!;
                        AssertEqual(choice, AncestorsAndSelf(hit).OfType<RadioButton>().FirstOrDefault(),
                            "The label and both padded edges hit the same radio");
                    }

                    // Render on transparency to distinguish the filled selection from text-only idle choices.
                    var bitmap = RenderGlyph(surface);
                    var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                    bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                    var painted = 0;
                    for (var alpha = 3; alpha < pixels.Length; alpha += 4)
                        if (pixels[alpha] != 0) painted++;
                    var coverage = (double)painted / (bitmap.PixelWidth * bitmap.PixelHeight);
                    AssertEqual(true, active ? coverage > .75 : choice.IsMouseOver || coverage is > 0 and < .65,
                        "The rendered selection fills the segment while idle choices show readable text on transparency");
                }
            }
        }
        finally { Click(control, "CloseButton"); }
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
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(root)!, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        InputManager.Current.ProcessInput(key); return key;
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
