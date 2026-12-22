using System.Diagnostics;

namespace NoiseTrace.Statistics.Tests;

/// <summary>
/// The adversarial cases of docs/research/correlation-statistics.md, section 12 (numbers in the names), and the
/// calibration of the complete procedure on data without any relationship. Observed rates are written to the test output.
/// </summary>
public class FamilyAnalysisTests(ITestOutputHelper output)
{
    private const int Minutes10 = 600;

    private static double[] Times(int n) => [.. Enumerable.Range(0, n).Select(i => i + 0.5)];

    private static FeatureSeries Sound(double[] level, string id = "band") => new(id, Times(level.Length), [.. level.Select(v => v - 60)]);

    private static SensorSeries Sensor(double[] values, SensorQuantity quantity = SensorQuantity.Power, string id = "sensor") =>
        new(id, Times(values.Length), values, quantity);

    private static PairResult Pair(double[] sensor, double[] level, SensorQuantity quantity = SensorQuantity.Power) =>
        FamilyAnalysis.Run([Sound(level)], [Sensor(sensor, quantity)], Whole(level.Length)).Pairs[0];

    private static FamilyOptions Whole(int n) => new() { Start = 0, End = n };

    /// <summary>Scales a pattern to a power reading: 100 W of variation on 50 W.</summary>
    private static double[] Watts(double[] pattern)
    {
        var range = Math.Max(Robust.Range(pattern), 1e-9);
        var low = pattern.Min();
        return [.. pattern.Select(v => 50 + 100 * (v - low) / range)];
    }

    private static PairResult[] Many(int runs, Func<Synthetic, PairResult> one)
    {
        var results = new PairResult[runs];
        Parallel.For(0, runs, i => results[i] = one(new Synthetic((ulong)i * 7919 + 101)));
        return results;
    }

    private (double Weak, double Moderate, double Strong) Report(string name, PairResult[] r)
    {
        double Share(Func<PairResult, bool> f) => 100.0 * r.Count(f) / r.Length;
        var rates = (Share(p => p.Level >= EvidenceLevel.Weak), Share(p => p.Level >= EvidenceLevel.Moderate), Share(p => p.Level >= EvidenceLevel.Strong));
        output.WriteLine($"{name}: weak or above {rates.Item1:F1} %, moderate or above {rates.Item2:F1} %, strong {rates.Item3:F1} %, " +
            $"none {Share(p => p.Level == EvidenceLevel.None):F1} %, inconclusive {Share(p => p.Level == EvidenceLevel.Inconclusive):F1} %, " +
            $"not assessable {Share(p => p.Level == EvidenceLevel.NotAssessable):F1} % ({r.Length} recordings)");
        return rates;
    }

    // --- Nothing is related: false positive rates ---

    [Theory]
    [InlineData("1 independent random walks", Minutes10, 1000, 9, 2)]
    [InlineData("1 independent random walks, 1 h", 3600, 200, 9, 2)]
    [InlineData("17 white noise", Minutes10, 1000, 1, 0.5)]
    [InlineData("AR(0.9)", Minutes10, 1000, 6, 1)]
    [InlineData("AR(0.98)", Minutes10, 1000, 10, 2)]
    [InlineData("2 independent linear trends", Minutes10, 1000, 0, 0)]
    [InlineData("2 independent linear trends, 1 h", 3600, 200, 0, 0)]
    [InlineData("5 independent single steps", Minutes10, 1000, 7, 0.5)]
    [InlineData("independent on/off patterns", Minutes10, 1000, 11, 4)]
    [InlineData("16 periodic, 40 s and 45 s", Minutes10, 300, 1, 0)]
    [InlineData("14 AR(0.8), 5 % clicks of 15 dB", Minutes10, 1000, 8, 2)]
    public void Unrelated_series_rarely_look_related(string name, int n, int runs, double maxWeak, double maxModerate)
    {
        static int Somewhere(Synthetic g, int n) => n / 6 + g.Random.NextInt(2 * n / 3);
        var r = Many(runs, g => name.Split(' ', 2)[name[0] is >= '0' and <= '9' ? 1 : 0] switch
        {
            var k when k.StartsWith("independent random") => Pair(Watts(g.RandomWalk(n)), g.RandomWalk(n, 0.5)),
            var k when k.StartsWith("white") => Pair(Watts(g.White(n)), g.White(n)),
            var k when k.StartsWith("independent linear") => Pair(Watts(g.Trend(n, 30, 1)), g.Trend(n, g.Random.NextInt(2) * 40 - 20, 1)),
            var k when k.StartsWith("independent single") => Pair(Watts(g.Step(n, Somewhere(g, n), 6, 1)), g.Step(n, Somewhere(g, n), 6, 1)),
            var k when k.StartsWith("independent on/off") || k.StartsWith("on/off") => OnOffPair(g),
            var k when k.StartsWith("periodic") => Pair(Watts(Synthetic.Periodic(n, 40, g.Random.NextDouble())),
                Synthetic.Mix(3, Synthetic.Periodic(n, 45, g.Random.NextDouble()), 0.5, g.White(n))),
            var k when k.StartsWith("AR(0.8)") => Pair(Watts(g.OnOff(n)), g.WithSpikes(g.Ar1(n, 0.8), 0.05, 15)),
            _ => name switch
            {
                "AR(0.9)" => Pair(Watts(g.Ar1(n, 0.9)), g.Ar1(n, 0.9)),
                "AR(0.98)" => Pair(Watts(g.Ar1(n, 0.98)), g.Ar1(n, 0.98, 3)),
                "independent on/off patterns" => OnOffPair(g),
                _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
            },
        });
        var (weak, moderate, strong) = Report($"{name}, {n} s", r);
        Assert.True(weak <= maxWeak, $"weak or above: {weak} %");
        Assert.True(moderate <= maxModerate, $"moderate or above: {moderate} %");
        Assert.True(strong <= 0.5, $"strong: {strong} %");

        PairResult OnOffPair(Synthetic g) => Pair(Watts(Synthetic.Mix(6, g.OnOff(n), 0.3, g.Ar1(n, 0.8))), Synthetic.Mix(6, g.OnOff(n), 1, g.Ar1(n, 0.8)));
    }

