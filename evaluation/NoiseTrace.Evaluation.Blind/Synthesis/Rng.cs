namespace NoiseTrace.Evaluation.Blind.Synthesis;

/// <summary>Small deterministic random number generator (SplitMix64). The same seed gives the same case on every machine.</summary>
internal sealed class Rng(ulong seed)
{
    private readonly ulong _seed = seed;
    private ulong _state = seed;
    private double _spare = double.NaN;

    public ulong Next()
    {
        var z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>An independent stream for one purpose, so that adding a part to a case does not change the other parts.</summary>
    public Rng Fork(string purpose)
    {
        var h = 14695981039346656037UL;
        foreach (var c in purpose) h = (h ^ c) * 1099511628211UL;
        return new Rng(new Rng(_seed ^ h).Next());
    }

    /// <summary>Uniform 0..1.</summary>
    public double U() => (Next() >> 11) * (1.0 / (1UL << 53));

    public double U(double low, double high) => low + (high - low) * U();

    /// <summary>Uniform on a logarithmic scale.</summary>
    public double LogU(double low, double high) => low * Math.Pow(high / low, U());

    public int I(int low, int highInclusive) => low + (int)(U() * (highInclusive - low + 1));

    public bool Chance(double probability) => U() < probability;

    public T Pick<T>(params T[] options) => options[I(0, options.Length - 1)];

    /// <summary>Standard normal.</summary>
    public double N()
    {
        if (!double.IsNaN(_spare))
        {
            var s = _spare;
            _spare = double.NaN;
            return s;
        }
        var r = Math.Sqrt(-2 * Math.Log(1 - U()));
        var a = 2 * Math.PI * U();
        _spare = r * Math.Sin(a);
        return r * Math.Cos(a);
    }

    /// <summary>Waiting time of a Poisson process.</summary>
    public double Exp(double mean) => -mean * Math.Log(1 - U());
}
