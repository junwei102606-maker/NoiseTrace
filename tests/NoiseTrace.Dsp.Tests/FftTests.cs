using System.Numerics;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Dsp.Tests;

public class FftTests
{
    /// <summary>Textbook DFT of one bin in double precision with exactly reduced angles.</summary>
    private static Complex DirectDft(ReadOnlySpan<float> x, int bin)
    {
        double re = 0, im = 0;
        for (var n = 0; n < x.Length; n++)
        {
            var (sin, cos) = Math.SinCos(-2 * Math.PI * ((long)n * bin % x.Length) / x.Length);
            re += x[n] * cos;
            im += x[n] * sin;
        }

        return new Complex(re, im);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(1024)]
    [InlineData(2048)]
    public void Forward_matches_a_direct_DFT_in_every_bin(int size)
    {
        var x = Signals.WhiteNoise(size, 1, -10, seed: size);
        var fft = new Fft(size);
        var re = new float[fft.BinCount];
        var im = new float[fft.BinCount];
        fft.Forward(x, re, im);

        var rms = Math.Sqrt(x.Sum(v => (double)v * v)); // expected magnitude of a bin
        for (var k = 0; k < fft.BinCount; k++)
        {
            var expected = DirectDft(x, k);
            Assert.True((expected - new Complex(re[k], im[k])).Magnitude < 2e-6 * rms, $"bin {k}");
        }
    }

    [Theory]
    [InlineData(4096)]
    [InlineData(8192)]
    [InlineData(16384)]
    [InlineData(32768)]
    [InlineData(65536)]
    public void Forward_matches_a_direct_DFT_in_sampled_bins_of_large_sizes(int size)
    {
        var x = Signals.WhiteNoise(size, 1, -10, seed: 3);
        var fft = new Fft(size);
        var re = new float[fft.BinCount];
        var im = new float[fft.BinCount];
        fft.Forward(x, re, im);

        var rms = Math.Sqrt(x.Sum(v => (double)v * v));
        int[] bins = [0, 1, 2, 3, 17, size / 8 - 1, size / 8, size / 4 - 1, size / 4, size / 4 + 1, size / 3, size / 2 - 1, size / 2];
        foreach (var k in bins)
            Assert.True((DirectDft(x, k) - new Complex(re[k], im[k])).Magnitude < 3e-6 * rms, $"bin {k}");
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(16384)]
    [InlineData(65536)]
    public void Parseval_holds(int size)
    {
        var x = Signals.WhiteNoise(size, 1, 0, seed: 5);
        var fft = new Fft(size);
        var re = new float[fft.BinCount];
        var im = new float[fft.BinCount];
        fft.Forward(x, re, im);

        double time = 0, frequency = 0;
        foreach (var v in x) time += (double)v * v;
        for (var k = 0; k < fft.BinCount; k++)
            frequency += ((double)re[k] * re[k] + (double)im[k] * im[k]) * (k == 0 || k == size / 2 ? 1 : 2);
        Assert.Equal(1, frequency / size / time, 1e-6);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(4096)]
    [InlineData(1 << 17)]
    public void Inverse_undoes_forward(int size)
    {
        var x = Signals.WhiteNoise(size, 1, -6, seed: 8);
        var fft = new Fft(size);
        var re = new float[fft.BinCount];
        var im = new float[fft.BinCount];
        var y = new float[size];
        fft.Forward(x, re, im);
        fft.Inverse(re, im, y);
        for (var i = 0; i < size; i++) Assert.Equal(x[i], y[i], 2e-6f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(1000)]
    [InlineData(1 << 21)]
    public void Unsupported_sizes_are_rejected(int size) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Fft(size));

