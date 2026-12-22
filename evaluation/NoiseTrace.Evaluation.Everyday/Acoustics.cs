namespace NoiseTrace.Evaluation.Everyday;

/// <summary>Repeatable random numbers. One generator per purpose, so that a change in one sound does not move the others.</summary>
internal sealed class Rng(ulong seed)
{
    private ulong _state = seed;
    private double _spare = double.NaN;

    public static Rng For(int scene, string purpose)
    {
        var hash = 14695981039346656037UL;
        foreach (var c in purpose) hash = (hash ^ c) * 1099511628211UL;
        return new Rng(hash ^ ((ulong)scene * 0x9E3779B97F4A7C15UL));
    }

    public double Next()
    {
        var z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return ((z ^ (z >> 31)) >> 11) * (1.0 / (1UL << 53));
    }

    public double Range(double low, double high) => low + (high - low) * Next();
    public int Int(int low, int highInclusive) => low + (int)(Next() * (highInclusive - low + 1));
    public bool Chance(double p) => Next() < p;
    public T Pick<T>(params T[] items) => items[Int(0, items.Length - 1)];
    /// <summary>Waiting time of a random process that happens on average every <paramref name="mean"/> seconds.</summary>
    public double Wait(double mean) => -mean * Math.Log(1 - Next());

    public double Gauss()
    {
        if (!double.IsNaN(_spare))
        {
            var kept = _spare;
            _spare = double.NaN;
            return kept;
        }
        var radius = Math.Sqrt(-2 * Math.Log(1 - Next()));
        var (sin, cos) = Math.SinCos(2 * Math.PI * Next());
        _spare = radius * sin;
        return radius * cos;
    }

    /// <summary>Slow random wandering around zero with the given spread and memory (seconds), one value per control step.</summary>
    public double[] Wander(int count, double spread, double memory)
    {
        var keep = Math.Exp(-1 / (memory * Track.Rate));
        var push = spread * Math.Sqrt(1 - keep * keep);
        var values = new double[count];
        var x = spread * Gauss();
        for (var i = 0; i < count; i++) values[i] = x = keep * x + push * Gauss();
        return values;
    }
}

/// <summary>Everything that changes slowly is an array with 50 values per second.</summary>
internal static class Track
{
    public const double Rate = 50;

    public static int Length(double seconds) => (int)(seconds * Rate) + 2;

    public static double At(double[] track, double time)
    {
        var x = Math.Clamp(time * Rate, 0, track.Length - 1.001);
        var i = (int)x;
        return track[i] + (track[i + 1] - track[i]) * (x - i);
    }

    public static double Mean(double[] track, double from, double to)
    {
        var a = Math.Clamp((int)(from * Rate), 0, track.Length - 1);
        var b = Math.Clamp((int)(to * Rate), a, track.Length - 1);
        var sum = 0.0;
        for (var i = a; i <= b; i++) sum += track[i];
        return sum / (b - a + 1);
    }

    /// <summary>First-order lag with separate time constants for rising and falling.</summary>
    public static double[] Follow(double[] target, double rise, double fall, double start)
    {
        var result = new double[target.Length];
        var x = start;
        for (var i = 0; i < target.Length; i++)
        {
            var constant = target[i] > x ? rise : fall;
            result[i] = x += (target[i] - x) * (1 - Math.Exp(-1 / (constant * Rate)));
        }
        return result;
    }

    public static double Quantile(IEnumerable<double> values, double q)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length == 0 ? double.NaN : sorted[(int)Math.Clamp(q * (sorted.Length - 1) + 0.5, 0, sorted.Length - 1)];
    }
}

/// <summary>Known facts about hearing. Levels are dB SPL throughout.</summary>
internal static class Hearing
{
    private static readonly double[] Hz =
        [20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 14000, 16000, 18000];
    // Threshold of hearing in a free field, ISO 389-7.
    private static readonly double[] Spl =
        [78.5, 68.7, 59.5, 51.1, 44.0, 37.5, 31.5, 26.5, 22.1, 17.9, 14.4, 11.4, 8.6, 6.2, 4.4, 3.0, 2.2, 2.4, 3.5, 1.7, -1.3, -4.2, -6.0, -5.4, -1.5, 6.0, 12.6, 13.9, 12.3, 18.4, 40.2, 73.2];

