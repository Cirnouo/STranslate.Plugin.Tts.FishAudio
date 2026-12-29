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

internal readonly record struct StreamingTextChunk(string Text, bool FlushSafe, bool IsFinal);

internal sealed class StreamingTextReader(IStreamingTextSource source)
{
    internal const int FirstWindowScalars = 100;
    private const int ShortTailCodeUnits = 12;
    private int _position;
    private readonly MarkupState _markup = new();
    private bool _readable;
    internal bool HasRemaining => _position < source.Length;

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

    internal StreamingTextChunk ReadNext(int target)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(target, 1);
        var firstWindow = _position == 0 && target == FirstWindowScalars;
        var text = new StringBuilder(target * 2);
        var sentence = 0;
        var newline = 0;
        var word = 0;
        var safe = 0;
        for (var scalars = 0; scalars < target && HasRemaining; scalars++)
        {
            var rune = ReadScalar(source, ref _position, text);

            if (_markup.Accept(rune) && !Rune.IsWhiteSpace(rune) && !Rune.IsPunctuation(rune) && !Rune.IsControl(rune))
                _readable = true;
            if (!_markup.IsSafe || !_readable) continue;
            safe = text.Length;
            if (rune.Value is '.' or '!' or '?' or '。' or '！' or '？') sentence = safe;
            else if (rune.Value is '\r' or '\n') newline = safe;
            else if (Rune.IsWhiteSpace(rune)) word = safe;
        }

        // Finished short input can stop immediately, including ambiguous/unclosed markup.
        // Prefer a natural boundary inside the bounded window.
        var chosen = !HasRemaining ? text.Length : sentence != 0 ? sentence : newline != 0 ? newline : word != 0 ? word : safe;
        if (chosen == 0) return new(text.ToString(), false, !HasRemaining);
        var flushSafe = chosen <= safe && _readable;
        // Measure from the chosen cut, which may be well before the scan cursor.
        // Only a short, complete ending can bypass the wait for playback.
        if (firstWindow && HasRemaining && flushSafe && source.Length - chosen <= ShortTailCodeUnits)
        {
            while (HasRemaining) _markup.Accept(ReadScalar(source, ref _position, text));
            if (_markup.IsSafe) chosen = text.Length;
            // Otherwise rewind to the original safe boundary below.
        }
        if (chosen < text.Length)
        {
            _position -= text.Length - chosen;
            _markup.Reset(); // Every selectable boundary has all recognized spans closed.
        }
        if (flushSafe) _readable = false;
        return new(text.ToString(0, chosen), flushSafe, !HasRemaining);
    }

    private sealed class MarkupState
    {
        private static readonly string[] PairedTags = ["whisper", "emphasis", "soft", "fast", "slow", "stress", "forceful"];
        private readonly int[] _depth = new int[PairedTags.Length];
        private readonly StringBuilder _token = new(32);
        private int _phonemeDepth;
        private int _directionDepth;
        private bool _inToken;
        private bool _longToken;
        internal bool InPhoneme => _phonemeDepth != 0;
        internal bool IsSafe => !_inToken && _directionDepth == 0 && _phonemeDepth == 0 && !_depth.Any(d => d != 0);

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
            else
            {
                for (var i = 0; i < PairedTags.Length; i++)
                {
                    if (token == PairedTags[i]) { _depth[i]++; return; }
                    if (token == "/" + PairedTags[i]) { _depth[i] = Math.Max(0, _depth[i] - 1); return; }
                }
            }
            // Speaker tags are atomic. Unknown tags (including experimental language tags)
            // stay byte-for-byte unchanged; only their angle-delimited token is protected.
            // The protocol gives no escaping/nesting grammar. We conservatively hold flush
            // across recognized open spans, bracket directions and incomplete '<' tokens.
            // Token recognition uses 32 UTF-16 units of state, never a whole-tag allocation.
        }

        internal void Reset()
        {
            Array.Clear(_depth);
            _phonemeDepth = _directionDepth = 0;
            _inToken = _longToken = false;
            _token.Clear();
        }
    }
}
