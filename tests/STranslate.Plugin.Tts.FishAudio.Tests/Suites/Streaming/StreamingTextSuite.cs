using STranslate.Plugin.Tts.FishAudio.Streaming;

internal static class StreamingTextSuite
{
    internal static void MarkupAndScalarBoundaries()
    {
        var longTag = "<" + new string('q', 35) + ">";
        var input = "One[low [b] up]" + longTag + "two<|phoneme_start|>skip<|phoneme_end|>three";
        var sample = StreamingTextReader.ReadLanguageSample(new StringStreamingTextSource(input));
        TestAssertions.AssertEqual("One two three", sample, "Nested directions, long tags and phonemes separate adjacent words");
        var prefix = new string('a', 99) + "🎧";
        var limited = new ReadSentinelSource(prefix + "[ignored]", prefix.Length);
        TestAssertions.AssertEqual(prefix, StreamingTextReader.ReadLanguageSample(limited), "Detection stops after a complete final scalar");
        TestAssertions.AssertEqual(TextLanguage.Unknown, TextLanguage.Detect(new StringStreamingTextSource("\ud800")),
            "An isolated surrogate provides no language evidence");
        var text = new string('x', SynthesisRequest.MaximumTextBytes - 1) + "🎧界";
        TestAssertions.AssertEqual((long)SynthesisRequest.MaximumTextBytes + 6, SynthesisRequest.TextBytes(text),
            "The UTF-8 guard counts a surrogate pair spanning its internal window only once");
    }

    internal sealed class ReadSentinelSource(string text, int permittedCharacters) : IStreamingTextSource
    {
        internal int PermittedCharacters { get; set; } = permittedCharacters;
        internal int CharactersRead { get; private set; }
        public int Length => text.Length;
        public char this[int index]
        {
            get
            {
                if (index >= PermittedCharacters) throw new InvalidOperationException("Unread tail was enumerated before playback began.");
                CharactersRead++;
                return text[index];
            }
        }
    }
}
