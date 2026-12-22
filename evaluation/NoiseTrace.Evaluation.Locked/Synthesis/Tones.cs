using System.Numerics;

namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>What a sound generator gets to work with.</summary>
internal sealed record Ctx(PcState Pc, Rand R, double MainsHz)
{
    public int Samples => (int)Math.Round(Pc.Seconds * Rate.Audio);
    public int Ticks => Pc.Ticks;
    public float[] Silence() => new float[Samples];
}

internal static class Tones
{
    /// <summary>
    /// Adds a fundamental with its harmonics. All of them come from one rotating phase, so they stay locked to each other as those
    /// of a real rotor or transformer do.
    /// </summary>
    /// <param name="hz">Frequency of the fundamental at a tick.</param>
    /// <param name="amplitude">Common amplitude at a tick.</param>
    /// <param name="partials">Amplitude of each harmonic, starting with the fundamental.</param>
    public static void Series(float[] sum, Rand r, Func<int, double> hz, Func<int, double> amplitude, ReadOnlySpan<double> partials)
    {
        var count = partials.Length;
        Span<double> start = stackalloc double[count];
        for (var h = 0; h < count; h++) start[h] = r.In(0, 2 * Math.PI);
        const int sub = 240;
        var lanes = Vector<float>.Count;
        Span<float> first = stackalloc float[lanes], second = stackalloc float[lanes], ramp = stackalloc float[lanes];
        for (var k = 0; k < lanes; k++) ramp[k] = k;
        var steps = new Vector<float>(ramp);
        var phase = 0.0;
        for (var tick = 0; tick * Rate.SamplesPerTick < sum.Length; tick++)
        {
            double f0 = hz(tick), f1 = hz(tick + 1), a0 = amplitude(tick), a1 = amplitude(tick + 1);
            if (a0 <= 0 && a1 <= 0) continue;
            for (var b = 0; b < Rate.SamplesPerTick / sub; b++)
            {
                var f = f0 + (f1 - f0) * (b + 0.5) * sub / Rate.SamplesPerTick;
                var turn = 2 * Math.PI * f / Rate.Audio;
                var from = tick * Rate.SamplesPerTick + b * sub;
                if (from + sub > sum.Length) return;
                var target = sum.AsSpan(from, sub);
                var a = a0 + (a1 - a0) * b * sub / Rate.SamplesPerTick;
                var da = (a1 - a0) / Rate.SamplesPerTick;
                for (var h = 0; h < count; h++)
                {
                    var w = turn * (h + 1);
                    if (partials[h] == 0 || w > 0.88 * Math.PI) continue;
                    // Several samples at once: one phasor per lane, all of them turned by the same angle.
                    var (s1, c1) = Math.SinCos(w);
                    var (sin, cos) = Math.SinCos(phase * (h + 1) + start[h]);
                    for (var k = 0; k < lanes; k++)
                    {
                        first[k] = (float)cos;
                        second[k] = (float)sin;
                        (cos, sin) = (cos * c1 - sin * s1, cos * s1 + sin * c1);
                    }
                    var (sl, cl) = Math.SinCos(w * lanes);
                    Vector<float> re = new(first), im = new(second), c = new((float)cl), s = new((float)sl);
                    var level = new Vector<float>((float)(a * partials[h])) + steps * (float)(da * partials[h]);
                    var rise = new Vector<float>((float)(da * partials[h] * lanes));
                    for (var i = 0; i + lanes <= sub; i += lanes)
                    {
                        (new Vector<float>(target[i..]) + re * level).CopyTo(target[i..]);
                        level += rise;
                        (re, im) = (re * c - im * s, re * s + im * c);
                    }
                }
                phase = Math.IEEERemainder(phase + turn * sub, 2 * Math.PI);
            }
        }
    }
    /// <summary>A line that wanders a little, as tones of switching converters do.</summary>
    public static void Line(float[] sum, Rand r, int ticks, Func<int, double> hz, Func<int, double> amplitude, double jitter)
    {
        var w = r.Wander(ticks + 2, Rate.Control, 0.35);
        var slow = r.Wander(ticks + 2, Rate.Control, 9);
        double F(int i) { var k = Math.Min(i, ticks); return hz(k) * (1 + jitter * (0.6 * w[k] + 0.8 * slow[k])); }
        Series(sum, r, F, amplitude, [1]);
    }

    /// <summary>Multiplies noise with a level that is given per tick.</summary>
    public static void Shape(float[] x, Func<int, double> level)
    {
        for (var tick = 0; tick * Rate.SamplesPerTick < x.Length; tick++)
        {
            double a = level(tick), b = level(tick + 1);
            var start = tick * Rate.SamplesPerTick;
            var end = Math.Min(x.Length, start + Rate.SamplesPerTick);
            for (var i = start; i < end; i++) x[i] *= (float)(a + (b - a) * (i - start) / Rate.SamplesPerTick);
        }
    }

    public static float[] Noise(Ctx c, params Biquad[] filters)
    {
        var x = c.R.White(c.Samples);
        for (var i = 0; i < filters.Length; i++) filters[i].Run(x);
        var rms = Buffers.Rms(x);
        Buffers.Scale(x, 1 / Math.Max(rms, 1e-12));
        return x;
    }
}
