using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace NoiseTrace.Audio;

/// <summary>
/// Converts interleaved device buffers to mono float32 in [-1, 1). Span-based and allocation-free, so it can run
/// on a capture thread.
/// <para>Scaling: integers are divided by 2^(bits-1) (32768, 8388608, 2147483648), so the most negative code maps to
/// exactly -1 and the most positive to just below +1. Float samples are passed through unchanged; they may
/// legitimately exceed +/-1 and are not clamped. With fewer valid bits than container bits the unused low bits
/// are ignored, as WAVEFORMATEXTENSIBLE requires.</para>
/// </summary>
public static class SampleConverter
{
    /// <summary>Value for the <c>channel</c> argument that averages all channels.</summary>
    public const int AverageChannels = -1;

    /// <summary>Number of whole frames contained in <paramref name="byteCount"/> bytes of <paramref name="format"/>.</summary>
    public static int FrameCount(int byteCount, in SampleFormat format)
    {
        var bytesPerFrame = format.BytesPerFrame;
        return bytesPerFrame <= 0 || byteCount <= 0 ? 0 : byteCount / bytesPerFrame;
    }

    /// <summary>
    /// Converts every whole frame in <paramref name="source"/> to one mono sample.
    /// </summary>
    /// <param name="source">Interleaved samples as delivered by the device. A trailing partial frame is ignored.</param>
    /// <param name="format">Layout of <paramref name="source"/>.</param>
    /// <param name="destination">Receives one float per frame; must hold at least <see cref="FrameCount"/> samples.</param>
    /// <param name="channel">
    /// <see cref="AverageChannels"/> (-1) for the arithmetic mean of all channels, otherwise the zero-based index of
    /// the channel to pick.
    /// </param>
    /// <returns>The number of frames written to <paramref name="destination"/>.</returns>
    /// <exception cref="NotSupportedException">The format is not one this converter understands.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="channel"/> is not valid for the format.</exception>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
    public static int ToMono(ReadOnlySpan<byte> source, in SampleFormat format, Span<float> destination, int channel = AverageChannels)
    {
        if (!format.IsSupported) throw new NotSupportedException($"Unsupported sample format: {format}.");
        var channels = format.Channels;
        if (channel < AverageChannels || channel >= channels)
            throw new ArgumentOutOfRangeException(nameof(channel), channel, $"The format has {channels} channel(s).");
        var bytesPerSample = format.BytesPerSample;
        var frames = source.Length / (bytesPerSample * channels);
        if (frames == 0) return 0;
        if (destination.Length < frames)
            throw new ArgumentException($"Destination holds {destination.Length} samples but {frames} frames were supplied.", nameof(destination));
        destination = destination[..frames];

        // Low bits below the valid precision are cleared before scaling (they may contain driver garbage).
        var mask = format.ValidBitsPerSample >= format.BitsPerSample ? -1 : -1 << (format.BitsPerSample - format.ValidBitsPerSample);

        if (format.Encoding == SampleEncoding.IeeeFloat)
        {
            if (bytesPerSample == 4) Convert<Float32Decoder>(source, destination, channels, 4, channel, mask);
            else Convert<Float64Decoder>(source, destination, channels, 8, channel, mask);
        }
        else
        {
            switch (bytesPerSample)
            {
                case 1: Convert<Pcm8Decoder>(source, destination, channels, 1, channel, mask); break;
                case 2: Convert<Pcm16Decoder>(source, destination, channels, 2, channel, mask); break;
                case 3: Convert<Pcm24Decoder>(source, destination, channels, 3, channel, mask); break;
                default: Convert<Pcm32Decoder>(source, destination, channels, 4, channel, mask); break;
            }
        }

        return frames;
    }

    private static void Convert<TDecoder>(ReadOnlySpan<byte> source, Span<float> destination, int channels, int bytesPerSample,
        int channel, int mask)
        where TDecoder : struct, ISampleDecoder
    {
        var bytesPerFrame = bytesPerSample * channels;
        if (channels == 1 || channel >= 0)
        {
            var offset = channel > 0 ? channel * bytesPerSample : 0;
            for (var f = 0; f < destination.Length; f++)
                destination[f] = TDecoder.Decode(source.Slice(f * bytesPerFrame + offset, bytesPerSample), mask);
            return;
        }

        var scale = 1f / channels;
        for (var f = 0; f < destination.Length; f++)
        {
            var frame = source.Slice(f * bytesPerFrame, bytesPerFrame);
            var sum = 0f;
            for (var c = 0; c < channels; c++)
                sum += TDecoder.Decode(frame.Slice(c * bytesPerSample, bytesPerSample), mask);
            destination[f] = sum * scale;
        }
    }

    private interface ISampleDecoder
    {
        static abstract float Decode(ReadOnlySpan<byte> sample, int mask);
    }

    private readonly struct Pcm8Decoder : ISampleDecoder
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Decode(ReadOnlySpan<byte> sample, int mask) => ((sample[0] - 128) & mask) * (1f / 128f);
    }

    private readonly struct Pcm16Decoder : ISampleDecoder
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Decode(ReadOnlySpan<byte> sample, int mask) =>
            (BinaryPrimitives.ReadInt16LittleEndian(sample) & mask) * (1f / 32768f);
    }

    private readonly struct Pcm24Decoder : ISampleDecoder
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Decode(ReadOnlySpan<byte> sample, int mask) =>
            ((sample[0] | (sample[1] << 8) | ((sbyte)sample[2] << 16)) & mask) * (1f / 8388608f);
    }

    private readonly struct Pcm32Decoder : ISampleDecoder
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Decode(ReadOnlySpan<byte> sample, int mask) =>
            (float)((BinaryPrimitives.ReadInt32LittleEndian(sample) & mask) * (1.0 / 2147483648.0));
    }

    private readonly struct Float32Decoder : ISampleDecoder
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Decode(ReadOnlySpan<byte> sample, int mask) => BinaryPrimitives.ReadSingleLittleEndian(sample);
    }

    private readonly struct Float64Decoder : ISampleDecoder
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Decode(ReadOnlySpan<byte> sample, int mask) => (float)BinaryPrimitives.ReadDoubleLittleEndian(sample);
    }
}
