namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>Repeatable random numbers (xoroshiro128+), seeded by a text so that every sound of every case has its own stream.</summary>
internal sealed class Rand
{
    private readonly string _seed;
    private ulong _a, _b;
    private double _spare = double.NaN;

    public Rand(string seed)
    {
        _seed = seed;
        var h = 14695981039346656037UL;
        foreach (var c in seed) h = (h ^ c) * 1099511628211UL;
        _a = Mix(ref h);
        _b = Mix(ref h) | 1;
    }

    /// <summary>An independent stream; taking one does not change this stream.</summary>
    public Rand Fork(string name) => new(_seed + "/" + name);

    private static ulong Mix(ref ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        var z = x;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private ulong Bits()
    {
        ulong a = _a, b = _b, sum = a + b;
        b ^= a;
        _a = ulong.RotateLeft(a, 24) ^ b ^ (b << 16);
        _b = ulong.RotateLeft(b, 37);
        return sum;
    }

    public double Next() => (Bits() >> 11) * (1.0 / (1UL << 53));
    public double In(double low, double high) => low + (high - low) * Next();
    public int Int(int low, int high) => low + (int)(Next() * (high - low + 1));
    public bool Chance(double p) => Next() < p;
    public T Pick<T>(params T[] items) => items[Int(0, items.Length - 1)];
    /// <summary>The value changed by up to ± <paramref name="relative"/>.</summary>
    public double Spread(double value, double relative) => value * (1 + relative * (2 * Next() - 1));
    /// <summary>Waiting time of a Poisson process.</summary>
    public double Wait(double perSecond) => -Math.Log(1 - Next()) / Math.Max(perSecond, 1e-9);

    public double Normal()
    {
        if (!double.IsNaN(_spare)) { var s = _spare; _spare = double.NaN; return s; }
        var r = Math.Sqrt(-2 * Math.Log(1 - Next()));
        var (sin, cos) = Math.SinCos(2 * Math.PI * Next());
        _spare = r * sin;
        return r * cos;
    }

    /// <summary>White noise with unit variance, near enough to a normal distribution.</summary>
    public void Fill(Span<float> x)
    {
        const float scale = 1.7320508f / 65536f;
        for (var i = 0; i < x.Length; i++)
        {
            var bits = Bits();
            x[i] = ((ushort)bits + (float)(ushort)(bits >> 16) + (ushort)(bits >> 32) + (ushort)(bits >> 48) - 131070f) * scale;
        }
    }

    public float[] White(int count)
    {
        var x = new float[count];
        Fill(x);
        return x;
    }

    /// <summary>Slow random wandering around 0 with unit standard deviation and the given time constant.</summary>
    public float[] Wander(int count, double rate, double seconds)
    {
        var x = new float[count];
        var keep = Math.Exp(-1 / (rate * seconds));
        var push = Math.Sqrt(1 - keep * keep);
        var v = Normal();
        for (var i = 0; i < count; i++) x[i] = (float)(v = v * keep + push * Normal());
        return x;
    }
}
