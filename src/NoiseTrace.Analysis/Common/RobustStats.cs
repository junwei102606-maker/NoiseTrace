namespace NoiseTrace.Analysis.Common;

/// <summary>Ordinary least-squares line <c>y = Intercept + Slope * x</c>.</summary>
/// <param name="RSquared">Coefficient of determination; NaN when y did not vary.</param>
internal readonly record struct LinearFit(double Slope, double Intercept, double RSquared, int Count)
{
    public static LinearFit Empty => new(double.NaN, double.NaN, double.NaN, 0);
}

/// <summary>Least-squares line through the origin <c>y = Slope * x</c>.</summary>
/// <param name="RSquared">
/// Centred coefficient of determination: <c>1 - SSR(origin model) / SST(about the mean of y)</c>. Unlike the
/// uncentred variant it is not close to one for any positive data: it is high only when the proportional model
/// explains the <em>variation</em> of y, and it is negative when a constant would describe y better.
/// </param>
internal readonly record struct OriginFit(double Slope, double RSquared, double SlopeStandardError, int Count)
{
    public static OriginFit Empty => new(double.NaN, double.NaN, double.NaN, 0);
}

/// <summary>
/// Small robust-statistics toolbox used by the detectors. All methods are pure and thread-safe; none of them tolerates NaN input
/// (callers filter first, see <see cref="FiniteValues"/>).
/// </summary>
internal static class RobustStats
{
    /// <summary>Scale factor turning a median absolute deviation into a standard deviation for Gaussian data.</summary>
    public const double MadToSigma = 1.4826;

    public static double MedianInPlace(Span<double> values)
    {
        var n = values.Length;
        if (n == 0) return double.NaN;
        values.Sort();
        return (n & 1) == 1 ? values[n / 2] : 0.5 * (values[n / 2 - 1] + values[n / 2]);
    }

    public static double Median(ReadOnlySpan<double> values)
    {
        if (values.Length == 0) return double.NaN;
        var copy = values.ToArray();
        return MedianInPlace(copy);
    }

    /// <summary>Median of the finite values; NaN when there are none.</summary>
    public static double MedianOfFinite(ReadOnlySpan<float> values)
    {
        var copy = FiniteValues(values);
        return MedianInPlace(copy);
    }

    /// <summary>Percentile by linear interpolation between order statistics. <paramref name="fraction"/> is 0..1.</summary>
    public static double PercentileSorted(ReadOnlySpan<double> sorted, double fraction)
    {
        var n = sorted.Length;
        if (n == 0) return double.NaN;
        if (n == 1) return sorted[0];
        var position = Math.Clamp(fraction, 0.0, 1.0) * (n - 1);
        var lower = (int)Math.Floor(position);
        var upper = Math.Min(lower + 1, n - 1);
        var weight = position - lower;
        return sorted[lower] + (sorted[upper] - sorted[lower]) * weight;
    }

    public static double Percentile(ReadOnlySpan<double> values, double fraction)
    {
        if (values.Length == 0) return double.NaN;
        var copy = values.ToArray();
        Array.Sort(copy);
        return PercentileSorted(copy, fraction);
    }

    /// <summary>Median absolute deviation about <paramref name="centre"/> (not scaled).</summary>
    public static double Mad(ReadOnlySpan<double> values, double centre)
    {
        if (values.Length == 0) return double.NaN;
        var deviations = new double[values.Length];
        for (var i = 0; i < values.Length; i++) deviations[i] = Math.Abs(values[i] - centre);
        return MedianInPlace(deviations);
    }

    /// <summary>Robust standard deviation estimate: 1.4826 x MAD about the median.</summary>
    public static double RobustSigma(ReadOnlySpan<double> values)
    {
        if (values.Length == 0) return double.NaN;
        return MadToSigma * Mad(values, Median(values));
    }

    public static double Mean(ReadOnlySpan<double> values)
    {
        if (values.Length == 0) return double.NaN;
        double sum = 0;
        foreach (var v in values) sum += v;
        return sum / values.Length;
    }

    /// <summary>The finite entries of <paramref name="values"/> as doubles (NaN and infinities dropped).</summary>
    public static double[] FiniteValues(ReadOnlySpan<float> values)
    {
        var count = 0;
        foreach (var v in values)
            if (float.IsFinite(v)) count++;
        var result = new double[count];
        var k = 0;
        foreach (var v in values)
            if (float.IsFinite(v)) result[k++] = v;
        return result;
    }

