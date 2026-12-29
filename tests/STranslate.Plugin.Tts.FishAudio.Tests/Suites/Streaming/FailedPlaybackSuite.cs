using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Playback;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using static TestAssertions;

internal static class FailedPlaybackSuite
{
    private static SynthesisRequest Request(string format = "pcm") =>
        new(new Settings { AudioFormat = format, SelectedModel = "s3-pro" });

    internal static async Task BufferedPcmAsync(bool deviceFailure)
    {
        var socket = new FishAudioSocketDouble();
        var output = new StreamingAudioOutputDouble();
        var clock = new ManualStreamingTimeProvider();
        var stages = new List<StreamingObservation>();
        var reports = new List<StreamingFailure>();
        var pcm = Enumerable.Range(0, 44_100).Select(i => (byte)(i % 251)).ToArray();
        using var session = new NativeStreamingTtsSession(_ => socket,
            () => new StreamingAudioPlayer(() => output), clock, stages.Add, reports.Add);
        using var guard = new CancellationTokenSource(RegressionExecution.Timeout);
        var operation = session.PlayAsync(Request(), "Offline example.", guard.Token);
        try
        {
            socket.QueueAudio(pcm[..1]);
            socket.QueueAudio(pcm[1..], 1023);
            while (output.PlayedQueryCount < 1 || output.BufferedBytes != pcm.Length)
                await Task.Delay(1, guard.Token);
            output.Read(17_640);
            output.SetPlayed(17_640);
            clock.Advance(TimeSpan.FromMilliseconds(200));
            socket.QueueEvent(new() { ["event"] = "error", ["message"] = "private failure" });
            while (Volatile.Read(ref socket.AbortCount) == 0) await Task.Delay(1, guard.Token);
            AssertEqual(false, operation.IsCompleted, "Network retirement must leave accepted PCM available");
            AssertEqual(0, Volatile.Read(ref output.StopCount), "Keep the device open while data remains");
            if (deviceFailure)
            {
                output.Fail();
            }
            else
            {
                output.Read(pcm.Length - 17_640);
                AssertEqual(true, pcm.SequenceEqual(output.DeviceBytes), "Play each accepted byte in order");
                AssertEqual(false, operation.IsCompleted, "Reading the ring cannot replace the device cursor");
                output.SetPlayed(pcm.Length);
                clock.Advance(TimeSpan.FromMilliseconds(300));
            }
            await ExpectRemoteFailureAsync(operation);
            var failure = reports.Single();
            AssertEqual(StreamingFailureKind.RemoteError, failure.Kind, "Device errors must preserve the receiver fault");
            AssertEqual<TimeSpan?>(TimeSpan.FromMilliseconds(300), failure.BufferedPcm, "Freeze ring duration before drain");
            AssertEqual<TimeSpan?>(TimeSpan.FromMilliseconds(200), failure.SincePlayback, "Do not include the later drain time");
            AssertEqual(true, session.PartialPlayback, "Signal incomplete speech to the host");
            AssertEqual(false, stages.Any(o => o.Stage is StreamingStage.Finish or StreamingStage.Drained), "No successful completion");
            AssertEqual(1, output.StopCount, "Stop once");
            AssertEqual(1, output.DisposeCount, "Dispose once");
            AssertEqual(1, socket.ConnectCount, "No retry after playback starts");
        }
        finally { await RetireAsync(session, operation); }
    }

    internal static async Task InterruptDrainAsync(string mode)
    {
        var socket = new FishAudioSocketDouble();
        var clock = new ManualStreamingTimeProvider();
        var player = new StreamingSessionSuite.SessionPlayerDouble { HoldDrain = true };
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        socket.OnSend = m =>
        {
            if (m.GetProperty("event").GetString() != "flush") return;
            socket.SendBehavior = async token =>
            {
                blocked.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { retired.TrySetResult(); }
            };
            socket.QueueAudio([1, 2]);
        };
        using var cancel = new CancellationTokenSource();
        using var session = new NativeStreamingTtsSession(_ => socket, () => player, clock);
        var operation = session.PlayAsync(Request(), new string('x', 500), cancel.Token);
        try
        {
            await blocked.Task.WaitAsync(RegressionExecution.Timeout);
            socket.QueueEvent(new() { ["event"] = "error" });
            await Task.WhenAll(player.InputEnded.Task, retired.Task).WaitAsync(RegressionExecution.Timeout);
            AssertEqual(3, socket.Sent.Count, "No tail or stop after a receiver failure interrupted the sender");
            AssertEqual(false, operation.IsCompleted, "The failed session still owns the output");
            if (mode == "deadline")
            {
                clock.Advance(TimeSpan.FromMilliseconds(11_999));
                AssertEqual(false, operation.IsCompleted, "The drain budget must not expire early");
                clock.Advance(TimeSpan.FromMilliseconds(1));
                await ExpectRemoteFailureAsync(operation);
            }
            else
            {
                if (mode == "caller") cancel.Cancel();
                else session.Dispose();
                try { await operation.WaitAsync(RegressionExecution.Timeout); throw new InvalidOperationException("Expected cancellation"); }
                catch (OperationCanceledException) when (operation.IsCanceled) { }
            }
            AssertEqual(true, player.Disposed, "All workers retire before returning");
        }
        finally { await RetireAsync(session, operation); }
    }

