namespace NoiseTrace.Evaluation.Unseen;

/// <summary>Cuts, repeats, stretches and spoils real recordings. Files are only opened when a case is rendered.</summary>
internal static class Tape
{
    private static readonly Lazy<RealAudioLibrary> Library = new(RealAudioLibrary.Open);

    public static float[] Piece(string id, int rate, double from = 0, double to = 1e6)
    {
        var (x, own) = Library.Value.Load(id);
        int a = (int)(from * own), b = (int)Math.Min(x.Length, to * own);
        var piece = PhoneSound.Resample(x[a..b], own, rate);
        // Old files often have an offset, and a cut must not click.
        Biquad.HighPass(18, rate).Run(piece);
        var edge = Math.Min(rate / 100, piece.Length / 4);
        for (var i = 0; i < edge; i++) { piece[i] *= i / (float)edge; piece[^(i + 1)] *= i / (float)edge; }
        return piece;
    }

    /// <summary>
    /// Repeats a piece until the length is reached, with short cross-fades. Without <paramref name="steady"/> every repeat begins somewhere else,
    /// so that no rhythm of its own arises; with it the piece is expected to hold whole periods.
    /// </summary>
    public static float[] Loop(float[] x, int length, int rate, Rng r, bool steady = false)
    {
        if (x.Length >= length) return x[..length];
        var fade = Math.Min(x.Length / 6, (int)(rate * (steady ? 0.02 : 0.2)));
        var y = new float[length];
        int at = 0, from = 0;
        while (at < length)
        {
            for (var i = from; i < x.Length && at + i - from < length; i++)
            {
                double inside = i - from, left = x.Length - 1 - i, g = 1;
                if (at > 0 && inside < fade) g = Math.Sin(Math.PI / 2 * inside / fade);
                if (left < fade) g *= Math.Sin(Math.PI / 2 * left / fade);
                y[at + i - from] += (float)(x[i] * g);
            }
            at += x.Length - from - fade;
            from = steady ? 0 : (int)(r.Range(0, 0.35) * x.Length);
        }
        return y;
    }

    /// <summary>Plays with a speed that changes over time, as a motor does that turns faster and slower.</summary>
    public static float[] Warp(float[] x, int rate, float[] speed, int length)
    {
        // Three times the rate first, so that a simple interpolation is good enough afterwards.
        var fine = PhoneSound.Resample(x, rate, 3 * rate);
        var y = new float[length];
        double at = 0;
        for (var i = 0; i < length; i++)
        {
            if (at + 3 >= fine.Length) at -= fine.Length - 4;
            var n = (int)at;
            var f = (float)(at - n);
            y[i] = fine[n] + (fine[n + 1] - fine[n]) * f;
            at += 3 * Curve.At(speed, i / (double)rate);
        }
        return y;
    }

    /// <summary>Adds a piece of a recording to a scene, at certain times or all the time.</summary>
    /// <param name="level">Of its loudest tenth, dB SPL.</param>
    public static void Add(Scene s, string id, double level, Rng r, SoundCharacter trait, bool target, Place place, double from = 0, double to = 1e6, float[]? db = null, bool steady = false, double share = 0.1) => s.Layers.Add(new WaveLayer
    {
        Name = id, Target = target, Place = place, Trait = trait, Db = db, Make = Frozen(r, (rate, q) => Around.Scale(Loop(Piece(id, rate, from, to), (int)(s.Seconds * rate), rate, q, steady), level, share)),
    });

    /// <summary>Plays the same piece from its beginning at every given time: a drive that starts, works and stops.</summary>
    public static void Starts(Scene s, string id, double level, Rng r, SoundCharacter trait, double from, double to, params double[] times)
    {
        s.Layers.Add(new WaveLayer
        {
            Name = id, Target = true, Place = Place.Pc, Trait = trait,
            Db = Curve.Map(Curve.Gate(s.N, 0.1, [.. times.Select(t => (t, t + to - from))]), g => g > 0.02 ? 20 * Math.Log10(g) : -90),
            Make = Frozen(r, (rate, _) =>
            {
                var piece = Around.Scale(Piece(id, rate, from, to), level, 0.1);
                var y = new float[(int)(s.Seconds * rate)];
                foreach (var t in times) { var start = (int)(t * rate); for (var i = 0; i < piece.Length && start + i < y.Length; i++) if (start + i >= 0) y[start + i] += piece[i]; }
                return y;
            }),
        });
    }

