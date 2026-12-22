using System.Numerics;

namespace NoiseTrace.Statistics;

/// <summary>Correlation coefficients. Pairs with a missing (NaN) member are left out.</summary>
public static class Correlation
{
    /// <summary>
    /// Ranks 1..n of the valid values; tied values share the mean of their ranks (mid-ranks). Missing values get NaN.
    /// </summary>
    public static double[] MidRanks(ReadOnlySpan<double> values)
    {
        var count = 0;
        var keys = new double[values.Length];
        var order = new int[values.Length];
        var ranks = new double[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            ranks[i] = double.NaN;
            if (double.IsNaN(values[i])) continue;
            keys[count] = values[i];
            order[count++] = i;
        }
        Array.Sort(keys, order, 0, count);
        for (var start = 0; start < count;)
        {
            var end = start;
            while (end + 1 < count && keys[end + 1] == keys[start]) end++;
            for (var i = start; i <= end; i++) ranks[order[i]] = 0.5 * (start + end) + 1;
            start = end + 1;
        }
        return ranks;
    }

    /// <summary>Pearson correlation; NaN with fewer than three pairs or when one series is constant.</summary>
    public static double Pearson(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        if (x.Length != y.Length) throw new ArgumentException("Series must have the same length.", nameof(y));
        double meanX = 0, meanY = 0;
        var n = 0;
        for (var i = 0; i < x.Length; i++)
        {
            if (double.IsNaN(x[i]) || double.IsNaN(y[i])) continue;
            n++;
            meanX += (x[i] - meanX) / n;
            meanY += (y[i] - meanY) / n;
        }
        if (n < 3) return double.NaN;
        double sxx = 0, syy = 0, sxy = 0;
        for (var i = 0; i < x.Length; i++)
        {
            if (double.IsNaN(x[i]) || double.IsNaN(y[i])) continue;
            var dx = x[i] - meanX;
            var dy = y[i] - meanY;
            sxx += dx * dx;
            syy += dy * dy;
            sxy += dx * dy;
        }
        var scale = Math.Sqrt(sxx) * Math.Sqrt(syy);
        return scale > 0 ? Math.Clamp(sxy / scale, -1, 1) : double.NaN;
    }

    /// <summary>Spearman rank correlation: Pearson correlation of the mid-ranks of the pairs that are complete.</summary>
    public static double Spearman(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        if (x.Length != y.Length) throw new ArgumentException("Series must have the same length.", nameof(y));
        var a = new double[x.Length];
        var b = new double[x.Length];
        for (var i = 0; i < x.Length; i++)
        {
            var valid = !double.IsNaN(x[i]) && !double.IsNaN(y[i]);
            a[i] = valid ? x[i] : double.NaN;
            b[i] = valid ? y[i] : double.NaN;
        }
        return Pearson(MidRanks(a), MidRanks(b));
    }
}

/// <summary>
/// A series prepared for rank correlation at many shifts. Ranks are stored as 2 * rank - (n + 1): whole numbers with
/// mean zero, so the sums below are exact and do not depend on vector width or summation order. That is what makes
/// surrogate comparisons (including ties) identical on every processor.
/// </summary>
internal sealed class RankedSeries
{
    private readonly double[] _rank;     // centred doubled rank, 0 where missing
    private readonly double[] _present;  // 1 or 0
    private readonly double[] _rank2;    // the same three arrays written twice in a row, so that a
    private readonly double[] _present2; // circular shift is a plain offset
    private readonly double[] _square2;
    private readonly double _sumSquares;

    public RankedSeries(ReadOnlySpan<double> values)
    {
        Length = values.Length;
        _rank = Correlation.MidRanks(values);
        _present = new double[Length];
        foreach (var r in _rank)
            if (!double.IsNaN(r)) ValidCount++;
        for (var i = 0; i < Length; i++)
        {
            var valid = !double.IsNaN(_rank[i]);
            _present[i] = valid ? 1 : 0;
            _rank[i] = valid ? 2 * _rank[i] - (ValidCount + 1) : 0;
            _sumSquares += _rank[i] * _rank[i];
        }
        _rank2 = [.. _rank, .. _rank];
        _present2 = [.. _present, .. _present];
        _square2 = new double[2 * Length];
        for (var i = 0; i < 2 * Length; i++) _square2[i] = _rank2[i] * _rank2[i];
    }

    public int Length { get; }
    public int ValidCount { get; }
    public bool Complete => ValidCount == Length;

