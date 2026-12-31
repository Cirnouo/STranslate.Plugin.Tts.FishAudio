using Concentus;
using NAudio.Wave;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;

namespace STranslate.Plugin.Tts.FishAudio.Playback;

// One Ogg logical stream, mapping family 0. HTTP reads can end inside
// any header, lacing table or packet. Never interpret unknown bytes as PCM.
internal sealed class OggOpusDecoder(CancellationToken cancellationToken = default) : IStreamingPcmDecoder
{
    private const int HeaderBytes = 27;
    private const int MaximumPacket = 61_440;
    private const int MaximumTags = 1024 * 1024;
    private const int MaximumSamples = 5760; // 120 ms at 48 kHz
    private static readonly WaveFormat Output = new(48000, 16, 1);
    private static readonly uint[] Checksums = BuildChecksums();

    private readonly byte[] _page = new byte[HeaderBytes + 255 + 255 * 255];
    private byte[] _packet = new byte[256];
    private int _pageBytes;
    private int _pageSize;
    private int _packetBytes;
    private uint _serial;
    private uint _sequence;
    private int _headers;
    private int _preSkip;
    private long _decoded;
    private long? _tailTrim;

    internal (int Headers, long Decoded, int PreSkip, long? TailTrim) Progress =>
        (_headers, _decoded, _preSkip, _tailTrim);
    private bool _ended;
    private bool _disposed;
    private IOpusDecoder? _decoder;

