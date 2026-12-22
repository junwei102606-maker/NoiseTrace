namespace NoiseTrace.Evaluation.Everyday;

/// <summary>
/// All steady noise of a recording: every layer (room, each fan, microphone) is a spectrum that changes slowly. The spectra are
/// added up and turned into one stream of random noise. Densities are in units of the hearing reference pressure, per hertz.
/// </summary>
internal sealed class NoiseBed(int sampleRate, Func<double, double> microphoneDb)
{
    private const int Size = 4096;

    /// <summary>One layer. A fan has one spectrum per speed step and moves between them.</summary>
    private sealed record Layer(float[][] Spectra, double[]? Position, double[] GainDb);

    private readonly List<Layer> _layers = [];
    private double Bin => sampleRate / (double)Size;

    /// <param name="shape">Any spectrum shape; it is scaled so that the layer has the wanted A-weighted level.</param>
    public int Add(Func<double, double> shape, double dba, double[] gainDb, bool insideMicrophone = false) =>
        Store([Scaled(shape, dba, insideMicrophone)], null, gainDb);

    public int AddFan(Fan fan, double[] speed, SoundPath path, double fall, double[] gainDb)
    {
        const int steps = 24;
        var spectra = new float[steps + 1][];
        for (var s = 0; s <= steps; s++)
        {
            var rpm = fan.Fastest * 1.1 * Math.Max(s, 0.5) / steps;
            var peak = fan.RushHz * Math.Pow(rpm / 1500, 0.6);
            spectra[s] = Scaled(hz => Math.Pow(hz / peak, 1.2) / (1 + Math.Pow(hz / peak, 1.2 + fall)) * Hearing.Power(path.Db(hz)),
                fan.LoudnessAtFastest + 55 * Math.Log10(rpm / fan.Fastest), false);
        }
        return Store(spectra, [.. speed.Select(rpm => rpm <= 0 ? -1 : rpm / (fan.Fastest * 1.1) * steps)], gainDb);
    }

    private int Store(float[][] spectra, double[]? position, double[] gainDb)
    {
        _layers.Add(new Layer(spectra, position, gainDb));
        return _layers.Count - 1;
    }

    private float[] Scaled(Func<double, double> shape, double dba, bool insideMicrophone)
    {
        var spectrum = new float[Size / 2 + 1];
        var sum = 0.0;
        for (var k = 1; k < spectrum.Length; k++)
        {
            var hz = k * Bin;
            var density = shape(Math.Max(hz, 15));
            spectrum[k] = (float)density;
            if (hz >= 20) sum += density * Hearing.Power(Hearing.AWeight(hz)) * Bin;
        }
        var scale = Hearing.Power(dba) / sum;
        for (var k = 1; k < spectrum.Length; k++) spectrum[k] *= (float)(insideMicrophone ? scale : scale * Hearing.Power(microphoneDb(k * Bin)));
        return spectrum;
    }

    private static double Value(Layer layer, int bin, int step)
    {
        var gain = Hearing.Power(layer.GainDb[step]);
        if (layer.Position is null) return layer.Spectra[0][bin] * gain;
        var position = layer.Position[step];
        if (position < 0) return 0;
        var low = (int)Math.Min(position, layer.Spectra.Length - 2);
        var share = Math.Min(1, position - low);
        return ((1 - share) * layer.Spectra[low][bin] + share * layer.Spectra[low + 1][bin]) * gain;
    }

    /// <summary>Noise in the critical band around a frequency, dB SPL as recorded, of one layer or of all.</summary>
    public double BandDb(double hz, int step, int layer = -1)
    {
        var width = Hearing.CriticalBand(hz);
        int first = Math.Max(2, (int)((hz - width / 2) / Bin)), last = Math.Min(Size / 2, (int)((hz + width / 2) / Bin) + 1);
        var sum = 0.0;
        for (var i = layer < 0 ? 0 : layer; i < (layer < 0 ? _layers.Count : layer + 1); i++)
            for (var k = first; k <= last; k++) sum += Value(_layers[i], k, step);
        return Hearing.Db(sum / (last - first + 1) * width);
    }