    /// <summary>All valid values are equal (or there are none): no correlation can be computed.</summary>
    public bool Constant => _sumSquares == 0;

    /// <summary>
    /// Rank correlation of sensor[t] with feature[(t + shift) mod N]; positive shifts mean the feature follows the
    /// sensor. NaN when fewer than <paramref name="minPairs"/> pairs are complete or one side is constant.
    /// </summary>
    public static double AtShift(RankedSeries sensor, RankedSeries feature, int shift, int minPairs)
    {
        var n = sensor.Length;
        var offset = shift % n;
        if (offset < 0) offset += n;
        if (sensor.Complete && feature.Complete)
        {
            if (n < minPairs || sensor.Constant || feature.Constant) return double.NaN;
            var dot = Dot(sensor._rank, feature._rank2.AsSpan(offset, n));
            return dot / Math.Sqrt(sensor._sumSquares * feature._sumSquares);
        }
        var s = Sums(sensor, feature, offset);
        return s.N < minPairs ? double.NaN : s.Correlation;
    }

    private static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        var width = Vector<double>.Count;
        var acc0 = Vector<double>.Zero;
        var acc1 = Vector<double>.Zero;
        var i = 0;
        for (; i <= a.Length - 2 * width; i += 2 * width)
        {
            acc0 += new Vector<double>(a[i..]) * new Vector<double>(b[i..]);
            acc1 += new Vector<double>(a[(i + width)..]) * new Vector<double>(b[(i + width)..]);
        }
        var sum = Vector.Sum(acc0 + acc1);
        for (; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    private static PairSums Sums(RankedSeries x, RankedSeries y, int offset)
    {
        var n = x.Length;
        ReadOnlySpan<double> xr = x._rank, xp = x._present, xs = x._square2.AsSpan(0, n);
        ReadOnlySpan<double> yr = y._rank2.AsSpan(offset, n), yp = y._present2.AsSpan(offset, n), ys = y._square2.AsSpan(offset, n);
        var width = Vector<double>.Count;
        Vector<double> vn = default, vx = default, vy = default, vxx = default, vyy = default, vxy = default;
        var i = 0;
        for (; i <= n - width; i += width)
        {
            var px = new Vector<double>(xp[i..]);
            var py = new Vector<double>(yp[i..]);
            var rx = new Vector<double>(xr[i..]);
            var ry = new Vector<double>(yr[i..]);
            vn += px * py;
            vx += rx * py;
            vy += px * ry;
            vxx += new Vector<double>(xs[i..]) * py;
            vyy += px * new Vector<double>(ys[i..]);
            vxy += rx * ry;
        }
        var sums = new PairSums(Vector.Sum(vn), Vector.Sum(vx), Vector.Sum(vy), Vector.Sum(vxx), Vector.Sum(vyy), Vector.Sum(vxy));
        for (; i < n; i++)
        {
            if (xp[i] * yp[i] == 0) continue;
            sums = sums.Plus(new PairSums(1, xr[i], yr[i], xs[i], ys[i], xr[i] * yr[i]));
        }
        return sums;
    }

    /// <summary>
    /// Running sums of the aligned pairs (sensor[t], feature[t + lag]) over t, two periods long, from which the sums of
    /// any circular block are a difference. Used by the block bootstrap.
    /// </summary>
    public static PairSums[] PrefixSums(RankedSeries sensor, RankedSeries feature, int lag)
    {
        var n = sensor.Length;
        var offset = lag % n;
        if (offset < 0) offset += n;
        var prefix = new PairSums[2 * n + 1];
        for (var t = 0; t < 2 * n; t++)
        {
            var i = t < n ? t : t - n;
            var valid = sensor._present[i] * feature._present2[i + offset];
            double a = sensor._rank[i], b = feature._rank2[i + offset];
            prefix[t + 1] = valid == 0 ? prefix[t] : prefix[t].Plus(new PairSums(1, a, b, a * a, b * b, a * b));
        }
        return prefix;
    }

    /// <summary>Autocorrelation at lags 0..<paramref name="maxLag"/> (not circular), each from the cells present at that lag.</summary>
    public double[] Autocorrelation(int maxLag)
    {
        var acf = new double[Math.Min(maxLag, Length - 1) + 1];
        if (Constant) return acf;
        acf[0] = 1;
        var variance = _sumSquares / ValidCount;
        for (var k = 1; k < acf.Length; k++)
        {
            var n = Length - k;
            var pairs = Complete ? n : Dot(_present.AsSpan(0, n), _present.AsSpan(k, n));
            if (pairs > 0) acf[k] = Dot(_rank.AsSpan(0, n), _rank.AsSpan(k, n)) / pairs / variance;
        }
        return acf;
    }

    internal readonly record struct PairSums(double N, double X, double Y, double Xx, double Yy, double Xy)
    {
        public PairSums Plus(in PairSums o) => new(N + o.N, X + o.X, Y + o.Y, Xx + o.Xx, Yy + o.Yy, Xy + o.Xy);
        public PairSums Minus(in PairSums o) => new(N - o.N, X - o.X, Y - o.Y, Xx - o.Xx, Yy - o.Yy, Xy - o.Xy);

        public double Correlation
        {
            get
            {
                var vx = N * Xx - X * X;
                var vy = N * Yy - Y * Y;
                return vx > 0 && vy > 0 ? Math.Clamp((N * Xy - X * Y) / Math.Sqrt(vx) / Math.Sqrt(vy), -1, 1) : double.NaN;
            }
        }
    }
}

/// <summary>How long a series remembers itself, and how many independent samples that leaves.</summary>
public static class Autocorrelation
{
    /// <summary>
    /// Autocorrelation at lags 0..<paramref name="maxLag"/>. Missing values are skipped pairwise. Each lag is normalised by
    /// its own number of pairs.
    /// </summary>
    public static double[] Compute(ReadOnlySpan<double> values, int maxLag)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLag);
        var mean = 0.0;
        var n = 0;
        foreach (var v in values)
            if (!double.IsNaN(v)) mean += (v - mean) / ++n;
        var acf = new double[Math.Min(maxLag, Math.Max(0, values.Length - 1)) + 1];
        double variance = 0;
        foreach (var v in values)
            if (!double.IsNaN(v)) variance += (v - mean) * (v - mean);
        if (n == 0 || variance <= 0) return acf;
        variance /= n;
        for (var k = 0; k < acf.Length; k++)
        {
            double sum = 0;
            var pairs = 0;
            for (var i = 0; i + k < values.Length; i++)
            {
                if (double.IsNaN(values[i]) || double.IsNaN(values[i + k])) continue;
                sum += (values[i] - mean) * (values[i + k] - mean);
                pairs++;
            }
            if (pairs > 0) acf[k] = sum / pairs / variance;
        }
        return acf;
    }

    /// <summary>First lag at which |rho(k)| falls below 1.96 / sqrt(n), i.e. into the noise of the estimate.</summary>
    public static int TruncationLag(ReadOnlySpan<double> acf, int sampleCount)
    {
        var noise = 1.96 / Math.Sqrt(Math.Max(1, sampleCount));
        for (var k = 1; k < acf.Length; k++)
            if (Math.Abs(acf[k]) < noise) return k;
        return Math.Max(0, acf.Length - 1);
    }

    /// <summary>
    /// Integrated autocorrelation time in samples, 1/2 + sum of rho(k) up to the truncation lag. 2 tau samples carry the
    /// information of one independent sample; white noise gives 0.5.
    /// </summary>
    public static double IntegratedTime(ReadOnlySpan<double> acf, int sampleCount)
    {
        var last = TruncationLag(acf, sampleCount);
        var sum = 0.5;
        for (var k = 1; k < last; k++) sum += acf[k];
        return Math.Max(0.5, sum);
    }

    /// <summary>
    /// Number of independent pairs that would scatter a correlation as much as <paramref name="sampleCount"/>
    /// autocorrelated pairs do: N / (1 + 2 sum (N-k)/N rho_x(k) rho_y(k)), limited to [2, N].
    /// </summary>
    /// <remarks>
    /// The sum runs over all lags supplied, so pass autocorrelations up to the length of the drift window: beyond it a
    /// detrended series has no memory left. Stopping at the first insignificant lag, as often recommended, misses the
    /// negative lobes that drift removal puts into both series (their product is positive) and overstates the result
    /// about twofold for on/off patterns.
    /// </remarks>
    public static double EffectiveSampleSize(ReadOnlySpan<double> acfX, ReadOnlySpan<double> acfY, int sampleCount)
    {
        if (sampleCount < 2) return sampleCount;
        double sum = 0;
        for (var k = 1; k < Math.Min(acfX.Length, acfY.Length); k++)
            sum += Math.Max(0, sampleCount - k) / (double)sampleCount * acfX[k] * acfY[k];
        var inflation = 1 + 2 * sum;
        return inflation <= 1 ? sampleCount : Math.Max(2, sampleCount / inflation);
    }
}
