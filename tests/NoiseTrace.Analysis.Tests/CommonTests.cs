using NoiseTrace.Analysis.Common;
using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Analysis.Tests;

public class CommonTests
{
    [Fact]
    public void Robust_statistics_match_hand_computed_values()
    {
        Assert.Equal(3, RobustStats.Median([5, 1, 3]));
        Assert.Equal(2.5, RobustStats.Median([4, 1, 2, 3]));
        Assert.True(double.IsNaN(RobustStats.Median([])));
        // Deviations from 3: 2, 1, 0, 1, 97 -> median 1.
        Assert.Equal(1, RobustStats.Mad([1, 2, 3, 4, 100], 3));
        Assert.Equal(1.4826, RobustStats.RobustSigma([1, 2, 3, 4, 100]), 1e-9);
        Assert.Equal(1.75, RobustStats.PercentileSorted([1, 2, 3, 4], 0.25), 1e-12);
        Assert.Equal(6, RobustStats.Gcd(18, 24));
        Assert.Equal([1.5, 2, 9, 9, 10], RobustStats.MovingMedian([1, 2, 9, 9, 11], 3));
    }

    [Fact]
    public void Theil_Sen_ignores_outliers_also_after_reduction_to_block_medians()
    {
        var random = new NoiseRandom(4);
        var x = new double[2000];
        var y = new double[2000];
        for (var i = 0; i < x.Length; i++)
        {
            x[i] = i * 0.085;
            y[i] = 500 + 0.25 * x[i] + 0.05 * random.NextGaussian() + (random.NextUniform() < 0.1 ? 80 : 0);
        }

        Assert.Equal(0.25, RobustStats.TheilSenSlope(x, y), 0.001);
        Assert.Equal(2, RobustStats.TheilSenSlope([0, 1, 2, 3, 4], [0, 2, 4, 60, 8]), 1e-9); // six slopes of 2, four of the outlier
        Assert.True(double.IsNaN(RobustStats.TheilSenSlope([1, 1], [2, 3])));
    }

    [Fact]
    public void Fits_match_closed_form_results()
    {
        // y = 2x + 1 with residuals +1, -2, +1 (orthogonal to 1 and x): SSE = 6, SST = 4 * 2 + 6 = 14.
        var line = RobustStats.FitLine([0, 1, 2], [2, 1, 6]);
        Assert.Equal(2, line.Slope, 1e-12);
        Assert.Equal(1, line.Intercept, 1e-12);
        Assert.Equal(8 / 14.0, line.RSquared, 1e-12);

        // Through the origin: slope = (1*2 + 2*4 + 3*7) / 14 = 31 / 14. Residuals -3/14, -6/14, 5/14.
        var origin = RobustStats.FitThroughOrigin([1, 2, 3], [2, 4, 7]);
        Assert.Equal(31 / 14.0, origin.Slope, 1e-12);
        Assert.Equal(1 - 70 / 196.0 / (38 / 3.0), origin.RSquared, 1e-12);
    }

    [Fact]
    public void Interpolation_neither_extrapolates_nor_bridges_gaps()
    {
        double[] time = [0, 1, 2, 10];
        float[] value = [0, 10, 20, 100];
        Assert.Equal(5, SeriesMath.Interpolate(time, value, 0.5, 2, 0.5));
        Assert.Equal(20, SeriesMath.Interpolate(time, value, 2.4, 2, 0.5));
        Assert.True(double.IsNaN(SeriesMath.Interpolate(time, value, 5, 2, 0.5)));
        Assert.True(double.IsNaN(SeriesMath.Interpolate(time, value, 11, 2, 0.5)));
        Assert.Equal((1, 3), SeriesMath.IndexRange(time, 0.5, 2));
        Assert.Equal((0, 4), SeriesMath.IndexRange(time, null, null));
        Assert.Equal((4, 4), SeriesMath.IndexRange(time, 20, 5));
    }

    [Fact]
    public void Envelope_level_is_relative_to_the_local_median_and_keeps_gaps()
    {
        var linear = new float[2000];
        for (var i = 0; i < linear.Length; i++) linear[i] = i < 1000 ? 0.001f : 0.01f;
        linear[500] = 0.01f;
        linear[700] = float.NaN;
        linear[701] = 0;
        var level = EnvelopeLevel.Compute(linear, 250);
        Assert.Equal(20, level.RelativeDb[500], 0.01f);
        Assert.Equal(0, level.RelativeDb[300], 0.01f);
        Assert.Equal(0, level.RelativeDb[1500], 0.01f);
        Assert.Equal(-60, level.BaselineDb[300], 0.01f);
        Assert.True(float.IsNaN(level.RelativeDb[700]) && float.IsNaN(level.RelativeDb[701]));
        Assert.All(EnvelopeLevel.Compute(new float[300], 250).RelativeDb, v => Assert.True(float.IsNaN(v)));
    }

