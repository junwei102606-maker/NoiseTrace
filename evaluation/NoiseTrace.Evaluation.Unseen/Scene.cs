using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>Where a sound starts. Sounds of the PC get weaker when the microphone is moved away and are coloured by reflections at the desk.</summary>
internal enum Place { Pc, Room }

internal abstract class Layer
{
    public required string Name { get; init; }
    /// <summary>Part of the noise the case is about, as opposed to what is normal or around it.</summary>
    public bool Target { get; init; }
    public Place Place { get; init; }
    public SoundCharacter Trait { get; init; }
}

/// <summary>Steady or slowly swelling noise. The curve is added to the level of the shape.</summary>
internal sealed class NoiseLayer : Layer
{
    public required Shape Shape { get; init; }
    public required float[] Db { get; init; }
}

/// <summary>One partial. Level in dB SPL at the microphone.</summary>
internal sealed class ToneLayer : Layer
{
    public required float[] Hz { get; init; }
    public required float[] Db { get; init; }
    public double JitterCents { get; init; } = 1.5;
    public double JitterSeconds { get; init; } = 0.4;
    /// <summary>Width of the line for squeals that are closer to a narrow noise than to a tone.</summary>
    public double WidthHz { get; init; }
    public double WobbleDb { get; init; } = 0.8;
    public ulong Seed { get; init; }
}

/// <summary>A row of short sounds. Levels are sound exposure levels, dB re (20 µPa)² s.</summary>
internal sealed class ClickLayer : Layer
{
    public required Grain Grain { get; init; }
    public required IReadOnlyList<(double Time, double Db)> Events { get; init; }
    public ulong Seed { get; init; }
}

/// <summary>Anything that is made as a waveform in pascal: voices, music, recordings.</summary>
internal sealed class WaveLayer : Layer
{
    public required Func<int, float[]> Make { get; init; }
    /// <summary>Level over time, dB added to the waveform.</summary>
    public float[]? Db { get; init; }
    /// <summary>For the self check: clicks per second or pitch, where it follows something.</summary>
    public float[]? Pitch { get; init; }
}

/// <summary>Sound of one short contact: a few ringing modes and a burst of noise. Always normalised to one pascal² second.</summary>
internal sealed class Grain
{
    public Grain(double noiseHz, double noiseMs, double noiseDb, params (double Hz, double Ms, double Db)[] modes)
    {
        (NoiseHz, NoiseMs, NoiseDb, Modes) = (noiseHz, noiseMs, noiseDb, modes);
    }

    public double NoiseHz { get; }
    public double NoiseMs { get; }
    public double NoiseDb { get; }
    public (double Hz, double Ms, double Db)[] Modes { get; }
    /// <summary>How much the ringing differs from one contact to the next. No two are alike, so their pitch never becomes a tone.</summary>
    public double Variety { get; init; } = 0.06;

    public float[][] Render(int rate, ulong seed)
    {
        var r = new Rng(seed ^ 0xC11C);
        var length = (int)(rate * Math.Min(0.4, 0.007 * Math.Max(NoiseMs, Modes.Length == 0 ? 0 : Modes.Max(m => m.Ms)) + 0.004));
        var variants = new float[14][];
        for (var v = 0; v < variants.Length; v++)
        {
            var x = new float[length];
            for (var i = 0; i < length; i++) x[i] = (float)(r.Gauss() * Math.Exp(-i / (rate * NoiseMs / 1000)));
            Biquad.BandPass(NoiseHz, 0.8, rate).Run(x);
            var e = Vec.SumOfSquares(x);
            Vec.Multiply(x, (float)(Math.Pow(10, NoiseDb / 20) / Math.Sqrt(e + 1e-20)), x);
            foreach (var (hz0, ms, db) in Modes)
            {
                double hz = r.Around(hz0, Variety), phase = r.Range(0, 6.28), tau = rate * r.Around(ms, 0.15) / 1000;
                if (hz > rate * 0.46) continue;
                // Energy of a decaying sine is A² tau / 4.
                var a = Math.Pow(10, (db + 1.2 * r.Gauss()) / 20) * 2 / Math.Sqrt(tau);
                for (var i = 0; i < length; i++) x[i] += (float)(a * Math.Exp(-i / tau) * Math.Sin(2 * Math.PI * hz * i / rate + phase));
            }
            var rise = Math.Max(1, rate / 4000);
            for (var i = 0; i < rise; i++) x[i] *= (i + 0.5f) / rise;
            var fall = length / 6;
            for (var i = 0; i < fall; i++) x[length - 1 - i] *= i / (float)fall;
            Vec.Multiply(x, (float)Math.Sqrt(rate / (double)Vec.SumOfSquares(x)), x);
            variants[v] = x;
        }
        return variants;
    }

