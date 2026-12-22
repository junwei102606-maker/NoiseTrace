namespace NoiseTrace.Evaluation.Blind.Synthesis;

/// <summary>A slowly changing quantity (load, temperature, fan speed, gain) sampled 50 times per second.</summary>
internal sealed class Curve
{
    public const double Rate = 50;
    public readonly double[] V;

    public Curve(double[] values) => V = values;

    public Curve(double seconds, Func<double, double> f)
    {
        V = new double[(int)Math.Ceiling(seconds * Rate) + 2];
        for (var i = 0; i < V.Length; i++) V[i] = f(i / Rate);
    }

    public double Seconds => (V.Length - 2) / Rate;

    /// <summary>Linear interpolation; constant beyond both ends.</summary>
    public double this[double t]
    {
        get
        {
            var x = t * Rate;
            if (x <= 0) return V[0];
            var i = (int)x;
            if (i >= V.Length - 1) return V[^1];
            var f = x - i;
            return V[i] + (V[i + 1] - V[i]) * f;
        }
    }

    public static Curve Constant(double seconds, double value) => new(seconds, _ => value);

    public Curve Map(Func<double, double> f) => new(Array.ConvertAll(V, v => f(v)));

    /// <summary>As <see cref="Map(Func{double,double})"/>, with the time as the first argument.</summary>
    public Curve MapT(Func<double, double, double> f)
    {
        var r = new double[V.Length];
        for (var i = 0; i < r.Length; i++) r[i] = f(i / Rate, V[i]);
        return new Curve(r);
    }

    public Curve Zip(Curve other, Func<double, double, double> f)
    {
        var r = new double[V.Length];
        for (var i = 0; i < r.Length; i++) r[i] = f(V[i], other.V[Math.Min(i, other.V.Length - 1)]);
        return new Curve(r);
    }

    public static Curve operator +(Curve a, Curve b) => a.Zip(b, (x, y) => x + y);
    public static Curve operator *(Curve a, Curve b) => a.Zip(b, (x, y) => x * y);
    public static Curve operator *(Curve a, double k) => a.Map(x => x * k);

    /// <summary>First-order lag with separate time constants for rising and falling, starting settled.</summary>
    public Curve Lag(double tauUp, double tauDown, double? start = null)
    {
        var r = new double[V.Length];
        var y = start ?? V[0];
        for (var i = 0; i < r.Length; i++)
        {
            var tau = V[i] > y ? tauUp : tauDown;
            y += (V[i] - y) * (1 - Math.Exp(-1 / (Rate * Math.Max(tau, 1e-3))));
            r[i] = y;
        }
        return new Curve(r);
    }

    public Curve Lag(double tau) => Lag(tau, tau);

    public Curve Delay(double seconds)
    {
        var n = (int)Math.Round(seconds * Rate);
        var r = new double[V.Length];
        for (var i = 0; i < r.Length; i++) r[i] = V[Math.Clamp(i - n, 0, V.Length - 1)];
        return new Curve(r);
    }

    /// <summary>Mean of the last <paramref name="seconds"/>.</summary>
    public Curve Average(double seconds)
    {
        var n = Math.Max(1, (int)Math.Round(seconds * Rate));
        var r = new double[V.Length];
        double sum = 0;
        for (var i = 0; i < r.Length; i++)
        {
            sum += V[i];
            if (i >= n) sum -= V[i - n];
            r[i] = sum / Math.Min(i + 1, n);
        }
        return new Curve(r);
    }

    /// <summary>Random wander around zero with the given standard deviation and correlation time.</summary>
    public static Curve Wander(Rng rng, double seconds, double sigma, double tau)
    {
        var a = Math.Exp(-1 / (Rate * tau));
        var b = sigma * Math.Sqrt(1 - a * a);
        var y = sigma * rng.N();
        return new Curve(seconds, _ => y = a * y + b * rng.N());
    }

    public double Min => V.Min();
    public double Max => V.Max();
}
