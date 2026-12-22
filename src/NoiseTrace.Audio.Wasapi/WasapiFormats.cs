using NAudio.CoreAudioApi;
using NAudio.Wave;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>Bridges NAudio's <see cref="WaveFormat"/> and the platform-neutral <see cref="SampleFormat"/>.</summary>
internal static class WasapiFormats
{
    /// <summary>Sample rates probed in exclusive mode.</summary>
    public static readonly int[] ProbeRates = [44100, 48000, 88200, 96000, 176400, 192000];

    private const int SpeakerFrontLeftRight = 0x3;
    private const int SpeakerFrontCenter = 0x4;

    /// <summary>Describes a device format, or returns false for encodings the converter does not handle.</summary>
    public static bool TryDescribe(WaveFormat format, out SampleFormat description)
    {
        if (format is WaveFormatExtensible extensible)
            return SampleFormat.TryFromWaveFormatExtensible(extensible.Channels, extensible.SampleRate, extensible.BitsPerSample,
                extensible.ValidBitsPerSample, extensible.SubFormat, out description);
        return SampleFormat.TryFromWaveFormatEx((ushort)format.Encoding, format.Channels, format.SampleRate, format.BitsPerSample,
            out description);
    }

    /// <summary>Core's device-format record for a wave format (null when the encoding is not PCM or float).</summary>
    public static AudioFormat? ToAudioFormat(WaveFormat? format) =>
        format is not null && TryDescribe(format, out var description) ? description.ToAudioFormat() : null;

    /// <summary>
    /// Candidate formats for an exclusive-mode stream at <paramref name="sampleRate"/>, best first: the channel
    /// layout of the mix format before stereo and mono; float before 32-bit, 24-in-32, packed 24-bit and 16-bit
    /// integers; WAVEFORMATEXTENSIBLE before plain WAVEFORMATEX (some drivers accept only one of the two styles).
    /// </summary>
    public static IEnumerable<WaveFormat> ExclusiveCandidates(int sampleRate, WaveFormat mixFormat)
    {
        var mixChannels = Math.Max(1, mixFormat.Channels);
        var mixMask = mixFormat is WaveFormatExtensible extensible ? extensible.ChannelMask : DefaultChannelMask(mixChannels);
        Span<int> layouts = [mixChannels, 2, 1];
        var seen = 0;
        var result = new List<WaveFormat>(24);
        foreach (var channels in layouts)
        {
            if ((seen & (1 << Math.Min(channels, 30))) != 0) continue;
            seen |= 1 << Math.Min(channels, 30);
            var mask = channels == mixChannels ? mixMask : DefaultChannelMask(channels);
            var plainAllowed = channels <= 2;

            result.Add(new WaveFormatExtensible(sampleRate, 32, channels, SampleFormat.SubTypeIeeeFloat, 32, mask));
            if (plainAllowed) result.Add(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels));
            result.Add(new WaveFormatExtensible(sampleRate, 32, channels, SampleFormat.SubTypePcm, 32, mask));
            if (plainAllowed) result.Add(new WaveFormat(sampleRate, 32, channels));
            result.Add(new WaveFormatExtensible(sampleRate, 32, channels, SampleFormat.SubTypePcm, 24, mask));
            result.Add(new WaveFormatExtensible(sampleRate, 24, channels, SampleFormat.SubTypePcm, 24, mask));
            if (plainAllowed) result.Add(new WaveFormat(sampleRate, 24, channels));
            result.Add(new WaveFormatExtensible(sampleRate, 16, channels, SampleFormat.SubTypePcm, 16, mask));
            if (plainAllowed) result.Add(new WaveFormat(sampleRate, 16, channels));
        }

        return result;
    }

    /// <summary>The first exclusive-mode format the driver accepts at the given rate, or null.</summary>
    public static WaveFormat? FindExclusiveFormat(AudioClient client, int sampleRate, WaveFormat mixFormat)
    {
        foreach (var candidate in ExclusiveCandidates(sampleRate, mixFormat))
        {
            if (!TryDescribe(candidate, out _)) continue;
            try
            {
                if (client.IsFormatSupported(AudioClientShareMode.Exclusive, candidate)) return candidate;
            }
            catch (Exception ex) when (ex.HResult == HResults.AUDCLNT_E_UNSUPPORTED_FORMAT)
            {
                // Some NAudio code paths report "unsupported" by throwing.
            }
        }

        return null;
    }

    private static int DefaultChannelMask(int channels) => channels switch
    {
        1 => SpeakerFrontCenter,
        2 => SpeakerFrontLeftRight,
        _ => channels >= 31 ? int.MaxValue : (1 << channels) - 1,
    };
}