    /// <summary>
    /// Between one and two minutes only repeated changes count. The states last 12 to 25 s, so that there are three to six changes, and eight sensors are compared
    /// with three sounds as in a real report. Coincidences must stay as rare as in long recordings.
    /// </summary>
    [Theory]
    [InlineData("on/off patterns", 60, 4, 0.5)]
    [InlineData("on/off patterns", 70, 4, 0.5)]
    [InlineData("on/off patterns", 100, 4, 0.5)]
    [InlineData("on/off patterns", 118, 4, 0.5)]
    [InlineData("on/off patterns", 160, 4, 0.5)]
    [InlineData("on/off patterns", 240, 4, 0.5)]
    [InlineData("AR(0.95)", 100, 3, 0.5)]
    [InlineData("drift", 100, 3, 0.5)]
    public void Short_recordings_without_a_relationship(string kind, int n, double maxModerate, double maxStrong)
    {
        const int runs = 2000;
        var r = new FamilyResult[runs];
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i * 31 + 77);
            double[] Sounds() => kind switch { "drift" => g.RandomWalk(n, 0.4), "AR(0.95)" => g.Ar1(n, 0.95, 3), _ => Synthetic.Mix(6, Free(g, 5, 60), 1, g.Ar1(n, 0.8)) };
            r[i] = FamilyAnalysis.Run([.. Enumerable.Range(0, 3).Select(k => Sound(Sounds(), $"f{k}"))],
                [.. Enumerable.Range(0, 8).Select(k => Sensor(Watts(Synthetic.Mix(6, Free(g), 0.3, g.Ar1(n, 0.8))), SensorQuantity.Power, $"s{k}"))], Whole(n));
        });
        // Cut out of a longer pattern: two that both begin to switch with the recording would have something in common.
        // The sound of something else has no reason to switch in the rhythm of the load.
        double[] Free(Synthetic g, int shortest = 12, int longest = 25) => g.OnOff(n + 150, shortest, longest)[g.Random.NextInt(150)..][..n];
        double Any(EvidenceLevel level) => 100.0 * r.Count(x => x.Pairs.Any(p => p.OwnLevel >= level)) / runs;
        output.WriteLine($"24 unrelated pairs, {kind}, {n} s: any moderate or above in {Any(EvidenceLevel.Moderate):F1} % of recordings, any strong in {Any(EvidenceLevel.Strong):F1} %; weak per recording {r.Average(x => x.Pairs.Count(p => p.OwnLevel == EvidenceLevel.Weak)):F2}");
        Assert.True(Any(EvidenceLevel.Moderate) <= maxModerate, $"{Any(EvidenceLevel.Moderate)}");
        Assert.True(Any(EvidenceLevel.Strong) <= maxStrong, $"{Any(EvidenceLevel.Strong)}");
    }

    [Theory]
    [InlineData(60, 0)]
    [InlineData(80, 45)]
    [InlineData(100, 90)]
    [InlineData(118, 98)]
    [InlineData(160, 98)]
    public void A_clear_connection_shows_in_a_short_recording(int n, double minModerate)
    {
        var r = Many(1000, g => { var x = g.OnOff(n, 12, 25); return Pair(Watts(x), Synthetic.Mix(6, x, 1, g.Ar1(n, 0.8))); });
        var (_, moderate, _) = Report($"true 6 dB change, {n} s", r);
        Assert.True(moderate >= minModerate, $"{moderate}");
        Assert.All(r.Where(p => p.Level >= EvidenceLevel.Weak), p => Assert.Equal(1, p.Direction));
    }

    /// <summary>Graphics card and processor start together. In a short recording the one that happens to fit a little better must not be singled out.</summary>
    [Fact]
    public void Sensors_that_move_together_stay_together_in_a_short_recording()
    {
        int named = 0, grouped = 0;
        Parallel.For(0, 600, i =>
        {
            var g = new Synthetic((ulong)i + 4100);
            var x = g.OnOff(100, 12, 25);
            var r = FamilyAnalysis.Run([Sound(Synthetic.Mix(6, x, 1, g.Ar1(100, 0.8)))], [.. Enumerable.Range(0, 3).Select(k => Sensor(Watts(Synthetic.Mix(6, x, 0.6, g.Ar1(100, 0.8))), id: $"s{k}"))], Whole(100));
            if (r.Pairs.Any(p => p.Level >= EvidenceLevel.Moderate)) Interlocked.Increment(ref named);
            if (r.Groups.Any(q => q.Level >= EvidenceLevel.Moderate)) Interlocked.Increment(ref grouped);
        });
        output.WriteLine($"three sensors in step, 100 s: one named {named / 6.0:F1} %, named as a group {grouped / 6.0:F1} %");
        Assert.True(named <= 12, $"{named}");
        Assert.True(grouped >= 510, $"{grouped}");
    }

    [Theory]
    [InlineData("AR(0.95)", 5, 1)]            // case 15 allows 10 % and 1 %
    [InlineData("on/off patterns", 14, 1)]    // the hardest null: both sides switch, so coincidences look like events
    public void Case15_eight_by_eight_unrelated_series(string kind, double maxModerate, double maxStrong)
    {
        const int runs = 150;
        var r = new FamilyResult[runs];
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i + 9000);
            double[] Make(double sd) => kind == "AR(0.95)" ? g.Ar1(Minutes10, 0.95, sd) : Synthetic.Mix(2 * sd, g.OnOff(Minutes10), sd / 3, g.Ar1(Minutes10, 0.8));
            r[i] = FamilyAnalysis.Run(
                [.. Enumerable.Range(0, 8).Select(k => Sound(Make(3), $"f{k}"))],
                [.. Enumerable.Range(0, 8).Select(k => Sensor(Make(30), SensorQuantity.Power, $"s{k}"))], Whole(Minutes10));
        });
        Assert.All(r, x => Assert.Equal(64, x.Comparisons));
        double Any(EvidenceLevel level) => 100.0 * r.Count(x => x.Pairs.Any(p => p.OwnLevel >= level)) / runs;
        output.WriteLine($"64 unrelated {kind} pairs: any moderate or above in {Any(EvidenceLevel.Moderate):F1} % of recordings, any strong in " +
            $"{Any(EvidenceLevel.Strong):F1} %; weak hints per recording {r.Average(x => x.Pairs.Count(p => p.OwnLevel == EvidenceLevel.Weak)):F1}");
        Assert.True(Any(EvidenceLevel.Moderate) <= maxModerate);
        Assert.True(Any(EvidenceLevel.Strong) <= maxStrong);
    }

    // --- Something is related: power ---

    [Theory]
    [InlineData("9 true 1 dB change", 1.0, 0, 65, 0, 25)]
    [InlineData("8 true 2 dB change", 2.0, 0, 99, 95, 40)]
    [InlineData("true 6 dB change", 6.0, 0, 100, 99, 100)]
    [InlineData("14 true 2 dB change with 5 % clicks of 15 dB", 2.0, 0.05, 99, 85, 40)]
    public void A_sound_that_follows_the_load_is_found(string name, double size, double clicks, double minWeak, double minModerate, double maxStrong)
    {
        var r = Many(1000, g =>
        {
            var x = g.OnOff(Minutes10);
            return Pair(Watts(x), g.WithSpikes(Synthetic.Mix(size, x, 1, g.Ar1(Minutes10, 0.8)), clicks, 15));
        });
        var (weak, moderate, strong) = Report(name, r);
        Assert.True(weak >= minWeak && moderate >= minModerate && strong <= maxStrong);
        if (size >= 2) Assert.All(r.Where(p => p.Level >= EvidenceLevel.Weak), p => Assert.Equal(1, p.Direction));
        if (size >= 6) Assert.True(strong >= 70, $"strong: {strong} %");
    }

    [Fact]
    public void Case10_a_fan_like_delay_is_found_and_the_lag_is_right_or_unresolved()
    {
        var r = Many(600, g =>
        {
            var x = g.OnOff(Minutes10);
            double[] rpm = [.. x.Select(v => 1000 + 800 * v)];
            return Pair(rpm, Synthetic.Mix(3, Synthetic.Lagged(x, 8, 3), 1, g.Ar1(Minutes10, 0.8)), SensorQuantity.FanSpeed);
        });
        var (weak, _, _) = Report("10 lagged response (8 s, delay 3 s), 3 dB", r);
        Assert.True(weak >= 95);
        // The best alignment of an on/off pattern with its smoothed copy lies near delay + time constant * ln 2 = 8.5 s.
        var resolved = r.Where(p => p.Correlation!.LagResolved).ToArray();
        var right = resolved.Count(p => Math.Abs(p.Correlation!.Lag - 8.5) <= 3);
        output.WriteLine($"lag resolved in {resolved.Length} of {r.Length}, of these within 3 s of the truth: {right}; median {Robust.Median(r.Select(p => (double)p.Correlation!.Lag).ToArray())} s");
        Assert.True(right >= 0.9 * resolved.Length);
    }

    [Fact]
    public void A_sensor_that_never_settles_can_still_be_confirmed()
    {
        // Load that jumps about every few seconds has no lasting states; repetition shows in every part of the recording.
        var r = Many(300, g =>
        {
            var x = g.Ar1(Minutes10, 0.6);
            return Pair(Watts(x), Synthetic.Mix(2, x, 1, g.White(Minutes10)));
        });
        var (_, moderate, _) = Report("fast fluctuating load", r);
        Assert.True(moderate >= 95);
    }

    [Fact]
    public void Planted_relationship_is_found_among_64_pairs()
    {
        const int runs = 100;
        int moderate = 0, strong = 0;
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i + 5000);
            var loads = Enumerable.Range(0, 8).Select(_ => g.OnOff(Minutes10)).ToArray();
            var r = FamilyAnalysis.Run(
                [.. Enumerable.Range(0, 8).Select(k => Sound(k == 3 ? Synthetic.Mix(8, loads[5], 1, g.Ar1(Minutes10, 0.8)) : g.Ar1(Minutes10, 0.95, 3), $"f{k}"))],
                [.. loads.Select((x, k) => Sensor(Watts(x), SensorQuantity.Power, $"s{k}"))], Whole(Minutes10));
            if (r["f3", "s5"].Level >= EvidenceLevel.Moderate) Interlocked.Increment(ref moderate);
            if (r["f3", "s5"].Level == EvidenceLevel.Strong) Interlocked.Increment(ref strong);
        });
        output.WriteLine($"8 dB change among 64 pairs: moderate or above {moderate} %, strong {strong} %");
        Assert.True(moderate >= 97 && strong >= 90);
    }

    // --- One coincidence, slow drift ---

    [Fact]
    public void Case4_one_coincident_step_is_weak_and_says_so()
    {
        var r = Many(1000, g =>
        {
            var cell = 100 + g.Random.NextInt(400);
            return Pair(Watts(g.Step(Minutes10, cell, 6, 1)), g.Step(Minutes10, cell, 6, 1));
        });
        Report("4 one coincident step", r);
        Assert.All(r, p => Assert.True(p.Level <= EvidenceLevel.Weak));
        Assert.True(r.Count(p => p is { Level: EvidenceLevel.Weak, Reason: EvidenceReason.SeenTooFewTimes }) >= 980);
    }

    [Theory]
    [InlineData("ramp")]
    [InlineData("slow random drift")]
    public void Case3_shared_slow_drift_is_never_above_weak_and_is_labelled(string kind)
    {
        var r = Many(1000, g =>
        {
            // 20 dB over the recording, or a wander of about 2.5 dB in 10 minutes.
            var drift = kind == "ramp" ? g.Trend(Minutes10, 20, 0) : g.RandomWalk(Minutes10, 0.1);
            return Pair(Watts(Synthetic.Mix(1, drift, 1, g.White(Minutes10))), Synthetic.Mix(1, drift, 1, g.White(Minutes10)));
        });
        var (_, moderate, _) = Report($"3 shared {kind}", r);
        Assert.True(moderate <= 0.5);
        Assert.All(r.Where(p => p.Reason == EvidenceReason.SlowDriftOnly), p => Assert.Equal(EvidenceLevel.Inconclusive, p.Level));
        if (kind == "ramp") Assert.True(r.Count(p => p.Reason == EvidenceReason.SlowDriftOnly) >= 990);
    }

    // --- Data that cannot answer ---

    [Fact]
    public void Case6_and_18_gates()
    {
        var g = new Synthetic(1);
        const int n = Minutes10;
        var sound = g.Ar1(n, 0.8);
        var fan = new double[n];
        for (var i = 0; i < n; i++) fan[i] = 1180 + 30 * g.Random.NextInt(2); // flickers by one step of the tachometer
        var load = g.OnOff(n);

        void Check(EvidenceReason reason, PairResult p)
        {
            Assert.Equal((EvidenceLevel.NotAssessable, reason), (p.Level, p.Reason));
            Assert.Null(p.Correlation);
        }

        Check(EvidenceReason.SensorDidNotVary, Pair([.. Enumerable.Repeat(40.0, n)], sound));
        Check(EvidenceReason.SensorDidNotVary, Pair(fan, sound, SensorQuantity.FanSpeed));
        Check(EvidenceReason.SensorUnavailable, Pair([.. Enumerable.Repeat(double.NaN, n)], sound));
        Check(EvidenceReason.SensorUnavailable, FamilyAnalysis.Run([Sound(sound)], [new SensorSeries("s", [], [], SensorQuantity.Load)]).Pairs[0]);
        Check(EvidenceReason.TooFewSamples, Pair(Watts(load)[..59], sound[..59]));
        Check(EvidenceReason.TooMuchMissingData, Pair(Watts(load), g.WithMissing(sound, 181)));
        Check(EvidenceReason.FeatureDidNotVary, Pair(Watts(g.Step(n, 300, 10, 0.1)), [.. sound.Select(v => 0.01 * v)]));
        Check(EvidenceReason.SensorDidNotVary, Pair([.. Enumerable.Range(0, n).Select(i => i is > 300 and < 305 ? 1.0 : 0)], sound, SensorQuantity.State));
        Check(EvidenceReason.SensorUnavailable, FamilyAnalysis.Run([new FeatureSeries("f", [], [])], [Sensor(Watts(load))]).Pairs[0]); // nothing recorded at all
        Assert.Empty(FamilyAnalysis.Run([], []).Pairs);
        Assert.Throws<ArgumentException>(() => FamilyAnalysis.Run([Sound(sound), Sound(sound)], []));
    }

    [Fact]
    public void A_steady_sound_through_many_load_changes_is_reported_as_no_relationship()
    {
        var g = new Synthetic(2);
        var x = g.OnOff(Minutes10);
        var steady = Pair(Watts(x), g.White(Minutes10, 0.1)); // sound varies by far less than 1 dB
        Assert.Equal((EvidenceLevel.None, EvidenceReason.None), (steady.Level, steady.Reason));
        var r = Many(300, h => Pair(Watts(h.OnOff(Minutes10)), h.White(Minutes10)));
        Report("steady sound with 1 dB of white noise", r);
        Assert.True(r.Count(p => p.Level == EvidenceLevel.None) >= 240);
    }

    [Fact]
    public void Absence_is_never_claimed_for_a_real_2_dB_relationship()
    {
        var r = Many(1000, g =>
        {
            var x = g.OnOff(Minutes10);
            return Pair(Watts(x), Synthetic.Mix(2, x, 1, g.Ar1(Minutes10, 0.8)));
        });
        Assert.DoesNotContain(r, p => p.Level == EvidenceLevel.None);
    }

    [Theory]
    [InlineData("30 % of the cells missing")]
    [InlineData("60 s gap in both")]
    [InlineData("jitter and 10 % lost readings")]
    public void Case7_missing_data_does_not_change_the_verdict(string damage)
    {
        const int runs = 400;
        int same = 0, found = 0;
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i + 300);
            var x = g.OnOff(Minutes10);
            var (sensor, sound) = (Watts(x), Synthetic.Mix(4, x, 1, g.Ar1(Minutes10, 0.8)));
            var complete = Pair(sensor, sound);
            PairResult damaged;
            if (damage.StartsWith("30"))
            {
                damaged = Pair(sensor, g.WithMissing(sound, 180));
            }
            else if (damage.StartsWith("60"))
            {
                var from = 100 + g.Random.NextInt(400);
                Array.Fill(sensor, double.NaN, from, 60);
                Array.Fill(sound, double.NaN, from, 60);
                damaged = Pair(sensor, sound);
                Assert.Equal(540, damaged.SampleCount); // nothing was interpolated into the gap
            }
            else
            {
                var times = new List<double>();
                var values = new List<double>();
                for (var t = 0; t < Minutes10; t++)
                {
                    if (g.Random.NextDouble() < 0.1) continue;
                    times.Add(t + 0.5 + 0.4 * (g.Random.NextDouble() - 0.5));
                    values.Add(sensor[t]);
                }
                damaged = FamilyAnalysis.Run([Sound(sound)], [new SensorSeries("s", [.. times], [.. values], SensorQuantity.Power)], Whole(Minutes10)).Pairs[0];
            }
            if (Math.Min((int)damaged.Level, 2) == Math.Min((int)complete.Level, 2)) Interlocked.Increment(ref same);
            if (damaged.Level >= EvidenceLevel.Moderate) Interlocked.Increment(ref found);
        });
        output.WriteLine($"7 {damage}: same verdict (moderate and strong counted as one) in {100.0 * same / runs:F1} %, found in {100.0 * found / runs:F1} %");
        Assert.True(same >= 0.9 * runs && found >= 0.9 * runs);
    }

    // --- Several sensors ---

    [Fact]
    public void Case11_sensors_that_always_move_together_are_reported_as_a_group()
    {
        const int runs = 200;
        int grouped = 0, named = 0;
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i + 40);
            var x = g.OnOff(Minutes10);
            double[] With(double size, double noise) => Synthetic.Mix(size, x, noise, g.Ar1(Minutes10, 0.7));
            var r = FamilyAnalysis.Run([Sound(Synthetic.Mix(6, x, 1, g.Ar1(Minutes10, 0.8)))],
            [
                Sensor(With(120, 4), SensorQuantity.Power, "gpu.power"), Sensor(With(70, 12), SensorQuantity.Load, "cpu.load"),
                new SensorSeries("gpu.fan", Times(Minutes10), [.. Synthetic.Lagged(x, 3, 1).Select(v => 1000 + 900 * v + 20 * g.Random.NextGaussian())], SensorQuantity.FanSpeed),
            ]);
            if (r.Groups is [{ SensorIds.Count: 3, Level: >= EvidenceLevel.Moderate }]
                && r.Pairs.All(p => p is { Level: EvidenceLevel.Inconclusive, Reason: EvidenceReason.CannotSeparate, GroupSensorIds.Count: 2 })) Interlocked.Increment(ref grouped);
            if (r.Pairs.Any(p => p.Level >= EvidenceLevel.Weak)) Interlocked.Increment(ref named);
        });
        output.WriteLine($"11 three sensors, one pattern: reported as one group in {100.0 * grouped / runs:F1} %, a single sensor named in {100.0 * named / runs:F1} %");
        Assert.True(grouped >= 0.95 * runs);
        Assert.True(named <= 0.02 * runs);
    }

    [Fact]
    public void Case12_the_sensor_that_also_moved_alone_is_named()
    {
        const int runs = 200;
        int right = 0, wrong = 0;
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i + 60);
            const int n = 1200;
            // All three switch together, but only the responsible one stays off in the second half.
            var x = g.OnOff(n);
            double[] own = [.. x.Select((v, t) => t < n / 2 ? v : 0)];
            double[] With(double[] pattern, double size, double noise) => Synthetic.Mix(size, pattern, noise, g.Ar1(n, 0.7));
            var r = FamilyAnalysis.Run([Sound(Synthetic.Mix(6, own, 1, g.Ar1(n, 0.8)))],
            [
                Sensor(With(x, 120, 4), SensorQuantity.Power, "other1"), Sensor(With(own, 120, 4), SensorQuantity.Power, "responsible"),
                Sensor(With(x, 70, 5), SensorQuantity.Load, "other2"),
            ]);
            if (r["band", "responsible"].Level >= EvidenceLevel.Moderate) Interlocked.Increment(ref right);
            if (r["band", "other1"].Level >= EvidenceLevel.Moderate || r["band", "other2"].Level >= EvidenceLevel.Moderate) Interlocked.Increment(ref wrong);
        });
        output.WriteLine($"12 one sensor also moved alone: named in {100.0 * right / runs:F1} %, another one blamed in {100.0 * wrong / runs:F1} %");
        Assert.True(right >= 0.9 * runs);
        Assert.True(wrong <= 0.02 * runs);
    }

    [Fact]
    public void An_unrelated_sensor_does_not_take_the_credit_away()
    {
        var r = Many(200, g =>
        {
            var x = g.OnOff(Minutes10);
            return FamilyAnalysis.Run([Sound(Synthetic.Mix(6, x, 1, g.Ar1(Minutes10, 0.8)))],
                [Sensor(Watts(x), id: "gpu"), Sensor(Watts(g.OnOff(Minutes10)), id: "other"), Sensor(Watts(g.Ar1(Minutes10, 0.95)), id: "third")], Whole(Minutes10))["band", "gpu"];
        });
        var (_, moderate, _) = Report("related sensor next to two unrelated ones", r);
        Assert.True(moderate >= 98);
    }

    // --- Other kinds of relationship ---

    [Fact]
    public void Case13_a_resonance_at_one_fan_speed_is_found_by_the_profile()
    {
        var r = Many(300, g =>
        {
            double[] rpm = [.. g.Ar1(1200, 0.95, 300).Select(v => 1500 + v)];
            return Pair(rpm, [.. rpm.Select(v => 8 * Math.Exp(-Math.Pow((v - 1500) / 150, 2)) + g.Random.NextGaussian())], SensorQuantity.FanSpeed);
        });
        Report("13 resonance at 1500 RPM", r);
        Assert.InRange(Robust.Median(r.Select(p => Math.Abs(p.Correlation!.Spearman)).ToArray()), 0, 0.2);
        Assert.True(r.Count(p => p.Profile is { PValue: <= 0.05, PeakSensorValue: > 1350 and < 1650 }) >= 285);
        // Where the fan happened to spend more time on one side of the resonance, the sound really does rise or fall with
        // its speed in that recording, and the event or correlation test may say so.
        Assert.True(r.Count(p => p.Level >= EvidenceLevel.Weak) >= 285);
        Assert.Contains(r, p => p is { Basis: EvidenceBasis.Profile, Direction: 0 });
    }

    [Fact]
    public void Tone_frequency_that_follows_the_fan_is_graded_relative_to_its_frequency()
    {
        var r = Many(200, g =>
        {
            double[] rpm = [.. g.OnOff(Minutes10).Select(v => 1200 + 300 * v)];
            double[] hz = [.. rpm.Select(v => v * 7 / 60 + 0.5 * g.Random.NextGaussian())]; // 7 blades: 140 to 175 Hz
            return FamilyAnalysis.Run([new FeatureSeries("tone", Times(Minutes10), hz, FeatureKind.FrequencyHz)], [Sensor(rpm, SensorQuantity.FanSpeed)], Whole(Minutes10)).Pairs[0];
        });
        var (_, _, strong) = Report("blade tone against fan speed", r);
        Assert.True(strong >= 95);
        Assert.All(r, p => Assert.InRange(p.RequiredFeatureRange, 0.015 * 139, 0.015 * 176));
        Assert.All(r, p => Assert.InRange(p.Events!.MeanDelta, 34, 36));
    }

    [Fact]
    public void Charger_events_can_be_tested_without_readings()
    {
        var g = new Synthetic(9);
        (double, bool)[] events = [(80, false), (170, true), (260, false), (350, true), (470, false)];
        var y = g.Ar1(Minutes10, 0.8, 0.7);
        for (var i = 0; i < y.Length; i++)
            if (i is < 80 or >= 170 and < 260 or >= 350 and < 470) y[i] += 7; // buzz while plugged in
        var p = FamilyAnalysis.Run([Sound(y)], [SensorSeries.FromEvents("charger", events, 0, Minutes10)]).Pairs[0];
        Assert.Equal(5, p.Events!.Count);
        Assert.InRange(p.Events.MeanDelta, 6, 8);
        Assert.Equal(1, p.Direction);
        Assert.Equal(EvidenceLevel.Strong, p.Level);
    }

    [Fact]
    public void Guided_test_carries_the_level_and_stays_calibrated_over_eight_features()
    {
        const int runs = 300;
        int falseModerate = 0, strong = 0, basis = 0;
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i + 70);
            var order = RandomisationTest.ProposeOrder(10, (ulong)i);
            GuidedBlock[] blocks = [.. order.Select((on, b) => new GuidedBlock(30 * b, 30 * (b + 1), on))];
            double[] load = [.. Enumerable.Range(0, 300).Select(t => order[t / 30] ? 95.0 + g.Random.NextGaussian() : 4)];
            var features = Enumerable.Range(0, 8).Select(k => Sound(k == 0
                ? Synthetic.Mix(8.0 / 91, load, 1, g.Ar1(300, 0.8)) : g.RandomWalk(300, 0.4), $"f{k}")).ToArray();
            var r = FamilyAnalysis.Run(features, [Sensor(load, SensorQuantity.Load, "load")],
                new FamilyOptions { Guided = new GuidedSchedule("load", blocks) });
            if (r["f0", "load"].Level == EvidenceLevel.Strong) Interlocked.Increment(ref strong);
            if (r["f0", "load"].Guided!.PValue <= 0.01) Interlocked.Increment(ref basis);
            if (r.Pairs.Skip(1).Any(p => p.Level >= EvidenceLevel.Moderate)) Interlocked.Increment(ref falseModerate);
        });
        output.WriteLine($"guided test, 10 blocks: true 8 dB change strong in {100.0 * strong / runs:F1} %, p <= 0.01 in {100.0 * basis / runs:F1} %; " +
            $"any of 7 drifting features moderate or above in {100.0 * falseModerate / runs:F1} %");
        Assert.True(basis >= 0.97 * runs);
        Assert.True(strong >= 0.85 * runs);
        Assert.True(falseModerate <= 0.06 * runs);
    }

    // --- Case 19, 20: surrogates, determinism, run time ---

    [Fact]
    public void Case19_surrogates_do_not_overlap_and_p_is_never_zero()
    {
        for (var n = FamilyAnalysis.MinSamples; n < 5000; n += 37)
        {
            foreach (var lag in new[] { 0, 5, 15, 30 })
            {
                foreach (var tau in new[] { 0.5, 10, 60 })
                {
                    var (maxLag, minShift, count, spacing) = AssociationTest.PlanSurrogates(n, lag, tau);
                    Assert.True(spacing >= 2 * maxLag + 1);
                    Assert.True(count >= AssociationTest.MinSurrogates, $"{n} {lag} {tau}: {count}");
                    Assert.True(minShift - maxLag > maxLag);                          // clear of the true alignment on one side ...
                    Assert.True(minShift + (count - 1) * spacing <= n - minShift);    // ... and, seen circularly, on the other
                }
            }
        }
        var x = new Synthetic(1).OnOff(Minutes10);
        var r = AssociationTest.Run(x, x);
        Assert.Equal(1.0 / (r.SurrogateCount + 1), r.CircularPValue, 12);
        Assert.Equal((1.0, 0), (r.PeakSpearman, r.Lag));
        Assert.InRange(r.EffectiveSamplePValue, 0, 1e-6);
    }

    [Fact]
    public void Case20_same_data_same_result_and_pairs_do_not_influence_each_other()
    {
        var g = new Synthetic(11);
        var x = Watts(g.OnOff(Minutes10));
        var y = Synthetic.Mix(0.03, x, 1, g.Ar1(Minutes10, 0.8));
        var (a, b) = (Pair(x, y), Pair(x, y));
        Assert.Equal(a.Correlation, b.Correlation);
        Assert.Equal((a.Level, a.Events!.PValue, a.Events.IntervalLow), (b.Level, b.Events!.PValue, b.Events.IntervalLow));
        var more = FamilyAnalysis.Run([Sound(g.White(Minutes10), "other"), Sound(y)], [Sensor(Watts(g.OnOff(Minutes10)), id: "extra"), Sensor(x)], Whole(Minutes10));
        Assert.Equal(a.Correlation, more["band", "sensor"].Correlation);
        Assert.NotEqual(a.CorrelationHolmP, more["band", "sensor"].CorrelationHolmP); // only the correction sees the family
    }

    [Theory]
    [InlineData(Minutes10, 1500)]
    [InlineData(3600, 4000)]
    public void Case20_run_time_of_64_pairs(int n, int limitMilliseconds)
    {
        var g = new Synthetic(5);
        SensorQuantity[] quantities = [SensorQuantity.Load, SensorQuantity.Power, SensorQuantity.FanSpeed, SensorQuantity.Temperature];
        var features = Enumerable.Range(0, 8).Select(k => Sound(Synthetic.Mix(6, g.OnOff(n), 1, g.Ar1(n, 0.8)), $"f{k}")).ToArray();
        var sensors = Enumerable.Range(0, 8).Select(k => Sensor(Synthetic.Mix(600, g.OnOff(n), 30, g.Ar1(n, 0.8)), quantities[k % 4], $"s{k}")).ToArray();
        FamilyAnalysis.Run(features[..1], sensors[..1]); // compile first
        var best = double.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            Assert.Equal(64, FamilyAnalysis.Run(features, sensors).Comparisons);
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }
        output.WriteLine($"8 features x 8 sensors on {n} cells: {best:F0} ms");
        Assert.True(best < limitMilliseconds); // generous: other work may be running on the machine
    }

    [Fact]
    public void Recordings_that_contradict_each_other_are_inconclusive()
    {
        static PairResult Result(EvidenceLevel level, double delta) => new()
        {
            FeatureId = "f", SensorId = "s", Level = level, Basis = EvidenceBasis.Events,
            Events = new EventTestResult { MeanDelta = delta, DriftDelta = 0 },
        };
        var up = Result(EvidenceLevel.Moderate, 4);
        Assert.Equal(new CombinedEvidence(EvidenceLevel.Moderate, 2, false), CombinedEvidence.Of([up, Result(EvidenceLevel.Weak, 2)]));
        Assert.Equal(new CombinedEvidence(EvidenceLevel.Inconclusive, 2, true), CombinedEvidence.Of([up, Result(EvidenceLevel.Strong, -8)]));
        Assert.Equal(new CombinedEvidence(EvidenceLevel.NotAssessable, 0, false), CombinedEvidence.Of([]));
    }
}
