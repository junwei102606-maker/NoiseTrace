using System.Buffers.Binary;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio;

/// <summary>How the samples of a device buffer are encoded.</summary>
public enum SampleEncoding
{
    /// <summary>Two's-complement little-endian integer PCM (8-bit PCM is unsigned, as in WAV).</summary>
    PcmInteger,
    /// <summary>IEEE 754 little-endian floating point (32 or 64 bit), nominal range [-1, 1].</summary>
    IeeeFloat,
}

/// <summary>
/// Describes an interleaved PCM buffer the way WAVEFORMATEX / WAVEFORMATEXTENSIBLE does, without depending on any
/// audio library: sample rate, channel count, container size, valid bits and encoding.
/// </summary>
/// <param name="SampleRate">Frames per second.</param>
/// <param name="Channels">Interleaved channels per frame.</param>
/// <param name="BitsPerSample">Container size of one sample in bits (8, 16, 24, 32 or 64).</param>
/// <param name="ValidBitsPerSample">
/// Bits of precision inside the container (WAVEFORMATEXTENSIBLE <c>wValidBitsPerSample</c>). Valid bits are
/// left-justified: a 24-in-32 sample occupies the upper 24 bits and the low byte is ignored.
/// </param>
/// <param name="Encoding">Integer PCM or IEEE float.</param>
public readonly record struct SampleFormat(int SampleRate, int Channels, int BitsPerSample, int ValidBitsPerSample, SampleEncoding Encoding)
{
    /// <summary>WAVE_FORMAT_PCM.</summary>
    public const ushort FormatTagPcm = 0x0001;
    /// <summary>WAVE_FORMAT_IEEE_FLOAT.</summary>
    public const ushort FormatTagIeeeFloat = 0x0003;
    /// <summary>WAVE_FORMAT_EXTENSIBLE.</summary>
    public const ushort FormatTagExtensible = 0xFFFE;

    /// <summary>KSDATAFORMAT_SUBTYPE_PCM.</summary>
    public static readonly Guid SubTypePcm = new("00000001-0000-0010-8000-00aa00389b71");
    /// <summary>KSDATAFORMAT_SUBTYPE_IEEE_FLOAT.</summary>
    public static readonly Guid SubTypeIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");

    /// <summary>Integer PCM whose container is fully used (16-bit, packed 24-bit, 32-bit ...).</summary>
    public static SampleFormat Pcm(int sampleRate, int channels, int bitsPerSample) =>
        new(sampleRate, channels, bitsPerSample, bitsPerSample, SampleEncoding.PcmInteger);

    /// <summary>Integer PCM with fewer valid bits than the container, e.g. 24 valid bits in a 32-bit container.</summary>
    public static SampleFormat Pcm(int sampleRate, int channels, int containerBits, int validBits) =>
        new(sampleRate, channels, containerBits, validBits, SampleEncoding.PcmInteger);

    /// <summary>IEEE float, 32 bit (default) or 64 bit.</summary>
    public static SampleFormat Float(int sampleRate, int channels, int bitsPerSample = 32) =>
        new(sampleRate, channels, bitsPerSample, bitsPerSample, SampleEncoding.IeeeFloat);

    /// <summary>Bytes occupied by one sample of one channel.</summary>
    public int BytesPerSample => BitsPerSample / 8;

    /// <summary>Bytes occupied by one frame (all channels), i.e. <c>nBlockAlign</c>.</summary>
    public int BytesPerFrame => BytesPerSample * Channels;

    /// <summary>Whether <see cref="SampleConverter"/> can convert buffers of this format.</summary>
    public bool IsSupported =>
        SampleRate > 0 && Channels is > 0 and <= 64 && BitsPerSample % 8 == 0 &&
        ValidBitsPerSample > 0 && ValidBitsPerSample <= BitsPerSample &&
        Encoding switch
        {
            SampleEncoding.PcmInteger => BitsPerSample is 8 or 16 or 24 or 32,
            SampleEncoding.IeeeFloat => BitsPerSample is 32 or 64 && ValidBitsPerSample == BitsPerSample,
            _ => false,
        };

    /// <summary>The format as Core's device-format record (which reports the precision, not the container size).</summary>
    public AudioFormat ToAudioFormat() => new(SampleRate, Channels, ValidBitsPerSample, Encoding == SampleEncoding.IeeeFloat);

    /// <summary>
    /// Builds a descriptor from WAVEFORMATEX fields. <paramref name="formatTag"/> must be WAVE_FORMAT_PCM or
    /// WAVE_FORMAT_IEEE_FLOAT; use <see cref="TryFromWaveFormatExtensible"/> for WAVE_FORMAT_EXTENSIBLE.
    /// </summary>
    public static bool TryFromWaveFormatEx(ushort formatTag, int channels, int sampleRate, int bitsPerSample, out SampleFormat format)
    {
        format = formatTag switch
        {
            FormatTagPcm => Pcm(sampleRate, channels, bitsPerSample),
            FormatTagIeeeFloat => Float(sampleRate, channels, bitsPerSample),
            _ => default,
        };
        return format.IsSupported;
    }

    /// <summary>Builds a descriptor from WAVEFORMATEXTENSIBLE fields.</summary>
    /// <param name="channels"><c>nChannels</c>.</param>
    /// <param name="sampleRate"><c>nSamplesPerSec</c>.</param>
    /// <param name="containerBits"><c>wBitsPerSample</c>.</param>
    /// <param name="validBits"><c>wValidBitsPerSample</c>; 0 means "same as the container".</param>
    /// <param name="subFormat"><c>SubFormat</c>.</param>
    /// <param name="format">The descriptor, when the sub-format is PCM or IEEE float.</param>
    public static bool TryFromWaveFormatExtensible(int channels, int sampleRate, int containerBits, int validBits, Guid subFormat,
        out SampleFormat format)
    {
        if (validBits <= 0 || validBits > containerBits) validBits = containerBits;
        if (subFormat == SubTypePcm) format = Pcm(sampleRate, channels, containerBits, validBits);
        else if (subFormat == SubTypeIeeeFloat) format = Float(sampleRate, channels, containerBits);
        else format = default;
        return format.IsSupported;
    }

    /// <summary>
    /// Parses a serialized WAVEFORMATEX or WAVEFORMATEXTENSIBLE structure (little-endian, as found in a WAV
    /// <c>fmt </c> chunk or in the PKEY_AudioEngine_DeviceFormat property blob).
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> waveFormatBytes, out SampleFormat format)
    {
        format = default;
        if (waveFormatBytes.Length < 16) return false;
        var tag = BinaryPrimitives.ReadUInt16LittleEndian(waveFormatBytes);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(waveFormatBytes[2..]);
        var sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(waveFormatBytes[4..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(waveFormatBytes[14..]);
        if (tag != FormatTagExtensible) return TryFromWaveFormatEx(tag, channels, sampleRate, bits, out format);
        // cbSize (2) + wValidBitsPerSample (2) + dwChannelMask (4) + SubFormat (16)
        if (waveFormatBytes.Length < 40) return false;
        int validBits = BinaryPrimitives.ReadUInt16LittleEndian(waveFormatBytes[18..]);
        var subFormat = new Guid(waveFormatBytes.Slice(24, 16));
        return TryFromWaveFormatExtensible(channels, sampleRate, bits, validBits, subFormat, out format);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var kind = Encoding == SampleEncoding.IeeeFloat ? "float" : "PCM";
        var bits = ValidBitsPerSample == BitsPerSample ? $"{BitsPerSample}-bit" : $"{ValidBitsPerSample}-in-{BitsPerSample}-bit";
        return $"{SampleRate} Hz / {bits} {kind} / {Channels} ch";
    }
}
