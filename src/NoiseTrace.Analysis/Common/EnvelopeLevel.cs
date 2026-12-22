namespace NoiseTrace.Analysis.Common;

/// <summary>
/// A level envelope in dB relative to its running median, with the robust local scatter. Missing values (lost audio,
/// digital silence) are NaN in <see cref="RelativeDb"/>.
/// </summary>
internal sealed class EnvelopeLevel
{
    private EnvelopeLevel(float[] relativeDb, float[] baselineDb, float[] sigmaDb)
    {
        RelativeDb = relativeDb;
        BaselineDb = baselineDb;
        SigmaDb = sigmaDb;
    }

    /// <summary>Value minus running median, dB.</summary>
    public float[] RelativeDb { get; }
    /// <summary>Running median, dB (20 log10 of the linear envelope).</summary>
    public float[] BaselineDb { get; }
    /// <summary>Running robust standard deviation (1.4826 x MAD), dB.</summary>
    public float[] SigmaDb { get; }

    /// <param name="linear">Linear RMS values.</param>
    /// <param name="window">Length of the running median in values. Shortened automatically for short series.</param>
    public static EnvelopeLevel Compute(ReadOnlySpan<float> linear, int window)
    {
        var n = linear.Length;
        var db = new float[n];
        for (var i = 0; i < n; i++)
            db[i] = linear[i] > 1e-8f && float.IsFinite(linear[i]) ? 20 * MathF.Log10(linear[i]) : float.NaN;

        // Median and scatter change slowly, so they are computed on a coarse grid and interpolated.
        window = Math.Max(8, window);
        var step = Math.Max(1, window / 8);
        var nodes = n / step + 2;
        var median = new double[nodes];
        var sigma = new double[nodes];
        var scratch = new double[window + 1];
        for (var k = 0; k < nodes; k++)
        {
            var centre = Math.Min(n, k * step);
            var from = Math.Max(0, Math.Min(centre - window / 2, n - window));
            var to = Math.Min(n, from + window);
            var count = 0;
            for (var i = from; i < to; i++)
                if (!float.IsNaN(db[i])) scratch[count++] = db[i];
            if (count < window / 8 + 1)
            {
                median[k] = sigma[k] = double.NaN;
                continue;
            }

            var values = scratch.AsSpan(0, count);
            median[k] = RobustStats.MedianInPlace(values);
            for (var i = 0; i < count; i++) values[i] = Math.Abs(values[i] - median[k]);
            sigma[k] = RobustStats.MadToSigma * RobustStats.MedianInPlace(values);
        }

        var baseline = new float[n];
        var scatter = new float[n];
        for (var i = 0; i < n; i++)
        {
            var k = i / step;
            var w = (i - k * step) / (double)step;
            baseline[i] = (float)Interpolate(median[k], median[k + 1], w);
            scatter[i] = (float)Interpolate(sigma[k], sigma[k + 1], w);
            db[i] -= baseline[i];
        }

        return new EnvelopeLevel(db, baseline, scatter);

        static double Interpolate(double a, double b, double w) => double.IsNaN(a) ? b : double.IsNaN(b) ? a : a + (b - a) * w;
    }
}
