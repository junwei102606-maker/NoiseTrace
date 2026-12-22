namespace NoiseTrace.Evaluation.Blind.Synthesis;

/// <summary>Second-order filter section (bilinear transform).</summary>
internal struct Biquad
{
    private double _b0, _b1, _b2, _a1, _a2, _z1, _z2;

    private static Biquad Make(double b0, double b1, double b2, double a0, double a1, double a2) => new()
    {
        _b0 = b0 / a0, _b1 = b1 / a0, _b2 = b2 / a0, _a1 = a1 / a0, _a2 = a2 / a0,
    };

    public static Biquad LowPass(double fs, double f, double q = 0.707)
    {
        var (c, a) = Prepare(fs, f, q);
        return Make((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + a, -2 * c, 1 - a);
    }

    public static Biquad HighPass(double fs, double f, double q = 0.707)
    {
        var (c, a) = Prepare(fs, f, q);
        return Make((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + a, -2 * c, 1 - a);
    }

    /// <summary>Unit gain at the centre.</summary>
    public static Biquad BandPass(double fs, double f, double q)
    {
        var (c, a) = Prepare(fs, f, q);
        return Make(a, 0, -a, 1 + a, -2 * c, 1 - a);
    }

    public static Biquad Peak(double fs, double f, double q, double db)
    {
        var (c, a) = Prepare(fs, f, q);
        var g = Math.Pow(10, db / 40);
        return Make(1 + a * g, -2 * c, 1 - a * g, 1 + a / g, -2 * c, 1 - a / g);
    }

    private static (double Cos, double Alpha) Prepare(double fs, double f, double q)
    {
        var w = 2 * Math.PI * Math.Clamp(f, 1, fs * 0.49) / fs;
        return (Math.Cos(w), Math.Sin(w) / (2 * q));
    }

    public double Step(double x)
    {
        var y = _b0 * x + _z1;
        _z1 = _b1 * x - _a1 * y + _z2;
        _z2 = _b2 * x - _a2 * y;
        return y;
    }

    public void Run(float[] x)
    {
        for (var i = 0; i < x.Length; i++) x[i] = (float)Step(x[i]);
    }
}

/// <summary>Plain radix-2 FFT of a fixed size.</summary>
internal sealed class Fft
{
    private readonly int _n;
    private readonly double[] _cos, _sin;
    private readonly int[] _rev;

    public Fft(int n)
    {
        _n = n;
        _cos = new double[n / 2];
        _sin = new double[n / 2];
        for (var i = 0; i < n / 2; i++)
        {
            _cos[i] = Math.Cos(2 * Math.PI * i / n);
            _sin[i] = -Math.Sin(2 * Math.PI * i / n);
        }
        var bits = (int)Math.Round(Math.Log2(n));
        _rev = new int[n];
        for (var i = 0; i < n; i++) _rev[i] = (_rev[i >> 1] >> 1) | ((i & 1) << (bits - 1));
    }

    public void Forward(double[] re, double[] im)
    {
        for (var i = 0; i < _n; i++)
        {
            var j = _rev[i];
            if (j <= i) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }
        for (var size = 2; size <= _n; size <<= 1)
        {
            int half = size >> 1, step = _n / size;
            for (var s = 0; s < _n; s += size)
            {
                for (int k = 0, w = 0; k < half; k++, w += step)
                {
                    int a = s + k, b = a + half;
                    double c = _cos[w], d = _sin[w];
                    double tr = re[b] * c - im[b] * d, ti = re[b] * d + im[b] * c;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }

    /// <summary>Inverse including the division by the size.</summary>
    public void Inverse(double[] re, double[] im)
    {
        Forward(im, re);
        for (var i = 0; i < _n; i++)
        {
            re[i] /= _n;
            im[i] /= _n;
        }
    }
}

internal static class Dsp
{
    public static float Db(double db) => (float)Math.Pow(10, db / 20);

    public static double ToDb(double amplitude) => 20 * Math.Log10(Math.Max(amplitude, 1e-12));

    public static double Rms(ReadOnlySpan<float> x)
    {
        double s = 0;
        foreach (var v in x) s += (double)v * v;
        return x.Length == 0 ? 0 : Math.Sqrt(s / x.Length);
    }

    /// <summary>RMS over the loudest part (95th percentile of half-second pieces), so pauses do not count.</summary>
    public static double LoudRms(float[] x, int fs)
    {
        var n = Math.Max(1, fs / 2);
        var r = new List<double>();
        for (var i = 0; i + n <= x.Length; i += n) r.Add(Rms(x.AsSpan(i, n)));
        if (r.Count == 0) return Rms(x);
        r.Sort();
        var loud = r[(int)(0.95 * (r.Count - 1))];
        if (loud > 0.1 * r[^1]) return loud;
        // Present for less than a twentieth of the time: judge by those moments alone.
        var present = r.Where(v => v > 0.1 * r[^1]).ToArray();
        return present[(int)(0.7 * (present.Length - 1))];
    }

    public static float[] White(int n, Rng rng)
    {
        var x = new float[n];
        for (var i = 0; i < n; i++)
        {
            var u = rng.Next();
            // Sum of four uniform numbers: close to a normal distribution, variance 1.
            var s = (u & 0xFFFF) + ((u >> 16) & 0xFFFF) + ((u >> 32) & 0xFFFF) + (u >> 48);
            x[i] = (float)((s / 65535.0 - 2) * 1.7320508);
        }
        return x;
    }

    /// <summary>
    /// Noise whose spectrum passes through the given points (Hz, dB per Hz, relative), with random irregularities as real
    /// machines have them. Result has RMS 1.
    /// </summary>
    public static float[] Shaped(int n, int fs, Rng rng, double rippleDb, params (double Hz, double Db)[] points)
    {
        const int taps = 4096;
        var ripple = new (double Hz, double Db)[40];
        for (var i = 0; i < ripple.Length; i++) ripple[i] = (30 * Math.Pow(fs / 60.0, i / (double)(ripple.Length - 1)), rippleDb * rng.N());
        var h = Fir(taps, fs, f => Interpolate(points, f) + Interpolate(ripple, f));
        var y = Convolve(White(n + taps, rng), h);
        var r = new float[n];
        Array.Copy(y, taps, r, 0, n);
        var g = (float)(1 / Math.Max(Rms(r), 1e-9));
        for (var i = 0; i < n; i++) r[i] *= g;
        return r;
    }

    public static double Interpolate((double Hz, double Db)[] p, double f)
    {
        if (f <= p[0].Hz) return p[0].Db;
        for (var i = 1; i < p.Length; i++)
        {
            if (f > p[i].Hz) continue;
            var x = Math.Log(f / p[i - 1].Hz) / Math.Log(p[i].Hz / p[i - 1].Hz);
            return p[i - 1].Db + (p[i].Db - p[i - 1].Db) * x;
        }
        return p[^1].Db;
    }

    /// <summary>Linear-phase filter from a response in dB (power of two number of taps).</summary>
    public static float[] Fir(int taps, int fs, Func<double, double> responseDb)
    {
        var re = new double[taps];
        var im = new double[taps];
        for (var k = 0; k <= taps / 2; k++)
        {
            var g = Math.Pow(10, responseDb(Math.Max(k, 0.5) * fs / taps) / 20) * ((k & 1) == 0 ? 1 : -1); // centred
            re[k] = g;
            if (k > 0 && k < taps / 2) re[taps - k] = g;
        }
        new Fft(taps).Inverse(re, im);
        var h = new float[taps];
        for (var i = 0; i < taps; i++) h[i] = (float)(re[i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / taps)));
        return h;
    }

    /// <summary>Fast convolution; the result has the length of <paramref name="x"/> (the tail is dropped).</summary>
    public static float[] Convolve(float[] x, float[] h)
    {
        var size = 4096;
        while (size < h.Length * 4) size <<= 1;
        var block = size - h.Length + 1;
        var fft = new Fft(size);
        var hr = new double[size];
        var hi = new double[size];
        for (var i = 0; i < h.Length; i++) hr[i] = h[i];
        fft.Forward(hr, hi);

        var y = new float[x.Length];
        var starts = new List<int>();
        for (var s = 0; s < x.Length; s += 2 * block) starts.Add(s);
        // Two blocks at a time (one in the real, one in the imaginary part), several pairs in parallel, added up in a
        // fixed order so the result is the same on every machine.
        const int batch = 16;
        var re = new double[batch][];
        var im = new double[batch][];
        for (var first = 0; first < starts.Count; first += batch)
        {
            var count = Math.Min(batch, starts.Count - first);
            var offset = first;
            Parallel.For(0, count, k =>
            {
                double[] r = re[k] ??= new double[size], q = im[k] ??= new double[size];
                Array.Clear(r);
                Array.Clear(q);
                int a = starts[offset + k], b = a + block;
                for (var i = 0; i < block && a + i < x.Length; i++) r[i] = x[a + i];
                for (var i = 0; i < block && b + i < x.Length; i++) q[i] = x[b + i];
                fft.Forward(r, q);
                for (var i = 0; i < size; i++)
                {
                    var v = r[i] * hr[i] - q[i] * hi[i];
                    q[i] = r[i] * hi[i] + q[i] * hr[i];
                    r[i] = v;
                }
                fft.Inverse(r, q);
            });
            for (var k = 0; k < count; k++)
            {
                int a = starts[first + k], b = a + block;
                for (var i = 0; i < size && a + i < x.Length; i++) y[a + i] += (float)re[k][i];
                for (var i = 0; i < size && b + i < x.Length; i++) y[b + i] += (float)im[k][i];
            }
        }
        return y;
    }

    /// <summary>Multiplies by a slowly changing gain.</summary>
    public static void Gain(float[] x, int fs, Curve gain, int from = 0)
    {
        var step = (int)(fs / Curve.Rate);
        for (var s = 0; s < x.Length; s += step)
        {
            double g0 = gain[(double)(s + from) / fs], g1 = gain[(double)(s + step + from) / fs];
            var end = Math.Min(step, x.Length - s);
            for (var i = 0; i < end; i++) x[s + i] *= (float)(g0 + (g1 - g0) * i / step);
        }
    }

    /// <summary>
    /// Adds a sine whose frequency and amplitude follow the given functions of time (evaluated 200 times per second).
    /// <paramref name="phaseNoise"/> is the random walk of the phase in radians per square root of a second.
    /// </summary>
    public static void AddTone(float[] y, int fs, Rng rng, Func<double, double> hz, Func<double, double> amplitude, double phaseNoise = 0)
    {
        const int updates = 200;
        var step = fs / updates;
        var phase = 2 * Math.PI * rng.U();
        var a0 = amplitude(0);
        for (var s = 0; s < y.Length; s += step)
        {
            var t = (double)s / fs;
            var f = hz(t);
            var a1 = amplitude(t + 1.0 / updates);
            if (f <= 0 || f > fs * 0.48)
            {
                a0 = 0;
                continue;
            }
            var w = 2 * Math.PI * f / fs;
            if (phaseNoise > 0) w += phaseNoise * rng.N() * Math.Sqrt(updates) / fs;
            if (a0 > 1e-7 || a1 > 1e-7)
            {
                double c = Math.Cos(phase), d = Math.Sin(phase), cw = Math.Cos(w), sw = Math.Sin(w);
                var end = Math.Min(step, y.Length - s);
                for (var i = 0; i < end; i++)
                {
                    y[s + i] += (float)(d * (a0 + (a1 - a0) * i / step));
                    var c2 = c * cw - d * sw;
                    d = d * cw + c * sw;
                    c = c2;
                }
            }
            phase = (phase + w * step) % (2 * Math.PI);
            a0 = a1;
        }
    }

    /// <summary>Adds one knock: a few damped resonances excited at the same moment.</summary>
    public static void AddImpact(float[] y, int fs, Rng rng, double time, double amplitude, params (double Hz, double DecaySeconds, double Gain)[] modes)
    {
        var start = (int)(time * fs);
        if (start < 0) return;
        foreach (var (hz, decay, gain) in modes)
        {
            if (hz > fs * 0.48) continue;
            var n = Math.Min((int)(decay * 8 * fs), y.Length - start);
            double w = 2 * Math.PI * hz / fs, c = Math.Cos(w), s = Math.Sin(w), damp = Math.Exp(-1 / (decay * fs));
            var phase = 2 * Math.PI * rng.U();
            double re = Math.Cos(phase) * amplitude * gain, im = Math.Sin(phase) * amplitude * gain;
            var attack = Math.Max(2, (int)(0.0003 * fs));
            for (var i = 0; i < n; i++)
            {
                y[start + i] += (float)(im * (i < attack ? (double)i / attack : 1));
                var r = (re * c - im * s) * damp;
                im = (im * c + re * s) * damp;
                re = r;
            }
        }
    }

    public static void Mix(float[] target, float[] source, double gain)
    {
        var g = (float)gain;
        for (var i = 0; i < target.Length; i++) target[i] += source[i] * g;
    }

    /// <summary>
    /// Average power spectrum (Hann window) of the pieces for which <paramref name="use"/> is true.
    /// </summary>
    public static double[] Spectrum(float[] x, int fs, int size, Func<double, bool>? use = null)
    {
        var fft = new Fft(size);
        var p = new double[size / 2 + 1];
        var re = new double[size];
        var im = new double[size];
        var count = 0;
        for (var s = 0; s + size <= x.Length; s += size)
        {
            if (use is not null && !use((s + size / 2.0) / fs)) continue;
            for (var i = 0; i < size; i++)
            {
                re[i] = x[s + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size));
                im[i] = 0;
            }
            fft.Forward(re, im);
            for (var k = 0; k < p.Length; k++) p[k] += re[k] * re[k] + im[k] * im[k];
            count++;
        }
        for (var k = 0; k < p.Length; k++) p[k] /= Math.Max(count, 1);
        return p;
    }
}
