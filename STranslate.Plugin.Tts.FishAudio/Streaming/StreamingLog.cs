using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Playback;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal readonly record struct StreamingProgress(TimeSpan Elapsed, long Reads, long ReceivedBytes, long DecodedBytes,
    PcmProgress Pcm, int QueueWaits, int PcmWaits);

internal enum PlaybackCancellation { Caller, Superseded, Retired, Disposed }

// Credentials, user text, response bodies, transport exceptions and arbitrary
// header values must never become logging state, including structured fields.
internal sealed class StreamingLog(ILogger? logger)
{
    private readonly string _id = Guid.NewGuid().ToString("N")[..10];
    private long _nextSample;
    private int _reportedFailure;

    internal void Start(SynthesisRequest request)
    {
        try
        {
            logger?.LogInformation("Fish Audio {RequestId} synthesis started", _id);
            if (logger?.IsEnabled(LogLevel.Debug) != true) return;
            var model = FishAudioModelPolicy.IsSupported(request.Model) ? request.Model : "unknown";
            var format = request.AudioFormat is "pcm" or "mp3" or "opus" ? request.AudioFormat : "unknown";
            var latency = request.Latency is "low" or "balanced" or "normal" ? request.Latency : "unknown";
            logger.LogDebug("Fish Audio {RequestId} model {Model}, format {Format}, latency {Latency}, normalize {Normalize}, speed {Speed}, volume {Volume}",
                _id, model, format, latency, request.Normalize, request.Speed, request.Volume);
        }
        catch { /* Logging is optional. */ }
    }

    internal void Response(int status)
    {
        try { logger?.LogDebug("Fish Audio {RequestId} HTTP {Status}", _id, status); }
        catch { /* Logging is optional. */ }
    }

    internal void Milestone(StreamingStage stage, TimeSpan elapsed)
    {
        try
        {
            if (stage == StreamingStage.PlaybackStarted)
                logger?.LogInformation("Fish Audio {RequestId} software playback started at {ElapsedMs} ms", _id, elapsed.TotalMilliseconds);
            else
                logger?.LogDebug("Fish Audio {RequestId} {Stage} at {ElapsedMs} ms", _id, stage, elapsed.TotalMilliseconds);
        }
        catch { /* Logging is optional. */ }
    }

    internal void Sample(StreamingActivity activity, bool final = false)
    {
        try
        {
            if (logger?.IsEnabled(LogLevel.Trace) != true) return;
            var next = Volatile.Read(ref _nextSample);
            var now = activity.Clock.GetTimestamp();
            if (!final && now < next) return;
            Volatile.Write(ref _nextSample, now + activity.Clock.TimestampFrequency);
            var p = activity.Progress;
            logger.LogTrace("Fish Audio {RequestId} reads {Reads}, received {ReceivedBytes} bytes, decoded {DecodedBytes} PCM bytes, " +
                "queued {QueuedBytes}, consumed {ConsumedBytes}, buffered {BufferedBytes}, inserted silence {SilenceBytes}, " +
                "queue waits {QueueWaits}, PCM waits {PcmWaits}",
                _id, p.Reads, p.ReceivedBytes, p.DecodedBytes, p.Pcm.Queued, p.Pcm.Consumed, p.Pcm.Buffered, p.Pcm.Silence,
                p.QueueWaits, p.PcmWaits);
        }
        catch { /* Logging is optional. */ }
    }

    internal void Opus(OggOpusDecoder decoder)
    {
        try
        {
            if (logger?.IsEnabled(LogLevel.Debug) != true) return;
            var p = decoder.Progress;
            logger.LogDebug("Fish Audio {RequestId} Ogg Opus headers {Headers}, decoded {Decoded} samples, pre-skip {PreSkip}, end trim {EndTrim}",
                _id, p.Headers, p.Decoded, p.PreSkip, p.TailTrim);
        }
        catch { /* No audio or metadata is forwarded, even after a malformed packet. */ }
    }

    internal void Cancelled(PlaybackCancellation reason)
    {
        try
        {
            if (logger?.IsEnabled(LogLevel.Trace) == true)
                logger.LogTrace("Fish Audio {RequestId} cancelled by {Reason}", _id, reason);
        }
        catch { /* Logging is optional. */ }
    }

    internal void Failed(Exception failure, StreamingProgress p = default)
    {
        if (Interlocked.Exchange(ref _reportedFailure, 1) != 0) return;
        try
        {
            var status = failure as SynthesisHttpException;
            var timeout = failure as SynthesisTimeoutException;
            logger?.LogError("Fish Audio {RequestId} TTS request failed after {ElapsedMs} ms, category {Type}, HTTP {Status}, " +
                "code {Code}, timeout stage {Stage}, budget {Seconds} s, received {ReceivedBytes}, consumed {ConsumedBytes}",
                _id, p.Elapsed.TotalMilliseconds, failure.GetType().Name, (int?)status?.StatusCode, status?.Code,
                timeout?.Stage, timeout?.Seconds, p.ReceivedBytes, p.Pcm.Consumed);
        }
        catch { /* Logging is optional. */ }
    }

    internal void End(StreamingActivity activity, Exception? failure, bool canceled)
    {
        try
        {
            Sample(activity, final: true);
            var p = activity.Progress;
            if (p.Pcm.Underruns != 0)
                logger?.LogWarning("Fish Audio {RequestId} playback underruns {Underruns}, inserted {GapBytes} bytes ({GapMs} ms) within audio",
                    _id, p.Pcm.Underruns, p.Pcm.UnderrunBytes,
                    p.Pcm.BytesPerSecond == 0 ? 0 : p.Pcm.UnderrunBytes * 1000.0 / p.Pcm.BytesPerSecond);
            if (canceled) return;
            if (failure is not null)
            {
                Failed(failure, p);
                return;
            }
            var duration = p.Pcm.BytesPerSecond == 0 ? 0 : p.Pcm.Consumed * 1000.0 / p.Pcm.BytesPerSecond;
            logger?.LogInformation("Fish Audio {RequestId} playback complete after {ElapsedMs} ms, audio {DurationMs} ms, underruns {Underruns}",
                _id, p.Elapsed.TotalMilliseconds, duration, p.Pcm.Underruns);
        }
        catch { /* Logging is optional. */ }
    }
}
