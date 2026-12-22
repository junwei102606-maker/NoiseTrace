using System.Numerics;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>Own random numbers (xoshiro256**), so that a case sounds the same on every runtime.</summary>
internal sealed class Rng
{
    private ulong _a, _b, _c, _d;
    private double _spare = double.NaN;

    public Rng(ulong seed)
    {
        _a = Mix(ref seed); _b = Mix(ref seed); _c = Mix(ref seed); _d = Mix(ref seed);
    }

    private static ulong Mix(ref ulong s)
    {
        var z = s += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    public ulong Next()
    {
        var r = BitOperations.RotateLeft(_b * 5, 7) * 9;
        var t = _b << 17;
        _c ^= _a; _d ^= _b; _b ^= _c; _a ^= _d; _c ^= t;
        _d = BitOperations.RotateLeft(_d, 45);
        return r;
    }

    public double Unit() => (Next() >> 11) * (1.0 / (1UL << 53));
    public double Range(double low, double high) => low + (high - low) * Unit();
    /// <summary>A value that is up to the given share larger or smaller.</summary>
    public double Around(double value, double share) => value * (1 + share * (2 * Unit() - 1));
    public bool Chance(double p) => Unit() < p;
    public int Below(int n) => (int)(Next() % (ulong)n);
    public T Pick<T>(params T[] values) => values[Below(values.Length)];

    public double Gauss()
    {
        if (!double.IsNaN(_spare)) { var s = _spare; _spare = double.NaN; return s; }
        double u, v, q;
        do { u = 2 * Unit() - 1; v = 2 * Unit() - 1; q = u * u + v * v; } while (q is >= 1 or 0);
        var f = Math.Sqrt(-2 * Math.Log(q) / q);
        _spare = v * f;
        return u * f;
    }

    public Rng Fork() => new(Next());
}

/// <summary>The few operations on whole blocks of samples that are worth doing several at a time.</summary>
internal static class Vec
{
    public static void Add(ReadOnlySpan<float> a, ReadOnlySpan<float> b, Span<float> to)
    {
        var i = 0;
        for (var w = Vector<float>.Count; i + w <= to.Length; i += w) (new Vector<float>(a[i..]) + new Vector<float>(b[i..])).CopyTo(to[i..]);
        for (; i < to.Length; i++) to[i] = a[i] + b[i];
    }

    public static void Multiply(ReadOnlySpan<float> a, float g, Span<float> to)
    {
        var i = 0;
        for (var w = Vector<float>.Count; i + w <= to.Length; i += w) (new Vector<float>(a[i..]) * g).CopyTo(to[i..]);
        for (; i < to.Length; i++) to[i] = a[i] * g;
    }

    /// <summary>to = a * g + b</summary>
    public static void MultiplyAdd(ReadOnlySpan<float> a, float g, ReadOnlySpan<float> b, Span<float> to)
    {
        var i = 0;
        for (var w = Vector<float>.Count; i + w <= to.Length; i += w) (new Vector<float>(a[i..]) * g + new Vector<float>(b[i..])).CopyTo(to[i..]);
        for (; i < to.Length; i++) to[i] = a[i] * g + b[i];
    }

    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = Vector<float>.Zero;
        var i = 0;
        for (var w = Vector<float>.Count; i + w <= a.Length; i += w) sum += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);
        var s = Vector.Sum(sum);
        for (; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    public static double SumOfSquares(ReadOnlySpan<float> a)
    {
        // In blocks, because a single float loses precision over millions of samples.
        double s = 0;
        for (; a.Length > 4096; a = a[4096..]) s += Dot(a[..4096], a[..4096]);
        return s + Dot(a, a);
    }

    public static float Largest(ReadOnlySpan<float> a)
    {
        var m = 0f;
        foreach (var v in a) m = Math.Max(m, Math.Abs(v));
        return m;
    }
}

/// <summary>In-place complex transform for one power of two. One instance per thread.</summary>
internal sealed class Fft
{
    private readonly int[] _swap;
    private readonly double[] _cos, _sin;

    public Fft(int n)
    {
        N = n;
        _swap = new int[n];
        _cos = new double[n / 2];
        _sin = new double[n / 2];
        var bits = BitOperations.Log2((uint)n);
        for (var i = 0; i < n; i++)
            for (var b = 0; b < bits; b++)
                if ((i >> b & 1) != 0) _swap[i] |= 1 << (bits - 1 - b);
        for (var i = 0; i < n / 2; i++) (_sin[i], _cos[i]) = Math.SinCos(-2 * Math.PI * i / n);
    }

    public int N { get; }