    /// <summary>Share of the energy per critical band.</summary>
    public (double Hz, double Share)[] Bands(int rate, ulong seed)
    {
        const int n = 16384;
        var fft = new Fft(n);
        var power = new double[n / 2 + 1];
        foreach (var v in Render(rate, seed))
        {
            double[] re = new double[n], im = new double[n];
            for (var i = 0; i < Math.Min(n, v.Length); i++) re[i] = v[i];
            fft.Forward(re, im);
            for (var k = 0; k < power.Length; k++) power[k] += re[k] * re[k] + im[k] * im[k];
        }
        var sum = power.Sum();
        return [.. Ear.Bands(rate * 0.45).Select(f =>
        {
            var (low, high) = Ear.CriticalBand(f);
            double p = 0;
            for (var k = (int)Math.Ceiling(low * n / rate); k <= Math.Min(high * n / rate, n / 2); k++) p += power[k];
            return (f, p / sum);
        })];
    }
}

/// <summary>A microphone as a recording shows it: frequency response, own noise, sensitivity.</summary>
internal sealed record Mic(string Name, int Rate, double SelfNoiseA, double Dbfs94, Func<int, Biquad[]> Response)
{
    /// <summary>Own noise of cheap inputs falls towards high frequencies; that of small capsules rises a little.</summary>
    public double NoiseTiltDb { get; init; }

    public static Mic Laptop(Rng r) => new("laptop", 48000, r.Range(28, 33), r.Range(-14, 2), f =>
        [Biquad.HighPass(130, f), Biquad.Peak(9000, 1.6, 6, f), Biquad.LowPass(15500, f), Biquad.Peak(420, 1.2, -2.5, f)]) { NoiseTiltDb = 2 };
    public static Mic Webcam(Rng r) => new("webcam", 16000, r.Range(31, 35), r.Range(-10, 4), f =>
        [Biquad.HighPass(110, f), Biquad.Peak(3200, 1.0, 3.5, f), Biquad.LowPass(7200, f)]) { NoiseTiltDb = 1 };
    public static Mic Usb(Rng r) => new("usb", 48000, r.Range(17, 22), r.Range(-12, 0), f =>
        [Biquad.HighPass(35, f), Biquad.Peak(8500, 0.9, 3, f), Biquad.LowPass(19500, f)]);
    public static Mic Usb44(Rng r) => Usb(r) with { Rate = 44100 };
    public static Mic Headset(Rng r) => new("headset", 44100, r.Range(32, 37), r.Range(-18, -6), f =>
        [Biquad.HighPass(150, f), Biquad.Peak(2600, 1.1, 5, f), Biquad.LowPass(11000, f), Biquad.LowPass(13000, f)]);
    public static Mic Jack(Rng r) => new("jack", 48000, r.Range(31, 36), r.Range(-12, 6), f =>
        [Biquad.HighPass(55, f), Biquad.Peak(5000, 0.8, 3, f), Biquad.LowPass(16000, f)]) { NoiseTiltDb = -2 };
    public static Mic Phone(Rng r) => new("phone", 48000, r.Range(27, 31), r.Range(-16, -4), f =>
        [Biquad.HighPass(85, f), Biquad.Peak(11000, 1.4, 4, f), Biquad.LowPass(20000, f)]) { NoiseTiltDb = 1 };
    public static Mic Recorder(Rng r) => new("recorder", 44100, r.Range(18, 23), r.Range(-10, 6), f =>
        [Biquad.HighPass(25, f), Biquad.Peak(10000, 1, 1.5, f), Biquad.LowPass(20000, f)]);

