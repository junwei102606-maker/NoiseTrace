namespace NoiseTrace.Simulation.Tests;

/// <summary>Small measuring tools, written independently of the code under test and of the DSP library.</summary>
internal static class Measure
{
    /// <summary>Level of the spectral line at a frequency (Hann-weighted single-bin DFT), dBFS with full-scale sine = 0.</summary>
    public static double LineDb(ReadOnlySpan<float> x, int sampleRate, double hz)
    {
        double re = 0, im = 0, weight = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / x.Length);
            var phase = 2 * Math.PI * (hz * i / sampleRate % 1);
            re += w * x[i] * Math.Cos(phase);
            im -= w * x[i] * Math.Sin(phase);
            weight += w;
        }

        return 20 * Math.Log10(2 * Math.Sqrt(re * re + im * im) / weight + 1e-12);
    }

    /// <summary>
    /// Frequency with the strongest line in a range: a coarse search in the first quarter second, then a fine one
    /// around its result over the whole signal, down to 1/50 of the bin width.
    /// </summary>
    public static double PeakHz(ReadOnlySpan<float> x, int sampleRate, double from, double to)
    {
        var coarse = x[..Math.Min(x.Length, sampleRate / 4)];
        var best = Search(coarse, sampleRate, from, to, 2);
        var bin = sampleRate / (double)x.Length;
        for (var (span, step) = (3.0, bin / 2); step >= bin / 50; (span, step) = (step, step / 5))
            best = Search(x, sampleRate, Math.Max(from, best - span), Math.Min(to, best + span), step);
        return best;
    }

    private static double Search(ReadOnlySpan<float> x, int sampleRate, double from, double to, double step)
    {
        var (best, bestDb) = (from, double.NegativeInfinity);
        for (var hz = from; hz <= to; hz += step)
        {
            var db = LineDb(x, sampleRate, hz);
            if (db > bestDb) (best, bestDb) = (hz, db);
        }

        return best;
    }
    /// <summary>Total level, dBFS with full-scale sine = 0.</summary>
    public static double RmsDb(ReadOnlySpan<float> x)
    {
        double sum = 0;
        foreach (var v in x) sum += (double)v * v;
        return 10 * Math.Log10(2 * sum / x.Length + 1e-20);
    }

    /// <summary>
    /// Power of a smooth spectrum between two frequencies, estimated from 16 bins spread over the band in 48 blocks of
    /// 4096 samples (Hann window).
    /// </summary>
    public static double BandDb(ReadOnlySpan<float> x, int sampleRate, double from, double to)
    {
        const int n = 4096;
        const int lines = 16;
        double power = 0;
        var blocks = 0;
        for (var start = 0; start + n <= x.Length && blocks < 48; start += n, blocks++)
            for (var k = 0; k < lines; k++)
                power += Math.Pow(10, LineDb(x.Slice(start, n), sampleRate, from + (to - from) * (k + 0.5) / lines) / 10);
        // A Hann window has a noise bandwidth of 1.5 bins.
        return 10 * Math.Log10(power / blocks / lines * (to - from) / (1.5 * sampleRate / n));
    }
    /// <summary>Part of a recording.</summary>
    public static ReadOnlySpan<float> Slice(SimulatedRecording r, double from, double to) =>
        r.Audio.AsSpan((int)(from * r.SampleRate), (int)((to - from) * r.SampleRate));
}
