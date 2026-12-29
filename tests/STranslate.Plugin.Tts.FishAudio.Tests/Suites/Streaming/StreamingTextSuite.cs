using System.Text;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using static TestAssertions;

internal static class StreamingTextSuite
{
    internal static Task FirstWindowIsLazyAndCutsOrdinaryLongSentencesAsync()
    {
        var prefix = string.Concat(Enumerable.Repeat("😀", 100));
        var source = new ReadSentinelSource(prefix + new string('x', 100_000), prefix.Length);
        var reader = new StreamingTextReader(source);
        var chunk = reader.ReadNext(100);
        AssertEqual(prefix, chunk.Text, "First unpunctuated prefix must contain exactly 100 Unicode scalars");
        AssertEqual(true, chunk.FlushSafe, "A complete ordinary prefix must be flushable");
        AssertEqual(false, chunk.IsFinal, "The unread tail must remain pending");
        return Task.CompletedTask;
    }

    internal static Task MarkupStaysOrderedAcrossWindowsWithoutDuplicateDirectionsAsync()
    {
        foreach (var text in new[]
        {
            "[" + new string('d', 120) + "]<|speaker:0|><whisper>" + new string('w', 130) + "</whisper> hello.",
            "<|phoneme_start|>" + new string('p', 180) + "<|phoneme_end|> hello.",
            "<emphasis><soft>" + new string('e', 110) + "</soft></emphasis> done.",
            "<fast>a</fast><slow>b</slow><stress>c</stress><forceful>d</forceful>",
            "[whisper] 你好😀。 Another sentence. " + new string('t', 500),
        })
        {
            var reader = new StreamingTextReader(new StringStreamingTextSource(text));
            var chunks = new List<StreamingTextChunk>();
            while (reader.HasRemaining) chunks.Add(reader.ReadNext(chunks.Count == 0 ? 100 : 300));
            AssertEqual(text, string.Concat(chunks.Select(c => c.Text)), "Splitting must preserve exact text and markup order");
            AssertEqual(false, chunks.Any(c => c.Text.Length > 0 && char.IsHighSurrogate(c.Text[^1])), "No chunk may split a surrogate pair");
            if (text.StartsWith('[') && text.Length > 100 && text[99] == 'd')
                AssertEqual(false, chunks[0].FlushSafe, "An unfinished bracket direction must not flush");
            if (text.StartsWith("<|phoneme_start|>", StringComparison.Ordinal))
                AssertEqual(false, chunks[0].FlushSafe, "An unfinished phoneme span must not flush");
        }
        return Task.CompletedTask;
    }

    internal static Task ControlOnlyAndIncompleteInputNeverClaimsReadablePrefixAsync()
    {
        foreach (var text in new[] { " \r\n\t", "[whisper]", "<|speaker:0|>", "<whisper>", "<|phoneme_start|>abc", "[unfinished" })
        {
            var reader = new StreamingTextReader(new StringStreamingTextSource(text));
            var chunk = reader.ReadNext(100);
            AssertEqual(false, chunk.FlushSafe, "Control-only or incomplete text must not promise a physical first word");
            AssertEqual(text, chunk.Text, "Ambiguous input must still pass through unchanged");
            AssertEqual(true, chunk.IsFinal, "Short inputs end directly");
        }
        return Task.CompletedTask;
    }

    internal static Task BoundaryPriorityAndHugeTailDoNotChangeFirstPrefixAsync()
    {
        const string beginning = "First sentence. Second line\nthird word ";
        var text = beginning + new string('x', 1000);
        var shortReader = new StreamingTextReader(new StringStreamingTextSource(text));
        var hugeReader = new StreamingTextReader(new StringStreamingTextSource(text + new string('z', 1_000_000)));
        var chunk = shortReader.ReadNext(100);
        AssertEqual("First sentence.", chunk.Text, "Sentence boundaries take precedence within one bounded window");
        AssertEqual(chunk.Text, hugeReader.ReadNext(100).Text, "An unvisited tail cannot affect first-prefix selection");
        return Task.CompletedTask;
    }

    internal static void ShortTailRespectsSelectedBoundary()
    {
        var prefix = new string('a', 94) + " ";
        foreach (var ending in new[] { "words.", new string('b', 12), new string('b', 10) + "😀", "end!?!", "[aside]" })
        {
            var text = prefix + ending;
            var first = new StreamingTextReader(new StringStreamingTextSource(text)).ReadNext(100);
            AssertEqual(new StreamingTextChunk(text, true, true), first, "A short complete ending stays in the first text event");
        }
        foreach (var ending in new[] { new string('b', 13), new string('b', 11) + "😀", "<soft>", "words[", "words<" })
        {
            var reader = new StreamingTextReader(new StringStreamingTextSource(prefix + ending));
            AssertEqual(new StreamingTextChunk(prefix, true, false), reader.ReadNext(100), "Keep the original safe boundary");
            var tail = reader.ReadNext(300);
            AssertEqual(ending, tail.Text, "Rewind every inspected character exactly once");
            AssertEqual(ending.Length == 13, tail.FlushSafe, "Unclosed markup must not flush");
        }
        const string heading = "Title.";
        var guarded = new ReadSentinelSource(heading + new string('x', 95), 100);
        var firstSentence = new StreamingTextReader(guarded).ReadNext(100);
        AssertEqual(heading, firstSentence.Text, "A single unscanned character can still leave a long selected tail");
        AssertEqual(100, guarded.CharactersRead, "Do not inspect that tail at startup");
    }

    internal static async Task ShortTailStopsBeforePlaybackAsync(int length)
    {
        var socket = new FishAudioSocketDouble();
        var player = new StreamingSessionSuite.SessionPlayerDouble { HoldStart = true };
        var input = new string('a', 94) + " " + new string('b', length - 96) + ".";
        using var session = new NativeStreamingTtsSession(_ => socket, () => player);
        var operation = session.PlayAsync(new SynthesisRequest(new()), input, CancellationToken.None);
        try
        {
            AssertEqual("start,text,flush,stop", string.Join(",", socket.Sent.Select(m => m.GetProperty("event").GetString())),
                "Send a single text and flush through stop before any audio is available");
            AssertEqual(input, socket.Sent.ElementAt(1).GetProperty("text").GetString(), "Preserve the complete original input");
            socket.QueueAudio([1, 2]);
            socket.QueueFinish();
            player.AllowStart.TrySetResult();
            await operation.WaitAsync(RegressionExecution.Timeout);
        }
        finally
        {
            if (!operation.IsCompleted)
            {
                session.Dispose();
                try { await operation; } catch (OperationCanceledException) { }
            }
        }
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