    /// <summary>A-weighted level of the whole bed.</summary>
    public double LevelA(int step)
    {
        var sum = 0.0;
        for (var k = 2; k <= Size / 2; k += 2)
        {
            var weight = Hearing.Power(Hearing.AWeight(k * Bin)) * 2 * Bin;
            foreach (var layer in _layers) sum += Value(layer, k, step) * weight;
        }
        return Hearing.Db(sum);
    }

    public void Render(float[] target, double scale, Rng rng)
    {
        const int hop = Size / 2;
        var window = new double[Size];
        for (var i = 0; i < Size; i++) window[i] = Math.Sin(Math.PI * (i + 0.5) / Size);
        var re = new float[Size];
        var im = new float[Size];
        var total = new double[Size / 2 + 1];
        // One transform of independent random numbers gives two independent blocks, one in each part.
        for (var start = -hop; start < target.Length; start += 2 * hop)
        {
            var step = (int)Math.Max(0, (start + hop * 1.5) / sampleRate * Track.Rate);
            Array.Clear(total);
            foreach (var layer in _layers)
            {
                step = Math.Min(step, layer.GainDb.Length - 1);
                var gain = Hearing.Power(layer.GainDb[step]);
                var position = layer.Position?[step] ?? 0;
                if (position < 0) continue;
                var low = (int)Math.Min(position, Math.Max(0, layer.Spectra.Length - 2));
                var share = Math.Min(1, position - low);
                float[] a = layer.Spectra[low], b = layer.Spectra[Math.Min(low + 1, layer.Spectra.Length - 1)];
                for (var k = 1; k < total.Length; k++) total[k] += gain * ((1 - share) * a[k] + share * b[k]);
            }
            for (var k = 0; k <= Size / 2; k++)
            {
                var size = scale * Math.Sqrt(total[k] * Bin / 2);
                re[k] = (float)(size * rng.Gauss());
                im[k] = (float)(size * rng.Gauss());
                if (k is 0 or Size / 2) continue;
                re[Size - k] = (float)(size * rng.Gauss());
                im[Size - k] = (float)(size * rng.Gauss());
            }
            Fourier.Transform(re, im);
            for (var i = 0; i < Size; i++)
            {
                if (start + i >= 0 && start + i < target.Length) target[start + i] += (float)(re[i] * window[i]);
                if (start + hop + i >= 0 && start + hop + i < target.Length) target[start + hop + i] += (float)(im[i] * window[i]);
            }
        }
    }
}

/// <summary>Single sounds, written into a buffer. Levels are dB SPL; <c>scale</c> turns the reference pressure into sample values.</summary>
internal static class Sounds
{
    /// <summary>A tone whose frequency and level follow tracks. The optional beat makes it rougher.</summary>
    public static void Tone(float[] target, int sampleRate, double[] hz, double[] spl, double scale, Rng rng, double[]? beatHz = null, double beatDepth = 0)
    {
        var phase = rng.Range(0, 2 * Math.PI);
        var beat = rng.Range(0, 2 * Math.PI);
        var perStep = sampleRate / Track.Rate;
        double Size(int step) => hz[step] <= 20 || hz[step] > sampleRate * 0.47 ? 0 : scale * Math.Sqrt(2) * Math.Pow(10, spl[step] / 20);
        for (var step = 0; step + 1 < hz.Length; step++)
        {
            int first = (int)(step * perStep), last = Math.Min(target.Length, (int)((step + 1) * perStep));
            double a = Size(step), b = Size(step + 1);
            if (a < 1e-9 && b < 1e-9) continue;
            for (var i = first; i < last; i++)
            {
                var x = (i - first) / perStep;
                phase += 2 * Math.PI * (hz[step] + x * (hz[step + 1] - hz[step])) / sampleRate;
                var size = a + x * (b - a);
                if (beatHz is not null)
                {
                    beat += 2 * Math.PI * beatHz[step] / sampleRate;
                    size *= 1 + beatDepth * Math.Sin(beat);
                }
                target[i] += (float)(size * Math.Sin(phase));
            }
            phase %= 2 * Math.PI;
            beat %= 2 * Math.PI;
        }
    }

