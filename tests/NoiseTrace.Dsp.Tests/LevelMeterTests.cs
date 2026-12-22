using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Dsp.Tests;

public class LevelMeterTests
{
    private const int Rate = 48000;

    private static void Feed(LevelMeter meter, ReadOnlySpan<float> signal, int rate = Rate, double start = 0)
    {
        for (var i = 0; i < signal.Length; i += 480)
            meter.Process(signal.Slice(i, Math.Min(480, signal.Length - i)), rate, start + i / (double)rate);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    [InlineData(192000)]
    public void Sine_reads_equal_RMS_and_peak(int rate)
    {
        var meter = new LevelMeter();
        Feed(meter, Signals.Sine(rate, 2, 997, -20), rate);
        var reading = meter.Latest;
        Assert.Equal(-20, reading.FastRmsDb, 0.1f);
        Assert.Equal(-20, reading.SlowRmsDb, 0.1f);
        Assert.Equal(-20, reading.PeakDb, 0.02f);
        Assert.Equal(2, reading.Time, 1e-9);
        Assert.Equal(SignalPresence.Present, reading.Presence);
        Assert.False(reading.Clipped);
    }

    [Fact]
    public void Empty_before_the_first_block_and_after_reset()
    {
        var meter = new LevelMeter();
        Assert.True(float.IsNaN(meter.Latest.FastRmsDb));
        Assert.Equal(SignalPresence.Unknown, meter.Latest.Presence);
        Feed(meter, Signals.Sine(Rate, 0.1, 997, -20));
        Assert.Equal(-20, meter.Latest.SlowRmsDb, 0.1f); // no start-up ramp
        Assert.Equal(SignalPresence.Unknown, meter.Latest.Presence);
        var version = meter.Version;
        meter.Reset();
        Assert.NotEqual(version, meter.Version);
        Assert.True(float.IsNaN(meter.Latest.PeakDb));
    }

    [Fact]
    public void Fast_and_slow_follow_their_time_constants()
    {
        var meter = new LevelMeter();
        var signal = Signals.Sine(Rate, 4, 1000, -10);
        signal.AsSpan(3 * Rate).Clear();
        Feed(meter, signal.AsSpan(0, 3 * Rate));
        Feed(meter, signal.AsSpan(3 * Rate, Rate / 4), start: 3);
        // 0.25 s of silence: fast falls 2 time constants (8.69 dB), slow a quarter (1.09 dB).
        Assert.Equal(-18.69, meter.Latest.FastRmsDb, 0.05f);
        Assert.Equal(-11.09, meter.Latest.SlowRmsDb, 0.05f);
    }

    [Fact]
    public void Peak_hold_holds_then_falls()
    {
        var meter = new LevelMeter(peakHoldSeconds: 1);
        var signal = Signals.Sine(Rate, 5, 1000, -60);
        signal[100] = 0.5f;
        Feed(meter, signal.AsSpan(0, Rate));
        Assert.Equal(-6.02, meter.Latest.PeakHoldDb, 0.01f);
        Assert.Equal(-60, meter.Latest.PeakDb, 0.1f);
        Feed(meter, signal.AsSpan(Rate, Rate), start: 1);
        Assert.Equal(-26, meter.Latest.PeakHoldDb, 0.5f); // 1 s hold, then 1 s at 20 dB/s
        Feed(meter, signal.AsSpan(2 * Rate), start: 2);
        Assert.Equal(-60, meter.Latest.PeakHoldDb, 0.1f);
    }

    [Fact]
    public void Offset_does_not_count_as_level_but_shows_in_the_sample_peak()
    {
        var meter = new LevelMeter();
        var signal = Signals.Sine(Rate, 2, 1000, -40);
        for (var i = 0; i < signal.Length; i++) signal[i] += 0.1f;
        Feed(meter, signal);
        Assert.Equal(-40, meter.Latest.SlowRmsDb, 0.1f);
        Assert.Equal(-19.2, meter.Latest.PeakDb, 0.05f); // 0.1 + 0.01
    }

    [Fact]
    public void Presence_distinguishes_silence_from_a_very_low_signal()
    {
        var muted = new LevelMeter();
        Feed(muted, new float[2 * Rate]);
        Assert.Equal(SignalPresence.None, muted.Latest.Presence);
        Assert.Equal(2, muted.Latest.ConstantSeconds, 0.001);
        Assert.Equal(Db.Floor, muted.Latest.SlowRmsDb);

        var low = new LevelMeter();
        Feed(low, Signals.WhiteNoise(Rate, 3, -80, 1));
        Assert.Equal(SignalPresence.VeryLow, low.Latest.Presence);
        Feed(low, Signals.WhiteNoise(Rate, 3, -50, 1), start: 3);
        Assert.Equal(SignalPresence.Present, low.Latest.Presence);
    }

    [Fact]
    public void Clipping_is_reported_with_time_and_count()
    {
        var meter = new LevelMeter();
        var signal = Signals.Sine(Rate, 2, 440, -12);
        for (var i = 0; i < 4800; i++) signal[i] = Math.Clamp(signal[i] * 6, -1f, 1f);
        Feed(meter, signal.AsSpan(0, 4800));
        Assert.True(meter.Latest.Clipped);
        Assert.InRange(meter.Latest.LastClipTime, 0.09, 0.1);
        var count = meter.Latest.ClippedSamples;
        Assert.True(count > 1000);
        Feed(meter, signal.AsSpan(4800), start: 0.1);
        Assert.False(meter.Latest.Clipped);
        Assert.Equal(count, meter.Latest.ClippedSamples);
    }

    [Fact]
    public void Unusable_samples_do_not_poison_the_meter()
    {
        var meter = new LevelMeter();
        var signal = Signals.Sine(Rate, 2, 1000, -20);
        signal[500] = float.NaN;
        signal[900] = float.PositiveInfinity;
        Feed(meter, signal);
        Assert.Equal(-20, meter.Latest.FastRmsDb, 0.1f);
    }

    [Fact]
    public void Steady_state_does_not_allocate()
    {
        var meter = new LevelMeter();
        var signal = Signals.Sine(Rate, 1, 1000, -20);
        Feed(meter, signal);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Feed(meter, signal, start: 1);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

public class ClipDetectorTests
{
    [Theory]
    [InlineData(48000, 50, 0.995)]
    [InlineData(48000, 997, 1.0)]
    [InlineData(48000, 12000, 1.0)]
    [InlineData(192000, 50, 0.999)]
    [InlineData(192000, 40, 0.7)]
    public void Loud_clean_sines_are_not_clipping(int rate, double hz, double amplitude)
    {
        var detector = new ClipDetector(rate);
        detector.Process(Signals.Sine(rate, 2, hz, 20 * Math.Log10(amplitude), 0.3));
        Assert.Equal(0, detector.ClippedSamples);
    }

    [Theory]
    [InlineData(48000, 50)]
    [InlineData(48000, 1000)]
    [InlineData(192000, 1000)]
    public void Hard_clipping_counts_every_flattened_sample(int rate, double hz)
    {
        var signal = Signals.Sine(rate, 1, hz, 3); // 3 dB over full scale
        var expected = 0;
        for (var i = 0; i < signal.Length; i++)
        {
            if (MathF.Abs(signal[i]) >= 1) expected++;
            signal[i] = Math.Clamp(signal[i], -1f, 1f);
        }

        var detector = new ClipDetector(rate);
        detector.Process(signal);
        Assert.Equal(expected, detector.HardClippedSamples, expected * 0.02);
        Assert.Equal(0, detector.UpstreamClippedSamples);
    }

    [Fact]
    public void Clipping_before_an_attenuator_is_recognised()
    {
        var signal = Signals.Sine(48000, 1, 300, 3);
        for (var i = 0; i < signal.Length; i++) signal[i] = 0.7f * Math.Clamp(signal[i], -1f, 1f);
        var detector = new ClipDetector(48000);
        detector.Process(signal);
        Assert.Equal(0, detector.HardClippedSamples);
        Assert.True(detector.UpstreamClippedSamples > 20000);
    }

    [Fact]
    public void Overs_count_as_clipping()
    {
        var signal = Signals.Sine(48000, 1, 1000, 1);
        var expected = signal.Count(v => MathF.Abs(v) > 1);
        var detector = new ClipDetector(48000);
        detector.Process(signal);
        Assert.Equal(expected, detector.Overs);
        Assert.Equal(expected, detector.ClippedSamples);
    }

    [Fact]
    public void Noise_is_not_clipping_and_block_size_does_not_matter()
    {
        var noise = Signals.WhiteNoise(48000, 5, -9, 4);
        var whole = new ClipDetector(48000);
        whole.Process(noise);
        Assert.Equal(whole.Overs, whole.ClippedSamples);

        var clipped = Array.ConvertAll(noise, v => Math.Clamp(v * 8, -1f, 1f));
        var once = new ClipDetector(48000);
        once.Process(clipped);
        var pieces = new ClipDetector(48000);
        for (var i = 0; i < clipped.Length; i += 7) pieces.Process(clipped.AsSpan(i, Math.Min(7, clipped.Length - i)));
        Assert.True(once.ClippedSamples > 1000);
        Assert.Equal(once.ClippedSamples, pieces.ClippedSamples);
    }
}