    /// <summary>
    /// A sine of amplitude a in white noise of variance s² has the share (a²/2) / (a²/2 + s²) of the variance. That is also
    /// its normalised autocorrelation at one period T, plus the band-limited autocorrelation sinc(T) of the noise.
    /// </summary>
    [Theory]
    [InlineData(20, 1, 0.5)]
    [InlineData(3.3, 2, 2)]
    [InlineData(97.3, 1, 1)]
    public void Periodicity_strength_equals_the_share_of_periodic_variance(double hz, double amplitude, double sigma)
    {
        var random = new NoiseRandom(8);
        var analyser = new EnvelopePeriodicity(2000, 250);
        double strength = 0, correlation = 0, rate = 0;
        const int repeats = 20;
        for (var r = 0; r < repeats; r++)
        {
            var db = new float[2000];
            var linear = new float[2000];
            for (var i = 0; i < db.Length; i++)
            {
                db[i] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / 250 + r) + sigma * random.NextGaussian());
                linear[i] = (float)Math.Pow(10, db[i] / 20);
            }

            var reading = Assert.NotNull(analyser.Analyse(db, linear, 1.8, 120));
            strength += reading.Strength / repeats;
            correlation += reading.Autocorrelation / repeats;
            rate += reading.RateHz / repeats;
        }

        var expected = amplitude * amplitude / 2 / (amplitude * amplitude / 2 + sigma * sigma);
        Assert.Equal(hz, rate, 0.01);
        Assert.Equal(expected, strength, 0.03);
        var period = Math.PI * 250 / hz;
        Assert.Equal(expected + (1 - expected) * Math.Sin(period) / period, correlation, 0.03);
    }

    [Fact]
    public void A_repetition_below_the_range_is_not_reported_as_its_multiple()
    {
        var db = new float[2000];
        var linear = new float[2000];
        Array.Fill(linear, 1);
        for (var i = 0; i < db.Length; i += 250) db[i] = 20; // once per second
        Assert.Null(new EnvelopePeriodicity(2000, 250).Analyse(db, linear, 1.8, 120));
        Assert.Equal(1, new EnvelopePeriodicity(2000, 250).Analyse(db, linear, 0.9, 120)!.Value.RateHz, 0.01);
    }

    [Fact]
    public void Slices_keep_the_session_time()
    {
        var builder = new SyntheticSeriesBuilder(20).Tone(1000).Fan("fan", t => 1000 + t);
        var features = SeriesSlice.Of(builder.Features(), 5, 10);
        Assert.InRange(features.Time[0], 5, 5.1);
        Assert.InRange(features.Time[^1], 9.9, 10);
        Assert.All([features.RmsDb.Length, features.BandDb[3].Length, features.Tones.Length, features.Discontinuity.Length], n => Assert.Equal(features.Count, n));
        var envelope = SeriesSlice.Of(builder.Envelope(), 5, 10);
        Assert.Equal(5, envelope.StartTime, 1e-9);
        Assert.Equal(1251, envelope.Count);
        Assert.Equal([5.4, 6.4, 7.4, 8.4, 9.4], SeriesSlice.Of(builder.Telemetry(), 5, 10).Time.Select(t => Math.Round(t, 6)));
        Assert.Empty(SeriesSlice.Of(builder.Features(), 50, 60).Time);
        Assert.Equal(0, SeriesSlice.Of(builder.Envelope(), 50, 60).Count);
    }

    [Fact]
    public void Sensor_trace_drops_missing_readings_and_thins_fast_polling()
    {
        var telemetry = new TelemetrySeries
        {
            Sensors = [new SensorDescriptor { Id = "f", Hardware = HardwareKind.Cooling, HardwareName = "", Kind = SensorKind.FanRpm, Name = "", Unit = "RPM", Provider = "" }],
            Time = [0, 0.25, 0.5, 0.75, 1, 1.25, 2],
            Values = [[1000, 1001, 1002, 1003, float.NaN, 1005, -1]],
        };
        var trace = Assert.Single(SensorTrace.Speeds(telemetry));
        Assert.Equal([0, 1.25], trace.Time);
        Assert.Equal([1000, 1005], trace.Values);
    }
}
