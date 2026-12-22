namespace NoiseTrace.Statistics;

/// <summary>Corrections for testing several hypotheses at once. NaN p-values mean "not tested" and are passed through.</summary>
public static class MultipleTesting
{
    /// <summary>Holm step-down adjusted p-values (controls the chance of any false positive, no independence needed).</summary>
    public static double[] Holm(ReadOnlySpan<double> p)
    {
        var (adjusted, order) = Prepare(p);
        var running = 0.0;
        for (var i = 0; i < order.Length; i++)
        {
            running = Math.Max(running, Math.Min(1, (order.Length - i) * p[order[i]]));
            adjusted[order[i]] = running;
        }
        return adjusted;
    }

    /// <summary>Benjamini-Hochberg adjusted p-values (limits the expected share of false positives among the findings).</summary>
    public static double[] BenjaminiHochberg(ReadOnlySpan<double> p)
    {
        var (adjusted, order) = Prepare(p);
        var running = 1.0;
        for (var i = order.Length - 1; i >= 0; i--)
        {
            running = Math.Min(running, (double)order.Length / (i + 1) * p[order[i]]);
            adjusted[order[i]] = running;
        }
        return adjusted;
    }

    /// <summary>
    /// Max-statistic adjustment: the share of surrogate rounds in which the largest statistic of the whole family reached
    /// this observed one. <paramref name="surrogates"/>[test][round] must hold the same round (the same shift) for all
    /// tests, and all statistics must be on a comparable scale.
    /// </summary>
    public static double[] MaxStatistic(ReadOnlySpan<double> observed, IReadOnlyList<double[]> surrogates)
    {
        if (surrogates.Count != observed.Length) throw new ArgumentException("One surrogate row per test is needed.", nameof(surrogates));
        var rounds = surrogates.Count == 0 ? 0 : surrogates[0].Length;
        var largest = new double[rounds];
        Array.Fill(largest, double.NegativeInfinity);
        foreach (var row in surrogates)
            for (var r = 0; r < rounds; r++)
                if (row[r] > largest[r]) largest[r] = row[r];
        var adjusted = new double[observed.Length];
        for (var i = 0; i < observed.Length; i++)
        {
            var reached = 0;
            foreach (var m in largest)
                if (m >= observed[i]) reached++;
            adjusted[i] = double.IsNaN(observed[i]) ? double.NaN : (1.0 + reached) / (1 + rounds);
        }
        return adjusted;
    }

    private static (double[] Adjusted, int[] Order) Prepare(ReadOnlySpan<double> p)
    {
        var adjusted = new double[p.Length];
        Array.Fill(adjusted, double.NaN);
        var order = new List<int>(p.Length);
        for (var i = 0; i < p.Length; i++)
            if (!double.IsNaN(p[i])) order.Add(i);
        var values = p.ToArray();
        order.Sort((a, b) => values[a] != values[b] ? values[a].CompareTo(values[b]) : a.CompareTo(b));
        return (adjusted, [.. order]);
    }
}

/// <summary>Ordinary least squares with an intercept.</summary>
public static class Regression
{
    /// <summary>
    /// Share of the variance of y explained by the predictors together (R squared), 0 without predictors. Rows with a
    /// missing value are left out. NaN when y is constant or there are too few rows.
    /// </summary>
    public static double RSquared(ReadOnlySpan<double> y, params IReadOnlyList<double[]> predictors) => Fit(y, predictors).RSquared;

    /// <summary>Residuals of y after removing what the predictors explain; NaN in incomplete rows.</summary>
    public static double[] Residuals(ReadOnlySpan<double> y, params IReadOnlyList<double[]> predictors) => Fit(y, predictors).Residuals;

    /// <summary>Variance inflation factor of predictor <paramref name="index"/>: 1 / (1 - R^2 from the other predictors).</summary>
    public static double VarianceInflation(IReadOnlyList<double[]> predictors, int index)
    {
        ArgumentNullException.ThrowIfNull(predictors);
        var others = predictors.Where((_, i) => i != index).ToList();
        if (others.Count == 0) return 1;
        var r2 = RSquared(predictors[index], others);
        return r2 >= 1 - 1e-12 ? double.PositiveInfinity : 1 / (1 - r2);
    }

    /// <summary>
    /// Splits R squared into the part only one predictor can explain (unique) and the part they share:
    /// unique_j = R^2(all) - R^2(all without j), shared = R^2(all) - sum of the unique parts.
    /// </summary>
    public static (double Total, double[] Unique, double Shared) UniqueShared(ReadOnlySpan<double> y, IReadOnlyList<double[]> predictors)
    {
        ArgumentNullException.ThrowIfNull(predictors);
        var total = RSquared(y, predictors);
        var unique = new double[predictors.Count];
        for (var j = 0; j < unique.Length; j++)
        {
            var skip = j;
            unique[j] = Math.Max(0, total - RSquared(y, predictors.Where((_, i) => i != skip).ToList()));
        }
        return (total, unique, total - unique.Sum());
    }

