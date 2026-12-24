using static TestAssertions;

internal static class PlaybackInputSuite
{
    internal static void ShortTruncation(int size) => ExpectAssertion(new byte[size]);

    internal static async Task ShortBackpressureAsync(int size)
    {
        try { await StreamingPlaybackSuite.StopsDecodingLargeMp3EventAtPcmBackpressureAsync(new byte[size]); }
        catch (InvalidOperationException error) when (IsAssertion(error)) { return; }
        throw new InvalidOperationException("Expected the missing MPEG header assertion");
    }

    internal static void HeaderOnly() => ExpectAssertion([0xff, 0xfb, 0x90, 0x00]);
    internal static void SingleFrame() => ExpectAssertion(Frame());

    internal static void MetadataTail()
    {
        var tag = new byte[128];
        "TAG"u8.CopyTo(tag);
        ExpectAssertion([.. Frame(), .. Frame(), .. tag]);
    }

    internal static void WholeAndCut() =>
        StreamingPlaybackSuite.Mp3RejectsTruncatedFinalFrame([.. Frame(), .. Frame()]);

    internal static void InvalidHeader()
    {
        try { StreamingPlaybackSuite.Mp3RejectsTruncatedFinalFrame(new byte[4]); }
        catch (InvalidDataException error) when (!IsAssertion(error)) { return; }
        throw new InvalidOperationException("Preserve the unexpected decoder error");
    }

    private static void ExpectAssertion(byte[] bytes)
    {
        try { StreamingPlaybackSuite.Mp3RejectsTruncatedFinalFrame(bytes); }
        catch (InvalidOperationException error) when (IsAssertion(error)) { return; }
        throw new InvalidOperationException("Expected an explicit truncation prerequisite");
    }

    // MPEG-1 Layer III, 128 kbps, 44.1 kHz, no padding. The double only reads framing.
    private static byte[] Frame()
    {
        var bytes = new byte[417];
        bytes[0] = 0xff;
        bytes[1] = 0xfb;
        bytes[2] = 0x90;
        return bytes;
    }
}
