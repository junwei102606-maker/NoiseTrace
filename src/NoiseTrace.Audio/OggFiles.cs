using System.Buffers.Binary;
using Concentus;
using NVorbis;

namespace NoiseTrace.Audio;

/// <summary>
/// Ogg files with Vorbis or Opus sound, as many messengers and recording apps write them. Windows does not open the Ogg
/// container for desktop programs, so two small managed decoders do the work.
/// </summary>
public static class OggFiles
{
    /// <summary>The four bytes every Ogg file starts with.</summary>
    public static ReadOnlySpan<byte> Signature => "OggS"u8;

    /// <exception cref="MediaFileException">The file is damaged or holds something else than Vorbis or Opus.</exception>
    public static IMediaFileReader Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
        try
        {
            var first = new OggPackets(stream).Next() ?? throw new MediaFileException(MediaFileProblem.Damaged, "The first Ogg packet is incomplete.");
            if (first.AsSpan().StartsWith("OpusHead"u8)) return new OpusFileReader(stream);
            if (first.AsSpan().StartsWith("\u0001vorbis"u8)) return new VorbisFileReader(stream);
            throw new MediaFileException(MediaFileProblem.UnknownFormat, "The Ogg file contains neither Vorbis nor Opus sound.");
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}

/// <summary>Splits an Ogg file into the packets of its first logical stream (RFC 3533). Checksums are not verified.</summary>
internal sealed class OggPackets(Stream stream)
{
    private readonly byte[] _header = new byte[27];
    private readonly Queue<byte[]> _packets = new();
    private readonly MemoryStream _partial = new();
    private uint? _serial;

    /// <summary>End position of the stream in samples, known once its last page was read; -1 before.</summary>
    public long EndGranule { get; private set; } = -1;
    /// <summary>True when the file broke off instead of ending with a page marked as the last one.</summary>
    public bool IsCut { get; private set; }

    /// <summary>The next packet, or null at the end.</summary>
    public byte[]? Next()
    {
        while (_packets.Count == 0)
            if (EndGranule >= 0 || IsCut || !ReadPage()) return null;
        return _packets.Dequeue();
    }

    private bool ReadPage()
    {
        if (stream.ReadAtLeast(_header, _header.Length, throwOnEndOfStream: false) < _header.Length || !_header.AsSpan().StartsWith(OggFiles.Signature)) return !(IsCut = true);
        var lacing = new byte[_header[26]];
        if (stream.ReadAtLeast(lacing, lacing.Length, throwOnEndOfStream: false) < lacing.Length) return !(IsCut = true);
        var body = new byte[lacing.Sum(b => b)];
        if (stream.ReadAtLeast(body, body.Length, throwOnEndOfStream: false) < body.Length) return !(IsCut = true);

        var serial = BinaryPrimitives.ReadUInt32LittleEndian(_header.AsSpan(14));
        if ((_serial ??= serial) != serial) return true; // another stream, for example the picture of a video
        var position = 0;
        foreach (var length in lacing)
        {
            _partial.Write(body, position, length);
            position += length;
            if (length == 255) continue; // the packet goes on, perhaps on the next page
            _packets.Enqueue(_partial.ToArray());
            _partial.SetLength(0);
        }
        if ((_header[5] & 4) != 0) EndGranule = Math.Max(0, BinaryPrimitives.ReadInt64LittleEndian(_header.AsSpan(6)));
        return true;
    }

    /// <summary>
    /// Position of the last page of the file in samples, or -1, and whether that page is marked as the end. Leaves the stream
    /// anywhere.
    /// </summary>
    public static (long Granule, bool IsEnd) LastPage(Stream stream)
    {
        var tail = new byte[Math.Min(stream.Length, 1 << 17)];
        stream.Position = stream.Length - tail.Length;
        stream.ReadExactly(tail);
        var at = tail.AsSpan().LastIndexOf(OggFiles.Signature);
        return at < 0 || at + 14 > tail.Length ? (-1, false) : (BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(at + 6)), (tail[at + 5] & 4) != 0);
    }
}

/// <summary>Opus in Ogg (RFC 7845), mono or stereo. Opus always decodes to 48 kHz.</summary>
internal sealed class OpusFileReader : IMediaFileReader
{
    private const int Rate = 48000;
    private const int LongestPacket = Rate * 120 / 1000;

    private readonly Stream _stream;
    private readonly OggPackets _packets;
    private readonly IOpusDecoder _decoder;
    private readonly float[] _samples;
    private readonly float _gain;
    private readonly int _preSkip;
    private int _skip;
    private int _position;
    private int _count;
    private long _frames;

    static OpusFileReader() => OpusCodecFactory.AttemptToUseNativeLibrary = false; // never load a libopus that happens to lie around