    /// <summary>
    /// Fit by modified Gram-Schmidt on centred columns. A predictor that is (numerically) a combination of earlier ones
    /// adds nothing and is skipped, so collinear sensors are not an error.
    /// </summary>
    private static (double RSquared, double[] Residuals) Fit(ReadOnlySpan<double> y, IReadOnlyList<double[]> predictors)
    {
        foreach (var p in predictors)
            if (p.Length != y.Length) throw new ArgumentException("Series must have the same length.", nameof(predictors));
        var rows = new List<int>(y.Length);
        for (var i = 0; i < y.Length; i++)
        {
            var complete = !double.IsNaN(y[i]);
            for (var j = 0; complete && j < predictors.Count; j++) complete = !double.IsNaN(predictors[j][i]);
            if (complete) rows.Add(i);
        }
        var residuals = new double[y.Length];
        Array.Fill(residuals, double.NaN);
        if (rows.Count < predictors.Count + 2) return (double.NaN, residuals);

        var target = new double[rows.Count];
        for (var i = 0; i < target.Length; i++) target[i] = y[rows[i]];
        var total = Centre(target);
        var basis = new List<double[]>(predictors.Count);
        foreach (var p in predictors)
        {
            var column = new double[rows.Count];
            for (var i = 0; i < column.Length; i++) column[i] = p[rows[i]];
            var before = Centre(column);
            if (before <= 0) continue;
            foreach (var q in basis) Project(column, q);
            foreach (var q in basis) Project(column, q); // a second pass restores orthogonality lost to rounding
            var after = SumOfSquares(column);
            if (after <= 1e-10 * before) continue;
            var scale = 1 / Math.Sqrt(after);
            for (var i = 0; i < column.Length; i++) column[i] *= scale;
            basis.Add(column);
        }
        foreach (var q in basis) Project(target, q);
        for (var i = 0; i < target.Length; i++) residuals[rows[i]] = target[i];
        return (total > 0 ? Math.Clamp(1 - SumOfSquares(target) / total, 0, 1) : double.NaN, residuals);
    }

    private static double Centre(double[] values)
    {
        double mean = 0;
        for (var i = 0; i < values.Length; i++) mean += (values[i] - mean) / (i + 1);
        for (var i = 0; i < values.Length; i++) values[i] -= mean;
        return SumOfSquares(values);
    }

    private static double SumOfSquares(double[] values)
    {
        double sum = 0;
        foreach (var v in values) sum += v * v;
        return sum;
    }

    private static void Project(double[] values, double[] unit)
    {
        double dot = 0;
        for (var i = 0; i < values.Length; i++) dot += values[i] * unit[i];
        for (var i = 0; i < values.Length; i++) values[i] -= dot * unit[i];
    }
}

/// <summary>Two-sample comparisons.</summary>
public static class EffectSize
{
    /// <summary>
    /// Cliff's delta: P(b &gt; a) - P(b &lt; a), from -1 (every b below every a) to +1. Describes how cleanly two groups
    /// separate; it says nothing about significance.
    /// </summary>
    public static double CliffsDelta(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        var sortedA = Robust.SortedValid(a);
        var sortedB = Robust.SortedValid(b);
        if (sortedA.Length == 0 || sortedB.Length == 0) return double.NaN;
        long balance = 0;
        int below = 0, notAbove = 0; // how many a are < b and <= b
        foreach (var v in sortedB)
        {
            while (below < sortedA.Length && sortedA[below] < v) below++;
            while (notAbove < sortedA.Length && sortedA[notAbove] <= v) notAbove++;
            balance += below - (sortedA.Length - notAbove);
        }
        return balance / ((double)sortedA.Length * sortedB.Length);
    }

    /// <summary>
    /// Mann-Whitney U of group b (pairs with b &gt; a, ties count half) and its two-sided p-value: exact for up to 400
    /// pairs without ties, otherwise the normal approximation with tie and continuity correction. Assumes independent
    /// observations, so feed it one value per repeat, never the samples of a time series.
    /// </summary>
    public static (double U, double PValue) MannWhitney(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        double[] x = Robust.SortedValid(a), y = Robust.SortedValid(b);
        if (x.Length == 0 || y.Length == 0) return (double.NaN, double.NaN);
        var pairs = (double)x.Length * y.Length;
        var u = 0.5 * (CliffsDelta(x, y) + 1) * pairs;
        double[] all = [.. x, .. y];
        Array.Sort(all);
        double ties = 0;
        for (var start = 0; start < all.Length;)
        {
            var end = start;
            while (end < all.Length && all[end] == all[start]) end++;
            double t = end - start;
            ties += t * t * t - t;
            start = end;
        }
        var smaller = Math.Min(u, pairs - u);
        if (ties == 0 && pairs <= 400) return (u, Math.Min(1, 2 * ExactLowerTail((int)Math.Round(smaller), x.Length, y.Length)));
        double n = all.Length;
        var variance = pairs / 12 * (n + 1 - ties / (n * (n - 1)));
        if (!(variance > 0)) return (u, 1);
        var z = Math.Max(0, pairs / 2 - smaller - 0.5) / Math.Sqrt(variance);
        return (u, Math.Min(1, Distributions.NormalTwoSidedP(z)));
    }

    /// <summary>P(U &lt;= u) when all orders are equally likely.</summary>
    private static double ExactLowerTail(int u, int m, int n)
    {
        // ways[i][s]: orders of i values of the first group among j of the second with U = s, built up over j.
        var max = m * n;
        var ways = new double[m + 1][];
        for (var i = 0; i <= m; i++)
        {
            ways[i] = new double[max + 1];
            ways[i][0] = 1;
        }
        for (var j = 1; j <= n; j++)
            for (var i = 1; i <= m; i++)
                for (var s = max; s >= 0; s--)
                    ways[i][s] = ways[i][s] + (s >= j ? ways[i - 1][s - j] : 0);
        double below = 0, total = 0;
        for (var s = 0; s <= max; s++)
        {
            total += ways[m][s];
            if (s <= u) below += ways[m][s];
        }
        return below / total;
    }
}
