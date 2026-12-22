namespace NoiseTrace.Statistics.Tests;

/// <summary>Known answers for the building blocks. The source of every expected number is stated next to it.</summary>
public class PrimitivesTests
{
    private const double Nan = double.NaN;

    // --- Random numbers ---

    [Fact]
    public void Generator_reproduces_the_published_xoshiro256starstar_sequence()
    {
        // Reference vector for state {1, 2, 3, 4}, as used by the rand_xoshiro test-suite. The first value is checked by
        // hand: rotl(2 * 5, 7) * 9 = 1280 * 9 = 11520.
        var random = new SeededRandom(1, 2, 3, 4);
        ulong[] expected = [11520, 0, 1509978240, 1215971899390074240, 1216172134540287360, 607988272756665600];
        Assert.Equal(expected, Enumerable.Range(0, 6).Select(_ => random.NextUInt64()));
    }

    [Fact]
    public void Seeding_reproduces_the_published_SplitMix64_sequence()
    {
        var state = 1234567UL; // Rosetta Code, "Pseudo-random numbers/Splitmix64"
        Assert.Equal(6457827717110365317UL, SeededRandom.SplitMix64(ref state));
        Assert.Equal(3203168211198807973UL, SeededRandom.SplitMix64(ref state));
    }

    [Fact]
    public void Random_integers_and_gaussians_have_the_right_distribution()
    {
        var random = new SeededRandom(7);
        var counts = new int[6];
        for (var i = 0; i < 60000; i++) counts[random.NextInt(6)]++;
        Assert.All(counts, c => Assert.InRange(c, 9600, 10400)); // 10000 +- 4.4 standard deviations
        var g = Enumerable.Range(0, 100000).Select(_ => random.NextGaussian()).ToArray();
        Assert.InRange(g.Average(), -0.015, 0.015);
        Assert.InRange(g.Average(v => v * v), 0.98, 1.02);
        Assert.InRange(g.Count(v => Math.Abs(v) > 1.96) / 100000.0, 0.047, 0.053);
    }

    [Fact]
    public void Derived_seeds_depend_on_seed_and_name()
    {
        Assert.Equal(SeededRandom.DeriveSeed(1, "band\ncpu"), SeededRandom.DeriveSeed(1, "band\ncpu"));
        Assert.NotEqual(SeededRandom.DeriveSeed(1, "a"), SeededRandom.DeriveSeed(1, "b"));
        Assert.NotEqual(SeededRandom.DeriveSeed(1, "a"), SeededRandom.DeriveSeed(2, "a"));
    }

    // --- Distributions ---

    [Theory] // math.erfc of CPython 3.12
    [InlineData(0.5, 0.4795001221869534)]
    [InlineData(1.0, 0.1572992070502851)]
    [InlineData(1.5, 0.033894853524689274)]
    [InlineData(2.0, 0.004677734981047265)]
    [InlineData(3.0, 2.209049699858544e-05)]
    [InlineData(5.0, 1.5374597944280351e-12)]
    [InlineData(10.0, 2.088487583762545e-45)]
    [InlineData(-1.0, 1.842700792949715)]
    public void Erfc(double x, double expected) =>
        Assert.InRange(Distributions.Erfc(x) / expected, 1 - 1e-13, 1 + 1e-13);

    [Fact]
    public void Normal_distribution()
    {
        Assert.Equal(0.9750021048517796, Distributions.NormalCdf(1.96), 14); // CPython math.erfc
        Assert.Equal(0.5, Distributions.NormalCdf(0), 15);
        Assert.Equal(0.05, Distributions.NormalTwoSidedP(1.959963984540054), 13); // textbook 97.5 % quantile
    }

    [Theory] // two-sided 5 % points from the usual t tables
    [InlineData(1, 12.7062)]
    [InlineData(2, 4.3027)]
    [InlineData(8, 2.3060)]
    [InlineData(30, 2.0423)]
    [InlineData(120, 1.9799)]
    public void Student_t_critical_values(double degrees, double expected) =>
        Assert.Equal(expected, Distributions.StudentTCritical(0.05, degrees), 4);

