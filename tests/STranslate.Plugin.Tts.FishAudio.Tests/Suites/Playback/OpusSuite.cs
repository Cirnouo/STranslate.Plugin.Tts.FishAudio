using STranslate.Plugin.Tts.FishAudio.Playback;
using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using static TestAssertions;

internal static class OpusSuite
{
    // A 20 ms Opus silence packet. The second encoding uses a code-3 frame
    // with explicit padding, forcing a 255-byte packet across the page edge.
    private static readonly byte[] Silence = [0xf8, 0xff, 0xfe];

    internal static byte[] Fixture()
    {
        var packet = new byte[255];
        new byte[] { 0xfb, 0x41, 250, 0xff, 0xfe }.CopyTo(packet, 0);
        return [.. Head(), .. Tags(),
            .. Page(2, 0, -1, [255], packet),
            .. Page(3, 1, 960, [0], []),
            .. Page(4, 4, 1800, [3], Silence)];
    }

    internal static void ArbitrarySplitsAndTrim()
    {
        var source = Fixture();
        var baseline = Decode(source, source.Length);
        AssertEqual((1800 - 312) * 2, baseline.Length, "Apply pre-skip and EOS granule trim once");
        foreach (var size in new[] { 1, 2, 17, 27, 40, 255, 512 })
            AssertEqual(true, baseline.SequenceEqual(Decode(source, size)), "HTTP splits do not alter decoded samples");

        var continued = new byte[255];
        "OpusTags"u8.CopyTo(continued);
        byte[] stream = [.. Head(), .. Page(1, 0, -1, [255], continued), .. Page(2, 1, 0, [0], []),
            .. Page(3, 4, 1800, [3, 3], [.. Silence, .. Silence])];
        AssertEqual(true, baseline.SequenceEqual(Decode(stream, 5)), "Preserve continued metadata and multiple audio packets per page");
    }

    internal static void RejectMalformedStreams()
    {
        var source = Fixture();
        foreach (var length in new[] { 0, 1, 4, 26, 27, 29, source.Length - 1, source.Length - 31 })
            Reject(source[..length]);
        var corrupt = source.ToArray();
        corrupt[^1] ^= 1;
        Reject(corrupt);
        Reject("RIFF"u8.ToArray());
        Reject([.. source, 0]);
        Reject(Head(2));
        Reject(Head(version: 2));
        Reject([.. Head(), .. Page(1, 0, 0, [8], "OpusTags"u8.ToArray())]);
        Reject([.. Head(), .. Tags(), .. Page(3, 4, 960, [3], Silence)]);
        Reject([.. Head(), .. Tags(), .. Page(2, 4, 960, [3], Silence, 9)]);
        Reject([.. Head(), .. Tags(), .. Page(2, 5, 960, [3], Silence)]);
        Reject([.. Head(), .. Tags(), .. Page(2, 4, 961, [3], Silence)]);
        Reject([.. Head(), .. Tags(), .. Page(2, 4, 100, [3], Silence)]);
        Reject([.. Head(), .. Tags(), .. Page(2, 4, 0, [0], [])]);
        Reject([.. Head(), .. Tags(), .. Page(2, 4, 960, [1], [0xff])]);
        Reject([.. Head(), .. Tags(), .. Page(2, 0, -1, Enumerable.Repeat((byte)255, 255).ToArray(), new byte[65025])]);
        var tags = Head().ToList();
        for (var i = 1; i <= 17; i++)
            tags.AddRange(Page(i, i == 1 ? 0 : 1, -1, Enumerable.Repeat((byte)255, 255).ToArray(), new byte[65025]));
        Reject(tags.ToArray());
    }

    internal static void CommentsAndMultiPacketTrim()
    {
        byte[] comments = [.. "OpusTags"u8, 3, 0, 0, 0, .. "TTS"u8, 2, 0, 0, 0,
            3, 0, 0, 0, .. "a=b"u8, 3, 0, 0, 0, .. "c=d"u8, 0, 0];
        var tags = Page(1, 0, 0, [(byte)comments.Length], comments);
        var audio = Page(2, 0, 960, [3], Silence);
        var last = Page(3, 4, 2600, [3, 3], [.. Silence, .. Silence]);
        // The whole first packet and the first 40 samples of the second are pre-skip.
        // EOS removes another 280 samples from the final packet.
        var stream = Decode([.. Head(preSkip: 1000), .. tags, .. audio, .. last], 9);
        AssertEqual(3200, stream.Length, "Pre-skip can span packets and comments never become audio");

        void RejectTags(byte[] payload) =>
            Reject([.. Head(), .. Page(1, 0, 0, [(byte)payload.Length], payload), .. audio, .. last]);
        RejectTags([.. "OpusHead"u8, .. comments[8..]]);
        RejectTags([.. "OpusTags"u8, 255, 255, 255, 255]);
        RejectTags([.. comments[..^3]]);
        RejectTags([.. comments[..15], 3, 0, 0, 0, .. comments[19..]]);
        Reject([.. Head(), .. Page(1, 0, 1, [(byte)comments.Length], comments), .. audio, .. last]);
        Reject([.. Head(), .. Page(1, 0, 0, [(byte)comments.Length, 3], [.. comments, .. Silence]), .. audio, .. last]);
        Reject([.. Head(), .. tags, .. Page(2, 8, 960, [3], Silence), .. last]);
        Reject([.. Head(), .. tags, .. Page(2, 0, 959, [3], Silence), .. last]);
        Reject([.. Head(), .. tags, .. audio, .. Page(3, 4, 959, [3], Silence)]);
        Reject([.. Head(), .. tags, .. audio, .. Page(3, 4, -1, [255], new byte[255])]);
        Reject([.. Head(), .. tags, .. Page(2, 0, 0, [255], new byte[255]), .. last]);
    }

