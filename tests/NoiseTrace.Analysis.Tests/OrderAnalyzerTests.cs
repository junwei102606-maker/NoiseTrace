using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Tests;

public class OrderAnalyzerTests
{
    private static (OrderAnalysis Orders, ToneTrackingResult Tones) Analyze(SyntheticSeriesBuilder builder,
        IReadOnlyDictionary<string, int>? blades = null, int? defaultBlades = null)
    {
        var token = TestContext.Current.CancellationToken;
        var features = builder.Features();
        var tones = ToneTracker.Track(features, cancellationToken: token);
        return (OrderAnalyzer.Analyze(tones, features, builder.Telemetry(), blades, defaultBlades, cancellationToken: token), tones);
    }

    /// <summary>Steady, up, steady, down, steady.</summary>
    private static double Ramp(double t, double low, double high) =>
        t < 10 ? low : t < 40 ? low + (high - low) * (t - 10) / 30 : t < 50 ? high : t < 80 ? high - (high - low) * (t - 50) / 30 : low;

    /// <summary>Research section 7, signal 8: 800 to 1600 RPM in 30 s, 9 blades, telemetry 1 s late with 1 % noise.</summary>
    [Fact]
    public void A_fan_ramp_gives_orders_blade_count_lag_and_fan_law()
    {
        double Rpm(double t) => Ramp(t, 800, 1600);
        var (orders, tones) = Analyze(new SyntheticSeriesBuilder(90)
            .Tone(t => 9 * Rpm(t) / 60).Tone(t => 18 * Rpm(t) / 60, _ => -62, 8).Tone(t => 27 * Rpm(t) / 60, _ => -68, 5)
            .Bands((t, hz) => -60 + 50 * Math.Log10(Rpm(t) / 1600) - 10 * Math.Log10(hz / 1000))
            .Fan("fan", Rpm, lag: 1, step: 10, noise: 0.01));

        Assert.Equal(3, tones.Tracks.Count);
        Assert.All(orders.Relations, r => Assert.Equal(RelationOutcome.Confirmed, r.Outcome));
        foreach (var r in orders.Relations)
        {
            var expected = (int)Math.Round(tones.Tracks.Single(t => t.Id == r.TrackId).MaxHz / (1600 / 60.0));
            Assert.Equal(expected, r.NearestOrder);
            Assert.Equal(expected, r.Order, 0.15);
            Assert.True(r.RSquared > 0.97);
            Assert.Equal(1, r.Exponent, 0.05);
            Assert.Equal(OrderKind.BladePass, r.Kind);
            Assert.Equal(expected / 9, r.BladeHarmonic);
            Assert.Equal(1, r.LagSeconds, 0.5);
            Assert.InRange(r.SpeedSpanPercent, 60, 100); // 800 RPM of a median of about 1100
        }

        var fan = Assert.Single(orders.Fans);
        Assert.Equal((9, BladeCountSource.Inferred), (fan.BladeCount, fan.BladeCountSource));
        Assert.True(fan.SpeedVaried);
        Assert.Equal(3, fan.ConfirmedTrackIds.Count);
        Assert.NotNull(fan.FanLaw);
        Assert.Equal(50, fan.FanLaw.SlopeDbPerDecade, 2.0);
        Assert.True(fan.FanLaw.FollowsFanLaw);
        Assert.True(fan.FanLaw.FanShareAtTopSpeed > 0.9);
    }

    [Fact]
    public void Constant_background_lowers_the_slope_but_not_the_verdict()
    {
        // Equal parts of background and fan at 1600 RPM: the straight line gives far less than 50 dB per decade.
        double Rpm(double t) => Ramp(t, 800, 1600);
        var law = Analyze(new SyntheticSeriesBuilder(90).Tone(t => 9 * Rpm(t) / 60)
            .Bands((t, _) => -60 + 10 * Math.Log10(0.5 + 0.5 * Math.Pow(Rpm(t) / 1600, 5)))
            .Fan("fan", Rpm, noise: 0.003)).Orders.Fans[0].FanLaw;
        Assert.NotNull(law);
        Assert.InRange(law.SlopeDbPerDecade, 3, 15);
        Assert.Equal(0.5, law.FanShareAtTopSpeed, 0.05);
        Assert.True(law.BackgroundModelRSquared > 0.8);

        var unrelated = Analyze(new SyntheticSeriesBuilder(90).Tone(t => 9 * Rpm(t) / 60).Fan("fan", Rpm)).Orders.Fans[0].FanLaw;
        Assert.NotNull(unrelated);
        Assert.False(unrelated.FollowsFanLaw); // the level never changed
    }