    [Fact]
    public void Student_t_probabilities_match_closed_forms_and_numerical_integration()
    {
        foreach (var t in new[] { -3.0, -0.4, 0.7, 2.5, 40 })
        {
            Assert.Equal(0.5 + Math.Atan(t) / Math.PI, Distributions.StudentTCdf(t, 1), 12); // Cauchy
            Assert.Equal(0.5 + t / (2 * Math.Sqrt(2 + t * t)), Distributions.StudentTCdf(t, 2), 12);
        }
        // Simpson integration of the density in Python, 200000 steps
        Assert.Equal(0.08561932856297594, Distributions.StudentTTwoSidedP(2, 7), 9);
        Assert.Equal(0.052345546960320455, Distributions.StudentTTwoSidedP(3.5, 2.5), 9);
        Assert.Equal(0.3292565771717091, Distributions.StudentTTwoSidedP(1, 20), 9);
        Assert.Equal(0, Distributions.StudentTTwoSidedP(double.PositiveInfinity, 5));
        Assert.True(double.IsNaN(Distributions.StudentTTwoSidedP(1, 0)));
    }

    [Fact]
    public void Beta_and_gamma_functions()
    {
        Assert.Equal(11 / 16.0, Distributions.RegularizedBeta(0.5, 2, 3), 13); // P(Binomial(4, 1/2) >= 2)
        Assert.Equal(Math.Log(24), Distributions.LogGamma(5), 13);
        Assert.Equal(0.5 * Math.Log(Math.PI), Distributions.LogGamma(0.5), 13);
    }

    // --- Order statistics and drift ---

    [Fact]
    public void Percentiles_and_spread_by_hand()
    {
        Assert.Equal(1.75, Robust.Percentile([4, 1, 3, 2], 25), 12); // type 7: position 0.75
        Assert.Equal(2.5, Robust.Median([4, Nan, 1, 3, 2]), 12);
        Assert.Equal(1.4826, Robust.MadSigma([1, 1, 2, 2, 4, 6, 9]), 12); // deviations 1 1 0 0 2 4 7, median 1
        Assert.True(double.IsNaN(Robust.Median([Nan])));
    }

    [Fact]
    public void Selection_based_median_equals_sorted_median()
    {
        var g = new Synthetic(3);
        for (var n = 1; n < 60; n++)
        {
            var values = g.White(n).Select(v => Math.Round(v * 3)).ToArray(); // with ties
            Assert.Equal(Robust.Median(values), Robust.MedianInPlace((double[])values.Clone()), 12);
        }
    }

    [Fact]
    public void Moving_median_equals_brute_force_with_gaps()
    {
        var g = new Synthetic(4);
        var y = g.WithMissing(g.White(200), 40);
        var fast = Robust.MovingMedian(y, 11);
        for (var i = 0; i < y.Length; i++)
            Assert.Equal(Robust.Median(y.AsSpan(Math.Max(0, i - 5)..Math.Min(y.Length, i + 6))), fast[i], 12);
    }

    [Fact]
    public void Drift_removal_takes_out_a_trend_completely_including_the_ends()
    {
        var y = Enumerable.Range(0, 300).Select(i => -70 + 0.05 * i).ToArray();
        Assert.All(Robust.RemoveDrift(y, 75), v => Assert.Equal(0, v, 7));
        Assert.All(Robust.RemoveDrift(new double[50], 11), v => Assert.Equal(0, v));
    }

    [Fact]
    public void Drift_removal_equals_brute_force_and_keeps_gaps_and_ties()
    {
        var g = new Synthetic(5);
        var y = g.WithMissing(g.White(300), 30);
        var fast = Robust.RemoveDrift(y, 61);
        for (var i = 30; i < 270; i++)
        {
            if (double.IsNaN(y[i])) Assert.True(double.IsNaN(fast[i]));
            else Assert.InRange(fast[i] - (y[i] - y[(i - 30)..(i + 31)].Where(v => !double.IsNaN(v)).Average()), -1e-8, 1e-8);
        }
        // The middle of a long flat stretch must come out as exact ties, not as rounding noise to be ranked.
        var flat = Robust.RemoveDrift([.. Enumerable.Range(0, 400).Select(i => i < 200 ? 50.1 : 61.7)], 61);
        Assert.Single(flat[50..150].Distinct());
    }

    [Fact]
    public void Theil_Sen_slope_ignores_outliers()
    {
        double[] x = [.. Enumerable.Range(0, 30).Select(i => (double)i)];
        double[] y = [.. x.Select(v => 2 * v + 1)];
        y[5] = 500;
        y[20] = -300;
        Assert.Equal(2, TheilSen.Slope(x, y), 12);
        Assert.True(double.IsNaN(TheilSen.Slope([1, 1, 1], [1, 2, 3])));
    }

    // --- Correlation ---