    [Fact]
    public void Transforms_do_not_allocate()
    {
        var fft = new Fft(4096);
        var x = new float[4096];
        var re = new float[fft.BinCount];
        var im = new float[fft.BinCount];
        fft.Forward(x, re, im);
        fft.Inverse(re, im, x);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10; i++)
        {
            fft.Forward(x, re, im);
            fft.Inverse(re, im, x);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

public class SpectralWindowTests
{
    /// <summary>Expected values: research table 3.1 (coherent gain and noise bandwidth at N = 2048).</summary>
    [Theory]
    [InlineData(WindowKind.Rectangular, 1.000, 1.000)]
    [InlineData(WindowKind.Hann, 0.500, 1.500)]
    [InlineData(WindowKind.Hamming, 0.540, 1.363)]
    [InlineData(WindowKind.Blackman, 0.420, 1.727)]
    [InlineData(WindowKind.BlackmanHarris, 0.359, 2.004)]
    [InlineData(WindowKind.FlatTop, 0.216, 3.770)]
    public void Gains_match_published_values(WindowKind kind, double coherentGain, double noiseBandwidth)
    {
        var window = new SpectralWindow(kind, 2048);
        Assert.Equal(coherentGain, window.CoherentGain, 0.0006);
        Assert.Equal(noiseBandwidth, window.NoiseBandwidthBins, 0.0006);
    }

    [Theory]
    [InlineData(WindowKind.Hann)]
    [InlineData(WindowKind.Hamming)]
    [InlineData(WindowKind.Blackman)]
    [InlineData(WindowKind.BlackmanHarris)]
    [InlineData(WindowKind.FlatTop)]
    public void Windows_are_periodic_and_peak_at_one(WindowKind kind)
    {
        var w = new SpectralWindow(kind, 1024).Coefficients;
        Assert.Equal(1f, w[512], 1e-6f);
        for (var i = 1; i < 512; i++) Assert.Equal(w[i], w[1024 - i], 1e-6f);
    }
}

public class PowerSpectrumTests
{
    public static TheoryData<WindowKind, int> WindowsAndSizes()
    {
        var data = new TheoryData<WindowKind, int>();
        foreach (var kind in Enum.GetValues<WindowKind>())
            foreach (var size in new[] { 1024, 4096, 16384, 65536 })
                data.Add(kind, size);
        return data;
    }

    [Theory]
    [MemberData(nameof(WindowsAndSizes))]
    public void Full_scale_sine_reads_0_dBFS_with_any_window_and_size(WindowKind kind, int size)
    {
        const int rate = 48000;
        var bin = size / 8 + 3;
        var sine = Signals.Sine(rate, size / (double)rate, bin * (double)rate / size, 0, 0.7);
        var spectrum = new PowerSpectrum(size, kind);
        var power = new float[spectrum.BinCount];
        var db = new float[spectrum.BinCount];
        spectrum.Compute(sine, power);
        PowerSpectrum.ToDb(power, db);

        Assert.Equal(0, db[bin], 0.001f);
        Assert.Equal(bin, Array.IndexOf(db, db.Max()));
        Assert.Equal(0, 10 * Math.Log10(power.Sum(p => (double)p) / spectrum.NoiseBandwidthBins), 0.001);
    }

    [Theory]
    [MemberData(nameof(WindowsAndSizes))]
    public void Noise_power_summed_over_bins_equals_the_AES17_level(WindowKind kind, int size)
    {
        const int rate = 48000;
        var noise = Signals.WhiteNoise(rate, 20.0 * size / rate, -23, seed: 11);
        var spectrum = new PowerSpectrum(size, kind);
        var power = new float[spectrum.BinCount];
        double bins = 0, samples = 0;
        for (var frame = 0; frame < 20; frame++)
        {
            var part = noise.AsSpan(frame * size, size);
            spectrum.Compute(part, power);
            foreach (var p in power) bins += p;
            // Independent reference: windowed mean square in the time domain, full-scale sine = 1/2.
            for (var i = 0; i < size; i++)
            {
                var v = (double)part[i] * spectrum.Window.Coefficients[i];
                samples += v * v;
            }
        }

        var fromBins = 10 * Math.Log10(bins / 20 / spectrum.NoiseBandwidthBins);
        var fromSamples = 10 * Math.Log10(2 * samples / 20 / spectrum.Window.SumOfSquares);
        Assert.Equal(fromSamples, fromBins, 0.001);
        Assert.Equal(-23, fromBins, size == 1024 ? 0.3 : 0.15);
    }

    [Fact]
    public void ToDb_matches_the_scalar_definition_and_clamps()
    {
        float[] power = [0, 1e-30f, 1e-16f, 1e-12f, 3e-7f, 0.5f, 1, 2, 100, float.Epsilon, 1e-15f];
        var db = new float[power.Length];
        PowerSpectrum.ToDb(power, db);
        for (var i = 0; i < power.Length; i++)
            Assert.Equal(NoiseTrace.Core.Db.FromPower(power[i]), db[i], 0.0005f);
        Assert.All(db, v => Assert.True(v >= NoiseTrace.Core.Db.Floor));
    }
}
