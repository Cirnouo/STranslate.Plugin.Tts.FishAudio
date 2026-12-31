using System.Text;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal interface IStreamingTextSource
{
    int Length { get; }
    char this[int index] { get; }
}

internal sealed class StringStreamingTextSource(string text) : IStreamingTextSource
{
    public int Length => text.Length;
    public char this[int index] => text[index];
}

internal static class StreamingTextReader
{
    private const int FirstWindowScalars = 100;

    // Detection includes the whole first window, even after a short heading.
    // Directions and tags consume the same budget as speech and never extend it.
    internal static string ReadLanguageSample(IStreamingTextSource source)
    {
        var text = new StringBuilder(FirstWindowScalars);
        var markup = new MarkupState();
        var hasLetter = false;
        var position = 0;
        for (var i = 0; i < FirstWindowScalars && position < source.Length; i++)
        {
            var start = text.Length;
            var rune = ReadScalar(source, ref position, text);
            if (!markup.Accept(rune) || markup.InPhoneme)
            {
                // Discard only the detection copy. Keep adjacent words separated.
                text.Length = start;
                if (start > 0 && !char.IsWhiteSpace(text[start - 1])) text.Append(' ');
                continue;
            }
            hasLetter |= Rune.IsLetter(rune);
        }
        return hasLetter ? text.ToString() : "";
    }

    private static Rune ReadScalar(IStreamingTextSource source, ref int position, StringBuilder text)
    {
        var c = source[position++];
        text.Append(c);
        if (char.IsHighSurrogate(c) && position < source.Length && char.IsLowSurrogate(source[position]))
        {
            var low = source[position++];
            text.Append(low);
            return new Rune(c, low);
        }
        return char.IsSurrogate(c) ? Rune.ReplacementChar : new Rune(c);
    }

    private sealed class MarkupState
    {
        private readonly StringBuilder _token = new(32);
        private int _phonemeDepth;
        private int _directionDepth;
        private bool _inToken;
        private bool _longToken;
        internal bool InPhoneme => _phonemeDepth != 0;
        internal bool Accept(Rune rune)
        {
            var c = rune.Value;
            if (_inToken)
            {
                if (c == '>')
                {
                    _inToken = false;
                    if (!_longToken) ApplyToken(_token.ToString());
                    _token.Clear();
                    _longToken = false;
                }
                else if (_token.Length + rune.Utf16SequenceLength <= 32) _token.Append(rune.ToString());
                else _longToken = true;
                return false;
            }
            if (_directionDepth != 0)
            {
                if (c == '[') _directionDepth++;
                else if (c == ']') _directionDepth--;
                return false;
            }
            if (c == '<') { _inToken = true; return false; }
            if (c == '[') { _directionDepth = 1; return false; }
            return true;
        }

        private void ApplyToken(string token)
        {
            if (token == "|phoneme_start|") _phonemeDepth++;
            else if (token == "|phoneme_end|") _phonemeDepth = Math.Max(0, _phonemeDepth - 1);
        }
    }
}
