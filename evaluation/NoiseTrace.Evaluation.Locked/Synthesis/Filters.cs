using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>Everything is synthesised at one rate and converted to the rate of the microphone at the end.</summary>
internal static class Rate
{
    public const int Audio = 48000;
    /// <summary>Rate of the hidden state of the PC (loads, speeds, temperatures).</summary>
    public const int Control = 50;
    public const int SamplesPerTick = Audio / Control;
}

/// <summary>Second-order filter section.</summary>
internal struct Biquad
{
    private double _b0, _b1, _b2, _a1, _a2, _z1, _z2;

    private static Biquad Make(double b0, double b1, double b2, double a0, double a1, double a2) =>
        new() { _b0 = b0 / a0, _b1 = b1 / a0, _b2 = b2 / a0, _a1 = a1 / a0, _a2 = a2 / a0 };

    private static (double Cos, double Alpha) Angle(double hz, double q, double rate)
    {
        var (sin, cos) = Math.SinCos(2 * Math.PI * Math.Min(hz, rate * 0.49) / rate);
        return (cos, sin / (2 * q));
    }

    public static Biquad LowPass(double hz, double q = 0.7071, double rate = Rate.Audio)
    {
        var (c, a) = Angle(hz, q, rate);
        return Make((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + a, -2 * c, 1 - a);
    }

    public static Biquad HighPass(double hz, double q = 0.7071, double rate = Rate.Audio)
    {
        var (c, a) = Angle(hz, q, rate);
        return Make((1 + c) / 2, -1 - c, (1 + c) / 2, 1 + a, -2 * c, 1 - a);
    }

    /// <summary>Resonator with 0 dB at its centre.</summary>
    public static Biquad BandPass(double hz, double q, double rate = Rate.Audio)
    {
        var (c, a) = Angle(hz, q, rate);
        return Make(a, 0, -a, 1 + a, -2 * c, 1 - a);
    }

    public static Biquad Peak(double hz, double q, double db, double rate = Rate.Audio)
    {
        var (c, a) = Angle(hz, q, rate);
        var g = Math.Pow(10, db / 40);
        return Make(1 + a * g, -2 * c, 1 - a * g, 1 + a / g, -2 * c, 1 - a / g);
    }

    public static Biquad HighShelf(double hz, double db, double rate = Rate.Audio)
    {
        var (c, a) = Angle(hz, 0.7071, rate);
        var g = Math.Pow(10, db / 40);
        var s = 2 * Math.Sqrt(g) * a;
        return Make(g * (g + 1 + (g - 1) * c + s), -2 * g * (g - 1 + (g + 1) * c), g * (g + 1 + (g - 1) * c - s),
            g + 1 - (g - 1) * c + s, 2 * (g - 1 - (g + 1) * c), g + 1 - (g - 1) * c - s);
    }

    /// <summary>First-order low-pass.</summary>
    public static Biquad Slope(double hz, double rate = Rate.Audio)
    {
        var k = Math.Tan(Math.PI * Math.Min(hz, rate * 0.49) / rate);
        return Make(k, k, 0, 1 + k, k - 1, 0);
    }

    /// <summary>First-order high-pass.</summary>
    public static Biquad Rise(double hz, double rate = Rate.Audio)
    {
        var k = Math.Tan(Math.PI * Math.Min(hz, rate * 0.49) / rate);
        return Make(1, -1, 0, 1 + k, k - 1, 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double Step(double x)
    {
        // The tiny offset keeps the state away from denormal numbers, which are slow.
        x += 1e-18;
        var y = _b0 * x + _z1;
        _z1 = _b1 * x - _a1 * y + _z2;
        _z2 = _b2 * x - _a2 * y;
        return y;
    }

    public void Run(Span<float> x)
    {
        var f = this; // a local copy stays in registers
        for (var i = 0; i < x.Length; i++) x[i] = (float)f.Step(x[i]);
        this = f;
    }

    /// <summary>Changes the filter but keeps its state, for filters that move slowly.</summary>
    public void Retune(in Biquad other) => (_b0, _b1, _b2, _a1, _a2) = (other._b0, other._b1, other._b2, other._a1, other._a2);
}

internal static class Buffers
{
    public static void AddTo(float[] sum, float[] x, double gain = 1)
    {
        var n = Math.Min(sum.Length, x.Length);
        var g = new Vector<float>((float)gain);
        var i = 0;
        for (; i <= n - Vector<float>.Count; i += Vector<float>.Count) (new Vector<float>(sum, i) + new Vector<float>(x, i) * g).CopyTo(sum, i);
        for (; i < n; i++) sum[i] += x[i] * (float)gain;
    }

    public static void Scale(float[] x, double gain)
    {
        for (var i = 0; i < x.Length; i++) x[i] *= (float)gain;
    }

    public static double Rms(ReadOnlySpan<float> x)
    {
        var s = 0.0;
        foreach (var v in x) s += v * (double)v;
        return Math.Sqrt(s / Math.Max(1, x.Length));
    }

    /// <summary>Runs the same input through several resonators in parallel and adds the results.</summary>
    public static float[] Resonate(float[] x, params (double Hz, double Q, double Db)[] modes)
    {
        var y = new float[x.Length];
        foreach (var (hz, q, db) in modes)
        {
            if (hz > Rate.Audio * 0.46) continue;
            var f = Biquad.BandPass(hz, q);
            // A resonator hit by a pulse rings with an amplitude in proportion to its bandwidth; level them, so that Db means the ring.
            var g = Math.Pow(10, db / 20) * q * Rate.Audio / (Math.PI * hz);
            for (var i = 0; i < x.Length; i++) y[i] += (float)(g * f.Step(x[i]));
        }
        return y;
    }

    /// <summary>Adds a pulse at a time between samples without the aliasing a pulse on whole samples would have.</summary>
    public static void AddPulse(float[] x, double sample, double height)
    {
        const int half = 6;
        var first = (int)Math.Floor(sample) - half + 1;
        if (first < 0 || first + 2 * half >= x.Length) return;
        var frac = sample - Math.Floor(sample);
        var row = PulseTable[(int)(frac * 64)];
        for (var i = 0; i < row.Length; i++) x[first + i] += (float)(row[i] * height);
    }

    private static readonly double[][] PulseTable = [.. Enumerable.Range(0, 64).Select(p =>
    {
        var row = new double[12];
        for (var i = 0; i < 12; i++)
        {
            var t = i - 5 - (p + 0.5) / 64;
            var w = 0.5 + 0.5 * Math.Cos(Math.PI * t / 6.5);
            var a = Math.PI * t * 0.85; // cut-off a little below half the rate
            row[i] = w * (Math.Abs(a) < 1e-9 ? 1 : Math.Sin(a) / a);
        }
        return row;
    })];
}

/// <summary>Complex FFT of a fixed power-of-two length.</summary>
internal sealed class Fft
{
    private readonly int _n;
    private readonly int[] _reverse;
    private readonly float[][] _cos, _sin;

    public Fft(int n)
    {
        if (!BitOperations.IsPow2(n)) throw new ArgumentOutOfRangeException(nameof(n));
        _n = n;
        var bits = BitOperations.Log2((uint)n);
        _reverse = new int[n];
        for (var i = 1; i < n; i++) _reverse[i] = (_reverse[i >> 1] >> 1) | ((i & 1) << (bits - 1));
        _cos = new float[bits][];
        _sin = new float[bits][];
        for (var s = 0; s < bits; s++)
        {
            var half = 1 << s;
            _cos[s] = new float[half];
            _sin[s] = new float[half];
            for (var j = 0; j < half; j++)
            {
                _cos[s][j] = (float)Math.Cos(Math.PI * j / half);
                _sin[s][j] = (float)-Math.Sin(Math.PI * j / half);
            }
        }
    }

    public int Length => _n;

    public void Forward(float[] re, float[] im)
    {
        for (var i = 0; i < _n; i++)
        {
            var j = _reverse[i];
            if (j <= i) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }
        FirstStages(re, im);
        for (var s = 3; s < _cos.Length; s++)
        {
            var half = 1 << s;
            for (var k = 0; k < _n; k += 2 * half)
                Butterflies(re.AsSpan(k, half), im.AsSpan(k, half), re.AsSpan(k + half, half), im.AsSpan(k + half, half), _cos[s], _sin[s]);
        }
    }

    /// <summary>The first three stages in one pass over groups of eight.</summary>
    private void FirstStages(float[] re, float[] im)
    {
        const float h = 0.70710678f;
        for (var k = 0; k < _n; k += 8)
        {
            var r = re.AsSpan(k, 8);
            var i = im.AsSpan(k, 8);
            float a0 = r[0] + r[1], a1 = r[0] - r[1], a2 = r[2] + r[3], a3 = r[2] - r[3], a4 = r[4] + r[5], a5 = r[4] - r[5], a6 = r[6] + r[7], a7 = r[6] - r[7];
            float b0 = i[0] + i[1], b1 = i[0] - i[1], b2 = i[2] + i[3], b3 = i[2] - i[3], b4 = i[4] + i[5], b5 = i[4] - i[5], b6 = i[6] + i[7], b7 = i[6] - i[7];
            float c0 = a0 + a2, c2 = a0 - a2, c1 = a1 + b3, c3 = a1 - b3, c4 = a4 + a6, c6 = a4 - a6, c5 = a5 + b7, c7 = a5 - b7;
            float d0 = b0 + b2, d2 = b0 - b2, d1 = b1 - a3, d3 = b1 + a3, d4 = b4 + b6, d6 = b4 - b6, d5 = b5 - a7, d7 = b5 + a7;
            float e5 = h * (c5 + d5), f5 = h * (d5 - c5), e7 = h * (d7 - c7), f7 = -h * (c7 + d7);
            (r[0], r[4]) = (c0 + c4, c0 - c4);
            (i[0], i[4]) = (d0 + d4, d0 - d4);
            (r[1], r[5]) = (c1 + e5, c1 - e5);
            (i[1], i[5]) = (d1 + f5, d1 - f5);
            (r[2], r[6]) = (c2 + d6, c2 - d6);
            (i[2], i[6]) = (d2 - c6, d2 + c6);
            (r[3], r[7]) = (c3 + e7, c3 - e7);
            (i[3], i[7]) = (d3 + f7, d3 - f7);
        }
    }

    /// <summary>Inverse including the division by the length.</summary>
    public void Inverse(float[] re, float[] im)
    {
        Forward(im, re);
        var g = 1f / _n;
        for (var i = 0; i < _n; i++) { re[i] *= g; im[i] *= g; }
    }

    private static void Butterflies(Span<float> ar, Span<float> ai, Span<float> br, Span<float> bi, float[] cos, float[] sin)
    {
        var i = 0;
        if (ar.Length >= Vector<float>.Count)
        {
            var xr = MemoryMarshal.Cast<float, Vector<float>>(ar);
            var xi = MemoryMarshal.Cast<float, Vector<float>>(ai);
            var vbr = MemoryMarshal.Cast<float, Vector<float>>(br);
            var vbi = MemoryMarshal.Cast<float, Vector<float>>(bi);
            var vc = MemoryMarshal.Cast<float, Vector<float>>(cos.AsSpan());
            var vs = MemoryMarshal.Cast<float, Vector<float>>(sin.AsSpan());
            for (var v = 0; v < xr.Length; v++)
            {
                var tr = vbr[v] * vc[v] - vbi[v] * vs[v];
                var ti = vbr[v] * vs[v] + vbi[v] * vc[v];
                vbr[v] = xr[v] - tr;
                vbi[v] = xi[v] - ti;
                xr[v] += tr;
                xi[v] += ti;
            }
            i = xr.Length * Vector<float>.Count;
        }
        for (; i < ar.Length; i++)
        {
            var tr = br[i] * cos[i] - bi[i] * sin[i];
            var ti = br[i] * sin[i] + bi[i] * cos[i];
            br[i] = ar[i] - tr;
            bi[i] = ai[i] - ti;
            ar[i] += tr;
            ai[i] += ti;
        }
    }

    /// <summary>Convolution, cut to the length of the input.</summary>
    public static float[] Convolve(float[] x, float[] h)
    {
        var n = 16384;
        while (n < h.Length * 3) n <<= 1;
        var fft = new Fft(n);
        var hr = new float[n];
        var hi = new float[n];
        h.CopyTo(hr, 0);
        fft.Forward(hr, hi);
        var block = n - h.Length + 1;
        var y = new float[x.Length];
        var re = new float[n];
        var im = new float[n];
        // The response is real, so the real and the imaginary part can carry two blocks at once.
        for (var start = 0; start < x.Length; start += 2 * block)
        {
            Array.Clear(re);
            Array.Clear(im);
            x.AsSpan(start, Math.Min(block, x.Length - start)).CopyTo(re);
            var second = start + block;
            if (second < x.Length) x.AsSpan(second, Math.Min(block, x.Length - second)).CopyTo(im);
            fft.Forward(re, im);
            for (var i = 0; i < n; i++) (re[i], im[i]) = (re[i] * hr[i] - im[i] * hi[i], re[i] * hi[i] + im[i] * hr[i]);
            fft.Inverse(re, im);
            for (var i = 0; i < n && start + i < y.Length; i++) y[start + i] += re[i];
            for (var i = 0; i < n && second + i < y.Length; i++) y[second + i] += im[i];
        }
        return y;
    }
}

internal static class Resampler
{
    /// <summary>Conversion between any two rates with a windowed sinc.</summary>
    /// <param name="step">Input samples per output sample. Above 1 the input is also band-limited to the new rate.</param>
    public static float[] Convert(float[] x, double step)
    {
        if (Math.Abs(step - 1) < 1e-12) return x;
        const int phases = 256;
        var cut = Math.Min(1, 1 / step) * 0.95;
        var half = (int)Math.Ceiling(16 / cut);
        var taps = 2 * half;
        var table = new float[phases + 1][];
        for (var p = 0; p <= phases; p++)
        {
            table[p] = new float[taps];
            for (var i = 0; i < taps; i++)
            {
                var t = i - half + 1 - p / (double)phases;
                var a = Math.PI * t * cut;
                var w = Math.Abs(t) >= half ? 0 : 0.42 + 0.5 * Math.Cos(Math.PI * t / half) + 0.08 * Math.Cos(2 * Math.PI * t / half);
                table[p][i] = (float)(w * cut * (Math.Abs(a) < 1e-9 ? 1 : Math.Sin(a) / a));
            }
        }
        var y = new float[(int)(x.Length / step)];
        for (var n = 0; n < y.Length; n++)
        {
            var at = n * step;
            var whole = (int)at;
            var row = table[(int)Math.Round((at - whole) * phases)];
            var first = whole - half + 1;
            if (first < 0 || first + taps > x.Length)
            {
                var edge = 0f;
                for (var i = 0; i < taps; i++) if (first + i >= 0 && first + i < x.Length) edge += row[i] * x[first + i];
                y[n] = edge;
                continue;
            }
            y[n] = Vector.Dot(new Vector<float>(row, 0), new Vector<float>(x, first));
            var k = Vector<float>.Count;
            var sum = 0f;
            for (; k <= taps - Vector<float>.Count; k += Vector<float>.Count) sum += Vector.Dot(new Vector<float>(row, k), new Vector<float>(x, first + k));
            for (; k < taps; k++) sum += row[k] * x[first + k];
            y[n] += sum;
        }
        return y;
    }
}

/// <summary>Sound pressure is kept in pascals, so that levels can be given as they would be measured at the microphone.</summary>
internal static class Loudness
{
    public const double ReferencePascal = 2e-5;

    public static double ToPascal(double spl) => ReferencePascal * Math.Pow(10, spl / 20);
    public static double ToSpl(double pascal) => 20 * Math.Log10(Math.Max(pascal, 1e-12) / ReferencePascal);

    /// <summary>A-weighting in dB (IEC 61672).</summary>
    public static double Weight(double hz)
    {
        var f2 = hz * hz;
        const double a = 20.6 * 20.6, b = 107.7 * 107.7, c = 737.9 * 737.9, d = 12194.0 * 12194.0;
        return 20 * Math.Log10(d * f2 * f2 / ((f2 + a) * Math.Sqrt((f2 + b) * (f2 + c)) * (f2 + d))) + 2.0;
    }

    /// <summary>A-weighted level of consecutive blocks in dB(A).</summary>
    public static float[] Blocks(float[] pascal, double seconds)
    {
        Biquad a = Biquad.HighPass(20.6, 0.5), b = Biquad.Rise(107.7), c = Biquad.Rise(737.9), d = Biquad.LowPass(12194, 0.5);
        var size = (int)(seconds * Rate.Audio);
        var levels = new float[Math.Max(1, pascal.Length / size)];
        for (var k = 0; k < levels.Length; k++)
        {
            var sum = 0.0;
            foreach (var x in pascal.AsSpan(k * size, Math.Min(size, pascal.Length - k * size)))
            {
                var v = d.Step(c.Step(b.Step(a.Step(x))));
                sum += v * v;
            }
            levels[k] = (float)(ToSpl(Math.Sqrt(sum / size)) + 2.0);
        }        return levels;
    }

    /// <summary>Scales a sound so that its loud passages reach the given level at the microphone.</summary>
    /// <param name="clicks">Take the loudest short moments instead of the loudest seconds, for sounds made of single clicks.</param>
    public static void SetLevel(float[] pascal, double dba, bool clicks = false)
    {
        var levels = Blocks(pascal, clicks ? 0.05 : 1);
        Array.Sort(levels);
        var now = levels[(int)((clicks ? 0.995 : 0.9) * (levels.Length - 1))];
        // A sound that is active for less than a tenth of the time would otherwise be judged by its silence.
        if (now < levels[^1] - 12) now = levels[^1] - 1;
        if (now > -100) Buffers.Scale(pascal, Math.Pow(10, (dba - now) / 20));
    }
}