    /// <summary>
    /// A knock: a few resonances and a burst of noise, with some reflections of the room. Scaled so that adding it with a level L
    /// moves a sound level meter (A, fast) up to about L.
    /// </summary>
    public static float[] Knock(int sampleRate, Rng rng, (double Hz, double Seconds, double Size)[] modes, double noise, double noiseSeconds, double secondAfter = 0, double room = 0.3)
    {
        var dry = new double[(int)(0.12 * sampleRate)];
        void Strike(int at, double size)
        {
            foreach (var (hz, seconds, share) in modes)
            {
                var phase = rng.Range(0, Math.PI);
                for (var i = at; i < dry.Length; i++)
                {
                    var t = (i - at) / (double)sampleRate;
                    dry[i] += size * share * Math.Exp(-t / seconds) * Math.Min(1, t / 0.0004) * Math.Sin(2 * Math.PI * hz * t + phase);
                }
            }
            var smooth = 0.0;
            for (var i = at; i < dry.Length; i++)
            {
                var white = rng.Gauss();
                smooth += 0.6 * (white - smooth);
                dry[i] += size * noise * Math.Exp(-(i - at) / (noiseSeconds * sampleRate)) * smooth;
            }
        }
        Strike(0, 1);
        if (secondAfter > 0) Strike((int)(secondAfter * sampleRate), 0.7);
        var wet = (double[])dry.Clone();
        for (var r = 0; r < 7; r++)
        {
            var delay = (int)(rng.Range(0.002, 0.045) * sampleRate);
            var size = room * rng.Range(0.3, 1) * rng.Pick(-1, 1) * Math.Exp(-delay / (0.02 * sampleRate));
            for (var i = delay; i < wet.Length; i++) wet[i] += size * dry[i - delay];
        }
        var fade = sampleRate / 50;
        for (var i = 0; i < fade; i++) wet[^(i + 1)] *= i / (double)fade;
        float[] re = new float[8192], im = new float[8192];
        for (var i = 0; i < wet.Length; i++) re[i] = (float)wet[i];
        Fourier.Transform(re, im);
        var energy = Enumerable.Range(1, re.Length / 2).Sum(k => 2 * Hearing.Power(Hearing.AWeight(k * sampleRate / (double)re.Length)) * (re[k] * (double)re[k] + im[k] * (double)im[k])) / re.Length / sampleRate;
        var norm = Math.Sqrt(0.125 / energy);
        return [.. wet.Select(x => (float)(x * norm))];
    }

    public static void Put(float[] target, int sampleRate, double time, float[] sound, double size)
    {
        var at = (int)(time * sampleRate);
        for (var i = 0; i < sound.Length && at + i < target.Length; i++)
            if (at + i >= 0) target[at + i] += (float)(sound[i] * size);
    }

