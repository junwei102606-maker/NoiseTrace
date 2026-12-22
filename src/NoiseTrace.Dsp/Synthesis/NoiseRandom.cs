namespace NoiseTrace.Dsp.Synthesis;

/// <summary>
/// Small seeded generator (SplitMix64) whose sequence is fixed by this code, so synthetic signals are reproducible
/// bit for bit on every runtime version. Not for cryptography. Not thread-safe.
/// </summary>
public sealed class NoiseRandom(long seed)
{
    private ulong _state = (ulong)seed;
    private double _spare;
    private bool _hasSpare;

    /// <summary>Next 64 random bits.</summary>
    public ulong NextBits()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Uniform value in [0, 1).</summary>
    public double NextUniform() => (NextBits() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Normally distributed value with mean 0 and variance 1.</summary>
    public double NextGaussian()
    {
        if (_hasSpare)
        {
            _hasSpare = false;
            return _spare;
        }

        // Marsaglia's polar method.
        double u, v, s;
        do
        {
            u = 2 * NextUniform() - 1;
            v = 2 * NextUniform() - 1;
            s = u * u + v * v;
        } while (s is >= 1 or 0);

        var scale = Math.Sqrt(-2 * Math.Log(s) / s);
        _spare = v * scale;
        _hasSpare = true;
        return u * scale;
    }

    /// <summary>Exponentially distributed value with mean 1 (waiting time of a Poisson process).</summary>
    public double NextExponential() => -Math.Log(1 - NextUniform());
}