    [Fact]
    public void Mid_ranks_share_ties_and_skip_missing() =>
        Assert.Equal([1, 2.5, Nan, 2.5, 4], Correlation.MidRanks([10, 20, Nan, 20, 30]));

    [Fact]
    public void Pearson_by_hand() => // sxy = 6, sxx = 10, syy = 6
        Assert.Equal(6 / Math.Sqrt(60), Correlation.Pearson([1, 2, 3, 4, 5], [2, 4, 5, 4, 5]), 13);

    [Fact]
    public void Spearman_textbook_example()
    {
        // IQ against hours of TV per week, the worked example of the Wikipedia article: rho = -29/165.
        double[] iq = [106, 100, 86, 101, 99, 103, 97, 113, 112, 110];
        double[] tv = [7, 27, 2, 50, 28, 29, 20, 12, 6, 17];
        Assert.Equal(-29.0 / 165, Correlation.Spearman(iq, tv), 13);
        Assert.Equal(-29.0 / 165, Correlation.Spearman([.. iq, Nan, 3], [.. tv, 4, Nan]), 13);
        Assert.True(double.IsNaN(Correlation.Pearson([1, 1, 1], [1, 2, 3])));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(15, 0)]
    [InlineData(15, 25)]
    public void Shifted_rank_correlation_equals_brute_force(int missingX, int missingY)
    {
        var g = new Synthetic(6);
        const int n = 101;
        var x = g.WithMissing([.. g.White(n).Select(v => Math.Round(v * 4))], missingX);
        var y = g.WithMissing(g.White(n), missingY);
        double[] rx = Correlation.MidRanks(x), ry = Correlation.MidRanks(y);
        var (a, b) = (new RankedSeries(x), new RankedSeries(y));
        foreach (var shift in new[] { 0, 1, 7, 50, 100, -3 })
        {
            double[] moved = [.. Enumerable.Range(0, n).Select(t => ry[((t + shift) % n + n) % n])];
            Assert.Equal(Correlation.Pearson(rx, moved), RankedSeries.AtShift(a, b, shift, 10), 12);
            var sums = RankedSeries.PrefixSums(a, b, shift);
            Assert.Equal(Correlation.Pearson(rx[20..60], moved[20..60]), sums[60].Minus(sums[20]).Correlation, 12);
        }
        Assert.True(double.IsNaN(RankedSeries.AtShift(a, b, 0, n + 1)));
    }

    [Fact]
    public void Autocorrelation_by_hand_and_for_ranks()
    {
        Assert.Equal(1 / 3.0, Autocorrelation.Compute([1, 2, 3, 4], 1)[1], 13); // (1.25 / 3) / 1.25
        var g = new Synthetic(8);
        var y = g.WithMissing(g.Ar1(400, 0.8), 50);
        var ranks = Autocorrelation.Compute(Correlation.MidRanks(y), 20);
        var fast = new RankedSeries(y).Autocorrelation(20);
        for (var k = 0; k <= 20; k++) Assert.Equal(ranks[k], fast[k], 10);
    }

    [Fact]
    public void Effective_sample_size_of_AR1_pairs_matches_Bartlett()
    {
        // rho_x(k) rho_y(k) = 0.81^k sums to N (1 - 0.81) / (1 + 0.81) = 0.105 N.
        double[] acf = [.. Enumerable.Range(0, 400).Select(k => Math.Pow(0.9, k))];
        Assert.Equal(0.19 / 1.81, Autocorrelation.EffectiveSampleSize(acf, acf, 10_000_000) / 1e7, 5);
        Assert.Equal(600, Autocorrelation.EffectiveSampleSize([1, 0, 0], [1, 0.9, 0.8], 600)); // one white series is enough
        Assert.Equal(2, Autocorrelation.EffectiveSampleSize([1, 1, 1, 1, 1], [1, 1, 1, 1, 1], 5));
        // Integrated time of AR(0.5): 1/2 + 0.5 + 0.25 + ... = 1.5 when nothing is cut off.
        Assert.Equal(1.5, Autocorrelation.IntegratedTime([.. Enumerable.Range(0, 60).Select(k => Math.Pow(0.5, k))], int.MaxValue), 3);
    }

    // --- Multiple testing, regression, effect sizes ---

    [Fact]
    public void Holm_and_Benjamini_Hochberg_by_hand()
    {
        double[] p = [0.01, 0.04, Nan, 0.03, 0.005]; // Holm: worked example of the Wikipedia article
        AssertClose([0.03, 0.06, Nan, 0.06, 0.02], MultipleTesting.Holm(p));
        AssertClose([0.02, 0.04, Nan, 0.04, 0.02], MultipleTesting.BenjaminiHochberg(p)); // 0.005*4, 0.01*2, 0.03*4/3, 0.04
        Assert.Empty(MultipleTesting.Holm([]));
    }