    /// <summary>Speech-like sound: syllables of voiced vowels with moving formants and hissed consonants. Not words.</summary>
    public static void Speak(float[] target, int sampleRate, double from, double to, double spl, double pitch, double scale, Rng rng)
    {
        (double, double, double)[] vowels = [(730, 1090, 2440), (570, 840, 2410), (300, 870, 2240), (390, 1990, 2550), (270, 2290, 3010), (530, 1840, 2480), (490, 1350, 1690)];
        int first = (int)(from * sampleRate), count = Math.Min(target.Length, (int)(to * sampleRate)) - first;
        if (count < sampleRate / 4) return;
        var sound = new double[count];
        double phase = 0, before = 0, hissLow = 0;
        var state = new double[6];
        var (f1, f2, f3) = rng.Pick(vowels);
        for (var at = 0; at < count;)
        {
            var (g1, g2, g3) = rng.Pick(vowels);
            var consonant = rng.Chance(0.65) ? (int)(rng.Range(0.03, 0.09) * sampleRate) : 0;
            var vowel = (int)(rng.Range(0.09, 0.22) * sampleRate);
            var hiss = rng.Range(0.05, 0.3);
            var stress = rng.Range(0.5, 1);
            var melody = pitch * rng.Range(0.9, 1.15) * (1.1 - 0.2 * at / count);
            for (var i = 0; i < consonant + vowel && at < count; i++, at++)
            {
                var white = rng.Gauss();
                var high = white - hissLow;
                hissLow += 0.45 * high;
                if (i < consonant)
                {
                    sound[at] = hiss * stress * high * Math.Sin(Math.PI * i / consonant);
                    continue;
                }
                var x = (i - consonant) / (double)vowel;
                phase += melody * (1 + 0.05 * Math.Sin(6 * x)) / sampleRate;
                phase -= Math.Floor(phase);
                var flow = phase < 0.6 ? 0.5 - 0.5 * Math.Cos(2 * Math.PI * phase / 0.6) : 0;
                var pulse = flow - before + 0.002 * white;
                before = flow;
                var voice = Resonate(state, 0, f1 + (g1 - f1) * x, 80, pulse) + 0.6 * Resonate(state, 2, f2 + (g2 - f2) * x, 110, pulse) + 0.35 * Resonate(state, 4, f3 + (g3 - f3) * x, 170, pulse);
                sound[at] = 4 * stress * voice * Math.Sin(Math.PI * Math.Min(1, x * 1.02));
            }
            (f1, f2, f3) = (g1, g2, g3);
        }
        var rms = Math.Sqrt(sound.Average(x => x * x));
        var size = scale * Math.Pow(10, spl / 20) / rms;
        for (var i = 0; i < count; i++) if (first + i >= 0) target[first + i] += (float)(sound[i] * size);

        double Resonate(double[] s, int at, double hz, double width, double input)
        {
            var r = Math.Exp(-Math.PI * width / sampleRate);
            var y = 2 * r * Math.Cos(2 * Math.PI * hz / sampleRate) * s[at] - r * r * s[at + 1] + (1 - r) * input;
            (s[at], s[at + 1]) = (y, s[at]);
            return y;
        }
    }

    /// <summary>One bird call: a few short whistles gliding up or down.</summary>
    public static void Bird(float[] target, int sampleRate, double time, double spl, double scale, Rng rng)
    {
        var hz = rng.Range(2800, 5200);
        for (var note = rng.Int(2, 7); note > 0; note--)
        {
            var length = rng.Range(0.05, 0.16);
            var glide = rng.Range(-0.25, 0.25);
            var phase = 0.0;
            var size = scale * Math.Sqrt(2) * Math.Pow(10, (spl + rng.Range(-4, 0)) / 20);
            for (var i = 0; i < length * sampleRate; i++)
            {
                var x = i / (length * sampleRate);
                phase += 2 * Math.PI * hz * (1 + glide * x + 0.03 * Math.Sin(40 * x)) / sampleRate;
                var at = (int)(time * sampleRate) + i;
                if (at < target.Length) target[at] += (float)(size * Math.Sin(Math.PI * x) * Math.Sin(phase));
            }
            time += length + rng.Range(0.04, 0.2);
        }
    }

    /// <summary>What a room adds to sounds that are not steady: early reflections and a short tail.</summary>
    public static void Reflect(float[] sound, int sampleRate, Rng rng)
    {
        var echoes = Enumerable.Range(0, 9).Select(_ => rng.Range(0.004, 0.11)).Select(t => ((int)(t * sampleRate), (float)(rng.Pick(-1, 1) * 0.35 * Math.Exp(-t / 0.045)))).ToArray();
        for (var i = sound.Length - 1; i >= 0; i--)
        {
            var sum = sound[i];
            foreach (var (delay, size) in echoes) if (i >= delay) sum += size * sound[i - delay];
            sound[i] = sum;
        }
    }