    /// <summary>A recorded fan that follows the speed of a simulated one. Clicks per second of the recording: <paramref name="rateAtOne"/>.</summary>
    public static void Turning(Scene s, string id, double level, float[] rpm, double recordedRpm, double rateAtOne, Rng r, SoundCharacter trait, double from = 0, double to = 1e6)
    {
        var top = Curve.Quantile(rpm, 0.95);
        s.Layers.Add(new WaveLayer
        {
            Name = id, Target = true, Place = Place.Pc, Trait = trait, Pitch = Curve.Map(rpm, v => v / recordedRpm * rateAtOne), Db = Curve.Map(rpm, v => v < 200 ? -90 : 45 * Math.Log10(v / top)),
            Make = Frozen(r, (rate, q) => Around.Scale(Warp(Loop(Piece(id, rate, from, to), (int)(1.6 * s.Seconds * rate), rate, q), rate, Curve.Map(rpm, v => Math.Max(0.3, v / recordedRpm)), (int)(s.Seconds * rate)), level, 0.1)),
        });
    }

    private static Func<int, float[]> Frozen(Rng r, Func<int, Rng, float[]> make)
    {
        var seed = r.Next();
        return rate => make(rate, new Rng(seed));
    }

    // ---- recordings without readings, made harder ----

    /// <summary>Heard from the other side of a room: less treble, more reverberation, and the noise of the room on top.</summary>
    public static float[] Far(float[] x, int rate, double roomBelow, Rng r)
    {
        var length = (int)(0.55 * rate);
        var echo = new float[length];
        echo[0] = 1;
        var energy = 0.0;
        for (var i = (int)(0.006 * rate); i < length; i++) { echo[i] = (float)(r.Gauss() * Math.Exp(-6.9 * i / length)); energy += echo[i] * echo[i]; }
        // The reverberation carries about twice the energy of the direct sound.
        for (var i = 1; i < length; i++) echo[i] *= (float)Math.Sqrt(2 / energy);
        var y = Convolve(x, echo);
        Biquad.LowPass(5200, rate, 0.6).Run(y);
        Biquad.HighPass(70, rate).Run(y);
        return WithNoise(y, rate, roomBelow, r);
    }

    /// <summary>Adds room noise the given number of dB below the louder part of the sound.</summary>
    public static float[] WithNoise(float[] x, int rate, double below, Rng r)
    {
        var n = new float[x.Length];
        double a = 0, b = 0;
        for (var i = 0; i < n.Length; i++)
        {
            var w = r.Gauss();
            a = 0.985 * a + 0.12 * w;
            b = 0.8 * b + 0.2 * w;
            n[i] = (float)(a + 0.5 * b + 0.05 * w);
        }
        var level = 10 * Math.Log10(Loud(x) + 1e-20) - below - 10 * Math.Log10(Loud(n));
        var y = new float[x.Length];
        Vec.MultiplyAdd(n, (float)Math.Pow(10, level / 20), x, y);
        return y;
    }

    private static double Loud(float[] x)
    {
        var p = Enumerable.Range(0, x.Length / 2048).Select(i => Vec.SumOfSquares(x.AsSpan(i * 2048, 2048)) / 2048).OrderDescending().ToArray();
        return p.Take(Math.Max(1, p.Length / 5)).Average();
    }

    /// <summary>Two recordings at once; the second one is louder or softer by the given number of dB.</summary>
    public static float[] Mix(float[] a, float[] b, double second)
    {
        var y = new float[a.Length];
        var g = Math.Pow(10, second / 20) * Math.Sqrt(Loud(a) / (Loud(b) + 1e-20));
        Vec.MultiplyAdd(b.AsSpan(0, a.Length), (float)g, a, y);
        return y;
    }

    public static float[] Normal(float[] x, double level)
    {
        Vec.Multiply(x, (float)Math.Min(Math.Pow(10, level / 20) / Math.Sqrt(Vec.SumOfSquares(x) / x.Length + 1e-20), 0.9 / (Vec.Largest(x) + 1e-9)), x);
        return x;
    }

    private static float[] Convolve(float[] x, float[] h)
    {
        const int n = 65536;
        var step = n - h.Length;
        var fft = new Fft(n);
        double[] hr = new double[n], hi = new double[n], re = new double[n], im = new double[n];
        for (var i = 0; i < h.Length; i++) hr[i] = h[i];
        fft.Forward(hr, hi);
        var y = new float[x.Length];
        for (var start = 0; start < x.Length; start += step)
        {
            for (var i = 0; i < n; i++) { re[i] = i < step && start + i < x.Length ? x[start + i] : 0; im[i] = 0; }
            fft.Forward(re, im);
            for (var k = 0; k < n; k++) { var a = re[k] * hr[k] - im[k] * hi[k]; im[k] = -(re[k] * hi[k] + im[k] * hr[k]); re[k] = a; }
            fft.Forward(re, im);
            for (var i = 0; i < n && start + i < y.Length; i++) y[start + i] += (float)(re[i] / n);
        }
        return y;
    }
}