    public OpusFileReader(Stream stream)
    {
        _stream = stream;
        var last = OggPackets.LastPage(stream).Granule;
        stream.Position = 0;
        _packets = new OggPackets(stream);
        var head = _packets.Next();
        if (head is not { Length: >= 19 } || _packets.Next() is null) throw new MediaFileException(MediaFileProblem.Damaged, "The Opus header is incomplete.");
        int channels = head[9], family = head[18];
        if (family != 0 || channels is < 1 or > 2) throw new MediaFileException(MediaFileProblem.UnknownFormat, $"Opus with {channels} channels (mapping {family}) is not supported.");
        _preSkip = _skip = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(10));
        _gain = MathF.Pow(10, BinaryPrimitives.ReadInt16LittleEndian(head.AsSpan(16)) / (20f * 256));
        _decoder = OpusCodecFactory.CreateDecoder(Rate, channels);
        _samples = new float[LongestPacket * channels];
        var seconds = last > _preSkip ? (last - _preSkip) / (double)Rate : double.NaN;
        Info = new MediaFileInfo
        {
            Codec = "Opus", IsLossy = true, SampleRate = Rate, Channels = channels, DurationSeconds = seconds,
            KilobitsPerSecond = seconds > 0 ? (int)Math.Round(stream.Length * 8 / seconds / 1000) : 0,
        };
    }

    public MediaFileInfo Info { get; }
    public bool EndedEarly { get; private set; }

    public int Read(Span<float> interleaved)
    {
        var channels = Info.Channels;
        var wanted = interleaved.Length / channels * channels;
        var total = 0;
        while (total < wanted)
        {
            if (_position == _count && !Fill()) break;
            var n = Math.Min(wanted - total, _count - _position);
            for (var i = 0; i < n; i++) interleaved[total + i] = _samples[_position + i] * _gain;
            _position += n;
            total += n;
        }
        return total / channels;
    }

    private bool Fill()
    {
        _position = _count = 0;
        while (_count == 0)
        {
            if (EndedEarly || _packets.Next() is not { } packet)
            {
                EndedEarly |= _packets.IsCut;
                return false;
            }
            int frames;
            try
            {
                frames = _decoder.Decode(packet, _samples, LongestPacket, false);
            }
            catch (OpusException)
            {
                EndedEarly = true;
                return false;
            }
            var skipped = Math.Min(_skip, frames); // the decoder needs a moment before its output is valid
            _skip -= skipped;
            var usable = frames - skipped;
            if (_packets.EndGranule >= 0) usable = (int)Math.Clamp(_packets.EndGranule - _preSkip - _frames, 0, usable); // the last packet is padded
            _frames += usable;
            _position = skipped * Info.Channels;
            _count = _position + usable * Info.Channels;
            if (usable == 0) _position = _count = 0;
        }
        return true;
    }

    public void Dispose()
    {
        _decoder.Dispose();
        _stream.Dispose();
    }
}

/// <summary>Vorbis in Ogg.</summary>
internal sealed class VorbisFileReader : IMediaFileReader
{
    private readonly VorbisReader _reader;
    private readonly bool _isComplete;

    public VorbisFileReader(Stream stream)
    {
        _isComplete = OggPackets.LastPage(stream).IsEnd;
        stream.Position = 0;
        try
        {
            _reader = new VorbisReader(stream, closeOnDispose: true) { ClipSamples = false };
            var seconds = _reader.TotalTime.TotalSeconds;
            Info = new MediaFileInfo
            {
                Codec = "Vorbis", IsLossy = true, SampleRate = _reader.SampleRate, Channels = _reader.Channels, DurationSeconds = seconds > 0 ? seconds : double.NaN,
                KilobitsPerSecond = seconds > 0 ? (int)Math.Round(stream.Length * 8 / seconds / 1000) : 0,
            };
        }
        catch (Exception e) when (e is not (OutOfMemoryException or IOException))
        {
            _reader?.Dispose();
            throw new MediaFileException(MediaFileProblem.Damaged, e.Message, e);
        }
    }

    public MediaFileInfo Info { get; }
    public bool EndedEarly { get; private set; }

    public int Read(Span<float> interleaved)
    {
        if (EndedEarly) return 0;
        var frames = 0;
        try
        {
            frames = _reader.ReadSamples(interleaved[..(interleaved.Length / Info.Channels * Info.Channels)]) / Info.Channels;
        }
        catch (Exception e) when (e is not (OutOfMemoryException or IOException))
        {
            EndedEarly = true; // the decoder reports damaged data in several ways
        }
        if (frames == 0 && !_isComplete) EndedEarly = true;
        return frames;
    }

    public void Dispose() => _reader.Dispose();
}