    internal static async Task CancelInlineConnectionAsync()
    {
        using var caller = new CancellationTokenSource();
        var socket = new FishAudioSocketDouble();
        var pending = new TaskCompletionSource();
        CancellationTokenRegistration registration = default;
        socket.ConnectBehavior = token =>
        {
            registration = token.Register(() => pending.TrySetCanceled(token));
            return pending.Task;
        };
        using var session = new NativeStreamingTtsSession(_ => socket, () => new StreamingSessionSuite.SessionPlayerDouble());
        var operation = session.PlayAsync(Request(), "Offline example.", caller.Token);
        try
        {
            await socket.Connected.Task.WaitAsync(RegressionExecution.Timeout);
            caller.Cancel();
            try { await operation.WaitAsync(RegressionExecution.Timeout); throw new InvalidOperationException("Expected cancellation"); }
            catch (OperationCanceledException) when (operation.IsCanceled) { }
            AssertEqual(true, socket.AbortCount > 0, "Inline connect retirement must abort before unregistering");
            AssertEqual(0, socket.Sent.Count, "Do not send after cancellation");
        }
        finally
        {
            registration.Dispose();
            await RetireAsync(session, operation);
        }
    }

    internal static async Task CallerStopsAsCloseArrivesAsync()
    {
        using var caller = new CancellationTokenSource();
        var socket = new FishAudioSocketDouble
        {
            BeforeReceiveReturn = type =>
            {
                if (type == System.Net.WebSockets.WebSocketMessageType.Close) caller.Cancel();
            },
        };
        var player = new StreamingSessionSuite.SessionPlayerDouble();
        var reports = new List<StreamingFailure>();
        using var session = new NativeStreamingTtsSession(_ => socket, () => player, failureObserver: reports.Add);
        var operation = session.PlayAsync(Request(), "Offline example.", caller.Token);
        try
        {
            socket.QueueAudio([1, 2]);
            await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
            socket.QueueFrame([], System.Net.WebSockets.WebSocketMessageType.Close);
            try { await operation.WaitAsync(RegressionExecution.Timeout); throw new InvalidOperationException("Expected quiet cancellation"); }
            catch (OperationCanceledException) when (operation.IsCanceled && caller.IsCancellationRequested) { }
            AssertEqual(0, reports.Count, "A close returned during caller cancellation is not a new failure");
            AssertEqual(false, session.PartialPlayback, "An intentional stop must not enter failure drain");
        }
        finally { await RetireAsync(session, operation); }
    }

    internal static async Task RejectUnsafeDrainAsync(string format)
    {
        var socket = new FishAudioSocketDouble();
        var player = new StreamingSessionSuite.SessionPlayerDouble { HoldDrain = true };
        using var session = new NativeStreamingTtsSession(_ => socket, () => player, new ManualStreamingTimeProvider());
        var operation = session.PlayAsync(Request(format), "Offline example.", CancellationToken.None);
        try
        {
            socket.QueueAudio(format == "pcm" ? [1, 2, 3] : [1, 2]);
            await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
            socket.QueueEvent(new() { ["event"] = "error" });
            await ExpectRemoteFailureAsync(operation);
            AssertEqual(false, session.PartialPlayback, "Incomplete samples and MP3 require immediate stop");
            AssertEqual(false, player.InputEnded.Task.IsCompleted, "An unsafe stream must not end as clean input");
        }
        finally { await RetireAsync(session, operation); }
    }

    private static async Task ExpectRemoteFailureAsync(Task operation)
    {
        try { await operation.WaitAsync(RegressionExecution.Timeout); throw new InvalidOperationException("Unexpected success"); }
        catch (InvalidDataException ex)
        {
            AssertEqual("Fish Audio streaming reported a remote error.", ex.Message, "Keep the primary exception");
        }
    }

    private static async Task RetireAsync(NativeStreamingTtsSession session, Task operation)
    {
        if (operation.IsCompleted) return;
        session.Dispose();
        try { await operation; } catch { /* Preserve the failing assertion. */ }
    }
}