    public static double Threshold(double hz)
    {
        if (hz <= Hz[0]) return Spl[0];
        for (var i = 1; i < Hz.Length; i++)
            if (hz <= Hz[i]) return Spl[i - 1] + (Spl[i] - Spl[i - 1]) * Math.Log(hz / Hz[i - 1]) / Math.Log(Hz[i] / Hz[i - 1]);
        return 90;
    }

    /// <summary>A-weighting as in IEC 61672-1, in dB.</summary>
    public static double AWeight(double hz)
    {
        var f2 = hz * hz;
        if (f2 < 1) return -120;
        var ratio = 12194.0 * 12194 * f2 * f2 / ((f2 + 20.6 * 20.6) * Math.Sqrt((f2 + 107.7 * 107.7) * (f2 + 737.9 * 737.9)) * (f2 + 12194.0 * 12194));
        return 20 * Math.Log10(ratio) + 2.0;
    }

    /// <summary>Critical bandwidth as in ISO 1996-2 annex C.</summary>
    public static double CriticalBand(double hz) => hz <= 500 ? 100 : 0.2 * hz;

    /// <summary>
    /// Level at which a tone just disappears: masking noise of the critical band as in ISO 1996-2 annex C, together with the
    /// threshold of hearing. <paramref name="noiseDb"/> is the noise in the whole critical band.
    /// </summary>
    public static double Masked(double hz, double noiseDb, double replayGain = 0) =>
        Db(Power(noiseDb - 2 - Math.Log10(1 + Math.Pow(hz / 502, 2.5))) + Power(Threshold(hz) - replayGain));

    public static double Power(double db) => Math.Pow(10, db / 10);
    public static double Db(double power) => 10 * Math.Log10(Math.Max(power, 1e-14));
}

/// <summary>What the way from a source to the microphone does to its spectrum: reflections and resonances of case, desk and room.</summary>
internal sealed class SoundPath
{
    private readonly double[] _depth = new double[14], _speed = new double[14], _phase = new double[14];

    public SoundPath(Rng rng, double spread)
    {
        for (var i = 0; i < _depth.Length; i++)
        {
            _depth[i] = spread * Math.Sqrt(2.0 / _depth.Length) * rng.Range(0.6, 1.4);
            _speed[i] = 1.5 * Math.Pow(30, rng.Next());
            _phase[i] = rng.Range(0, 2 * Math.PI);
        }
    }

    public double Db(double hz)
    {
        var octave = Math.Log2(Math.Max(hz, 10) / 1000);
        var sum = 0.0;
        for (var i = 0; i < _depth.Length; i++) sum += _depth[i] * Math.Sin(_speed[i] * octave + _phase[i]);
        return Math.Clamp(sum, -7, 7);
    }
}

internal static class Fourier
{
    /// <summary>In-place radix-2 transform with the sign exp(+i...); the length must be a power of two. Not scaled.</summary>
    public static void Transform(float[] re, float[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (re[i], re[j], im[i], im[j]) = (re[j], re[i], im[j], im[i]);
        }
        var (cos, sin) = Twiddles(n);
        for (var half = 1; half < n; half <<= 1)
        {
            var stride = n / (2 * half);
            for (var start = 0; start < n; start += 2 * half)
            {
                for (var k = 0; k < half; k++)
                {
                    int a = start + k, b = a + half, w = k * stride;
                    var r = re[b] * cos[w] - im[b] * sin[w];
                    var m = re[b] * sin[w] + im[b] * cos[w];
                    re[b] = re[a] - r;
                    im[b] = im[a] - m;
                    re[a] += r;
                    im[a] += m;
                }
            }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (float[] Cos, float[] Sin)> Tables = new();

    private static (float[] Cos, float[] Sin) Twiddles(int n) => Tables.GetOrAdd(n, static size =>
    {
        var cos = new float[size / 2];
        var sin = new float[size / 2];
        for (var i = 0; i < cos.Length; i++)
        {
            cos[i] = (float)Math.Cos(2 * Math.PI * i / size);
            sin[i] = (float)Math.Sin(2 * Math.PI * i / size);
        }
        return (cos, sin);
    });
}
