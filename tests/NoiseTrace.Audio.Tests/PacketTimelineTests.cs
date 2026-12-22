using NAudio.CoreAudioApi;
using NAudio.Wave;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Tests;

public sealed class PacketTimelineTests
{
    private const int Rate = 48000;
    private const int Frames = 480; // 10 ms

    [Fact]
    public void Plausible_device_times_are_passed_through_and_the_start_flag_is_dropped()
    {
        var timeline = new PacketTimeline(Rate);
        for (var i = 0; i < 100; i++)
        {
            var device = 100 + i * 0.01 + (i % 2) * 1e-5;
            var flags = i == 0 ? AudioClientBufferFlags.DataDiscontinuity : AudioClientBufferFlags.None;
            Assert.Equal(device, timeline.Stamp(device, i * Frames, Frames, flags, device + 0.012, out var block));
            Assert.Equal(AudioBlockFlags.None, block);
        }
    }

    [Theory]
    [InlineData(double.NaN, AudioClientBufferFlags.None)]           // driver reports no position
    [InlineData(0.0, AudioClientBufferFlags.None)]                  // nonsense far in the past
    [InlineData(5000.0, AudioClientBufferFlags.None)]               // nonsense in the future
    [InlineData(100.0, AudioClientBufferFlags.None)]                // not later than the previous packet
    [InlineData(100.5, AudioClientBufferFlags.TimestampError)]      // flagged as invalid
    public void Bogus_device_time_is_replaced_by_a_flagged_estimate(double bogus, AudioClientBufferFlags flags)
    {
        var timeline = new PacketTimeline(Rate);
        timeline.Stamp(100.49, 0, Frames, AudioClientBufferFlags.None, 100.505, out _);
        var estimate = timeline.Stamp(bogus, Frames, Frames, flags, 100.515, out var block);
        Assert.Equal(AudioBlockFlags.TimestampEstimated, block);
        Assert.Equal(100.50, estimate, 3);
        // Back to the device clock as soon as it is usable.
        Assert.Equal(100.51, timeline.Stamp(100.51, 2 * Frames, Frames, AudioClientBufferFlags.None, 100.525, out block));
        Assert.Equal(AudioBlockFlags.None, block);
    }

    [Fact]
    public void Estimates_stay_monotonic_and_follow_the_real_rate_despite_arrival_jitter()
    {
        var timeline = new PacketTimeline(Rate);
        var random = new Random(7);
        const double trueBlock = 0.01 * (1 + 300e-6); // device clock 300 ppm slow
        double previous = 0, worst = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var start = 50 + i * trueBlock;
            var now = start + trueBlock + random.NextDouble() * 0.008; // packets arrive 0 to 8 ms late
            var t = timeline.Stamp(double.NaN, i * Frames, Frames, AudioClientBufferFlags.None, now, out var flags);
            Assert.Equal(AudioBlockFlags.TimestampEstimated, flags);
            if (i > 0) Assert.True(t > previous);
            previous = t;
            if (i > 500) worst = Math.Max(worst, Math.Abs(t - start - 0.004)); // 4 ms mean arrival delay
        }

        Assert.True(worst < 0.0015, $"estimate strays {worst * 1000:0.00} ms");
    }

    [Fact]
    public void Lost_frames_are_flagged_by_the_driver_bit_or_by_a_position_gap_confirmed_by_the_clock()
    {
        var timeline = new PacketTimeline(Rate);
        timeline.Stamp(10.00, 0, Frames, AudioClientBufferFlags.None, 10.02, out _);
        timeline.Stamp(10.01, Frames, Frames, AudioClientBufferFlags.DataDiscontinuity, 10.03, out var flagged);
        Assert.Equal(AudioBlockFlags.Discontinuity, flagged);

        // 20 ms are missing according to position and clock.
        timeline.Stamp(10.04, 4 * Frames, Frames, AudioClientBufferFlags.None, 10.06, out var gap);
        Assert.Equal(AudioBlockFlags.Discontinuity, gap);

        // The position jumps but the clock runs on: an unreliable counter, not a loss.
        timeline.Stamp(10.05, 1_000_000, Frames, AudioClientBufferFlags.None, 10.07, out var odd);
        Assert.Equal(AudioBlockFlags.None, odd);
    }

    [Fact]
    public void Silent_packets_are_flagged()
    {
        new PacketTimeline(Rate).Stamp(1, 0, Frames, AudioClientBufferFlags.Silent, 1.01, out var flags);
        Assert.Equal(AudioBlockFlags.Silent, flags);
    }
}

public sealed class WasapiFormatTests
{
    [Fact]
    public void Wave_formats_are_described_with_container_and_valid_bits()
    {
        Assert.True(WasapiFormats.TryDescribe(new WaveFormatExtensible(96000, 32, 2, SampleFormat.SubTypePcm, 24, 3), out var packed));
        Assert.Equal(SampleFormat.Pcm(96000, 2, 32, 24), packed);
        Assert.True(WasapiFormats.TryDescribe(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2), out var floating));
        Assert.Equal(SampleFormat.Float(48000, 2), floating);
        Assert.True(WasapiFormats.TryDescribe(new WaveFormat(44100, 16, 1), out var cd));
        Assert.Equal(SampleFormat.Pcm(44100, 1, 16), cd);
        Assert.False(WasapiFormats.TryDescribe(WaveFormat.CreateALawFormat(8000, 1), out _));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void Exclusive_candidates_cover_both_descriptor_styles_and_start_with_the_device_layout(int channels)
    {
        var mix = new WaveFormatExtensible(48000, 32, channels, SampleFormat.SubTypeIeeeFloat, 32, 0);
        var candidates = WasapiFormats.ExclusiveCandidates(96000, mix).ToList();
        Assert.All(candidates, c => Assert.Equal(96000, c.SampleRate));
        Assert.Equal(channels, candidates[0].Channels);
        Assert.Equal(new[] { channels, 2, 1 }.Distinct(), candidates.Select(c => c.Channels).Distinct());
        Assert.Contains(candidates, c => c is not WaveFormatExtensible && c.BitsPerSample == 24);
        Assert.Contains(candidates, c => c is WaveFormatExtensible { BitsPerSample: 32, ValidBitsPerSample: 24 });
        Assert.All(candidates, c => Assert.True(WasapiFormats.TryDescribe(c, out _)));
        Assert.All(candidates, c => Assert.Equal(c.Channels * c.BitsPerSample / 8, c.BlockAlign));
    }
}

public sealed class DeviceListComparisonTests
{
    private static readonly AudioDeviceInfo Device = new() { Id = "a", Name = "A", SupportedSampleRates = [44100, 48000] };

    [Fact]
    public void Lists_are_compared_by_content()
    {
        Assert.True(WasapiDeviceService.SameDevices([Device], [Device with { SupportedSampleRates = [44100, 48000] }]));
        Assert.False(WasapiDeviceService.SameDevices([Device], [Device with { SupportedSampleRates = [48000] }]));
        Assert.False(WasapiDeviceService.SameDevices([Device], [Device with { IsDefault = true }]));
        Assert.False(WasapiDeviceService.SameDevices([Device], []));
    }
}
