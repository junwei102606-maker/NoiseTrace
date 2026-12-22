namespace NoiseTrace.Statistics.Tests;

/// <summary>Seeded generators for the null and signal models of the calibration tests. One value per 1 s cell.</summary>
internal sealed class Synthetic(ulong seed)
{
    private readonly SeededRandom _random = new(seed);

    public SeededRandom Random => _random;

    public double[] White(int n, double sd = 1)
    {
        var y = new double[n];
        for (var i = 0; i < n; i++) y[i] = sd * _random.NextGaussian();
        return y;
    }

    /// <summary>Stationary AR(1) series with the given marginal standard deviation.</summary>
    public double[] Ar1(int n, double phi, double sd = 1)
    {
        var y = new double[n];
        var innovation = sd * Math.Sqrt(1 - phi * phi);
        y[0] = sd * _random.NextGaussian();
        for (var i = 1; i < n; i++) y[i] = phi * y[i - 1] + innovation * _random.NextGaussian();
        return y;
    }

    public double[] RandomWalk(int n, double step = 1)
    {
        var y = new double[n];
        for (var i = 1; i < n; i++) y[i] = y[i - 1] + step * _random.NextGaussian();
        return y;
    }

    /// <summary>A linear ramp covering <paramref name="total"/> units plus white noise.</summary>
    public double[] Trend(int n, double total, double noise)
    {
        var y = White(n, noise);
        for (var i = 0; i < n; i++) y[i] += total * i / n;
        return y;
    }

    /// <summary>One lasting step of the given size at <paramref name="cell"/> plus AR(0.8) noise.</summary>
    public double[] Step(int n, int cell, double size, double noise)
    {
        var y = Ar1(n, 0.8, noise);
        for (var i = cell; i < n; i++) y[i] += size;
        return y;
    }

    /// <summary>On/off pattern (0/1) whose states last between <paramref name="shortest"/> and <paramref name="longest"/> cells.</summary>
    public double[] OnOff(int n, int shortest = 25, int longest = 95)
    {
        var y = new double[n];
        double state = _random.NextInt(2);
        for (var i = 0; i < n;)
        {
            var end = Math.Min(n, i + shortest + _random.NextInt(longest - shortest + 1));
            for (; i < end; i++) y[i] = state;
            state = 1 - state;
        }
        return y;
    }

    /// <summary>First-order response: follows the input with a time constant, <paramref name="delay"/> cells later.</summary>
    public static double[] Lagged(double[] input, double timeConstant, int delay)
    {
        var y = new double[input.Length];
        var level = input[0];
        for (var i = 0; i < y.Length; i++)
        {
            level += (input[Math.Max(0, i - delay)] - level) * (1 - Math.Exp(-1 / timeConstant));
            y[i] = level;
        }
        return y;
    }

    public static double[] Periodic(int n, double period, double phase = 0) =>
        [.. Enumerable.Range(0, n).Select(i => Math.Sin(2 * Math.PI * (i / period + phase)))];

    /// <summary>a * x + b * y, element by element.</summary>
    public static double[] Mix(double a, double[] x, double b, double[] y) => [.. x.Zip(y, (u, v) => a * u + b * v)];

    /// <summary>Copy with exactly <paramref name="count"/> cells set to missing at random.</summary>
    public double[] WithMissing(double[] values, int count)
    {
        var index = Enumerable.Range(0, values.Length).ToArray();
        _random.Shuffle<int>(index);
        var y = (double[])values.Clone();
        foreach (var i in index.Take(count)) y[i] = double.NaN;
        return y;
    }

    /// <summary>Copy in which each cell is raised by <paramref name="height"/> with the given probability (clicks, speech).</summary>
    public double[] WithSpikes(double[] values, double probability, double height)
    {
        var y = (double[])values.Clone();
        for (var i = 0; i < y.Length; i++)
            if (_random.NextDouble() < probability) y[i] += height;
        return y;
    }
}
