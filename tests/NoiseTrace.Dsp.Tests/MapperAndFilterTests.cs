using NoiseTrace.Core;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Dsp.Tests;

public class LogSpectrumMapperTests
{
    private const double BinHz = 48000.0 / 16384;
    private const int Bins = 8193;

    [Fact]
    public void Log_axis_matches_the_recorded_spectrogram_rows()
    {
        var mapper = new LogSpectrumMapper(Bins, BinHz, 256, 20, 24000);
        var series = new SpectrogramSeries { Bins = 256, MinHz = 20, MaxHz = 24000, FloorDb = -130, CeilingDb = -10 };
        for (var row = 0; row < 256; row++)
        {
            Assert.Equal(series.RowToHz(row), mapper.HzAt(row + 0.5), 1e-6 * series.RowToHz(row));
            Assert.Equal(row + 0.5, mapper.ColumnAt(series.RowToHz(row)), 1e-6);
        }
    }

    [Theory]
    [InlineData(FrequencyScale.Logarithmic)]
    [InlineData(FrequencyScale.Linear)]
    public void Every_single_bin_peak_survives_at_full_level(FrequencyScale scale)
    {
        var mapper = new LogSpectrumMapper(Bins, BinHz, 300, 20, 24000, scale);
        var bins = new float[Bins];
        var columns = new float[300];
        for (var k = 8; k < Bins - 1; k += 13)
        {
            Array.Fill(bins, -100);
            bins[k] = -20;
            mapper.Map(bins, columns);
            var column = Array.IndexOf(columns, columns.Max());
            Assert.Equal(-20, columns[column]);
            Assert.InRange(k * BinHz, mapper.HzAt(column) - 1e-6, mapper.HzAt(column + 1) + 1e-6);
        }
    }

    [Fact]
    public void Fine_columns_interpolate_between_bins()
    {
        var mapper = new LogSpectrumMapper(101, 10, 1000, 0, 1000, FrequencyScale.Linear);
        var bins = new float[101];
        for (var i = 0; i < bins.Length; i++) bins[i] = -i;
        var columns = new float[1000];
        mapper.Map(bins, columns);
        for (var c = 0; c < 1000; c++)
            Assert.Equal(-mapper.HzAt(c + 0.5) / 10, columns[c], 0.051); // exact, or the bin centre inside the column
    }

    [Fact]
    public void Columns_beyond_the_spectrum_are_NaN()
    {
        var mapper = new LogSpectrumMapper(513, 8000.0 / 1024, 100, 20, 20000);
        var columns = new float[100];
        mapper.Map(new float[513], columns);
        for (var c = 0; c < 100; c++)
            Assert.Equal(mapper.HzAt(c) > 4000, float.IsNaN(columns[c]));
    }
}

public class FilterTests
{
    private const double Rate = 48000;

    [Fact]
    public void Cookbook_filters_have_their_defining_gains()
    {
        static double DbAt(BiquadCoefficients c, double hz) => 20 * Math.Log10(c.Magnitude(Rate, hz));

        var lowPass = BiquadCoefficients.LowPass(Rate, 1000);
        Assert.Equal(0, DbAt(lowPass, 1), 0.001);
        Assert.Equal(-3.01, DbAt(lowPass, 1000), 0.01);
        Assert.Equal(-24.1, DbAt(lowPass, 4000), 0.6);

        var highPass = BiquadCoefficients.HighPass(Rate, 1000);
        Assert.Equal(0, DbAt(highPass, 23990), 0.001);
        Assert.Equal(-3.01, DbAt(highPass, 1000), 0.01);
        Assert.Equal(-40, DbAt(highPass, 100), 0.1);

        var bandPass = BiquadCoefficients.BandPass(Rate, 3000, 10);
        Assert.Equal(0, DbAt(bandPass, 3000), 0.001);
        // Analogue band edge for Q = 10, moved by the frequency warping of the bilinear transform.
        var edge = Rate / Math.PI * Math.Atan(Math.Tan(Math.PI * 3000 / Rate) * (Math.Sqrt(1 + 1 / 400.0) + 1 / 20.0));
        Assert.Equal(-3.01, DbAt(bandPass, edge), 0.001);

        Assert.True(DbAt(BiquadCoefficients.Notch(Rate, 3000, 10), 3000) < -200);
        Assert.Equal(6, DbAt(BiquadCoefficients.Peaking(Rate, 3000, 2, 6), 3000), 0.001);
        Assert.Equal(6, DbAt(BiquadCoefficients.LowShelf(Rate, 1000, 6), 1), 0.001);
        Assert.Equal(0, DbAt(BiquadCoefficients.LowShelf(Rate, 1000, 6), 23000), 0.001);
        Assert.Equal(-9, DbAt(BiquadCoefficients.HighShelf(Rate, 1000, -9), 23990), 0.001);
        Assert.Equal(0, DbAt(BiquadCoefficients.HighShelf(Rate, 1000, -9), 1), 0.001);
        Assert.Throws<ArgumentOutOfRangeException>(() => BiquadCoefficients.LowPass(Rate, 24000));
    }

