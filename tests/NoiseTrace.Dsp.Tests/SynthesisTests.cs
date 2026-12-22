using NoiseTrace.Core;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Dsp.Tests;

public class SynthesisTests
{
    private const int Rate = 48000;

    private static double LevelDb(ReadOnlySpan<float> x)
    {
        double sum = 0;
        foreach (var v in x) sum += (double)v * v;
        return 10 * Math.Log10(2 * sum / x.Length + 1e-30);
    }

    /// <summary>Level of one frequency by correlation with a Hann-windowed sine and cosine; independent of the FFT code.</summary>
    private static double ToneDb(ReadOnlySpan<float> x, double hz)
    {
        double re = 0, im = 0, sum = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / x.Length);
            var (sin, cos) = Math.SinCos(2 * Math.PI * (hz * i / Rate % 1));
            re += w * x[i] * cos;
            im += w * x[i] * sin;
            sum += w;
        }

        return 20 * Math.Log10(2 * Math.Sqrt(re * re + im * im) / sum + 1e-12);
    }

    [Fact]
    public void Sines_have_exact_level_and_phase()
    {
        var sine = Signals.Sine(Rate, 1, 1000, -6, Math.PI / 2);
        Assert.Equal(Db.ToAmplitude(-6), sine[0], 1e-6);
        Assert.Equal(-6, LevelDb(sine), 0.001);
        Assert.Equal(-6, ToneDb(sine, 1000), 0.001);
    }

    [Fact]
    public void Comb_contains_the_requested_harmonics()
    {
        var comb = Signals.HarmonicComb(Rate, 1, 100, 6, -20, rollOff: 1, oddOnly: true);
        Assert.Equal(-20, ToneDb(comb, 100), 0.01);
        Assert.Equal(-20 - 20 * Math.Log10(3), ToneDb(comb, 300), 0.01);
        Assert.Equal(-20 - 20 * Math.Log10(5), ToneDb(comb, 500), 0.01);
        Assert.True(ToneDb(comb, 200) < -100);
        Assert.True(ToneDb(comb, 700) < -100);
    }

    [Fact]
    public void Modulated_tones_have_the_textbook_sidebands()
    {
        var am = Signals.AmTone(Rate, 1, 2000, 50, 0.5, -20);
        Assert.Equal(-20, ToneDb(am, 2000), 0.01);
        Assert.Equal(-20 + 20 * Math.Log10(0.25), ToneDb(am, 2050), 0.01); // depth / 2

        // FM with index 1: Bessel values J0(1) = 0.7652, J1(1) = 0.4401.
        var fm = Signals.FmTone(Rate, 1, 2000, 50, 50, -20);
        Assert.Equal(-20 + 20 * Math.Log10(0.7652), ToneDb(fm, 2000), 0.02);
        Assert.Equal(-20 + 20 * Math.Log10(0.4401), ToneDb(fm, 1950), 0.02);
    }

    [Fact]
    public void Sweeps_pass_their_frequencies_at_the_right_time()
    {
        static double ZeroCrossingHz(ReadOnlySpan<float> x)
        {
            var crossings = 0;
            for (var i = 1; i < x.Length; i++)
                if (x[i - 1] < 0 != x[i] < 0) crossings++;
            return crossings / 2.0 / (x.Length / (double)Rate);
        }

        var linear = Signals.LinearSweep(Rate, 10, 1000, 5000, -10);
        var log = Signals.LogSweep(Rate, 10, 100, 10000, -10);
        Assert.Equal(3000, ZeroCrossingHz(linear.AsSpan(5 * Rate - 2400, 4800)), 15.0);
        Assert.Equal(1000, ZeroCrossingHz(log.AsSpan(5 * Rate - 4800, 9600)), 15.0);
        Assert.Equal(-10, LevelDb(log), 0.05);
    }

    [Fact]
    public void Event_times_follow_their_process()
    {
        var periodic = Signals.PeriodicTimes(10, 20, 0.01);
        Assert.Equal(200, periodic.Length);
        Assert.Equal(0.05, periodic[101] - periodic[100], 1e-9);
        var jittered = Signals.PeriodicTimes(100, 20, 0, 0.01);
        var intervals = jittered.Zip(jittered.Skip(1), (a, b) => b - a).ToArray();
        Assert.Equal(0.05, intervals.Average(), 1e-4);
        Assert.Equal(0.0005 * Math.Sqrt(2), Math.Sqrt(intervals.Average(d => (d - 0.05) * (d - 0.05))), 1e-4);

        var poisson = Signals.PoissonTimes(1000, 5, 3);
        Assert.InRange(poisson.Length, 4780, 5220); // 5000 +- 3 sigma
        var gaps = poisson.Zip(poisson.Skip(1), (a, b) => b - a).ToArray();
        Assert.Equal(gaps.Average(), Math.Sqrt(gaps.Average(g => Math.Pow(g - gaps.Average(), 2))), 0.02); // sd = mean
    }

    [Fact]
    public void Bursts_start_at_their_times_and_decay()
    {
        double Level(double from, double to)
        {
            double power = 0;
            for (var seed = 0; seed < 40; seed++)
            {
                var burst = Signals.Bursts(Rate, 0.5, [0.1], 0.01, -20, seed);
                for (var i = (int)(from * Rate); i < (int)(to * Rate); i++) power += burst[i] * (double)burst[i];
            }

            return 10 * Math.Log10(2 * power / 40 / ((to - from) * Rate) + 1e-30);
        }

        Assert.True(Level(0, 0.1) < -200);
        Assert.Equal(-20, Level(0.1, 0.1005), 0.8);
        Assert.Equal(-20 - 8.686, Level(0.11, 0.1105), 0.9); // one time constant later
    }

    [Fact]
    public void Compressor_follows_its_static_curve_and_time_constants()
    {
        var settings = new CompressorSettings { ThresholdDb = -40, Ratio = 4, AttackSeconds = 0.05, ReleaseSeconds = 1 };
        var signal = Signals.WithGain(Signals.Sine(Rate, 12, 1000, -40), Rate, t => t is > 2 and < 6 ? 20 : 0);
        var result = Effects.Compress(signal, Rate, settings);
        Assert.Equal(-40, LevelDb(result.AsSpan(Rate, Rate)), 0.1);
        Assert.Equal(-35, LevelDb(result.AsSpan(5 * Rate, Rate / 2)), 0.1);      // 20 dB over the threshold become 5
        Assert.Equal(-40 - 15 * Math.Exp(-1), LevelDb(result.AsSpan(7 * Rate, 480)), 0.2); // recovering after one second
        Assert.Equal(-40, LevelDb(result.AsSpan(11 * Rate, Rate / 2)), 0.2);
    }

    [Fact]
    public void Spectral_gate_passes_tones_and_suppresses_steady_noise()
    {
        var noise = Signals.WhiteNoise(Rate, 8, -50, 1);
        var gated = Effects.SpectralGate(noise, Rate);
        Assert.True(LevelDb(gated.AsSpan(4 * Rate)) < -55);
        var open = Effects.SpectralGate(noise, Rate, new SpectralGateSettings { ThresholdDb = -200 });
        for (var i = 0; i < noise.Length; i++) Assert.Equal(noise[i], open[i], 1e-5f); // an open gate is transparent
    }

    [Theory]
    [InlineData(4000)]
    [InlineData(16000)]
    public void Brick_wall_is_flat_below_and_empty_above_the_cutoff(double cutoff)
    {
        foreach (var hz in new[] { 0.5 * cutoff, 0.95 * cutoff })
        {
            var tone = Signals.Sine(Rate, 1, hz, -10);
            var filtered = Effects.BrickWallLowPass(tone, Rate, cutoff);
            for (var i = 2000; i < Rate - 2000; i++) Assert.Equal(tone[i], filtered[i], 2e-5f); // no delay, no ripple
        }

        var above = Effects.BrickWallLowPass(Signals.Sine(Rate, 1, cutoff + 300, -10), Rate, cutoff);
        Assert.True(LevelDb(above.AsSpan(2000, 44000)) < -95);
    }

    [Fact]
    public void Shaped_noise_has_the_requested_spectrum()
    {
        // Two plateaus 20 dB apart.
        var noise = Signals.ShapedNoise(Rate, 30, -20, 5, hz => hz < 6000 ? 1 : 0.01);
        var frames = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(Rate), noise).Frames;
        var bands = AnalysisConfig.ForSampleRate(Rate).Bands;
        var low = bands.ToList().FindIndex(b => Math.Abs(b.CenterHz - 3162) < 1);
        var high = bands.ToList().FindIndex(b => Math.Abs(b.CenterHz - 12589) < 1);
        double Density(int band) => 10 * Math.Log10(
            frames.Average(f => Db.ToPower(f.BandDb[band])) / (bands[band].HighHz - bands[band].LowHz));
        Assert.Equal(20, Density(low) - Density(high), 0.1);
        Assert.Equal(-20, LevelDb(noise), 0.1);
    }
}