    public Shape Noise(Rng r)
    {
        var s = Shape.Of(SelfNoiseA, (20, 14), (60, 7), (200, 1), (1000, 0), (4000, NoiseTiltDb / 2), (12000, NoiseTiltDb), (20000, NoiseTiltDb));
        return s.Rough(0.4, r);
    }
}

/// <summary>What a phone does to a recording before anybody can save it.</summary>
internal sealed record PhoneChain
{
    public bool Gain { get; init; }
    /// <summary>Deepest attenuation of the noise suppression, dB; 0 = off.</summary>
    public double SuppressionDb { get; init; }
    /// <summary>Opus bit rate; 0 = not coded.</summary>
    public int Kbps { get; init; }
    /// <summary>Upper limit of a narrow connection, Hz; 0 = full.</summary>
    public double BandHz { get; init; }

    public IEnumerable<string> Conditions()
    {
        yield return "processing:phone";
        if (Gain) yield return "processing:agc";
        if (SuppressionDb > 0) yield return "processing:noise-suppression";
        if (Kbps > 0) yield return $"codec:opus{Kbps}";
        if (BandHz > 0) yield return "processing:narrow-band";
    }
}

/// <summary>Everything one simulated recording consists of. Building it is cheap; sound is only made by <see cref="Render"/>.</summary>
internal sealed class Scene
{
    private const double Pa = 2e-5;
    private readonly (double Seconds, double Gain)[] _taps;
    private readonly Biquad[] _response;
    private Shape? _selfNoise;
    private readonly ulong _noise;

    public Scene(double seconds, ulong seed, Func<Rng, Mic> mic)
    {
        R = new Rng(seed);
        Seconds = seconds;
        N = Curve.Length(seconds);
        Mic = mic(R.Fork());
        _response = Mic.Response(Mic.Rate);
        _noise = R.Next();
        var t = R.Fork();
        _taps = [.. Enumerable.Range(0, 9).Select(_ => (0.0008 + 0.028 * Math.Pow(t.Unit(), 1.6), Math.Pow(10, t.Range(-24, -11) / 20) * (t.Chance(0.5) ? 1 : -1)))];
        Distance = Curve.Flat(N, 0);
    }

    public double Seconds { get; }
    /// <summary>Number of values in every curve.</summary>
    public int N { get; }
    public Rng R { get; }
    public Mic Mic { get; }
    public int Rate => Mic.Rate;
    public List<Layer> Layers { get; } = [];
    public PhoneChain? Phone { get; set; }
    /// <summary>dB by which the sounds of the PC are weaker than at the usual place of the microphone.</summary>
    public float[] Distance { get; set; }
    public Pc? Pc { get; set; }
    public List<SessionSegment> Segments { get; } = [];
    public string? GuidedTestId { get; set; }
    /// <summary>The recording is meant to be overdriven.</summary>
    public double OverdriveDb { get; set; }

    private Shape SelfNoise => _selfNoise ??= Mic.Noise(new Rng(0x5E1F ^ (ulong)N));

    private double ResponseAt(double hz)
    {
        if (hz >= Rate * 0.495) return 1e-9;
        double p = 1;
        foreach (var b in _response) p *= b.PowerAt(hz, Rate);
        return Math.Max(p, 1e-9);
    }

    private double TapsAt(double hz)
    {
        double re = 1, im = 0;
        foreach (var (s, g) in _taps) { re += g * Math.Cos(2 * Math.PI * hz * s); im -= g * Math.Sin(2 * Math.PI * hz * s); }
        return re * re + im * im;
    }

