using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Dsp.Synthesis;
using NoiseTrace.Verification.Engine;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>The measurements behind the checks, on data whose truth is known.</summary>
public class MeasurementTests
{
    private static BlockTimeline Timeline(double seconds, double ppm, double jitter, Func<int, double>? gapBefore = null, bool announced = true, double wander = 0)
    {
        const int rate = 48000, block = 480;
        var line = new BlockTimeline();
        var random = new Random(3);
        double time = 50, slow = 0;
        for (var i = 0; i * 0.01 < seconds; i++)
        {
            var gap = gapBefore?.Invoke(i) ?? 0;
            time += gap;
            slow = 0.999 * slow + wander * (random.NextDouble() - 0.5); // a deviation that lasts for seconds, as real clocks have
            line.Add(time + jitter * (random.NextDouble() - 0.5) * 2 + slow, rate, block, gap > 0 && announced ? AudioBlockFlags.Discontinuity : AudioBlockFlags.None);
            time += 0.01 / (1 + ppm * 1e-6);
        }
        return line;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(80)]
    [InlineData(-450)]
    [InlineData(5000)]
    public void The_speed_of_a_clock_is_found_within_its_uncertainty(double ppm)
    {
        var fit = Timeline(120, ppm, 0.002).FitClock()!;
        Assert.InRange(ppm, fit.Ppm - 1.5 * fit.Uncertainty, fit.Ppm + 1.5 * fit.Uncertainty);
        Assert.InRange(fit.Uncertainty, 0.1, 10);
    }

    /// <summary>Slow wandering makes neighbouring times resemble each other. Whoever ignores that promises far too much.</summary>
    [Fact]
    public void The_uncertainty_is_honest_for_a_wandering_clock()
    {
        var hits = 0;
        for (var i = 0; i < 20; i++)
        {
            var truth = 10 * i;
            var random = new Random(i);
            var line = new BlockTimeline();
            double time = 0, slow = 0;
            for (var n = 0; n < 6000; n++)
            {
                slow = 0.998 * slow + 2e-5 * (random.NextDouble() - 0.5);
                line.Add(time + slow, 48000, 480, AudioBlockFlags.None);
                time += 0.01 / (1 + truth * 1e-6);
            }
            var fit = line.FitClock()!;
            if (Math.Abs(fit.Ppm - truth) <= fit.Uncertainty) hits++;
        }
        Assert.InRange(hits, 16, 20); // 95 % promised, some slack for twenty tries
    }

