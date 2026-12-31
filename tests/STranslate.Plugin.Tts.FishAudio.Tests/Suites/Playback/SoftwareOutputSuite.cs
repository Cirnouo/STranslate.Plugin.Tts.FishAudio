using NAudio.Wave;
using STranslate.Plugin.Tts.FishAudio.Playback;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using static TestAssertions;

internal static class SoftwareOutputSuite
{
    internal static void UnderrunAccounting()
    {
        var changes = 0;
        var ring = new StreamingPcmBuffer(new WaveFormat(48000, 16, 1), () => changes++);
        var read = Enumerable.Repeat((byte)99, 8).ToArray();
        AssertEqual(4, ring.Write(new byte[] { 1, 2, 3, 4 }), "Four source bytes enter the queue");
        ring.Read(read, 1, 6);
        AssertSequenceEqual([99, 1, 2, 3, 4, 0, 0, 99], read, "Pad the requested region without overwriting adjacent output");
        ring.Read(read, 1, 6);
        AssertEqual(new PcmProgress(4, 4, 8, 0, 0, 0, 96000), ring.Progress,
            "Device read-ahead alone cannot prove an interruption");
        ring.Write(new byte[] { 5, 6, 7, 8 });
        AssertEqual(false, ring.TryGetDrainTail(out _), "Newly queued samples invalidate a previous drain point");
        ring.Read(read, 1, 6);
        AssertEqual(new PcmProgress(8, 8, 10, 1, 8, 0, 96000), ring.Progress,
            "Two consecutive short reads make a single gap when speech resumes");
        ring.Write(new byte[] { 9, 10 });
        ring.Read(read, 1, 6);
        ring.Read(read, 1, 6);
        AssertEqual(new PcmProgress(10, 10, 20, 2, 10, 0, 96000), ring.Progress,
            "Keep internal gaps separate from padding after the last real sample");
        AssertEqual(true, ring.TryGetDrainTail(out var tail), "No pending real PCM remains");
        AssertEqual(20L, tail, "Drain position includes both gaps and excludes final padding");
        AssertEqual(8, changes, "Each write and device read wakes waiting playback");
    }

    internal static void ReentrantDeviceFailure()
    {
        var wave = new StreamingWavePlayerDouble();
        using var output = new WaveOutStreamingAudioOutput(wave, () => 0);
        var failure = new IOException("device disconnected");
        var callbacks = 0;
        using var registration = output.FailureToken.Register(() =>
        {
            callbacks++;
            // A device may report another stop or be retired synchronously by
            // a cancellation observer before the initial stop event returns.
            wave.UnexpectedStop(new ApplicationException("secondary stop"));
            output.Dispose();
            throw new InvalidOperationException("observer failed");
        });
        output.Init(new SilenceProvider(new WaveFormat(48000, 16, 1)));
        output.Play();
        wave.UnexpectedStop(failure);
        output.Dispose();
        wave.UnexpectedStop();
        AssertEqual(1, callbacks, "A second device stop does not recursively notify cancellation");
        try { output.ThrowIfFailed(); }
        catch (IOException error) when (ReferenceEquals(error, failure)) { return; }
        throw new InvalidOperationException("The original device failure must survive reentrant disposal");
    }

    internal static async Task DecoderContractsAsync()
    {
        var mono = new WaveFormat(44100, 16, 1);
        foreach (var invalid in new[] { "unaligned", "depth", "rate", "empty" })
        {
            PcmBlock[] blocks = invalid switch
            {
                "unaligned" => [new(new byte[3], mono)],
                "depth" => [new(new byte[4], new WaveFormat(44100, 8, 1))],
                "rate" => [new(new byte[2], mono), new(new byte[2], new WaveFormat(48000, 16, 1))],
                _ => [new(ReadOnlyMemory<byte>.Empty, mono)],
            };
            var decoder = new ContractDecoder(blocks);
            var output = new StreamingAudioOutputDouble();
            var input = new StreamingAudioInput();
            input.Send([1, 2]);
            input.Complete();
            var activity = new StreamingActivity(new ManualStreamingTimeProvider());
            using var player = new StreamingAudioPlayer(() => output, _ => decoder);
            var operation = player.PlayAsync(input.Chunks, "pcm", () => { }, activity, default);
            AssertEqual(true, await HttpStreamingSuite.FailedAsync(operation) is InvalidDataException,
                "Reject malformed, missing or changing PCM before output starts");
            AssertEqual(0, output.PlayCount, "An invalid first block or format change before prebuffering is never playable");
            AssertEqual((1, 1, 1), (decoder.Disposals, output.StopCount, output.DisposeCount), "Release every resource exactly once");
            AssertEqual(invalid == "rate", activity.FirstPlayablePcm.IsCompletedSuccessfully,
                "Only a valid first block qualifies for the first-PCM milestone");
        }
    }

    private sealed class ContractDecoder(PcmBlock[] blocks) : IStreamingPcmDecoder
    {
        public int Disposals { get; private set; }
        public IEnumerable<PcmBlock> Decode(ReadOnlyMemory<byte> encoded) => blocks;
        public void Complete() { }
        public void Dispose() => Disposals++;
    }
}