    /// <summary>Density of all noise at the output of the microphone, as sound pressure: the average of the marked times or their quiet end.</summary>
    private double Density(double hz, float[]? when, bool quiet = false)
    {
        var x = Shape.Position(hz);
        var k = (int)x;
        double At(Shape s) => Math.Pow(10, (s.Db[k] + (s.Db[k + 1] - s.Db[k]) * (x - k)) / 10);
        double response = ResponseAt(hz), self = At(SelfNoise);
        var values = new List<double>(N / 10 + 1);
        var layers = Layers.OfType<NoiseLayer>().Where(l => !l.Target).Select(l => (l, Power: At(l.Shape))).ToArray();
        for (var i = 0; i < N; i += 10)
        {
            if (when is not null && when[i] <= 0.6) continue;
            double p = 0;
            foreach (var (l, power) in layers) p += power * Math.Pow(10, (l.Db[i] - (l.Place == Place.Pc ? Distance[i] : 0)) / 10);
            values.Add(p * response + self);
        }
        if (values.Count == 0) throw new InvalidOperationException("The noise is never on.");
        if (!quiet) return values.Average();
        values.Sort();
        return values[values.Count / 12];
    }

    /// <summary>Level in dB SPL a tone needs at its source to be heard with the given audibility at the marked times.</summary>
    /// <param name="quiet">Measured against the quietest of these moments, for tones that must never stand out.</param>
    public double ToneLevel(double hz, double audibility, float[]? when = null, Place place = Place.Pc, bool quiet = false)
    {
        var (low, high) = Ear.CriticalBand(hz);
        double p = 0;
        const int steps = 12;
        for (var i = 0; i < steps; i++) p += Density(low + (high - low) * (i + 0.5) / steps, when, quiet) * (high - low) / steps;
        var gain = ResponseAt(hz) * (place == Place.Pc ? TapsAt(hz) : 1);
        return 10 * Math.Log10(p) + Ear.MaskingIndex(hz) + audibility - 10 * Math.Log10(gain);
    }

    /// <summary>The same for the exposure level of a click.</summary>
    public double ClickLevel(Grain grain, ulong seed, double audibility, float[]? when = null)
    {
        var best = double.NegativeInfinity;
        foreach (var (hz, share) in grain.Bands(Rate, seed))
            if (share > 1e-6) best = Math.Max(best, 10 * Math.Log10(share * ResponseAt(hz) / Density(hz, when)));
        return Ear.ClickThresholdDb + audibility - best;
    }

    public void Segment(string condition, double start, double end, string label)
    {
        var repeat = Segments.Count(s => s.Condition == condition) + 1;
        Segments.Add(new SessionSegment { Id = $"{condition}-{repeat}", Start = start, End = end, Condition = condition, Label = LocalizedText.Literal(label), Repeat = repeat });
    }

    /// <summary>The noise the case is about and everything else, after the microphone but before anything that is not linear.</summary>
    public (float[] Target, float[] Others) Stems()
    {
        var n = (int)(Seconds * Rate);
        float[] target = Side(n, true), rest = Side(n, false);
        AddNoise(target, [.. Layers.OfType<NoiseLayer>().Where(l => l.Target)], false, new Rng(0xA11CE ^ (ulong)n));
        AddNoise(rest, [.. Layers.OfType<NoiseLayer>().Where(l => !l.Target)], true, new Rng(_noise));
        var gain = (float)(Math.Sqrt(0.5) * Math.Pow(10, Mic.Dbfs94 / 20));
        Vec.Multiply(target, gain, target);
        Vec.Multiply(rest, gain, rest);
        return (target, rest);
    }

    public CaseRecording Render()
    {
        var (target, rest) = Stems();
        return new CaseRecording
        {
            Audio = Finish(target, rest), SampleRate = Phone is { } p ? PhoneSound.OutputRate(p, Rate) : Rate,
            Telemetry = Pc?.Telemetry() ?? new(), Segments = [.. Segments], GuidedTestId = GuidedTestId,
        };
    }

    public float[] Finish(float[] target, float[] rest)
    {
        var x = new float[rest.Length];
        Vec.Add(target, rest, x);
        if (OverdriveDb > 0)
        {
            Vec.Multiply(x, (float)Math.Pow(10, OverdriveDb / 20), x);
            for (var i = 0; i < x.Length; i++) x[i] = Math.Clamp(x[i], -1f, 1f);
        }
        if (Phone is { } phone) x = PhoneSound.Process(x, Rate, phone);
        for (var i = 0; i < x.Length; i++) x[i] = MathF.Round(x[i] * 32767f) / 32768f;
        return x;
    }

