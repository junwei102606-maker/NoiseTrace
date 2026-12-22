using System.Buffers.Binary;
using System.Text;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Tests;

/// <summary>Core's WAV reader and writer, checked against byte layouts assembled by hand.</summary>
public sealed class WavTests
{
    [Theory]
    [InlineData(16, 1.5 / 32768)]
    [InlineData(24, 1.5 / 8388608)]
    [InlineData(32, 0)]
    public void Round_trip_preserves_samples(int bits, double tolerance)
    {
        var random = new Random(1);
        var samples = new float[20_000]; // larger than the internal scratch buffer
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)(random.NextDouble() * 2 - 1);
        (samples[0], samples[1], samples[2]) = (1f, -1f, 0f);
        using var stream = new MemoryStream();
        using (var writer = new WavWriter(stream, 48000, bits, leaveOpen: true))
        {
            foreach (var chunk in samples.Chunk(777)) writer.Write(chunk);
            Assert.Equal(samples.Length, writer.SamplesWritten);
        }

        stream.Position = 0;
        using var reader = new WavReader(stream);
        Assert.Equal(new AudioFormat(48000, 1, bits, bits == 32), reader.Format);
        Assert.Equal(samples.Length, reader.Length);
        var read = reader.ReadToEnd();
        Assert.Equal(samples.Length, read.Length);
        for (var i = 0; i < samples.Length; i++) Assert.True(Math.Abs(samples[i] - read[i]) <= tolerance, $"sample {i}");
    }

    [Fact]
    public void Integer_formats_clip_instead_of_wrapping()
    {
        using var stream = new MemoryStream();
        using (var writer = new WavWriter(stream, 8000, 16, leaveOpen: true)) writer.Write([1.5f, -1.5f]);
        stream.Position = 44;
        var bytes = new byte[4];
        stream.ReadExactly(bytes);
        Assert.Equal(32767, BinaryPrimitives.ReadInt16LittleEndian(bytes));
        Assert.Equal(-32767, BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(2)));
    }

    [Fact]
    public void Multichannel_files_are_averaged_or_one_channel_is_picked()
    {
        // Two 16-bit frames: (0.5, -0.25) and (-1, 0).
        var bytes = Riff(Fmt(1, 2, 44100, 16), Chunk("data", Shorts(16384, -8192, -32768, 0)));
        Assert.Equal([0.125f, -0.5f], Read(bytes));
        Assert.Equal([0.5f, -1f], Read(bytes, 0));
        Assert.Equal([-0.25f, 0f], Read(bytes, 1));
        using var reader = new WavReader(new MemoryStream(bytes));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Read(new float[2], 2));
    }

    [Fact]
    public void File_with_a_header_that_was_never_finalised_is_readable()
    {
        using var stream = new MemoryStream();
        var writer = new WavWriter(stream, 48000, 16, leaveOpen: true);
        writer.Write(new float[1000]); // no Flush, no Dispose: the process died here
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(stream.ToArray().AsSpan(40)));
        Assert.Equal(1000, Read(stream.ToArray()).Length);

        writer.Flush();
        writer.Write(new float[500]); // died between two flushes: the header covers the flushed part
        Assert.Equal(1000, Read(stream.ToArray()).Length);
        writer.Write(new float[1]);
        writer.Dispose();
        Assert.Equal(1501, Read(stream.ToArray()).Length);
    }

    [Fact]
    public void File_cut_off_in_the_middle_of_a_frame_yields_the_whole_frames()
    {
        var bytes = Riff(Fmt(1, 2, 8000, 16), Chunk("data", Shorts(1, 2, 3, 4, 5, 6)));
        Assert.Equal(2, Read(bytes[..^3]).Length);
    }

    [Fact]
    public void Odd_sized_chunks_before_the_data_are_skipped_including_their_padding()
    {
        var bytes = Riff(Chunk("LIST", [1, 2, 3]), Fmt(1, 1, 8000, 16), Chunk("junk", [9]), Chunk("data", Shorts(16384, -16384)),
            Chunk("id3 ", [1, 2, 3, 4]));
        Assert.Equal([0.5f, -0.5f], Read(bytes));
    }

    [Theory]
    [InlineData(1, 16)]
    [InlineData(1, 24)]
    [InlineData(1, 32)]
    [InlineData(3, 32)]
    [InlineData(3, 64)]
    public void Extensible_headers_are_resolved_through_the_sub_format(int subFormat, int bits)
    {
        var fmt = new byte[40];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt, 0xFFFE);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(4), 96000);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8), (uint)(96000 * bits / 8));
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12), (ushort)(bits / 8));
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14), (ushort)bits);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(16), 22);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(18), (ushort)bits);
        (subFormat == 1 ? SampleFormat.SubTypePcm : SampleFormat.SubTypeIeeeFloat).ToByteArray().CopyTo(fmt, 24);
        byte[] half = (subFormat, bits) switch
        {
            (1, 16) => [0x00, 0x40],
            (1, 24) => [0x00, 0x00, 0x40],
            (1, 32) => [0x00, 0x00, 0x00, 0x40],
            (3, 32) => BitConverter.GetBytes(0.5f),
            _ => BitConverter.GetBytes(0.5),
        };
        Assert.Equal([0.5f, 0.5f], Read(Riff(Chunk("fmt ", fmt), Chunk("data", [.. half, .. half]))));
        Assert.True(SampleFormat.TryParse(fmt, out var parsed));
        Assert.Equal(subFormat == 3 ? SampleEncoding.IeeeFloat : SampleEncoding.PcmInteger, parsed.Encoding);
    }

    [Fact]
    public void Files_that_are_not_usable_wav_are_rejected_with_a_clear_exception()
    {
        Assert.Throws<InvalidDataException>(() => new WavReader(new MemoryStream(Encoding.ASCII.GetBytes("this is not a wave file"))));
        Assert.Throws<InvalidDataException>(() => new WavReader(new MemoryStream([1, 2, 3])));
        Assert.Throws<InvalidDataException>(() => new WavReader(new MemoryStream(Riff(Fmt(1, 1, 8000, 16)))));              // no data
        Assert.Throws<InvalidDataException>(() => new WavReader(new MemoryStream(Riff(Fmt(6, 1, 8000, 8), Chunk("data", [1]))))); // A-law
    }

    /// <summary>A PC that sleeps for days while it records: the file ends at the limit of the format instead of damaging itself.</summary>
    [Fact]
    public void Silence_stops_at_the_limit_of_the_format()
    {
        using var stream = new CountingStream();
        using var writer = new WavWriter(stream, 48000);
        writer.Write([0.5f, -0.5f]);
        writer.WriteSilence(48000);
        Assert.Equal((48002, false), (writer.SamplesWritten, writer.IsFull));
        writer.WriteSilence(72L * 3600 * 48000);
        Assert.True(writer.IsFull);
        Assert.InRange(stream.Length, uint.MaxValue - 100, uint.MaxValue);
        Assert.Equal(44 + 2 * writer.SamplesWritten, stream.Length);
        writer.Write([0.5f]);
        Assert.Equal(44 + 2 * writer.SamplesWritten, stream.Length);
    }

    private sealed class CountingStream : Stream
    {
        private long _length;
        public override bool CanRead => false;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _length = Math.Max(_length, Position += count);
        public override void Write(ReadOnlySpan<byte> buffer) => _length = Math.Max(_length, Position += buffer.Length);
    }

    [Fact]
    public void Reading_more_than_two_gibibytes_in_one_call_works()
    {
        const int channels = 64, frames = 4_300_000; // 512 bytes per frame, 2.05 GiB
        using var reader = new WavReader(new ZeroStream(Riff(Fmt(3, channels, 48000, 64), [.. "data"u8, 0, 0, 0, 0]), (long)frames * channels * 8));
        Assert.Equal(frames, reader.Length);
        Assert.Equal(frames, reader.Read(new float[frames]));
    }

    internal static byte[] Riff(params byte[][] chunks)
    {
        var body = chunks.SelectMany(static c => c).ToArray();
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(4 + body.Length));
        return [.. "RIFF"u8, .. size, .. "WAVE"u8, .. body];
    }

    internal static byte[] Chunk(string id, byte[] data)
    {
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)data.Length);
        return [.. Encoding.ASCII.GetBytes(id), .. size, .. data, .. (data.Length % 2 == 1 ? new byte[1] : [])];
    }

    internal static byte[] Fmt(ushort tag, int channels, int sampleRate, int bits)
    {
        var b = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(b, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), (uint)(sampleRate * channels * bits / 8));
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(12), (ushort)(channels * bits / 8));
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(14), (ushort)bits);
        return Chunk("fmt ", b);
    }

    private static byte[] Shorts(params short[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();

    private static float[] Read(byte[] file, int channel = -1)
    {
        using var reader = new WavReader(new MemoryStream(file));
        return reader.ReadToEnd(channel);
    }

    /// <summary>A header followed by a very long run of zero bytes that are never stored.</summary>
    private sealed class ZeroStream(byte[] header, long zeros) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => header.Length + zeros;
        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, Length - Position);
            for (var i = 0; i < n; i++)
            {
                var at = Position + i;
                buffer[offset + i] = at < header.Length ? header[at] : (byte)0;
                if (at < header.Length) continue;
                Array.Clear(buffer, offset + i, n - i);
                break;
            }

            Position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            Position = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? Position + offset : Length + offset;

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