    [Fact]
    public void Interruptions_do_not_disturb_the_clock_and_are_counted()
    {
        foreach (var announced in new[] { true, false })
        {
            var line = Timeline(100, 200, 0.001, i => i is 2000 or 7000 ? 0.4 : 0, announced);
            Assert.Equal(200, line.FitClock()!.Ppm, 5.0);
            Assert.Equal(2, line.Interruptions);
            Assert.Equal(0.8, line.LostSeconds, 2);
            Assert.Equal(0.4, line.LongestGap, 2);
            Assert.InRange(line.JitterMs, 0.3, 1);
        }
        Assert.Null(Timeline(5, 0, 0).FitClock()); // too short to say anything
        Assert.Equal(0, Timeline(20, 0, 0.004).Interruptions); // scatter is no gap
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.2)]
    [InlineData(2.0)]
    public void The_delay_of_a_reading_is_found(double delay)
    {
        (double, double)[] work = [(20, 22.5), (26.25, 28.75), (32.5, 35)];
        var random = new Random(5);
        var readings = Enumerable.Range(5, 40).Select(t => ((double)t, 10 + random.NextDouble() + work.Sum(w => 6 * Math.Max(0, Math.Min(w.Item2, t - delay) - Math.Max(w.Item1, t - delay - 1))))).ToList();
        var found = DelayEstimator.Estimate(readings, work)!;
        Assert.Equal(delay, found.Seconds, 0.35);
        Assert.Equal(0.5, found.Uncertainty, 0.01);
        Assert.InRange(found.Rise, 4, 7);
    }

    [Fact]
    public void A_delay_that_cannot_be_seen_is_not_invented()
    {
        (double, double)[] work = [(20, 22.5), (26.25, 28.75), (32.5, 35)];
        var wrong = 0;
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            if (DelayEstimator.Estimate([.. Enumerable.Range(5, 40).Select(t => ((double)t, 10 + 5 * random.NextDouble()))], work) is not null) wrong++;
        }
        Assert.InRange(wrong, 0, 4);
        Assert.Null(DelayEstimator.Estimate([(1, 1), (2, 2)], work));
        Assert.Null(DelayEstimator.Estimate([.. Enumerable.Range(5, 40).Select(t => ((double)t, 10.0))], work));
    }

    [Fact]
    public void Jumps_are_missing_samples_and_not_ordinary_sounds()
    {
        static long Count(float[] x)
        {
            var c = new JumpCounter();
            for (var i = 0; i + 480 <= x.Length; i += 480) c.Process(x.AsSpan(i, 480), i == 0);
            return c.Count;
        }
        const int rate = 48000;
        Assert.Equal(0, Count(Signals.WhiteNoise(rate, 20, -40, 1)));
        Assert.Equal(0, Count(Signals.Sine(rate, 5, 8000, -3)));
        Assert.Equal(0, Count(Signals.Mix(Signals.WhiteNoise(rate, 5, -50, 1), Signals.Bursts(rate, 5, [1, 2, 3, 4], 0.004, -10, 2)))); // real clicks
        Assert.Equal(0, Count(new float[rate]));
        var hum = Signals.Mix(Signals.Sine(rate, 5, 100, -10), Signals.WhiteNoise(rate, 5, -70, 1));
        Assert.Equal(0, Count(hum));
        // Sixty samples left out where the hum rises, three times.
        float[] cut = [.. hum[..rate], .. hum[(rate + 60)..(2 * rate)], .. hum[(2 * rate + 60)..(3 * rate)], .. hum[(3 * rate + 60)..]];
        Assert.Equal(3, Count(cut));
    }

    [Fact]
    public void A_digest_finds_a_single_changed_sample()
    {
        var x = Signals.WhiteNoise(48000, 1, -20, 1);
        static SampleDigest Of(float[] samples, int piece) { var d = new SampleDigest(); foreach (var p in samples.Chunk(piece)) d.Add(p); return d; }
        Assert.Equal(0, Of(x, 480).Differences(Of(x, 777)));
        var y = (float[])x.Clone();
        y[30000] += 0.001f;
        Assert.Equal(1, Of(x, 480).Differences(Of(y, 480)));
        Assert.Equal(1, Of(x, 480).Differences(Of(x[..^1], 480)));
        Assert.True(Of(x, 480).Differences(Of(x[1..], 480)) > 10); // moved by one
    }

    [Fact]
    public void A_rise_of_the_load_is_noticed_and_a_short_peak_is_not()
    {
        SensorDescriptor[] sensors = [.. FakeHardware.Standard];
        static Reading At(double t, float cpu, float gpu) => new(t, t, [cpu, gpu, float.NaN, 0]);
        var before = Enumerable.Range(0, 20).Select(t => At(t, 5 + t % 3, 2)).ToList();
        var baseline = new LoadBaseline(sensors, before, 0, 20, []);
        Assert.True(baseline.CanNotice);
        Assert.False(baseline.HasRisen(before));
        Assert.False(baseline.HasRisen([.. before, At(21, 60, 2), At(22, 6, 2), At(23, 6, 2)]));
        Assert.False(baseline.HasRisen([.. before, At(21, 60, 2), At(22, 60, 2)]));
        Assert.True(baseline.HasRisen([.. before, At(21, 8, 40), At(22, 8, 45), At(23, 8, 50)]));
        Assert.False(new LoadBaseline([], before, 0, 20, []).CanNotice);
    }

    [Fact]
    public void Readings_that_fail_and_come_back_are_counted()
    {
        static Reading At(double t, params float[] v) => new(t, t, v);
        Assert.Equal(1, Readings.Recovered([.. FakeHardware.Standard.Take(3)], [At(1, 1, 1, float.NaN), At(2, float.NaN, 1, float.NaN), At(3, 1, 1, 1)]));
        Assert.Empty(Readings.Of(FakeHardware.Standard, [At(1, float.NaN, 1, 1, 1)], SensorRole.CpuLoad)); // missing, not zero
    }
}
