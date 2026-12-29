using System.Net.WebSockets;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using static TestAssertions;

internal static class StreamingFailureSuite
{
    private const string PrivateValue = "private-untrusted-value";

    internal static async Task ProtocolFailureAsync(StreamingFailureKind expected)
    {
        var socket = new FishAudioSocketDouble();
        var logger = new TestLogger();
        var reports = new List<StreamingFailure>();
        var clock = new ManualStreamingTimeProvider();
        var player = new StreamingSessionSuite.SessionPlayerDouble();
        using var session = new NativeStreamingTtsSession(_ => socket, () => player, clock, failureObserver: report =>
        {
            reports.Add(report);
            report.Log(logger);
            throw new InvalidOperationException("A logging failure must not change playback.");
        });
        var operation = session.PlayAsync(new SynthesisRequest(new Settings { ApiKey = PrivateValue }),
            PrivateValue + "😀", CancellationToken.None);
        // All sends complete synchronously with this short input and the in-memory socket.
        socket.QueueAudio([]);
        socket.QueueAudio([1, 2, 3, 4], 1);
        await player.Started.Task.WaitAsync(RegressionExecution.Timeout);
        clock.Advance(TimeSpan.FromMilliseconds(173));
        switch (expected)
        {
            case StreamingFailureKind.ClosedBeforeFinish: socket.QueueFrame([], WebSocketMessageType.Close); break;
            case StreamingFailureKind.NonBinaryMessage: socket.QueueFrame([1], WebSocketMessageType.Text); break;
            case StreamingFailureKind.InvalidMessage: socket.QueueFrame([0xc1]); break;
            case StreamingFailureKind.ErrorFinish: socket.QueueFinish("error"); break;
            case StreamingFailureKind.UnexpectedFinish: socket.QueueFinish(PrivateValue); break;
            case StreamingFailureKind.RemoteError: socket.QueueEvent(new() { ["event"] = "error", ["message"] = PrivateValue }); break;
            default: throw new ArgumentOutOfRangeException(nameof(expected));
        }
        try { await operation.WaitAsync(RegressionExecution.Timeout); throw new InvalidOperationException("Unexpected success"); }
        catch (InvalidDataException) { }
        var failure = reports.Single();
        AssertEqual(expected, failure.Kind, "Remote failures must have distinct local classifications");
        AssertEqual<TimeSpan?>(TimeSpan.FromMilliseconds(173), failure.SincePlayback, "Capture request time at failure");
        AssertEqual(1, failure.TextCount, "Count sent segments");
        AssertEqual((PrivateValue.Length + 1).ToString(), failure.RecentSegmentScalars, "Count Unicode scalars");
        AssertEqual(1, failure.FlushCount, "Count completed flush sends");
        AssertEqual(StopProgress.Sent, failure.Stop, "Stop was sent before the scripted reply");
        AssertEqual(2L, failure.AudioCount, "Count empty events and reassemble fragments");
        AssertEqual(4L, failure.AudioBytes, "Count payload bytes only");
        AssertEqual(true, logger.Contains(expected.ToString()), "Include the local failure label");
        AssertEqual(false, logger.Contains(PrivateValue), "Never log credentials, text, remote messages or arbitrary reasons");
    }

    internal static async Task BeforeStopAsync(bool oversized)
    {
        var reports = new List<StreamingFailure>();
        var socket = new FishAudioSocketDouble();
        var player = new StreamingSessionSuite.SessionPlayerDouble();
        socket.OnSend = message =>
        {
            if (message.GetProperty("event").GetString() != "flush") return;
            if (oversized)
            {
                socket.QueueFrame(new byte[FishAudioStreamingProtocol.MaximumMessageBytes], end: false);
                socket.QueueFrame([1]);
            }
            else socket.QueueFinish();
        };
        using var session = new NativeStreamingTtsSession(_ => socket, () => player, failureObserver: reports.Add);
        var operation = session.PlayAsync(new SynthesisRequest(new Settings()), new string('a', 500), CancellationToken.None);
        try { await operation.WaitAsync(RegressionExecution.Timeout); throw new InvalidOperationException("Unexpected success"); }
        catch (InvalidDataException) { }
        var report = reports.Single();
        AssertEqual(oversized ? StreamingFailureKind.OversizedMessage : StreamingFailureKind.PrematureFinish,
            report.Kind, "Distinguish a premature finish from message overflow");
        AssertEqual(StopProgress.NotStarted, report.Stop, "Stop waits for playback when a tail is pending");
    }

    internal static async Task RecentSegmentsAsync()
    {
        var reports = new List<StreamingFailure>();
        var socket = new FishAudioSocketDouble();
        var player = new StreamingSessionSuite.SessionPlayerDouble();
        socket.OnSend = message =>
        {
            if (message.GetProperty("event").GetString() == "flush") socket.QueueAudio([1, 2]);
            if (message.GetProperty("event").GetString() == "stop") socket.QueueFinish("error");
        };
        using var session = new NativeStreamingTtsSession(_ => socket, () => player, failureObserver: reports.Add);
        var operation = session.PlayAsync(new SynthesisRequest(new Settings()),
            new string('a', 100 + 8 * 300 + 77), CancellationToken.None);
        try { await operation.WaitAsync(RegressionExecution.Timeout); throw new InvalidOperationException("Unexpected success"); }
        catch (InvalidDataException) { }
        var report = reports.Single();
        AssertEqual(10, report.TextCount, "Count the full request");
        AssertEqual("300,300,300,300,300,300,300,77", report.RecentSegmentScalars, "Keep only the last eight lengths in order");
    }

    internal static async Task FailedSendAsync()
    {
        var socket = new FishAudioSocketDouble();
        var cause = new IOException(PrivateValue);
        var reports = new List<StreamingFailure>();
        var player = new StreamingSessionSuite.SessionPlayerDouble();
        socket.OnSend = m =>
        {
            if (m.GetProperty("event").GetString() == "flush") socket.SendFailure = cause;
        };
        using var session = new NativeStreamingTtsSession(_ => socket, () => player, failureObserver: reports.Add);
        try
        {
            await session.PlayAsync(new SynthesisRequest(new Settings()), "short", CancellationToken.None)
                .WaitAsync(RegressionExecution.Timeout);
            throw new InvalidOperationException("Expected stop send failure.");
        }
        catch (IOException ex) when (ReferenceEquals(ex, cause)) { }
        var failure = reports.Single();
        AssertEqual(StreamingFailureKind.Send, failure.Kind, "Preserve the sender as the primary failure");
        AssertEqual(StopProgress.Sending, failure.Stop, "Failed stop must not be reported as sent");
        AssertEqual(true, failure.SincePlayback is null && failure.BufferedPcm is null, "No playback yet");
    }
}
