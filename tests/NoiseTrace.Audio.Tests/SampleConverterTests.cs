using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Tests;

/// <summary>Expected values are written out by hand from the definition of each format.</summary>
public sealed class SampleConverterTests
{
    public static TheoryData<SampleFormat, byte[], float> Codes => new()
    {
        { SampleFormat.Pcm(48000, 1, 8), [0x00], -1f },
        { SampleFormat.Pcm(48000, 1, 8), [0x80], 0f },
        { SampleFormat.Pcm(48000, 1, 8), [0xC0], 0.5f },
        { SampleFormat.Pcm(48000, 1, 16), [0x00, 0x80], -1f },
        { SampleFormat.Pcm(48000, 1, 16), [0xFF, 0x7F], 32767f / 32768f },
        { SampleFormat.Pcm(48000, 1, 16), [0x01, 0x00], 1f / 32768f },
        { SampleFormat.Pcm(48000, 1, 16), [0xFF, 0xFF], -1f / 32768f },
        { SampleFormat.Pcm(48000, 1, 24), [0x00, 0x00, 0x80], -1f },
        { SampleFormat.Pcm(48000, 1, 24), [0xFF, 0xFF, 0x7F], 8388607f / 8388608f },
        { SampleFormat.Pcm(48000, 1, 24), [0xFF, 0xFF, 0xFF], -1f / 8388608f },
        { SampleFormat.Pcm(48000, 1, 24), [0x00, 0x00, 0x20], 0.25f },
        { SampleFormat.Pcm(48000, 1, 32), [0x00, 0x00, 0x00, 0x80], -1f },
        { SampleFormat.Pcm(48000, 1, 32), [0x00, 0x00, 0x00, 0x40], 0.5f },
        { SampleFormat.Pcm(48000, 1, 32), [0x00, 0x01, 0x00, 0x00], 256f / 2147483648f },
        // 24 valid bits in 32: the low byte is undefined and must not leak into the result.
        { SampleFormat.Pcm(48000, 1, 32, 24), [0xFF, 0x01, 0x00, 0x00], 1f / 8388608f },
        { SampleFormat.Pcm(48000, 1, 32, 24), [0xAB, 0x00, 0x00, 0xC0], -0.5f },
        { SampleFormat.Pcm(48000, 1, 24, 20), [0x0F, 0x00, 0x40], 0.5f },
        { SampleFormat.Float(48000, 1), BitConverter.GetBytes(-0.75f), -0.75f },
        { SampleFormat.Float(48000, 1), BitConverter.GetBytes(1.5f), 1.5f }, // float overs are kept for clip detection
        { SampleFormat.Float(48000, 1, 64), BitConverter.GetBytes(0.125), 0.125f },
    };

    [Theory]
    [MemberData(nameof(Codes))]
    public void Single_codes_decode_to_their_defined_value(SampleFormat format, byte[] bytes, float expected)
    {
        var result = new float[1];
        Assert.Equal(1, SampleConverter.ToMono(bytes, format, result));
        Assert.Equal(expected, result[0]);
    }

    [Theory]
    [InlineData(-1, new[] { 0.25f, -0.25f })]
    [InlineData(0, new[] { 0.5f, -1f })]
    [InlineData(1, new[] { 0.25f, 0.25f })]
    [InlineData(2, new[] { 0f, 0f })]
    public void Channels_are_averaged_or_picked(int channel, float[] expected)
    {
        // 3 channels, 16 bit: (0.5, 0.25, 0) and (-1, 0.25, 0); the dangling byte is an incomplete frame.
        byte[] bytes = [0x00, 0x40, 0x00, 0x20, 0x00, 0x00, 0x00, 0x80, 0x00, 0x20, 0x00, 0x00, 0x7F];
        var result = new float[4];
        var format = SampleFormat.Pcm(48000, 3, 16);
        Assert.Equal(2, SampleConverter.FrameCount(bytes.Length, format));
        Assert.Equal(2, SampleConverter.ToMono(bytes, format, result, channel));
        Assert.Equal(expected[0], result[0], 6);
        Assert.Equal(expected[1], result[1], 6);
    }

    [Fact]
    public void Invalid_requests_are_rejected()
    {
        var format = SampleFormat.Pcm(48000, 2, 16);
        Assert.Throws<ArgumentOutOfRangeException>(() => SampleConverter.ToMono(new byte[8], format, new float[2], 2));
        Assert.Throws<ArgumentException>(() => SampleConverter.ToMono(new byte[8], format, new float[1]));
        Assert.Throws<NotSupportedException>(() => SampleConverter.ToMono(new byte[8], SampleFormat.Float(48000, 1, 16), new float[8]));
    }

    [Fact]
    public void Conversion_does_not_allocate()
    {
        var bytes = new byte[480 * 8];
        var result = new float[480];
        var format = SampleFormat.Float(48000, 2);
        SampleConverter.ToMono(bytes, format, result);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) SampleConverter.ToMono(bytes, format, result);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Core_format_reports_the_precision()
    {
        Assert.Equal(new AudioFormat(96000, 2, 24, false), SampleFormat.Pcm(96000, 2, 32, 24).ToAudioFormat());
        Assert.Equal("48000 Hz / 32-bit float / 2 ch", SampleFormat.Float(48000, 2).ToString());
    }
}