    private float[] Side(int n, bool wanted)
    {
        float[] pc = new float[n], room = new float[n];
        var any = false;
        foreach (var layer in Layers.Where(l => l.Target == wanted))
        {
            var mix = layer.Place == Place.Pc ? pc : room;
            var near = layer.Place == Place.Pc ? Distance : null;
            switch (layer)
            {
                case ToneLayer t: AddTone(mix, t, near); any = true; break;
                case ClickLayer c: AddClicks(mix, c, near); any = true; break;
                case WaveLayer w: AddWave(mix, w, near); any = true; break;
            }
        }
        if (!any) return pc;
        var dry = pc;
        pc = (float[])dry.Clone();
        foreach (var (s, g) in _taps)
        {
            var d = (int)(s * Rate);
            Vec.MultiplyAdd(dry.AsSpan(0, n - d), (float)g, pc.AsSpan(d), pc.AsSpan(d));
        }
        Vec.Add(pc, room, pc);
        foreach (var b in _response) b.Run(pc);
        return pc;
    }

    private void AddTone(float[] mix, ToneLayer t, float[]? near)
    {
        const int block = 64;
        var r = new Rng(t.Seed);
        var dt = block / (double)Rate;
        double phase = r.Range(0, 2 * Math.PI), cents = r.Gauss() * t.JitterCents, wobble = r.Gauss() * t.WobbleDb;
        double keepCents = Math.Exp(-dt / t.JitterSeconds), keepWobble = Math.Exp(-dt / 1.3), keepWidth = Math.Exp(-Math.PI * t.WidthHz * dt);
        double gr = r.Gauss() * 0.7071, gi = r.Gauss() * 0.7071, envR = 0, envI = 0;
        for (var start = 0; start < mix.Length; start += block)
        {
            var at = (start + block) / (double)Rate;
            cents = cents * keepCents + r.Gauss() * t.JitterCents * Math.Sqrt(1 - keepCents * keepCents);
            wobble = wobble * keepWobble + r.Gauss() * t.WobbleDb * Math.Sqrt(1 - keepWobble * keepWobble);
            double hz = Curve.At(t.Hz, at) * Math.Pow(2, cents / 1200), db = Curve.At(t.Db, at) + wobble - (near is null ? 0 : Curve.At(near, at));
            var a = hz > 5 && hz < Rate * 0.48 && db > -40 ? Pa * Math.Sqrt(2) * Math.Pow(10, db / 20) : 0;
            double nextR = a, nextI = 0;
            if (t.WidthHz > 0)
            {
                var k = 0.7071 * Math.Sqrt(1 - keepWidth * keepWidth);
                gr = gr * keepWidth + r.Gauss() * k;
                gi = gi * keepWidth + r.Gauss() * k;
                (nextR, nextI) = (a * gr, a * gi);
            }
            var w = 2 * Math.PI * hz / Rate;
            if (nextR != 0 || envR != 0 || nextI != 0 || envI != 0)
            {
                var (s, c) = Math.SinCos(phase);
                var (ds, dc) = Math.SinCos(w);
                double stepR = (nextR - envR) / block, stepI = (nextI - envI) / block, eR = envR, eI = envI;
                var end = Math.Min(start + block, mix.Length);
                for (var i = start; i < end; i++)
                {
                    mix[i] += (float)(eR * s + eI * c);
                    (s, c) = (s * dc + c * ds, c * dc - s * ds);
                    eR += stepR; eI += stepI;
                }
            }
            phase = (phase + w * block) % (2 * Math.PI);
            (envR, envI) = (nextR, nextI);
        }
    }

    private void AddClicks(float[] mix, ClickLayer c, float[]? near)
    {
        var variants = c.Grain.Render(Rate, c.Seed);
        var r = new Rng(c.Seed ^ 77);
        foreach (var (time, db) in c.Events)
        {
            var g = variants[r.Below(variants.Length)];
            var start = (int)(time * Rate);
            if (start < 0 || start >= mix.Length) continue;
            var length = Math.Min(g.Length, mix.Length - start);
            var a = (float)(Pa * Math.Pow(10, (db - (near is null ? 0 : Curve.At(near, time))) / 20));
            Vec.MultiplyAdd(g.AsSpan(0, length), a, mix.AsSpan(start, length), mix.AsSpan(start, length));
        }
    }

