using STranslate.Plugin.Tts.FishAudio.Streaming;

internal static class StreamingTextSuite
{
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