    public void Forward(double[] re, double[] im)
    {
        for (var i = 0; i < N; i++)
        {
            var j = _swap[i];
            if (j > i) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var size = 2; size <= N; size <<= 1)
        {
            var half = size / 2;
            var step = N / size;
            for (var start = 0; start < N; start += size)
                for (int k = 0, w = 0; k < half; k++, w += step)
                {
                    int p = start + k, q = p + half;
                    double c = _cos[w], s = _sin[w];
                    double r = re[q] * c - im[q] * s, m = re[q] * s + im[q] * c;
                    re[q] = re[p] - r; im[q] = im[p] - m;
                    re[p] += r; im[p] += m;
                }
        }
    }
}

/// <summary>Second-order filter section (bilinear transform of the usual analogue prototypes).</summary>
internal readonly record struct Biquad(double B0, double B1, double B2, double A1, double A2)
{
    private static Biquad Norm(double b0, double b1, double b2, double a0, double a1, double a2) => new(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);

    public static Biquad HighPass(double hz, int rate, double q = 0.707)
    {
        var (s, c) = Math.SinCos(2 * Math.PI * hz / rate);
        var a = s / (2 * q);
        return Norm((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + a, -2 * c, 1 - a);
    }

    public static Biquad LowPass(double hz, int rate, double q = 0.707)
    {
        if (hz >= rate * 0.49) return new Biquad(1, 0, 0, 0, 0);
        var (s, c) = Math.SinCos(2 * Math.PI * hz / rate);
        var a = s / (2 * q);
        return Norm((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + a, -2 * c, 1 - a);
    }

    /// <summary>Resonance with 0 dB at its peak.</summary>
    public static Biquad BandPass(double hz, double q, int rate)
    {
        var (s, c) = Math.SinCos(2 * Math.PI * Math.Min(hz, rate * 0.48) / rate);
        var a = s / (2 * q);
        return Norm(a, 0, -a, 1 + a, -2 * c, 1 - a);
    }

    public static Biquad Peak(double hz, double q, double db, int rate)
    {
        if (hz >= rate * 0.48) return new Biquad(1, 0, 0, 0, 0);
        var g = Math.Pow(10, db / 40);
        var (s, c) = Math.SinCos(2 * Math.PI * hz / rate);
        var a = s / (2 * q);
        return Norm(1 + a * g, -2 * c, 1 - a * g, 1 + a / g, -2 * c, 1 - a / g);
    }

    public double PowerAt(double hz, int rate)
    {
        var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / rate);
        var h = (B0 + B1 * z + B2 * z * z) / (1 + A1 * z + A2 * z * z);
        return h.Real * h.Real + h.Imaginary * h.Imaginary;
    }

    public void Run(Span<float> x)
    {
        double s1 = 0, s2 = 0;
        foreach (ref var v in x)
        {
            var y = B0 * v + s1;
            s1 = B1 * v - A1 * y + s2 + 1e-25;
            s2 = B2 * v - A2 * y;
            v = (float)y;
        }
    }
}

/// <summary>
/// The psychoacoustic yardstick of this set. Tones: audibility after DIN 45681 / ISO 1996-2 (tone level minus the noise in the critical band
/// around it minus the masking index); 0 dB = just audible, 4 dB = the standard begins to penalise it, 10 dB = clear. Clicks: energy of the click in a
/// critical band over the density of the noise there, minus 11 dB, the classic threshold for signals shorter than the ear integrates.
/// </summary>
internal static class Ear
{
    public const double ClickThresholdDb = 11;

    public static double AWeight(double f)
    {
        var q = f * f;
        var r = 12194.0 * 12194 * q * q / ((q + 20.6 * 20.6) * Math.Sqrt((q + 107.7 * 107.7) * (q + 737.9 * 737.9)) * (q + 12194.0 * 12194));
        return 20 * Math.Log10(Math.Max(r, 1e-9)) + 2;
    }

    public static double CriticalWidth(double f) => 25 + 75 * Math.Pow(1 + 1.4 * f * f / 1e6, 0.69);

    /// <summary>The critical band around a frequency; its edges have the frequency as their geometric mean.</summary>
    public static (double Low, double High) CriticalBand(double f)
    {
        var w = CriticalWidth(f);
        var low = -w / 2 + Math.Sqrt(w * w + 4 * f * f) / 2;
        return (low, low + w);
    }

    public static double MaskingIndex(double f) => -2 - Math.Log10(1 + Math.Pow(f / 502, 2.5));

    /// <summary>Threshold in quiet for a pure tone, dB SPL (Terhardt).</summary>
    public static double Quiet(double f)
    {
        var k = f / 1000;
        return 3.64 * Math.Pow(k, -0.8) - 6.5 * Math.Exp(-0.6 * (k - 3.3) * (k - 3.3)) + 1e-3 * k * k * k * k;
    }

    /// <summary>Centres of adjoining critical bands from 100 Hz up.</summary>
    public static IEnumerable<double> Bands(double highest)
    {
        for (var f = 100.0; f < highest; f += CriticalWidth(f)) yield return f;
    }
}

/// <summary>Curves over time with 50 values per second: everything slower than hearing (levels, speeds, loads).</summary>
internal static class Curve
{
    public const double Rate = 50;

    public static int Length(double seconds) => (int)Math.Ceiling(seconds * Rate) + 2;

    public static float[] Of(int n, Func<double, double> f)
    {
        var c = new float[n];
        for (var i = 0; i < n; i++) c[i] = (float)f(i / Rate);
        return c;
    }

    public static float[] Flat(int n, double v)
    {
        var c = new float[n];
        Array.Fill(c, (float)v);
        return c;
    }

    public static float[] Map(float[] a, Func<double, double> f) => Array.ConvertAll(a, v => (float)f(v));

    public static float[] Map(float[] a, float[] b, Func<double, double, double> f)
    {
        var c = new float[a.Length];
        for (var i = 0; i < c.Length; i++) c[i] = (float)f(a[i], b[i]);
        return c;
    }

    public static double At(float[] c, double t)
    {
        var x = Math.Clamp(t * Rate, 0, c.Length - 1.001);
        var i = (int)x;
        return c[i] + (c[i + 1] - c[i]) * (x - i);
    }

    /// <summary>First-order follower with different times for rising and falling.</summary>
    public static float[] Follow(float[] a, double rise, double fall)
    {
        var c = new float[a.Length];
        double y = a[0];
        for (var i = 0; i < c.Length; i++)
        {
            var tau = a[i] > y ? rise : fall;
            y += (a[i] - y) * (1 - Math.Exp(-1 / (Rate * Math.Max(tau, 1e-3))));
            c[i] = (float)y;
        }
        return c;
    }

    /// <summary>Wandering around zero with the given spread and memory.</summary>
    public static float[] Wander(int n, double sd, double tau, Rng r)
    {
        var c = new float[n];
        var k = Math.Exp(-1 / (Rate * tau));
        var y = r.Gauss() * sd;
        for (var i = 0; i < n; i++)
        {
            y = y * k + r.Gauss() * sd * Math.Sqrt(1 - k * k);
            c[i] = (float)y;
        }
        return c;
    }

    /// <summary>1 inside the given spans, 0 outside, with soft edges.</summary>
    public static float[] Gate(int n, double edge, params (double Start, double End)[] spans) => Of(n, t =>
    {
        double v = 0;
        foreach (var (a, b) in spans) v = Math.Max(v, Math.Clamp(Math.Min(t - a, b - t) / Math.Max(edge, 1e-3) + 0.5, 0, 1));
        return v;
    });

    public static double Quantile(IEnumerable<float> values, double q)
    {
        var s = values.Where(v => !float.IsNaN(v)).Order().ToArray();
        return s.Length == 0 ? double.NaN : s[(int)Math.Clamp(q * (s.Length - 1) + 0.5, 0, s.Length - 1)];
    }
}

/// <summary>Density of a steady noise over frequency, kept on a logarithmic grid: dB re (20 µPa)² per Hz.</summary>
internal sealed class Shape
{
    public const int Points = 120;
    private const double Low = 15, High = 25000;
    private static readonly double Step = Math.Log(High / Low) / (Points - 1);
    public static readonly double[] Hz = [.. Enumerable.Range(0, Points).Select(i => Low * Math.Exp(i * Step))];

    public double[] Db { get; } = new double[Points];

    /// <summary>Straight lines between the given points on a logarithmic frequency axis, then moved to the wanted A-weighted level.</summary>
    public static Shape Of(double levelA, params (double Hz, double Db)[] points)
    {
        var s = new Shape();
        for (var i = 0; i < Points; i++)
        {
            var f = Hz[i];
            var k = Array.FindIndex(points, p => p.Hz >= f);
            s.Db[i] = k == 0 ? points[0].Db : k < 0 ? points[^1].Db
                : points[k - 1].Db + (points[k].Db - points[k - 1].Db) * Math.Log(f / points[k - 1].Hz) / Math.Log(points[k].Hz / points[k - 1].Hz);
        }
        s.Shift(levelA - s.LevelA());
        return s;
    }

    public Shape Shift(double db)
    {
        for (var i = 0; i < Points; i++) Db[i] += db;
        return this;
    }

    /// <summary>Gentle random unevenness, as every room and every case has it.</summary>
    public Shape Rough(double sd, Rng r)
    {
        var level = LevelA();
        double y = r.Gauss() * sd;
        for (var i = 0; i < Points; i++) { Db[i] += y; y = y * 0.75 + r.Gauss() * sd * 0.66; }
        return Shift(level - LevelA());
    }

    public double LevelA(double from = 20, double to = 20000)
    {
        double p = 0;
        for (var i = 0; i < Points; i++)
            if (Hz[i] >= from && Hz[i] <= to) p += Math.Pow(10, (Db[i] + Ear.AWeight(Hz[i])) / 10) * Hz[i] * Step;
        return 10 * Math.Log10(p + 1e-30);
    }

    public static double Position(double hz) => Math.Clamp(Math.Log(Math.Max(hz, Low) / Low) / Step, 0, Points - 1.001);
}