    /// <summary>Research section 7, signal 9.</summary>
    [Fact]
    public void Constant_speed_never_confirms_anything()
    {
        // 1 % above the blade-pass frequency of 9 blades at 1200 RPM (180 Hz).
        var (orders, _) = Analyze(new SyntheticSeriesBuilder(120).Tone(181.8).Fan("fan", _ => 1200));
        var r = Assert.Single(orders.Relations);
        Assert.Equal(RelationOutcome.ConsistentUnconfirmed, r.Outcome);
        Assert.Equal(RelationLimitation.ReferenceDidNotVary, r.Limitation);
        Assert.Equal((9, OrderKind.BladePass, 1), (r.NearestOrder, r.Kind, r.BladeHarmonic));
        Assert.Equal(180, r.ExpectedHz, 1);
        Assert.Equal(1.8, r.DeviationHz, 1);
        Assert.True(double.IsNaN(r.RSquared));
        Assert.Null(orders.Fans[0].BladeCount);
        Assert.Null(orders.Fans[0].FanLaw);

        // Orders tried: 1 (20 Hz, below the range), 5, 7, 9, 11, 13 and two multiples of each at 20 Hz per order. Half
        // widths max(5.86 Hz, 2 %): 100, 140, 180, 200, 220, 260, 280 Hz use 5.86; 300 and up 2 %. 360 of 9 and 18 ...
        double covered = 0, end = 0;
        foreach (var order in new[] { 5, 7, 9, 10, 11, 13, 14, 15, 18, 21, 22, 26, 27, 33, 39 })
        {
            var hz = 20.0 * order;
            var half = Math.Max(2 * 48000 / 16384.0, 0.02 * hz);
            covered += hz + half - Math.Max(end, hz - half);
            end = hz + half;
        }

        Assert.Equal(covered / 1950, r.CoincidenceProbability, 0.01);
        Assert.InRange(r.CoincidenceProbability, 0.1, 0.2); // research: about 16 %
        Assert.Equal(r.CoincidenceProbability, orders.CoincidenceProbability, 1e-9);
    }

    [Fact]
    public void A_known_blade_count_narrows_the_comparison()
    {
        SyntheticSeriesBuilder Builder() => new SyntheticSeriesBuilder(60).Tone(220).Fan("fan", _ => 1200, noise: 0); // order 11
        Assert.Equal(11, Analyze(Builder()).Orders.Relations[0].NearestOrder);
        var known = Analyze(Builder(), new Dictionary<string, int> { ["fan"] = 9 }).Orders;
        Assert.Equal(RelationOutcome.NotAssessable, known.Relations[0].Outcome);
        Assert.Equal((9, BladeCountSource.Given), (known.Fans[0].BladeCount, known.Fans[0].BladeCountSource));
        Assert.Equal(9, Analyze(Builder(), null, 9).Orders.Fans[0].BladeCount);

        var match = Analyze(new SyntheticSeriesBuilder(60).Tone(360).Fan("fan", _ => 1200, noise: 0), null, 9).Orders.Relations[0];
        Assert.Equal((RelationOutcome.ConsistentUnconfirmed, 18, 2), (match.Outcome, match.NearestOrder, match.BladeHarmonic));
        // 180, 360 and 540 Hz: 11.72 + 14.4 + 21.6 of 1950 Hz.
        Assert.Equal(47.72 / 1950, match.CoincidenceProbability, 1e-4);
    }

    /// <summary>Research section 7, signal 10.</summary>
    [Fact]
    public void A_fixed_tone_is_rejected_when_the_speed_changes()
    {
        var (orders, _) = Analyze(new SyntheticSeriesBuilder(90).Tone(180).Fan("fan", t => Ramp(t, 800, 1600)));
        var r = Assert.Single(orders.Relations);
        Assert.Equal(RelationOutcome.NotRelated, r.Outcome);
        Assert.Equal(0, r.Exponent, 0.05);
        Assert.True(r.RSquared < 0);
        Assert.Null(orders.BestFor(r.TrackId));
    }

    [Fact]
    public void A_moving_tone_does_not_belong_to_a_fan_at_constant_speed()
    {
        double Rpm(double t) => Ramp(t, 800, 1600);
        var (orders, _) = Analyze(new SyntheticSeriesBuilder(90).Tone(t => 9 * Rpm(t) / 60).Fan("moving", Rpm).Fan("steady", _ => 1200));
        Assert.Equal(RelationOutcome.Confirmed, orders.Relations.Single(r => r.SensorId == "moving").Outcome);
        Assert.Equal(RelationOutcome.NotRelated, orders.Relations.Single(r => r.SensorId == "steady").Outcome);
        Assert.Equal("moving", orders.BestFor(1)!.SensorId);
    }

    [Fact]
    public void Two_fans_in_step_are_both_named()
    {
        double Rpm(double t) => Ramp(t, 800, 1600);
        var (orders, _) = Analyze(new SyntheticSeriesBuilder(90).Tone(t => 9 * Rpm(t) / 60)
            .Fan("a", Rpm).Fan("b", Rpm).Fan("c", t => 0.86 * Rpm(t)));
        var a = orders.Relations.Single(r => r.SensorId == "a");
        Assert.Equal(["b"], a.AlsoConfirmedFor);
        Assert.Equal(["b", "c"], orders.Fans.Single(f => f.SensorId == "a").InStepWith);
        // 9 / 0.86 = 10.47: the tone follows this fan too, but at no whole-number order.
        Assert.Equal(RelationOutcome.FollowsSpeed, orders.Relations.Single(r => r.SensorId == "c").Outcome);
    }

