using Microsoft.Extensions.Logging;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal enum StreamingFailureKind
{
    Connect,
    Send,
    Receive,
    Playback,
    Watchdog,
    ClosedBeforeFinish,
    NonBinaryMessage,
    OversizedMessage,
    InvalidMessage,
    RemoteError,
    ErrorFinish,
    UnexpectedFinish,
    PrematureFinish,
}

internal enum StopProgress { NotStarted, Sending, Sent }

// Only plugin-defined labels and measurements cross the logging boundary.
internal sealed record StreamingFailure(
    StreamingFailureKind Kind, TimeSpan Elapsed, TimeSpan? SincePlayback,
    int TextCount, string RecentSegmentScalars, int FlushCount, StopProgress Stop,
    long AudioCount, long AudioBytes, TimeSpan? BufferedPcm)
{
    internal void Log(ILogger? logger) =>
        logger?.LogError(
            "Fish Audio streaming failure {Kind} at {ElapsedMs} ms, since playback {PlaybackMs} ms, " +
            "text count {TextCount}, recent segment scalars [{SegmentScalars}], flush count {FlushCount}, " +
            "stop {Stop}, audio count {AudioCount}, audio bytes {AudioBytes}, buffered PCM {BufferedMs} ms",
            Kind, Elapsed.TotalMilliseconds, SincePlayback?.TotalMilliseconds,
            TextCount, RecentSegmentScalars, FlushCount, Stop, AudioCount, AudioBytes, BufferedPcm?.TotalMilliseconds);
}
