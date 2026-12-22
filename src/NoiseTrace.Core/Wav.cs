using System.Buffers.Binary;
using System.Text;

namespace NoiseTrace.Core.Audio;

/// <summary>
/// Streaming mono WAV writer. The RIFF sizes are rewritten on every <see cref="Flush"/>, so a file left behind by a
/// crash is still a valid WAV up to the last flush. Files are limited to 4 GiB (plain RIFF).
/// Not thread-safe: use from one thread.
/// </summary>
public sealed class WavWriter : IDisposable
{
    private const int HeaderSize = 44;
    private const long MaxDataBytes = uint.MaxValue - HeaderSize - 8L;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly int _bytesPerSample;
    private readonly bool _float;
    private readonly byte[] _scratch = new byte[1 << 16];
    private long _dataBytes;
    private bool _disposed;

    /// <param name="stream">Seekable, writable stream.</param>
    /// <param name="sampleRate">Samples per second.</param>
    /// <param name="bitsPerSample">16 or 24 (integer PCM), or 32 (IEEE float).</param>
    /// <param name="leaveOpen">Leave the stream open on dispose.</param>
    public WavWriter(Stream stream, int sampleRate, int bitsPerSample = 16, bool leaveOpen = false)
    {
        if (!stream.CanSeek || !stream.CanWrite) throw new ArgumentException("Stream must be seekable and writable.", nameof(stream));
        if (bitsPerSample is not (16 or 24 or 32)) throw new ArgumentOutOfRangeException(nameof(bitsPerSample));
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        _stream = stream;
        _leaveOpen = leaveOpen;
        SampleRate = sampleRate;
        BitsPerSample = bitsPerSample;
        _bytesPerSample = bitsPerSample / 8;
        _float = bitsPerSample == 32;
        WriteHeader();
    }

    public WavWriter(string path, int sampleRate, int bitsPerSample = 16)
        : this(new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16), sampleRate, bitsPerSample)
    {
    }

    public int SampleRate { get; }
    public int BitsPerSample { get; }
    public long SamplesWritten => _dataBytes / _bytesPerSample;
    /// <summary>True once the 4 GiB RIFF limit was reached; further samples are dropped.</summary>
    public bool IsFull { get; private set; }

    /// <summary>Appends samples in [-1, 1]; values outside are clipped for integer formats.</summary>
    public void Write(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (samples.Length > 0 && !IsFull)
        {
            var room = (MaxDataBytes - _dataBytes) / _bytesPerSample;
            if (room <= 0)
            {
                IsFull = true;
                break;
            }
            var n = (int)Math.Min(Math.Min(samples.Length, _scratch.Length / _bytesPerSample), room);
            var bytes = _scratch.AsSpan(0, n * _bytesPerSample);
            Encode(samples[..n], bytes);
            _stream.Write(bytes);
            _dataBytes += bytes.Length;
            samples = samples[n..];
        }
    }

    /// <summary>Appends silence. Hours of it take seconds.</summary>
    public void WriteSilence(long samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var room = (MaxDataBytes - _dataBytes) / _bytesPerSample;
        if (samples > room) IsFull = true;
        Array.Clear(_scratch); // zero is silence in every format this class writes
        for (var bytes = Math.Min(samples, room) * _bytesPerSample; bytes > 0;)
        {
            var n = (int)Math.Min(bytes, _scratch.Length);
            _stream.Write(_scratch, 0, n);
            _dataBytes += n;
            bytes -= n;
        }
    }

    /// <summary>Updates the header sizes and flushes to disk, making everything written so far recoverable.</summary>
    public void Flush()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var end = _stream.Position;
        WriteSizes();
        _stream.Position = end;
        _stream.Flush();
    }

    private void Encode(ReadOnlySpan<float> samples, Span<byte> bytes)
    {
        if (_float)
        {
            for (var i = 0; i < samples.Length; i++)
                BinaryPrimitives.WriteSingleLittleEndian(bytes[(i * 4)..], samples[i]);
        }
        else if (_bytesPerSample == 2)
        {
            for (var i = 0; i < samples.Length; i++)
            {
                var v = (int)MathF.Round(Math.Clamp(samples[i], -1f, 1f) * 32767f);
                BinaryPrimitives.WriteInt16LittleEndian(bytes[(i * 2)..], (short)v);
            }
        }
        else
        {
            for (var i = 0; i < samples.Length; i++)
            {
                var v = (int)Math.Round(Math.Clamp(samples[i], -1f, 1f) * 8388607.0);
                bytes[i * 3] = (byte)v;
                bytes[i * 3 + 1] = (byte)(v >> 8);
                bytes[i * 3 + 2] = (byte)(v >> 16);
            }
        }
    }

    private void WriteHeader()
    {
        Span<byte> h = stackalloc byte[HeaderSize];
        Encoding.ASCII.GetBytes("RIFF", h);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], HeaderSize - 8);
        Encoding.ASCII.GetBytes("WAVE", h[8..]);
        Encoding.ASCII.GetBytes("fmt ", h[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(h[20..], (ushort)(_float ? 3 : 1));
        BinaryPrimitives.WriteUInt16LittleEndian(h[22..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..], (uint)SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(h[28..], (uint)(SampleRate * _bytesPerSample));
        BinaryPrimitives.WriteUInt16LittleEndian(h[32..], (ushort)_bytesPerSample);
        BinaryPrimitives.WriteUInt16LittleEndian(h[34..], (ushort)BitsPerSample);
        Encoding.ASCII.GetBytes("data", h[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[40..], 0);
        _stream.Position = 0;
        _stream.Write(h);
    }

    private void WriteSizes()
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)(HeaderSize - 8 + _dataBytes));
        _stream.Position = 4;
        _stream.Write(b);
        BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)_dataBytes);
        _stream.Position = 40;
        _stream.Write(b);
    }

    public void Dispose()
    {
        if (_disposed) return;
        try
        {
            Flush();
        }
        finally
        {
            _disposed = true;
            if (!_leaveOpen) _stream.Dispose();
        }
    }
}