    public IEnumerable<PcmBlock> Decode(ReadOnlyMemory<byte> encoded)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (!encoded.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_ended) throw new InvalidDataException("Unexpected bytes after Ogg end of stream.");
            if (_pageBytes < HeaderBytes)
            {
                Append(ref encoded, HeaderBytes);
                if (_pageBytes >= 4 && !_page.AsSpan(0, 4).SequenceEqual("OggS"u8))
                    throw new InvalidDataException("Expected an Ogg Opus stream.");
                if (_pageBytes < HeaderBytes) yield break;
                if (_page[4] != 0 || (_page[5] & ~7) != 0 || _page[26] == 0)
                    throw new InvalidDataException("Unsupported Ogg page header.");
            }
            if (_pageSize == 0)
            {
                var tableEnd = HeaderBytes + _page[26];
                Append(ref encoded, tableEnd);
                if (_pageBytes < tableEnd) yield break;
                _pageSize = tableEnd;
                for (var i = HeaderBytes; i < tableEnd; i++) _pageSize += _page[i];
            }
            Append(ref encoded, _pageSize);
            if (_pageBytes < _pageSize) yield break;
            ValidatePage();
            foreach (var block in ReadPackets()) yield return block;
            _pageBytes = _pageSize = 0;
        }
    }

    private void Append(ref ReadOnlyMemory<byte> input, int target)
    {
        var take = Math.Min(input.Length, target - _pageBytes);
        input.Span[..take].CopyTo(_page.AsSpan(_pageBytes));
        input = input[take..];
        _pageBytes += take;
    }

    private void ValidatePage()
    {
        var expected = BinaryPrimitives.ReadUInt32LittleEndian(_page.AsSpan(22));
        _page.AsSpan(22, 4).Clear();
        uint checksum = 0;
        for (var i = 0; i < _pageSize; i++)
            checksum = (checksum << 8) ^ Checksums[(checksum >> 24) ^ _page[i]];
        if (checksum != expected) throw new InvalidDataException("Invalid Ogg checksum.");

        var serial = BinaryPrimitives.ReadUInt32LittleEndian(_page.AsSpan(14));
        var sequence = BinaryPrimitives.ReadUInt32LittleEndian(_page.AsSpan(18));
        var continuation = (_page[5] & 1) != 0;
        var beginning = (_page[5] & 2) != 0;
        var ending = (_page[5] & 4) != 0;
        if (_headers == 0) _serial = serial;
        if (_serial != serial || sequence != _sequence++ || beginning != (_headers == 0)
            || continuation != (_packetBytes > 0) || (ending && _headers < 2))
            throw new InvalidDataException("Inconsistent Ogg stream or page sequence.");
        _ended = ending;
    }

    private IEnumerable<PcmBlock> ReadPackets()
    {
        var segments = _page[26];
        var offset = HeaderBytes + segments;
        var granule = BinaryPrimitives.ReadInt64LittleEndian(_page.AsSpan(6));
        var completed = false;
        var headerPage = _headers < 2;
        var previous = _decoded;
        for (var index = 0; index < segments; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = _page[HeaderBytes + index];
            var limit = _headers switch { 0 => 19, 1 => MaximumTags, _ => MaximumPacket };
            if (size > limit - _packetBytes) throw new InvalidDataException("Ogg packet exceeds its size limit.");
            if (_packetBytes + size > _packet.Length)
                Array.Resize(ref _packet, Math.Min(limit, Math.Max(_packet.Length * 2, _packetBytes + size)));
            _page.AsSpan(offset, size).CopyTo(_packet.AsSpan(_packetBytes));
            _packetBytes += size;
            offset += size;
            if (size == 255) continue;
            if (_packetBytes == 0) throw new InvalidDataException("Empty Opus packet.");
            completed = true;
            if (headerPage)
            {
                if (index != segments - 1 || granule != 0)
                    throw new InvalidDataException("Invalid Opus header page.");
                ReadHeader(_packet.AsSpan(0, _packetBytes));
                _headers++;
            }
            else
            {
                var block = DecodeAudio(granule);
                if (!block.Bytes.IsEmpty) yield return block;
            }
            _packetBytes = 0;
        }
        if (!completed && (granule != -1 || _ended || _headers == 0))
            throw new InvalidDataException("Invalid unfinished Ogg packet.");
        if (!headerPage && completed && (_ended
            ? _packetBytes != 0 || granule < previous || granule > _decoded || granule <= _preSkip
            : granule != _decoded))
            throw new InvalidDataException("Inconsistent Opus sample position.");
        if (_ended) _tailTrim = _decoded - granule;
    }

    private void ReadHeader(ReadOnlySpan<byte> data)
    {
        if (_headers == 0)
        {
            if (data.Length != 19 || !data.StartsWith("OpusHead"u8) || data[8] != 1 || data[9] != 1 || data[18] != 0)
                throw new InvalidDataException("Expected mono Ogg Opus with channel mapping 0.");
            _preSkip = BinaryPrimitives.ReadUInt16LittleEndian(data[10..]);
            // The original input rate is informational. Opus positions always
            // count 48 kHz samples. Keep the private decoder fully managed.
            OpusCodecFactory.AttemptToUseNativeLibrary = false;
            _decoder = OpusCodecFactory.CreateDecoder(48000, 1);
            _decoder.Gain = BinaryPrimitives.ReadInt16LittleEndian(data[16..]);
            return;
        }

        if (!data.StartsWith("OpusTags"u8)) throw new InvalidDataException("Missing Opus comment header.");
        data = data[8..];
        SkipComment(ref data);
        var count = ReadLength(ref data);
        for (var i = 0; i < count; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            SkipComment(ref data);
        }
        // The comment header can contain optional trailing binary data.
    }

    private static void SkipComment(ref ReadOnlySpan<byte> data)
    {
        var size = ReadLength(ref data);
        if (size > data.Length) throw new InvalidDataException("Truncated Opus comment.");
        data = data[size..];
    }

    private static int ReadLength(ref ReadOnlySpan<byte> data)
    {
        if (!BinaryPrimitives.TryReadInt32LittleEndian(data, out var value) || value < 0)
            throw new InvalidDataException("Invalid Opus comment length.");
        data = data[4..];
        return value;
    }

    private PcmBlock DecodeAudio(long granule)
    {
        var samples = new short[MaximumSamples];
        int count;
        try { count = _decoder!.Decode(_packet.AsSpan(0, _packetBytes), samples.AsSpan(), MaximumSamples, false); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw new InvalidDataException("Invalid Opus audio packet.", error);
        }
        if (count is <= 0 or > MaximumSamples) throw new InvalidDataException("Invalid Opus frame duration.");
        var start = _decoded;
        _decoded = checked(start + count);
        var first = Math.Max(start, _preSkip);
        var end = _ended ? Math.Min(granule, _decoded) : _decoded;
        if (end <= first) return default;
        var kept = samples.AsSpan((int)(first - start), (int)(end - first));
        return new PcmBlock(MemoryMarshal.AsBytes(kept).ToArray(), Output);
    }

    public void Complete()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_ended || _pageBytes != 0 || _packetBytes != 0 || _decoded <= _preSkip)
            throw new InvalidDataException("Truncated or empty Ogg Opus stream.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _decoder?.Dispose();
    }

    private static uint[] BuildChecksums()
    {
        var table = new uint[256];
        for (var i = 0; i < table.Length; i++)
        {
            var value = (uint)i << 24;
            for (var bit = 0; bit < 8; bit++)
                value = (value << 1) ^ ((value & 0x80000000) == 0 ? 0u : 0x04c11db7u);
            table[i] = value;
        }
        return table;
    }
}