    /// <summary>The limits of the microphone for sounds that were made in the time domain.</summary>
    public static void Limit(float[] sound, int sampleRate, double low, double high)
    {
        Second(sound, sampleRate, low, true);
        if (high >= sampleRate * 0.45) return;
        Second(sound, sampleRate, high, false);
        Second(sound, sampleRate, high, false);
    }

    private static void Second(float[] sound, int sampleRate, double hz, bool keepHigh)
    {
        var w = 2 * Math.PI * hz / sampleRate;
        double cos = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2), a0 = 1 + alpha;
        double b0 = (keepHigh ? 1 + cos : 1 - cos) / 2 / a0, b1 = (keepHigh ? -(1 + cos) : 1 - cos) / a0, a1 = -2 * cos / a0, a2 = (1 - alpha) / a0;
        double s1 = 0, s2 = 0;
        for (var i = 0; i < sound.Length; i++)
        {
            double x = sound[i], y = b0 * x + s1;
            s1 = b1 * x - a1 * y + s2;
            s2 = b0 * x - a2 * y;
            sound[i] = (float)y;
        }
    }

    /// <summary>Automatic gain: quick to turn down, slow to turn up again.</summary>
    public static void AutoGain(float[] sound, int sampleRate, double targetDbfs, double mostDb)
    {
        double power = 1e-9, gain = mostDb / 2;
        var fast = 1 - Math.Exp(-1 / (0.15 * sampleRate));
        for (var i = 0; i < sound.Length; i++)
        {
            power += fast * (sound[i] * (double)sound[i] - power);
            if (i % 48 == 0)
            {
                var wanted = Math.Clamp(targetDbfs - Hearing.Db(power * 2), 0, mostDb);
                gain += (wanted - gain) * (1 - Math.Exp(-48.0 / sampleRate / (wanted < gain ? 0.08 : 5)));
            }
            sound[i] *= (float)Math.Pow(10, gain / 20);
        }
    }

    /// <summary>Noise suppression as built into headsets and calls: every frequency that stays at its usual level is turned down.</summary>
    public static void Suppress(float[] sound, double mostDb)
    {
        const int size = 1024, hop = size / 2;
        var source = (float[])sound.Clone();
        Array.Clear(sound);
        var window = new float[size];
        for (var i = 0; i < size; i++) window[i] = (float)Math.Sin(Math.PI * (i + 0.5) / size);
        var level = new double[size / 2 + 1];
        var noise = new double[size / 2 + 1];
        var gain = new double[size / 2 + 1];
        Array.Fill(gain, 1);
        var least = Math.Pow(10, -mostDb / 20);
        float[] re = new float[size], im = new float[size];
        for (var start = -hop; start < source.Length; start += hop)
        {
            for (var i = 0; i < size; i++)
            {
                re[i] = start + i >= 0 && start + i < source.Length ? source[start + i] * window[i] : 0;
                im[i] = 0;
            }
            Fourier.Transform(re, im);
            for (var k = 0; k <= hop; k++)
            {
                var power = re[k] * (double)re[k] + im[k] * (double)im[k];
                level[k] = start < hop ? power : 0.8 * level[k] + 0.2 * power;
                noise[k] = start < hop ? power : level[k] < noise[k] ? 0.9 * noise[k] + 0.1 * level[k] : noise[k] * 1.003;
                var wanted = Math.Max(least, 1 - 1.6 * noise[k] / (level[k] + 1e-20));
                gain[k] += 0.4 * (wanted - gain[k]);
                re[k] *= (float)gain[k];
                im[k] *= (float)gain[k];
                if (k is 0 or hop) continue;
                re[size - k] = re[k];
                im[size - k] = -im[k];
            }
            // The transform has a fixed sign; reading the result backwards gives the inverse.
            Fourier.Transform(re, im);
            for (var i = 0; i < size; i++)
                if (start + i >= 0 && start + i < source.Length) sound[start + i] += re[(size - i) % size] * window[i] / size;
        }
    }
}
