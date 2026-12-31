using STranslate.Plugin.Tts.FishAudio.Streaming;

internal sealed class SessionPlayerDouble : IStreamingAudioPlayer
{
    internal bool HoldStart;
    internal bool HoldDrain;
    internal bool HoldAfterStart;
    internal bool ReportPcm = true;
    internal bool CaptureBytes;
    internal Exception? Failure;
    internal Exception? CancellationCallbackFailure;
    internal int CancellationCallbackCount;
    internal bool Disposed;
    private CancellationTokenRegistration _cancellationRegistration;
    internal long Bytes;
    internal int MaximumBlock;
    internal StreamingActivity? Activity;
    internal List<byte> Captured { get; } = [];
    internal TaskCompletionSource FirstBlock { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource AllowStart { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource InputEnded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource AllowDrain { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource AllowContinue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task PlayAsync(IAsyncEnumerable<ReadOnlyMemory<byte>> chunks, string format, Action playbackStarted, StreamingActivity activity, CancellationToken cancellationToken)
    {
        Activity = activity;
        if (CancellationCallbackFailure is { } callbackFailure)
            _cancellationRegistration = cancellationToken.Register(() =>
            {
                Interlocked.Increment(ref CancellationCallbackCount);
                throw callbackFailure;
            });
        var started = false;
        await foreach (var block in chunks.WithCancellation(cancellationToken))
        {
            if (Failure is { } failure) throw failure;
            Interlocked.Add(ref Bytes, block.Length);
            MaximumBlock = Math.Max(MaximumBlock, block.Length);
            if (CaptureBytes) Captured.AddRange(block.ToArray());
            if (ReportPcm) activity.ReportFirstPlayablePcm();
            FirstBlock.TrySetResult();
            if (!started)
            {
                if (HoldStart) await AllowStart.Task.WaitAsync(cancellationToken);
                playbackStarted();
                started = true;
                Started.TrySetResult();
                if (HoldAfterStart) await AllowContinue.Task.WaitAsync(cancellationToken);
            }
        }
        InputEnded.TrySetResult();
        if (HoldDrain) await AllowDrain.Task.WaitAsync(cancellationToken);
    }
    public void Dispose() { Disposed = true; _cancellationRegistration.Dispose(); }
}
