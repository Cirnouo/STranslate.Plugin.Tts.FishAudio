using NAudio.Wave;
using STranslate.Plugin.Tts.FishAudio.Playback;
using static TestAssertions;

internal static class Mp3BoundarySuite
{
    // Let the production frame reader parse the header. No platform codec or
    // device is required to test the stream's lifetime and frame boundaries.
    private static byte[] Frame(byte version, byte rate, int length, bool mono = false)
    {
        var bytes = new byte[length];
        bytes[0] = 0xff;
        bytes[1] = version;
        bytes[2] = rate;
        bytes[3] = mono ? (byte)0xc0 : (byte)0;
        return bytes;
    }

    internal static void MetadataAndTail()
    {
        var codec = new StreamingMp3FrameDecoderDouble();
        using var decoder = new IncrementalMp3Decoder(_ => codec);
        byte[] id3 = [.. "ID3"u8, 4, 0, 0x10, 0, 0, 0, 3, 0, 0, 0,
            .. "3DI"u8, 4, 0, 0x10, 0, 0, 0, 3];
        byte[] tail = [.. "TAG"u8, .. new byte[125]];
        var frame = Frame(0xfb, 0x90, 417);
        var padded = Frame(0xfb, 0x92, 418);
        byte[] stream = [.. id3, .. frame, .. padded, .. tail];
        var decoded = stream.Chunk(7).SelectMany(bytes => decoder.Decode(bytes)).ToArray();
        decoder.Complete();
        AssertEqual(2, codec.Calls, "ID3v2.4 footer and ID3v1 tag must never reach the decompressor");
        AssertSequenceEqual([1, 0, 1, 0, 2, 0, 2, 0], decoded.SelectMany(block => block.Bytes.ToArray()).ToArray(),
            "The complete padded frame survives a split tag at the end");
        Reject<InvalidOperationException>(() => decoder.Decode(frame).ToArray(), "The final tag seals this stream");
        decoder.Dispose();
        decoder.Dispose();
        AssertEqual(1, codec.DisposeCount, "One decompressor owns both frames and retires once");
        Reject<ObjectDisposedException>(decoder.Complete, "A retired decoder cannot complete a later stream");

        RejectStream([.. id3, .. frame, .. tail, 0], 1);
        RejectStream([.. frame, .. tail[..^1]], 1);
        RejectStream([.. frame, .. "TAG"u8], 1);
        RejectStream([.. id3[..^1]], 0);
        RejectStream([.. "ID3"u8, 1, 0, 0, 0, 0, 0, 0, .. frame], 0);
        RejectStream([.. "ID3"u8, 5, 0, 0, 0, 0, 0, 0, .. frame], 0);
        RejectStream([.. "ID3"u8, 3, 0, 0, 0, 0, 0, 128, .. frame], 0);
    }

    internal static void FrameContinuity()
    {
        // MPEG-2 and 2.5 use 72 instead of 144 and a separate bitrate table.
        foreach (var (version, samples, length) in new[] { ((byte)0xf3, 22050, 208), ((byte)0xe3, 11025, 417) })
        {
            var codec = new StreamingMp3FrameDecoderDouble { FrameBytes = 0 };
            WaveFormat? input = null;
            using var decoder = new IncrementalMp3Decoder(format => { input = format; return codec; });
            var frame = Frame(version, 0x80, length, mono: true);
            AssertEqual(0, decoder.Decode(frame).Count(), "A codec may consume a complete frame before producing PCM");
            AssertEqual((samples, 1), (input!.SampleRate, input.Channels), "Use actual decoded header values for a mono stream");
            codec.FrameBytes = 4;
            var block = decoder.Decode(frame).Single();
            decoder.Complete();
            AssertSequenceEqual([2, 0, 2, 0], block.Bytes.ToArray(), "A delayed decoder keeps its frame history");
            AssertEnumerableEqual(new[] { 64000, 64000 }, codec.BitRates, "Both low-rate frames consumed in order");
        }

        var first = Frame(0xfb, 0x90, 417);
        RejectStream([.. first, .. Frame(0xfb, 0x90, 417, mono: true)], 1);
        RejectStream([.. first, .. Frame(0xfb, 0x94, 384)], 1);
        foreach (var (version, rate) in new[] { (0xdb, 0x90), (0xeb, 0x90), (0xfd, 0x90), (0xfb, 0), (0xfb, 0xf0), (0xfb, 0x9c) })
            RejectStream([.. first, 0xff, (byte)version, (byte)rate, 0], 1);
        foreach (var bytes in new[] { -1, 65540, 2 })
            RejectStream(first, 1, bytes);
    }

    private static void RejectStream(byte[] data, int completeFrames, int decodedLength = 4)
    {
        var codec = new StreamingMp3FrameDecoderDouble { FrameBytes = decodedLength };
        using (var decoder = new IncrementalMp3Decoder(_ => codec))
        {
            Reject<InvalidDataException>(() =>
            {
                foreach (var chunk in data.Chunk(11)) _ = decoder.Decode(chunk).ToArray();
                decoder.Complete();
            }, "Only complete frames with valid aligned output may succeed");
            AssertEqual(completeFrames, codec.Calls, "Never pass a partial or incompatible next frame to the codec");
        }
        AssertEqual(completeFrames == 0 ? 0 : 1, codec.DisposeCount, "Retire only the acquired decompressor");
    }

    private static void Reject<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException(message);
    }
}
