namespace NoiseTrace.Statistics.Tests;

public class ConditionTestTests(ITestOutputHelper output)
{
    /// <summary>Segments in the order A B A B ..., each with its own offset (repeat scatter) and a steady drift over the run.</summary>
    private static (double[][] A, double[][] B) Record(Synthetic g, int repeats, int seconds, double difference, double phi, double scatter, double drift)
    {
        double[] Segment(int position, double level)
        {
            var offset = level + scatter * g.Random.NextGaussian() + drift * position - 60;
            return [.. g.Ar1(seconds, phi).Select(v => v + offset)];
        }

        var (a, b) = (new double[repeats][], new double[repeats][]);
        for (var r = 0; r < repeats; r++)
        {
            a[r] = Segment(2 * r, 0);
            b[r] = Segment(2 * r + 1, difference);
        }
        return (a, b);
    }

    private static ConditionTestResult[] Many(int runs, int repeats, int seconds, double difference, double phi, double scatter, double drift)
    {
        var results = new ConditionTestResult[runs];
        Parallel.For(0, runs, i =>
        {
            var (a, b) = Record(new Synthetic((ulong)i * 31 + 7), repeats, seconds, difference, phi, scatter, drift);
            results[i] = ConditionTest.Compare(a, b);
        });
        return results;
    }

    [Fact]
    public void Linear_drift_between_repeats_cancels()
    {
        // Constant segments rising by 1 dB per segment, B 4 dB above A: A -60, B -55, A -58, B -53.
        static double[] Flat(double v) => [.. Enumerable.Repeat(v, 30)];
        var r = ConditionTest.Compare([Flat(-60), Flat(-58)], [Flat(-55), Flat(-53)]);
        Assert.Equal(4, r.Delta, 9); // the plain difference of means would be 5
        Assert.Equal((2, 2, true), (r.RepeatsA, r.RepeatsB, r.ConsistentAcrossRepeats));
        Assert.Equal(1, r.EffectSize);
    }

    [Fact]
    public void One_segment_each_is_never_above_weak()
    {
        var (a, b) = Record(new Synthetic(1), 1, 60, 20, 0.5, 0, 0);
        var r = ConditionTest.Compare(a, b);
        Assert.Equal(EvidenceLevel.Weak, r.Level);
        Assert.Null(r.ConsistentAcrossRepeats);
        Assert.False(r.IntervalCoversRepeats);
        Assert.InRange(r.Delta, 19, 21);
        Assert.Equal(r, ConditionTest.Compare(a, b)); // deterministic
    }

    [Fact]
    public void Unusable_segments_are_left_out()
    {
        var g = new Synthetic(2);
        double[] empty = [.. Enumerable.Repeat(double.NaN, 40)], brief = g.White(9);
        Assert.Equal((EvidenceLevel.NotAssessable, 0, 1), Summary(ConditionTest.Compare([empty, brief], [g.White(30)])));
        Assert.True(double.IsNaN(ConditionTest.Compare([], [g.White(30)]).Delta));
        Assert.Equal((1, 2), (ConditionTest.Compare([g.White(30), empty], [g.White(30), g.White(30)]) is var r ? r.RepeatsA : 0, r.RepeatsB));

        static (EvidenceLevel, int, int) Summary(ConditionTestResult r) => (r.Level, r.RepeatsA, r.RepeatsB);
    }

    [Fact]
    public void Repeats_that_disagree_are_flagged()
    {
        var g = new Synthetic(3);
        double[] At(double level) => [.. g.White(40, 0.3).Select(v => v + level)];
        var r = ConditionTest.Compare([At(-60), At(-60), At(-60)], [At(-54), At(-62), At(-53)]);
        Assert.False(r.ConsistentAcrossRepeats);
        Assert.True(r.Level <= EvidenceLevel.Weak);
    }

    [Theory] // repeats, seconds, noise correlation, scatter between repeats (dB), drift per segment (dB)
    [InlineData(1, 60, 0.8, 0, 0, 100, 6)]
    [InlineData(2, 60, 0.8, 0, 1, 100, 6)]
    [InlineData(2, 60, 0.8, 1, 0, 2, 15)]
    [InlineData(3, 25, 0.8, 1, 0, 1, 9)]
    [InlineData(3, 60, 0.8, 1, 1, 1, 9)]
    [InlineData(3, 180, 0.95, 0, 0, 1, 6)]
    public void No_difference_is_rarely_called_one(int repeats, int seconds, double phi, double scatter, double drift, double maxModerate, double maxMiss)
    {
        var r = Many(1000, repeats, seconds, 0, phi, scatter, drift);
        double Share(Func<ConditionTestResult, bool> f) => 100.0 * r.Count(f) / r.Length;
        var miss = Share(x => x.IntervalLow > 0 || x.IntervalHigh < 0);
        output.WriteLine($"{repeats} x {seconds} s, AR({phi}), scatter {scatter} dB, drift {drift} dB: interval misses 0 in {miss:F1} %; weak or above " +
            $"{Share(x => x.Level >= EvidenceLevel.Weak):F1} %, moderate or above {Share(x => x.Level >= EvidenceLevel.Moderate):F1} %, strong {Share(x => x.Level == EvidenceLevel.Strong):F1} %");
        Assert.True(miss <= maxMiss);
        Assert.True(Share(x => x.Level >= EvidenceLevel.Moderate) <= Math.Min(maxModerate, 2));
        Assert.True(Share(x => x.Level == EvidenceLevel.Strong) <= 0.3);
    }

    [Fact]
    public void One_pair_with_scatter_between_repeats_shows_why_it_stays_weak()
    {
        var r = Many(1000, 1, 60, 0, 0.8, 1, 0);
        var weak = 100.0 * r.Count(x => x.Level == EvidenceLevel.Weak) / r.Length;
        output.WriteLine($"1 x 60 s with 1 dB scatter between repeats and no difference: weak in {weak:F1} %");
        Assert.DoesNotContain(r, x => x.Level > EvidenceLevel.Weak);
    }

    [Theory]
    [InlineData(1, 5, EvidenceLevel.Weak, 85)]
    [InlineData(2, 5, EvidenceLevel.Moderate, 85)]
    [InlineData(3, 9, EvidenceLevel.Strong, 85)]
    public void Clear_differences_are_found(int repeats, double difference, EvidenceLevel level, double minimum)
    {
        var r = Many(500, repeats, 60, difference, 0.8, 0.3, 0.5);
        var share = 100.0 * r.Count(x => x.Level >= level) / r.Length;
        output.WriteLine($"{repeats} x 60 s, {difference} dB: {level} or above in {share:F1} %");
        Assert.True(share >= minimum);
    }
}
