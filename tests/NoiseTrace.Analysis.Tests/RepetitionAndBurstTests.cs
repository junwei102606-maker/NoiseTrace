using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Analysis.Tests;

public class RepetitionAndBurstTests
{
    private static RepetitionAnalysis Repetitions(SyntheticSeriesBuilder builder, IReadOnlyDictionary<string, int>? blades = null, int? mains = null) =>
        RepetitionDetector.Analyze(builder.Envelope(), builder.Features(), builder.Telemetry(), blades, mains,
            cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Research section 7, signal 15: 20 per second with 1 % jitter, fan at 1200 RPM.</summary>
    [Fact]
    public void Regular_ticks_are_found_and_matched_to_the_shaft_rate()
    {
        var result = Repetitions(new SyntheticSeriesBuilder(60).Impulses(Signals.PeriodicTimes(60, 20, 0.02, 0.01))
            .Fan("fan", _ => 1200).Fan("other", _ => 900));
        Assert.Empty(result.Modulations);
        var train = Assert.Single(result.PeriodicImpulses);
        Assert.Equal(20, train.RateHz, 0.05);
        Assert.True(train.Harmonics >= 4);
        Assert.True(train.Strength > 0.7, $"strength {train.Strength:0.00}");
        Assert.True(train.Regularity > 0.9);
        Assert.InRange(train.PulseDuty, 0.05, 0.3);
        Assert.Equal((0.0, 60.0), (Math.Round(train.StartTime), Math.Round(train.EndTime)));
        var match = Assert.Single(train.Matches);
        Assert.Equal((RepetitionReference.ShaftRate, "fan", RelationOutcome.ConsistentUnconfirmed), (match.Reference, match.SensorId, match.Outcome));
        Assert.Equal(20, match.ExpectedHz, 0.1);
    }

    /// <summary>Research section 7, signal 14.</summary>
    [Fact]
    public void Poisson_ticks_are_not_periodic()
    {
        for (var seed = 1; seed <= 8; seed++)
        {
            var result = Repetitions(new SyntheticSeriesBuilder(120, seed).Impulses(Signals.PoissonTimes(120, seed % 2 == 0 ? 20 : 3, seed)));
            Assert.Empty(result.PeriodicImpulses);
            Assert.Empty(result.Modulations);
        }
    }

    [Fact]
    public void Steady_noise_has_no_repetition()
    {
        for (var seed = 1; seed <= 3; seed++)
        {
            var result = Repetitions(new SyntheticSeriesBuilder(600, seed));
            Assert.True(result.Assessed);
            Assert.Equal(0.5, result.LowestRateHz);
            Assert.Empty(result.PeriodicImpulses.Concat(result.Modulations));
        }
    }

    [Theory]
    [InlineData(0.6)]
    [InlineData(1)]
    [InlineData(1.9)]
    [InlineData(3.3)]
    [InlineData(47.3)]
    public void Rates_from_half_a_hertz_upwards_are_recovered(double rate)
    {
        var result = Repetitions(new SyntheticSeriesBuilder(90).Impulses(Signals.PeriodicTimes(90, rate, 0.1), 25));
        var train = Assert.Single(result.PeriodicImpulses);
        Assert.Equal(rate, train.RateHz, 0.01 * rate + 0.005);
    }

    [Fact]
    public void Ticks_that_follow_the_fan_speed_are_confirmed()
    {
        double Rpm(double t) => t < 30 ? 900 : t < 40 ? 900 + 60 * (t - 30) : 1500;
        var times = new List<double>();
        double turns = 0;
        for (var t = 0.0; t < 80; t += 0.0005)
        {
            var next = turns + Rpm(t) / 60 * 0.0005;
            if (Math.Floor(next) > Math.Floor(turns)) times.Add(t);
            turns = next;
        }

        var builder = new SyntheticSeriesBuilder(80).Impulses(times).Fan("fan", Rpm).Fan("steady", _ => 1500);
        var result = Repetitions(builder);
        Assert.Equal(2, result.PeriodicImpulses.Count);
        Assert.All(result.PeriodicImpulses, t => Assert.Equal(RelationOutcome.Confirmed, t.Matches.Single(m => m.SensorId == "fan").Outcome));
        Assert.Equal([15, 25], result.PeriodicImpulses.Select(t => Math.Round(t.RateHz)));

        // All ticks count as periodic, also those during the change of speed.
        var bursts = BurstDetector.Detect(builder.Envelope(), builder.Features(), result.PeriodicImpulses);
        Assert.Equal(times.Count, bursts.TotalCount, times.Count * 0.02);
        Assert.True(bursts.IsolatedCount <= 3, $"{bursts.IsolatedCount} isolated");
    }

    [Fact]
    public void A_rate_that_ignores_the_fan_is_marked_unrelated()
    {
        var result = Repetitions(new SyntheticSeriesBuilder(60).Impulses(Signals.PeriodicTimes(60, 20)).Fan("fan", t => 1000 + 15 * t));
        var match = Assert.Single(Assert.Single(result.PeriodicImpulses).Matches);
        Assert.Equal(RelationOutcome.NotRelated, match.Outcome);
    }

    [Fact]
    public void Blade_pass_rate_is_matched_when_the_blade_count_is_known()
    {
        var builder = new SyntheticSeriesBuilder(60).Impulses(Signals.PeriodicTimes(60, 70)).Fan("fan", _ => 600);
        var train = Assert.Single(Repetitions(builder, new Dictionary<string, int> { ["fan"] = 7 }).PeriodicImpulses);
        Assert.Contains(train.Matches, m => m is { Reference: RepetitionReference.BladePassRate, SensorId: "fan" });
    }

    /// <summary>Gate with the given rate and duty; 10 % of the sound remains while it is closed.</summary>
    private static Func<double, double> Gate(double hz, double duty) => t => t * hz - Math.Floor(t * hz) < duty ? 1 : 0.1;

    [Theory]
    [InlineData(60, 60)]
    [InlineData(100, 100)]
    [InlineData(144, 106)] // folded at 250 Hz
    public void Modulation_rates_are_recovered_and_matched_to_the_frame_rate(double hz, double apparent)
    {
        var result = Repetitions(new SyntheticSeriesBuilder(60).Modulate(Gate(hz, 0.5))
            .Sensor("fps", SensorRole.FrameRate, SensorKind.FrameRate, _ => hz, noise: 0.002));
        var train = Assert.Single(result.Modulations);
        Assert.Empty(result.PeriodicImpulses);
        Assert.Equal(apparent, train.RateHz, 0.05);
        Assert.Equal(EnvelopeBand.High, train.Band);
        Assert.Contains(new[] { train.RateHz, train.AliasRatesHz[0], train.AliasRatesHz[1] }, r => Math.Abs(r - hz) < 0.05);
        var match = train.Matches.Single(m => m.Reference == RepetitionReference.FrameRate);
        Assert.Equal(RelationOutcome.ConsistentUnconfirmed, match.Outcome);
        Assert.Equal(hz, match.ReferenceHz, 0.5);

        var fps = Assert.Single(result.FrameRates);
        Assert.Equal(RelationOutcome.ConsistentUnconfirmed, fps.Outcome);
        Assert.True(fps.WindowsWithModulation > 0.95 * fps.Windows);
    }

    [Fact]
    public void A_modulation_close_to_the_envelope_rate_is_not_assessable()
    {
        // At 237 Hz each envelope value averages over almost a whole period.
        var result = Repetitions(new SyntheticSeriesBuilder(60).Modulate(Gate(237, 0.5)).Sensor("fps", SensorRole.FrameRate, SensorKind.FrameRate, _ => 237));
        var fps = Assert.Single(result.FrameRates);
        Assert.Equal((RelationOutcome.NotAssessable, 0), (fps.Outcome, fps.Windows));
    }

    [Fact]
    public void Modulation_depth_matches_the_definition()
    {
        var result = Repetitions(new SyntheticSeriesBuilder(40).Modulate(t => 1 + 0.5 * Math.Sin(2 * Math.PI * 30 * t)));
        Assert.Equal(0.5, Assert.Single(result.Modulations).ModulationDepth, 0.02);
        // 20 lg(1.5 / 0.5) = 9.5 dB between the extremes; averaging over a tenth of a period takes a little off.
        Assert.Equal(9.5, result.Modulations[0].PeakToTroughDb, 1.0);
    }

    [Fact]
    public void A_changing_frame_rate_is_confirmed_by_the_targeted_test()
    {
        // The frame rate wanders by 30 % with a period of 20 s: too fast for the eight-second windows.
        double Fps(double t) => 80 + 12 * Math.Sin(2 * Math.PI * t / 20);
        double Phase(double t) => 80 * t - 12 * 20 / (2 * Math.PI) * Math.Cos(2 * Math.PI * t / 20);
        var builder = new SyntheticSeriesBuilder(90).Modulate(t => Phase(t) - Math.Floor(Phase(t)) < 0.5 ? 1 : 0.2)
            .Sensor("fps", SensorRole.FrameRate, SensorKind.FrameRate, t => Fps(Math.Max(0, t - 0.5)));
        var fps = Assert.Single(Repetitions(builder).FrameRates);
        Assert.Equal(RelationOutcome.Confirmed, fps.Outcome);
        Assert.Equal(80, fps.MedianFps, 4.0);
        Assert.InRange(fps.ModulationDepth, 0.3, 0.9); // 0.85 at a constant rate; less because the rate changes within a window

        // The same frame rate with a steady sound, and with a modulation that has nothing to do with it.
        var steady = new SyntheticSeriesBuilder(90).Sensor("fps", SensorRole.FrameRate, SensorKind.FrameRate, Fps);
        Assert.Equal(RelationOutcome.NotRelated, Assert.Single(Repetitions(steady).FrameRates).Outcome);
        var other = new SyntheticSeriesBuilder(90).Modulate(Gate(43, 0.5)).Sensor("fps", SensorRole.FrameRate, SensorKind.FrameRate, Fps);
        Assert.NotEqual(RelationOutcome.Confirmed, Assert.Single(Repetitions(other).FrameRates).Outcome);
    }

    [Fact]
    public void Mains_modulation_is_matched()
    {
        var builder = new SyntheticSeriesBuilder(40).Modulate(t => 1 + 0.8 * Math.Sin(2 * Math.PI * 100 * t));
        var match = Assert.Single(Assert.Single(Repetitions(builder).Modulations).Matches);
        Assert.Equal((RepetitionReference.TwiceMains, 100.0), (match.Reference, match.ReferenceHz));
        Assert.Empty(Assert.Single(Repetitions(builder, mains: 60).Modulations).Matches);
    }

    [Fact]
    public void Gaps_and_missing_data_are_handled()
    {
        var envelope = new SyntheticSeriesBuilder(60).Impulses(Signals.PeriodicTimes(60, 10)).Envelope();
        for (var i = 5000; i < 6500; i++) envelope.Broadband[i] = envelope.HighBand[i] = float.NaN; // 20 to 26 s
        var token = TestContext.Current.CancellationToken;
        var result = RepetitionDetector.Analyze(envelope, cancellationToken: token);
        Assert.Equal(2, result.PeriodicImpulses.Count);
        Assert.All(result.PeriodicImpulses, t => Assert.Equal(10, t.RateHz, 0.02));
        Assert.True(double.IsNaN(result.PeriodicImpulses[0].Kurtosis));
        var bursts = BurstDetector.Detect(envelope, null, result.PeriodicImpulses);
        Assert.DoesNotContain(bursts.Events, e => e.Time is > 19.99 and < 26);

        Assert.False(RepetitionDetector.Analyze(new EnvelopeSeries { Rate = 250 }, cancellationToken: token).Assessed);
        Assert.False(RepetitionDetector.Analyze(new SyntheticSeriesBuilder(3).Envelope(), cancellationToken: token).Assessed);
        Assert.False(BurstDetector.Detect(new EnvelopeSeries { Rate = 250 }).Assessed);
        // Digital silence.
        var silence = new EnvelopeSeries { Rate = 250, Broadband = new float[5000], HighBand = new float[5000] };
        Assert.Empty(RepetitionDetector.Analyze(silence, cancellationToken: token).Modulations);
        Assert.Empty(BurstDetector.Detect(silence).Events);
    }

    [Fact]
    public void Isolated_bursts_are_counted_exactly()
    {
        double[] times = [.. Signals.PoissonTimes(120, 0.3, 11).Where(t => t < 119)];
        var builder = new SyntheticSeriesBuilder(120).Impulses(times, 18);
        var result = BurstDetector.Detect(builder.Envelope(), builder.Features());
        Assert.Equal(times.Length, result.TotalCount);
        Assert.Equal(times.Length, result.IsolatedCount);
        for (var i = 0; i < times.Length; i++)
        {
            Assert.Equal(times[i], result.Events[i].Time, 0.006);
            Assert.Equal(EnvelopeBand.High, result.Events[i].Band);
            Assert.InRange(result.Events[i].DurationSeconds, 0.004, 0.02);
        }

        Assert.Equal(times.Length / 2.0, result.IsolatedPerMinute, 1e-9);
    }

    [Fact]
    public void Noise_and_long_events_give_no_bursts()
    {
        for (var seed = 1; seed <= 3; seed++) Assert.Equal(0, BurstDetector.Detect(new SyntheticSeriesBuilder(600, seed).Envelope()).TotalCount);
        // Half a second of louder sound is not a burst.
        Assert.Equal(0, BurstDetector.Detect(new SyntheticSeriesBuilder(60).Modulate(t => t is > 30 and < 30.5 ? 8 : 1, broadBand: true).Envelope()).TotalCount);
    }

    [Fact]
    public void Borderline_events_need_support_from_the_frames()
    {
        // About 9 dB above the noise.
        double[] times = [10, 20, 30];
        var supported = new SyntheticSeriesBuilder(40).Impulses(times, 12);
        Assert.Equal(3, BurstDetector.Detect(supported.Envelope(), supported.Features()).TotalCount);
        var unsupported = new SyntheticSeriesBuilder(40).Impulses(times, 12).EachFrame(f => (f.Kurtosis, f.FluxDb) = (0, 0.4f));
        Assert.Equal(0, BurstDetector.Detect(unsupported.Envelope(), unsupported.Features()).TotalCount);
    }
}