    internal static void CancelBetweenPackets()
    {
        using var cancel = new CancellationTokenSource();
        using var decoder = new OggOpusDecoder(cancel.Token);
        using var iterator = decoder.Decode(Fixture()).GetEnumerator();
        AssertEqual(true, iterator.MoveNext(), "The first packet yields before processing the entire response");
        cancel.Cancel();
        try { iterator.MoveNext(); }
        catch (OperationCanceledException e) when (e.CancellationToken == cancel.Token) { return; }
        throw new InvalidOperationException("Cancellation must stop packet decoding.");
    }

    internal static void InstalledDecoderLoads()
    {
        // The coverage runner does not package. Keep this isolated load independent
        // of that runner's default context. PackageVerifier checks the actual zip.
        var directory = Directory.CreateTempSubdirectory("Fish Opus ");
        var context = new InstalledContext(directory.FullName);
        try
        {
            var plugin = typeof(OggOpusDecoder).Assembly;
            foreach (var assembly in new[] { plugin, typeof(NAudio.Wave.WaveFormat).Assembly, typeof(Concentus.IOpusDecoder).Assembly })
                File.Copy(assembly.Location, Path.Combine(directory.FullName, Path.GetFileName(assembly.Location)));
            var isolated = context.LoadFromAssemblyName(plugin.GetName());
            var type = isolated.GetType(typeof(OggOpusDecoder).FullName!, true)!;
            using var decoder = (IDisposable)Activator.CreateInstance(type, BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance, null, [CancellationToken.None], null)!;
            var packets = (IEnumerable)type.GetMethod("Decode")!.Invoke(decoder, [new ReadOnlyMemory<byte>(Fixture())])!;
            AssertEqual(2, packets.Cast<object>().Count(), "Installed decoder handles both trimmed packets");
            type.GetMethod("Complete")!.Invoke(decoder, null);
            AssertEqual(true, context.Assemblies.Any(a => a.GetName().Name == "Concentus"), "Load the private codec in the plugin context");
        }
        finally
        {
            context.Unload();
            directory.Delete(recursive: true);
        }
    }

    private sealed class InstalledContext(string path) : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is not ("Concentus" or "NAudio.Core" or "STranslate.Plugin.Tts.FishAudio")) return null;
            using var stream = File.OpenRead(Path.Combine(path, name.Name + ".dll"));
            return LoadFromStream(stream);
        }
    }

    private static byte[] Decode(byte[] bytes, int chunk)
    {
        using var decoder = new OggOpusDecoder();
        using var pcm = new MemoryStream();
        for (var offset = 0; offset < bytes.Length; offset += chunk)
            foreach (var block in decoder.Decode(bytes.AsMemory(offset, Math.Min(chunk, bytes.Length - offset))))
            {
                AssertEqual((48000, 1, 16), (block.Format.SampleRate, block.Format.Channels, block.Format.BitsPerSample),
                    "Ogg Opus yields signed 48 kHz mono PCM");
                pcm.Write(block.Bytes.Span);
            }
        decoder.Complete();
        return pcm.ToArray();
    }

    private static void Reject(byte[] bytes)
    {
        try { Decode(bytes, 1024); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Accepted malformed or incomplete Ogg Opus.");
    }

    private static byte[] Head(byte channels = 1, byte version = 1, ushort preSkip = 312)
    {
        var data = new byte[19];
        "OpusHead"u8.CopyTo(data);
        data[8] = version;
        data[9] = channels;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), preSkip);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), 48000);
        return Page(0, 2, 0, [19], data);
    }

    private static byte[] Tags()
    {
        var data = new byte[16];
        "OpusTags"u8.CopyTo(data);
        return Page(1, 0, 0, [16], data);
    }

    private static byte[] Page(int sequence, int flags, long granule, byte[] lacing, byte[] payload, int serial = 7)
    {
        var page = new byte[27 + lacing.Length + payload.Length];
        "OggS"u8.CopyTo(page);
        page[5] = (byte)flags;
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), granule);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(14), serial);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(18), sequence);
        page[26] = (byte)lacing.Length;
        lacing.CopyTo(page, 27);
        payload.CopyTo(page, 27 + lacing.Length);
        uint crc = 0;
        foreach (var value in page)
        {
            crc ^= (uint)value << 24;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04c11db7 : crc << 1;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), crc);
        return page;
    }
}
