using STranslate.Plugin.Tts.FishAudio.Playback;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal sealed class StreamingActivity
{
    private readonly object _gate = new();
    private readonly long _started;
    private readonly TaskCompletionSource _firstPcm = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HashSet<StreamingStage> _observations = [];
    private long _audioCount;
    private long _audioBytes;
    private long _decodedBytes;
    private int _queueWaits;
    private int _pcmWaits;
    private readonly StreamingLog? _log;
    private StreamingPcmBuffer? _buffer;
    private long _backpressureStarted;
    private TimeSpan _excluded;
    private int _backpressureLeases;

    internal StreamingActivity(TimeProvider timeProvider, StreamingLog? log = null)
    {
        _log = log;
        Clock = timeProvider;
        _started = Clock.GetTimestamp();
    }

    internal TimeProvider Clock { get; }
    internal Task FirstPlayablePcm => _firstPcm.Task;
    internal bool IsBackpressured { get { lock (_gate) return _backpressureLeases != 0; } }


    internal void Decoded(int bytes) => Interlocked.Add(ref _decodedBytes, bytes);

    internal StreamingProgress Progress
    {
        get
        {
            lock (_gate)
                return new(Clock.GetElapsedTime(_started), _audioCount, _audioBytes, Interlocked.Read(ref _decodedBytes),
                    _buffer?.Progress ?? default, _queueWaits, _pcmWaits);
        }
    }

    internal TimeSpan ActiveElapsed
    {
        get
        {
            lock (_gate)
            {
                var now = Clock.GetTimestamp();
                return Clock.GetElapsedTime(_started, now) - _excluded
                    - (_backpressureLeases == 0 ? TimeSpan.Zero : Clock.GetElapsedTime(_backpressureStarted, now));
            }
        }
    }

    internal void AudioReceived(long bytes)
    {
        lock (_gate)
        {
            _audioCount++;
            _audioBytes += bytes;
        }
    }

    internal void ObservePcmBuffer(StreamingPcmBuffer buffer)
    {
        lock (_gate) _buffer = buffer;
    }

    internal void ReportFirstPlayablePcm()
    {
        ReportStage(StreamingStage.FirstPcm);
        _firstPcm.TrySetResult();
    }

    internal void ReportOpus(OggOpusDecoder decoder) => _log?.Opus(decoder);

    internal void ReportStage(StreamingStage stage)
    {
        TimeSpan elapsed;
        lock (_gate)
        {
            elapsed = Clock.GetElapsedTime(_started);
            if (!_observations.Add(stage)) return;
        }
        _log?.Milestone(stage, elapsed);
    }

    internal IDisposable EnterBackpressure(StreamingBackpressure stage)
    {
        lock (_gate)
        {
            if (stage == StreamingBackpressure.EncodedQueue) _queueWaits++;
            else _pcmWaits++;
            if (_backpressureLeases++ == 0) _backpressureStarted = Clock.GetTimestamp();
        }
        return new BackpressureLease(this);
    }

    private void LeaveBackpressure()
    {
        lock (_gate)
        {
            if (--_backpressureLeases == 0)
                _excluded += Clock.GetElapsedTime(_backpressureStarted);
        }
    }

    private sealed class BackpressureLease(StreamingActivity owner) : IDisposable
    {
        private StreamingActivity? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.LeaveBackpressure();
    }
}
