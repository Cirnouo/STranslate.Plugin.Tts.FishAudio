using System.Diagnostics;
using System.Runtime.ExceptionServices;

// The two child processes may execute concurrently. All parent mutations and
// publication stay on a single scheduler. Only pipe readers leave that scheduler.
internal sealed class RegressionParallelRun(RegressionReport report, CancellationToken cancellation)
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private ExceptionDispatchInfo? _failure;
    private volatile bool _interrupted;

    internal void Stop(Exception error) => _failure ??= ExceptionDispatchInfo.Capture(error);

    internal bool Owns(Exception error) => ReferenceEquals(_failure?.SourceException, error);

    internal void Check()
    {
        if (_failure is not null || _interrupted || cancellation.IsCancellationRequested)
            throw new OperationCanceledException();
    }

    internal void Publish(string path)
    {
        try
        {
            report.ElapsedMilliseconds = _clock.ElapsedMilliseconds;
            report.Write(path);
            if (report.ProjectionExceptionType is not null)
                throw new IOException("parallel-report-unavailable");
        }
        catch (Exception error)
        {
            Stop(error);
            throw;
        }
    }

    internal async Task ExecuteAsync(Func<IEnumerable<string>, Task> run, Func<Task<RegressionSourceIdentity>> recapture)
    {
        var pair = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, maxConcurrencyLevel: 1);
        var partitions = RegressionProcessProtocol.Partitions;
        void Interrupt(object? sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            _interrupted = true;
        }

        Task Start(IEnumerable<string> lane) => Task.Factory.StartNew(async () =>
        {
            try { await run(lane); }
            catch (Exception error) { Stop(error); }
        }, CancellationToken.None, TaskCreationOptions.DenyChildAttach, pair.ExclusiveScheduler).Unwrap();

        Console.CancelKeyPress += Interrupt;
        try
        {
            await Task.WhenAll(Start(["core"]), Start(partitions.Where(name => name != "core")));
            _failure?.Throw();
            Check();
            if (!RegressionProcessProtocol.SameSource(await recapture(), report.Source))
                throw new RegressionSelectionException("parallel-source-changed");
        }
        finally
        {
            pair.Complete();
            await pair.Completion;
            Console.CancelKeyPress -= Interrupt;
        }
        Check();
    }
}