    [Fact]
    public void Constant_speeds_one_after_the_other_confirm_an_order_together()
    {
        // The fan jumps; the tone is not detected during the change.
        double Rpm(double t) => t < 30 ? 1200 : 1620;
        var (orders, tones) = Analyze(new SyntheticSeriesBuilder(60)
            .Tone(t => t is > 28 and < 33 ? double.NaN : 7 * Rpm(t) / 60).Fan("fan", Rpm, lag: 0));
        Assert.Equal(2, tones.Tracks.Count);
        Assert.All(orders.Relations, r =>
        {
            Assert.Equal(RelationOutcome.Confirmed, r.Outcome);
            Assert.True(r.PooledAcrossTracks);
            Assert.Equal(7, r.NearestOrder);
        });
        Assert.Equal(7, orders.Fans[0].BladeCount);
    }

    [Fact]
    public void A_single_harmonic_leaves_the_blade_count_open()
    {
        double Rpm(double t) => Ramp(t, 800, 1600);
        BladesOf(18, null, [6, 9, 18]); // 3rd harmonic of 6, 2nd of 9, or 18 blades
        BladesOf(37, 37, []);
        BladesOf(4, null, []);       // motor, not blades
        BladesOf(11, 11, []);

        void BladesOf(int order, int? expected, int[] candidates)
        {
            var (orders, _) = Analyze(new SyntheticSeriesBuilder(90).Tone(t => order * Rpm(t) / 60).Fan("fan", Rpm));
            Assert.Equal(order, orders.Relations[0].NearestOrder);
            Assert.Equal(expected, orders.Fans[0].BladeCount);
            Assert.Equal(candidates, orders.Fans[0].BladeCountCandidates);
            if (order == 4) Assert.Equal(OrderKind.Commutation, orders.Relations[0].Kind);
        }
    }

    [Fact]
    public void A_tone_heard_while_the_fan_rests_is_not_its_tone()
    {
        var (orders, _) = Analyze(new SyntheticSeriesBuilder(60).Tone(220).Fan("fan", t => t < 30 ? 0 : 1200));
        var r = Assert.Single(orders.Relations);
        Assert.Equal(RelationOutcome.NotRelated, r.Outcome);
        Assert.True(r.PresentWhileStopped);
    }

    [Fact]
    public void Missing_readings_are_tolerated_or_reported()
    {
        double Rpm(double t) => Ramp(t, 800, 1600);
        var partly = Analyze(new SyntheticSeriesBuilder(90).Tone(t => 9 * Rpm(t) / 60).Fan("fan", Rpm, missing: 0.4)).Orders;
        Assert.Equal(RelationOutcome.Confirmed, partly.Relations[0].Outcome);
        // A sensor that never delivered a value does not count as a fan.
        Assert.Empty(Analyze(new SyntheticSeriesBuilder(90).Tone(1000).Fan("fan", Rpm, missing: 1)).Orders.Fans);
        Assert.Empty(Analyze(new SyntheticSeriesBuilder(30).Tone(1000).Sensor("load", SensorRole.CpuLoad, SensorKind.Load, _ => 50)).Orders.Relations);

        var few = Analyze(new SyntheticSeriesBuilder(6).Tone(180).Fan("fan", t => 1200 + 60 * t)).Orders.Relations[0];
        Assert.NotEqual(RelationOutcome.Confirmed, few.Outcome);
        Assert.Equal(RelationLimitation.TooFewPoints, few.Limitation);
    }

    [Fact]
    public void Slow_tachometers_are_compensated()
    {
        double Rpm(double t) => Ramp(t, 800, 1600);
        var r = Analyze(new SyntheticSeriesBuilder(90).Tone(t => 9 * Rpm(t) / 60).Fan("fan", Rpm, lag: 4)).Orders.Relations[0];
        Assert.Equal(RelationOutcome.Confirmed, r.Outcome);
        Assert.Equal(4, r.LagSeconds, 0.5);
    }

    [Fact]
    public void No_tones_still_describe_the_fans()
    {
        var orders = Analyze(new SyntheticSeriesBuilder(60).Fan("fan", t => Ramp(t, 800, 1600))).Orders;
        Assert.Empty(orders.Relations);
        Assert.True(Assert.Single(orders.Fans).SpeedVaried);
        Assert.Empty(OrderAnalyzer.Analyze(ToneTrackingResult.Empty, new FeatureSeries { Config = AnalysisConfig.ForSampleRate(48000) },
            new TelemetrySeries(), cancellationToken: TestContext.Current.CancellationToken).Fans);
    }
}