    [Fact]
    public void Filtering_agrees_with_the_computed_response()
    {
        var filter = BiquadFilter.HighPass4(Rate, 2000);
        foreach (var hz in new[] { 500.0, 2000, 5000 })
        {
            filter.Reset();
            var sine = Signals.Sine((int)Rate, 1, hz, 0);
            filter.Process(sine, sine);
            double sum = 0;
            for (var i = 24000; i < 48000; i++) sum += sine[i] * (double)sine[i];
            Assert.Equal(filter.Magnitude(Rate, hz), Math.Sqrt(2 * sum / 24000), 0.0005);
        }

        Assert.Equal(-3.01, 20 * Math.Log10(filter.Magnitude(Rate, 2000)), 0.01);
        Assert.Equal(-3.01, 20 * Math.Log10(BiquadFilter.LowPass4(Rate, 2000).Magnitude(Rate, 2000)), 0.01);
    }

    [Theory]
    [InlineData(8000)]
    [InlineData(48000)]
    [InlineData(192000)]
    public void Dc_blocker_removes_offsets_and_keeps_low_tones(int rate)
    {
        var offset = new float[2 * rate];
        Array.Fill(offset, 0.3f);
        new DcBlocker(rate).Process(offset, offset);
        Assert.All(offset, v => Assert.Equal(0, v, 1e-6f)); // settled from the first sample

        var tone = Signals.Sine(rate, 4, 25, -10);
        new DcBlocker(rate).Process(tone, tone);
        double sum = 0;
        for (var i = 2 * rate; i < 4 * rate; i++) sum += tone[i] * (double)tone[i];
        // First-order high-pass at 5 Hz: -10 log10(1 + (5/25)^2) = -0.17 dB.
        Assert.Equal(-10.17, Db.FromPower(2 * sum / (2 * rate)), 0.02);
    }
}

public class SynthesisBasicsTests
{
    private static double LevelDb(ReadOnlySpan<float> x)
    {
        double sum = 0;
        foreach (var v in x) sum += (double)v * v;
        return 10 * Math.Log10(2 * sum / x.Length);
    }

    [Fact]
    public void Noise_has_the_requested_level_and_is_reproducible()
    {
        var white = Signals.WhiteNoise(48000, 10, -33, 7);
        var pink = Signals.PinkNoise(48000, 20, -33, 7);
        Assert.Equal(-33, LevelDb(white), 0.05);
        Assert.Equal(-33, LevelDb(pink), 0.5);
        Assert.Equal(white, Signals.WhiteNoise(48000, 10, -33, 7));
        Assert.Equal(pink, Signals.PinkNoise(48000, 20, -33, 7));
        Assert.NotEqual(white, Signals.WhiteNoise(48000, 10, -33, 8));
    }

    [Fact]
    public void Gated_resonance_reads_its_level_while_open()
    {
        var always = Signals.GatedResonance(48000, 10, 7500, 8, 60, 1, -30, 3);
        Assert.Equal(-30, LevelDb(always.AsSpan(4800)), 0.15);
        var half = Signals.GatedResonance(48000, 10, 7500, 8, 60, 0.5, -30, 3);
        Assert.Equal(-33, LevelDb(half), 0.25);
    }
}