    private void AddWave(float[] mix, WaveLayer w, float[]? near)
    {
        var x = w.Make(Rate);
        if (w.Db is null && near is null)
        {
            var length = Math.Min(x.Length, mix.Length);
            Vec.Add(x.AsSpan(0, length), mix.AsSpan(0, length), mix.AsSpan(0, length));
            return;
        }
        const int block = 32;
        double Gain(int i) => Math.Pow(10, ((w.Db is null ? 0 : Curve.At(w.Db, i / (double)Rate)) - (near is null ? 0 : Curve.At(near, i / (double)Rate))) / 20);
        var g = Gain(0);
        for (var start = 0; start < Math.Min(x.Length, mix.Length); start += block)
        {
            var next = Gain(start + block);
            var step = (next - g) / block;
            for (var i = start; i < Math.Min(start + block, Math.Min(x.Length, mix.Length)); i++) mix[i] += (float)(x[i] * (g + step * (i - start)));
            g = next;
        }
    }

    /// <summary>
    /// All noise of one side at once: overlapping windows of random spectra whose power follows the shapes and curves. The squares of the two
    /// overlapping sine windows add up to one, so the level stays even.
    /// </summary>
    private void AddNoise(float[] mix, NoiseLayer[] layers, bool self, Rng r)
    {
        if (layers.Length == 0 && !self) return;
        var n = Rate > 30000 ? 4096 : 2048;
        var fft = new Fft(n);
        var half = n / 2;
        var window = new double[n];
        for (var i = 0; i < n; i++) window[i] = Math.Sin(Math.PI * (i + 0.5) / n);
        var index = new int[half];
        var part = new double[half];
        var response = new double[half];
        for (var k = 1; k < half; k++)
        {
            var hz = k * (double)Rate / n;
            var x = Shape.Position(hz);
            index[k] = (int)x;
            part[k] = x - index[k];
            response[k] = Math.Sqrt(ResponseAt(hz));
        }
        var powers = Array.ConvertAll(layers, l => Array.ConvertAll(l.Shape.Db, d => Math.Pow(10, d / 10)));
        var own = Array.ConvertAll(SelfNoise.Db, d => Math.Sqrt(Math.Pow(10, d / 10)));
        var hzPerBin = Rate / (double)n;
        double[] re = new double[n], im = new double[n], sum = new double[Shape.Points];
        for (var start = -half; start < mix.Length; start += half)
        {
            var at = Math.Clamp((start + half) / (double)Rate, 0, Seconds);
            Array.Clear(sum);
            var i0 = (int)Math.Clamp(at * Curve.Rate, 0, N - 1);
            for (var l = 0; l < layers.Length; l++)
            {
                var db = layers[l].Db[i0] - (layers[l].Place == Place.Pc ? Distance[i0] : 0);
                if (db < -90) continue;
                var g = Math.Pow(10, db / 10);
                for (var p = 0; p < sum.Length; p++) sum[p] += powers[l][p] * g;
            }
            for (var p = 0; p < sum.Length; p++) sum[p] = Math.Sqrt(sum[p]);
            // Real part of a random complex spectrum: one FFT gives a real noise with the wanted density.
            Array.Clear(re); Array.Clear(im);
            for (var k = 1; k < half; k++)
            {
                double a = (sum[index[k]] * (1 - part[k]) + sum[index[k] + 1] * part[k]) * response[k];
                if (self)
                {
                    var b = own[index[k]] * (1 - part[k]) + own[index[k] + 1] * part[k];
                    a = Math.Sqrt(a * a + b * b);
                }
                a *= Pa * Math.Sqrt(hzPerBin);
                re[k] = a * r.Gauss();
                im[k] = a * r.Gauss();
            }
            fft.Forward(re, im);
            for (var i = Math.Max(0, -start); i < n && start + i < mix.Length; i++) mix[start + i] += (float)(re[i] * window[i]);
        }
    }
}