    /// <summary>
    /// Theil-Sen estimator: the median of the slopes of all point pairs. Insensitive to up to about 29 % outliers.
    /// Inputs longer than <paramref name="maxPoints"/> are first reduced to block medians so the pair count stays
    /// bounded (at most maxPoints^2 / 2 slopes). Returns NaN with fewer than two distinct x values.
    /// </summary>
    public static double TheilSenSlope(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int maxPoints = 300)
    {
        var n = Math.Min(x.Length, y.Length);
        if (n < 2) return double.NaN;
        double[] xs, ys;
        if (n > maxPoints)
        {
            var block = (n + maxPoints - 1) / maxPoints;
            var blocks = (n + block - 1) / block;
            xs = new double[blocks];
            ys = new double[blocks];
            var scratch = new double[block];
            for (var b = 0; b < blocks; b++)
            {
                var start = b * block;
                var length = Math.Min(block, n - start);
                x.Slice(start, length).CopyTo(scratch);
                xs[b] = MedianInPlace(scratch.AsSpan(0, length));
                y.Slice(start, length).CopyTo(scratch);
                ys[b] = MedianInPlace(scratch.AsSpan(0, length));
            }
            n = blocks;
        }
        else
        {
            xs = x[..n].ToArray();
            ys = y[..n].ToArray();
        }

        var slopes = new double[n * (n - 1) / 2];
        var count = 0;
        for (var i = 0; i < n - 1; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var dx = xs[j] - xs[i];
                if (dx == 0) continue;
                slopes[count++] = (ys[j] - ys[i]) / dx;
            }
        }
        return count == 0 ? double.NaN : MedianInPlace(slopes.AsSpan(0, count));
    }

    public static LinearFit FitLine(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        var n = Math.Min(x.Length, y.Length);
        if (n < 2) return LinearFit.Empty with { Count = n };
        double meanX = 0, meanY = 0;
        for (var i = 0; i < n; i++)
        {
            meanX += x[i];
            meanY += y[i];
        }
        meanX /= n;
        meanY /= n;
        double sxx = 0, sxy = 0, syy = 0;
        for (var i = 0; i < n; i++)
        {
            var dx = x[i] - meanX;
            var dy = y[i] - meanY;
            sxx += dx * dx;
            sxy += dx * dy;
            syy += dy * dy;
        }
        if (sxx <= 0) return LinearFit.Empty with { Count = n };
        var slope = sxy / sxx;
        var intercept = meanY - slope * meanX;
        var r2 = syy > 0 ? Math.Clamp(sxy * sxy / (sxx * syy), 0.0, 1.0) : double.NaN;
        return new LinearFit(slope, intercept, r2, n);
    }

    public static OriginFit FitThroughOrigin(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        var n = Math.Min(x.Length, y.Length);
        if (n < 2) return OriginFit.Empty with { Count = n };
        double sxx = 0, sxy = 0, meanY = 0;
        for (var i = 0; i < n; i++)
        {
            sxx += x[i] * x[i];
            sxy += x[i] * y[i];
            meanY += y[i];
        }
        if (sxx <= 0) return OriginFit.Empty with { Count = n };
        meanY /= n;
        var slope = sxy / sxx;
        double ssr = 0, sst = 0;
        for (var i = 0; i < n; i++)
        {
            var residual = y[i] - slope * x[i];
            var dy = y[i] - meanY;
            ssr += residual * residual;
            sst += dy * dy;
        }
        double r2;
        if (sst > 0) r2 = 1.0 - ssr / sst;
        else r2 = ssr > 0 ? double.NegativeInfinity : double.NaN;
        var standardError = Math.Sqrt(ssr / (n - 1) / sxx);
        return new OriginFit(slope, r2, standardError, n);
    }

    /// <summary>
    /// Centred moving median with an odd window (truncated at both ends). O(n * window log window): meant for the
    /// short windows (about one second of feature frames) used by the detectors.
    /// </summary>
    public static double[] MovingMedian(ReadOnlySpan<double> values, int window)
    {
        var n = values.Length;
        var result = new double[n];
        if (n == 0) return result;
        var half = Math.Max(0, (window - 1) / 2);
        var scratch = new double[2 * half + 1];
        for (var i = 0; i < n; i++)
        {
            var start = Math.Max(0, i - half);
            var end = Math.Min(n - 1, i + half);
            var length = end - start + 1;
            values.Slice(start, length).CopyTo(scratch);
            result[i] = MedianInPlace(scratch.AsSpan(0, length));
        }
        return result;
    }

    /// <summary>Greatest common divisor of two non-negative integers.</summary>
    public static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return Math.Abs(a);
    }
}
