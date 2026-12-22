using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>Turns short real recordings into long ones that can be combined with invented sensor values.</summary>
internal static class HybridTools
{
    /// <summary>
    /// Fills the length of the scene with pieces of one recording, joined by crossfades in random order so that no rhythm
    /// arises from the repetition. <paramref name="from"/> and <paramref name="to"/> (seconds) limit the part that is used.
    /// </summary>
    public static float[] Loop(Scene s, RealAudioLibrary library, string id, double from = 0, double to = double.PositiveInfinity)
    {
        var (samples, rate) = library.Load(id);
        var a = Math.Clamp((int)(from * rate), 0, samples.Length - 1);
        var b = double.IsInfinity(to) ? samples.Length : Math.Clamp((int)(to * rate), a + 1, samples.Length);
        var x = Resample(samples.AsSpan(a, b - a).ToArray(), rate, s.Fs);
        var r = s.Rng.Fork("loop:" + id + from);
        var y = s.Buffer();
        var fade = Math.Min((int)(0.6 * s.Fs), x.Length / 4);
        if (x.Length >= y.Length)
        {
            Array.Copy(x, r.I(0, x.Length - y.Length), y, 0, y.Length);
            return y;
        }
        for (var at = -fade; at < y.Length;)
        {
            var length = Math.Min(x.Length, (int)(r.U(6, 22) * s.Fs));
            length = Math.Max(length, Math.Min(x.Length, 4 * fade));
            var start = r.I(0, x.Length - length);
            for (var i = 0; i < length; i++)
            {
                var k = at + i;
                if (k < 0 || k >= y.Length) continue;
                double g = 1;
                if (i < fade) g = Math.Sin(0.5 * Math.PI * i / fade);
                else if (i >= length - fade) g = Math.Sin(0.5 * Math.PI * (length - i) / fade);
                y[k] += (float)(x[start + i] * g);
            }
            at += length - fade;
        }
        return y;
    }

    public static float[] HighPassed(Scene s, float[] x, double hz)
    {
        for (var k = 0; k < 3; k++) Biquad.HighPass(s.Fs, hz).Run(x);
        return x;
    }

    /// <summary>
    /// Plays a steady fan recording faster and slower, the way a tape machine would, and makes it louder with the speed:
    /// about what the same fan does when its speed changes. <paramref name="ratio"/> 1 = as recorded.
    /// </summary>
    public static float[] WithSpeed(Scene s, float[] steady, Curve ratio, double levelExponent = 2.7)
    {
        var y = s.Buffer();
        var position = 0.0;
        double top = ratio.Max;
        for (var i = 0; i < y.Length; i++)
        {
            var v = ratio[(double)i / s.Fs];
            position += v;
            while (position >= steady.Length - 2) position -= steady.Length - 2;
            var k = (int)position;
            var f = position - k;
            // Cubic interpolation keeps the treble better than a straight line.
            double p0 = steady[Math.Max(k - 1, 0)], p1 = steady[k], p2 = steady[k + 1], p3 = steady[Math.Min(k + 2, steady.Length - 1)];
            var value = p1 + 0.5 * f * (p2 - p0 + f * (2 * p0 - 5 * p1 + 4 * p2 - p3 + f * (3 * (p1 - p2) + p3 - p0)));
            y[i] = (float)(value * Math.Pow(v / top, levelExponent));
        }
        return y;
    }

    /// <summary>The recording already went through a microphone and a room; do not colour it a second time.</summary>
    public static void Transparent(Scene s) => s.Microphone = new Microphone
    {
        HighPassHz = 18, PeakDb = 0, RollOffHz = s.Fs * 0.46, SelfNoiseDb = -84,
    };

    private static float[] Resample(float[] x, int from, int to)
    {
        if (from == to) return x;
        const int half = 24;
        var ratio = (double)to / from;
        var cut = Math.Min(1, ratio) * 0.96;
        var y = new float[(int)(x.Length * ratio)];
        Parallel.For(0, y.Length, i =>
        {
            var centre = i / ratio;
            var width = half / cut;
            double sum = 0;
            for (var k = Math.Max(0, (int)Math.Ceiling(centre - width)); k <= Math.Min(x.Length - 1, (int)(centre + width)); k++)
            {
                var d = (k - centre) * cut;
                var sinc = Math.Abs(d) < 1e-9 ? 1 : Math.Sin(Math.PI * d) / (Math.PI * d);
                sum += x[k] * sinc * (0.5 + 0.5 * Math.Cos(Math.PI * d / half));
            }
            y[i] = (float)(sum * cut);
        });
        return y;
    }
}
