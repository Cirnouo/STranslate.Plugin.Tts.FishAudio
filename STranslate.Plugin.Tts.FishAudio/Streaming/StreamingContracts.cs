namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal interface IStreamingTtsSession : IDisposable
{
    bool PartialPlayback { get; }
    Task PlayAsync(SynthesisRequest request, string text, CancellationToken cancellationToken);
}

internal interface IStreamingAudioPlayer : IDisposable
{
    Task PlayAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> chunks,
        string format,
        Action playbackStarted,
        StreamingActivity activity,
        CancellationToken cancellationToken);
}

internal enum StreamingBackpressure
{
    EncodedQueue,
    PcmBuffer,
}

internal enum StreamingStage
{
    Request,
    ResponseHeaders,
    Connected,
    PrefixSent,
    FirstAudio,
    FirstPcm,
    PlaybackStarted,
    Finish,
    LastRealSample,
    Drained,
}

internal readonly record struct StreamingObservation(StreamingStage Stage, TimeSpan Elapsed);