/// <summary>
/// WAV reader that delivers mono float samples. Understands integer PCM (8/16/24/32-bit), IEEE float (32/64-bit)
/// and WAVE_FORMAT_EXTENSIBLE wrappers of those; multi-channel files are averaged to mono (or one channel picked).
/// Tolerates files whose header sizes were never finalised (reads to end of file).
/// </summary>
public sealed class WavReader : IDisposable
{
    private const int MaxFramesPerPiece = 1 << 14; // at most 1 GiB even for the largest possible frame (65535 bytes)

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly long _dataStart;
    private readonly long _dataLength;
    private readonly int _blockAlign;
    private readonly int _bytesPerSample;
    private readonly bool _float;
    private byte[] _scratch = [];

    public WavReader(string path)
        : this(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16))
    {
    }

    public WavReader(Stream stream, bool leaveOpen = false)
    {
        _stream = stream;
        _leaveOpen = leaveOpen;
        try
        {
            Span<byte> riff = stackalloc byte[12];
            ReadExactly(riff);
            if (Encoding.ASCII.GetString(riff[..4]) != "RIFF" || Encoding.ASCII.GetString(riff[8..12]) != "WAVE")
                throw new InvalidDataException("Not a RIFF/WAVE file.");

            int channels = 0, sampleRate = 0, bits = 0, blockAlign = 0;
            ushort tag = 0;
            long dataStart = -1, dataLength = 0;
            Span<byte> chunk = stackalloc byte[8];
            Span<byte> fmt = stackalloc byte[40];
            while (dataStart < 0)
            {
                if (_stream.Read(chunk) < 8) break;
                var id = Encoding.ASCII.GetString(chunk[..4]);
                long size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
                if (id == "fmt ")
                {
                    var n = (int)Math.Min(size, fmt.Length);
                    ReadExactly(fmt[..n]);
                    tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);
                    sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(fmt[4..]);
                    blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(fmt[12..]);
                    bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]);
                    if (tag == 0xFFFE && n >= 26) tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt[24..]); // sub-format GUID data1
                    _stream.Seek(size - n + (size & 1), SeekOrigin.Current);
                }
                else if (id == "data")
                {
                    dataStart = _stream.Position;
                    var remaining = _stream.Length - dataStart;
                    dataLength = size == 0 || size > remaining ? remaining : size;
                }
                else
                {
                    _stream.Seek(size + (size & 1), SeekOrigin.Current);
                }
            }

            if (dataStart < 0 || channels <= 0 || sampleRate <= 0)
                throw new InvalidDataException("WAV file has no usable fmt/data chunk.");
            _float = tag == 3;
            if (tag != 1 && tag != 3) throw new InvalidDataException($"Unsupported WAV encoding (format tag {tag}).");
            _bytesPerSample = (bits + 7) / 8;
            if (_float ? _bytesPerSample is not (4 or 8) : _bytesPerSample is < 1 or > 4)
                throw new InvalidDataException($"Unsupported WAV sample size ({bits} bits).");
            if (blockAlign < channels * _bytesPerSample) blockAlign = channels * _bytesPerSample;

            _dataStart = dataStart;
            _blockAlign = blockAlign;
            _dataLength = dataLength - dataLength % blockAlign;
            Format = new AudioFormat(sampleRate, channels, bits, _float);
        }
        catch
        {
            if (!leaveOpen) stream.Dispose();
            throw;
        }
    }

    public AudioFormat Format { get; }
    public int SampleRate => Format.SampleRate;
    /// <summary>Number of sample frames in the file.</summary>
    public long Length => _dataLength / _blockAlign;
    public double DurationSeconds => Length / (double)SampleRate;
    /// <summary>Current position in sample frames.</summary>
    public long Position
    {
        get => (_stream.Position - _dataStart) / _blockAlign;
        set => _stream.Position = _dataStart + Math.Clamp(value, 0, Length) * _blockAlign;
    }

    /// <summary>
    /// Reads up to <paramref name="destination"/>.Length frames as mono float.
    /// <paramref name="channel"/> = -1 averages all channels, otherwise picks that channel.
    /// Returns the number of frames read (0 at end of file).
    /// </summary>
    public int Read(Span<float> destination, int channel = -1)
    {
        var channels = Format.Channels;
        if (channel >= channels) throw new ArgumentOutOfRangeException(nameof(channel));
        var total = 0;
        while (total < destination.Length)
        {
            // In pieces, so the byte count cannot overflow and the buffer stays small for long files.
            var n = ReadPiece(destination.Slice(total, Math.Min(destination.Length - total, MaxFramesPerPiece)), channel);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    /// <summary>
    /// Reads whole frames with all their channels, interleaved. Returns the number of frames read (0 at end of file).
    /// </summary>
    public int ReadInterleaved(Span<float> destination)
    {
        var channels = Format.Channels;
        var wanted = destination.Length / channels;
        var total = 0;
        while (total < wanted)
        {
            var bytes = ReadBytes(Math.Min(wanted - total, MaxFramesPerPiece), out var frames);
            if (frames == 0) break;
            var target = destination.Slice(total * channels, frames * channels);
            if (_bytesPerSample == 2 && _blockAlign == 2 * channels && BitConverter.IsLittleEndian)
            {
                // By far the most common case, worth a loop of its own for long files.
                var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes);
                for (var i = 0; i < target.Length; i++) target[i] = samples[i] / 32768f;
            }
            else
            {
                for (var f = 0; f < frames; f++)
                for (var c = 0; c < channels; c++)
                    target[f * channels + c] = Decode(bytes[(f * _blockAlign + c * _bytesPerSample)..]);
            }
            total += frames;
        }
        return total;
    }

    private Span<byte> ReadBytes(int maxFrames, out int frames)
    {
        frames = (int)Math.Min(maxFrames, Length - Position);
        if (frames <= 0) { frames = 0; return []; }
        var byteCount = frames * _blockAlign;
        if (_scratch.Length < byteCount) _scratch = new byte[byteCount];
        var bytes = _scratch.AsSpan(0, byteCount);
        var got = 0;
        while (got < byteCount)
        {
            var r = _stream.Read(bytes[got..]);
            if (r <= 0) break;
            got += r;
        }
        frames = got / _blockAlign;
        return bytes;
    }

    private int ReadPiece(Span<float> destination, int channel)
    {
        var channels = Format.Channels;
        var bytes = ReadBytes(destination.Length, out var frames);
        for (var f = 0; f < frames; f++)
        {
            var frame = bytes.Slice(f * _blockAlign, _blockAlign);
            if (channel >= 0)
            {
                destination[f] = Decode(frame[(channel * _bytesPerSample)..]);
            }
            else
            {
                var sum = 0f;
                for (var c = 0; c < channels; c++) sum += Decode(frame[(c * _bytesPerSample)..]);
                destination[f] = sum / channels;
            }
        }
        return frames;
    }

    /// <summary>Reads the whole file (from the current position) into memory as mono float.</summary>
    public float[] ReadToEnd(int channel = -1)
    {
        var result = new float[Length - Position];
        var offset = 0;
        while (offset < result.Length)
        {
            var n = Read(result.AsSpan(offset), channel);
            if (n == 0) break;
            offset += n;
        }
        return offset == result.Length ? result : result[..offset];
    }

    private float Decode(ReadOnlySpan<byte> s)
    {
        if (_float)
            return _bytesPerSample == 4
                ? BinaryPrimitives.ReadSingleLittleEndian(s)
                : (float)BinaryPrimitives.ReadDoubleLittleEndian(s);
        return _bytesPerSample switch
        {
            1 => (s[0] - 128) / 128f,
            2 => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
            3 => ((s[0] | (s[1] << 8) | ((sbyte)s[2] << 16)) / 8388608f),
            _ => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
        };
    }

    private void ReadExactly(Span<byte> buffer)
    {
        var got = 0;
        while (got < buffer.Length)
        {
            var r = _stream.Read(buffer[got..]);
            if (r <= 0) throw new InvalidDataException("Unexpected end of WAV file.");
            got += r;
        }
    }

    public void Dispose()
    {
        if (!_leaveOpen) _stream.Dispose();
    }
}