    [Fact]
    public void Max_statistic_by_hand() => // row maxima 2, 5, 1, 3
        AssertClose([2 / 5.0, 4 / 5.0], MultipleTesting.MaxStatistic([4, 2], [[1, 5, 1, 0], [2, 0, 0, 3]]));

    [Fact]
    public void Regression_by_hand()
    {
        double[] y = [2, 4, 5, 4, 5];
        Assert.Equal(0.6, Regression.RSquared(y, [1, 2, 3, 4, 5]), 12); // square of the Pearson example
        Assert.Equal(0, Regression.RSquared(y, []), 12);
        // y = 2.2 + 0.6 x: residuals -0.8, 0.6, 1.0, -0.6, -0.2
        AssertClose([-0.8, 0.6, 1.0, -0.6, -0.2], Regression.Residuals(y, [1, 2, 3, 4, 5]));
        // A duplicate predictor changes nothing and has an infinite inflation factor.
        Assert.Equal(0.6, Regression.RSquared(y, [1, 2, 3, 4, 5], [2, 4, 6, 8, 10]), 12);
        Assert.Equal(double.PositiveInfinity, Regression.VarianceInflation([[1, 2, 3, 4, 5], [2, 4, 6, 8, 10]], 0));
    }

    [Fact]
    public void Unique_and_shared_variance_of_orthogonal_and_correlated_predictors()
    {
        double[] a = [-1, -1, 1, 1], b = [-1, 1, -1, 1];
        double[] y = [.. a.Zip(b, (u, v) => 3 * u + 4 * v)]; // 9 : 16, no residual
        double[] a2 = [.. a, .. a], b2 = [.. b, .. b], y2 = [.. y, .. y];
        var (total, unique, shared) = Regression.UniqueShared(y2, [a2, b2]);
        Assert.Equal(1, total, 12);
        AssertClose([0.36, 0.64], unique);
        Assert.Equal(0, shared, 12);
        Assert.Equal(1, Regression.VarianceInflation([a2, b2], 0), 12);
        // Two predictors with r = 0.9 have VIF = 1 / (1 - 0.81).
        double[] c = [.. a2.Zip(b2, (u, v) => 0.9 * u + Math.Sqrt(0.19) * v)];
        Assert.Equal(1 / 0.19, Regression.VarianceInflation([a2, c], 1), 9);
    }

    [Fact]
    public void Cliffs_delta_by_hand() // 6 of 9 pairs b > a, 1 pair b < a
    {
        Assert.Equal(5 / 9.0, EffectSize.CliffsDelta([1, 2, 3], [2, 3, 4]), 13);
        Assert.Equal(-1, EffectSize.CliffsDelta([5, 6], [1, Nan, 2]), 13);
    }

    [Fact]
    public void Mann_Whitney_exact_p_equals_enumeration()
    {
        var (u, p) = EffectSize.MannWhitney([1, 2, 3], [4, 5, 6]);
        Assert.Equal(9, u);
        Assert.Equal(0.1, p, 12); // 2 of C(6,3) = 20 orders
        // Every way to choose 4 of 9 ranks for group a.
        double[] a = [1, 3, 4, 7], b = [2, 5, 6, 8, 9];
        var all = new List<double>();
        for (var mask = 0; mask < 512; mask++)
        {
            if (System.Numerics.BitOperations.PopCount((uint)mask) != 4) continue;
            var first = Enumerable.Range(0, 9).Where(i => (mask >> i & 1) == 1);
            var second = Enumerable.Range(0, 9).Where(i => (mask >> i & 1) == 0).ToArray();
            all.Add(first.Sum(i => second.Count(j => j > i)));
        }
        (u, p) = EffectSize.MannWhitney(a, b);
        Assert.Equal(15, u); // 5 + 4 + 4 + 2
        Assert.Equal(2.0 * all.Count(v => v >= u) / all.Count, p, 12);
        // Large samples with ties use the normal approximation; identical groups give no evidence.
        double[] many = [.. Enumerable.Range(0, 60).Select(i => (double)(i % 7))];
        Assert.InRange(EffectSize.MannWhitney(many, many).PValue, 0.99, 1);
    }

    private static void AssertClose(double[] expected, double[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++) Assert.Equal(expected[i], actual[i], 12);
    }
}
