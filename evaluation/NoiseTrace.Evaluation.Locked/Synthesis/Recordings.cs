namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>
/// Tools for cases that are made from real recordings (see Cases/RecordedCases.cs): bring a recording to the right length, make
/// it harder, combine it with other sounds. Nothing here changes the array that is passed in.
/// </summary>
internal static class Recordings
{
    /// <summary>A recording from the library at <see cref="Rate.Audio"/>.</summary>
    public static float[] Load(RealAudioLibrary library, string id)
    {
        var (samples, rate) = library.Load(id);
        return Resampler.Convert(samples, rate / (double)Rate.Audio);
    }

    /// <summary>
    /// Brings a steady recording to a length: cuts it, or joins pieces from random places with cross-fades, so that no loop with a
    /// rhythm of its own arises.
    /// </summary>
    public static float[] Stretch(float[] x, double seconds, Rand r, double fade = 0.4)
    {
        var length = (int)(seconds * Rate.Audio);
        if (x.Length >= length)
        {
            var from = (int)(r.Next() * (x.Length - length));
            return x[from..(from + length)];
        }
        var overlap = Math.Min((int)(fade * Rate.Audio), x.Length / 4);
        var y = new float[length];
        x.AsSpan(0, Math.Min(x.Length, length)).CopyTo(y);
        for (var end = x.Length; end < length;)
        {
            var piece = (int)(x.Length * r.In(0.5, 1));
            var from = (int)(r.Next() * (x.Length - piece));
            var start = end - overlap;
            for (var i = 0; i < piece && start + i < length; i++)
            {
                // Equal power, because the two sides of a joint have nothing in common.
                var g = i < overlap ? Math.Sin(Math.PI / 2 * i / overlap) : 1;
                y[start + i] = (float)(y[start + i] * (i < overlap ? Math.Cos(Math.PI / 2 * i / overlap) : 0) + g * x[from + i]);
            }
            end = start + piece;
        }
        return y;
    }

    /// <summary>
    /// The same sound from farther away: the room answers, the high frequencies get weaker and the level falls. The noise of the
    /// original microphone moves away too, so a new microphone has to be added with <see cref="Record"/>.
    /// </summary>
    public static float[] MoveAway(float[] x, Room room, double metres, double levelDb, Rand r)
    {
        var y = Fft.Convolve(x, room.Response(r, new Place(metres)));
        var rms = Buffers.Rms(y);
        if (rms > 1e-12) Buffers.Scale(y, Buffers.Rms(x) / rms * Math.Pow(10, levelDb / 20));
        return y;
    }

    /// <summary>
    /// A steady recording of something that turns, played faster and slower: pitch and level follow the speed as they do with a
    /// real rotor.
    /// </summary>
    /// <param name="speed">Speed at a tick against that of the recording.</param>
    /// <param name="power">Level grows with 10 × this × log10 of the speed.</param>
    public static float[] Turn(float[] x, Ctx c, Func<int, double> speed, double power)
    {
        const int phases = 256, zeros = 14;
        double top = 0.1, way = 0;
        for (var tick = 0; tick <= c.Ticks; tick++) { top = Math.Max(top, speed(tick)); way += speed(tick); }
        x = Stretch(x, way / Rate.Control + 0.5, c.R);
        // Played faster, the upper end of the recording would pass half the sampling rate and be mirrored there.
        var cut = 0.95 / Math.Max(1, top);
        var half = (int)Math.Ceiling(zeros / cut);
        var table = new float[phases + 1][];
        for (var p = 0; p <= phases; p++)
        {
            table[p] = new float[2 * half];
            for (var i = 0; i < 2 * half; i++)
            {
                var t = i - half + 1 - p / (double)phases;
                var a = Math.PI * t * cut;
                var w = Math.Abs(t) >= half ? 0 : 0.5 + 0.5 * Math.Cos(Math.PI * t / half);
                table[p][i] = (float)(w * cut * (Math.Abs(a) < 1e-9 ? 1 : Math.Sin(a) / a));
            }
        }
        var y = c.Silence();
        var at = (double)half;
        for (var n = 0; n < y.Length; n++)
        {
            var tick = n / Rate.SamplesPerTick;
            var s = speed(tick) + (speed(tick + 1) - speed(tick)) * (n % Rate.SamplesPerTick) / Rate.SamplesPerTick;
            if (s < 0.02) continue;
            var whole = (int)at;
            if (whole + half >= x.Length) break;
            var row = table[(int)((at - whole) * phases + 0.5)];
            var sum = 0f;
            var from = x.AsSpan(whole - half + 1, row.Length);
            for (var i = 0; i < row.Length; i++) sum += row[i] * from[i];
            y[n] = (float)(sum * Math.Pow(s, power / 2));
            at += s;
        }
        return y;
    }

    /// <summary>
    /// Joins stretches of one recording. Every joint fades from what followed in the recording before to what came before the next
    /// stretch, so that a second of the result always is the second of the recording it is said to be.
    /// </summary>
    public static float[] Splice(float[] x, IReadOnlyList<(double From, double To)> cuts, double fade = 0.3)
    {
        var y = new float[(int)Math.Round(cuts.Sum(c => c.To - c.From) * Rate.Audio)];
        var half = (int)(fade / 2 * Rate.Audio);
        var start = 0;
        for (var k = 0; k < cuts.Count; k++)
        {
            var from = (int)(cuts[k].From * Rate.Audio);
            var length = (int)Math.Round((cuts[k].To - cuts[k].From) * Rate.Audio);
            for (var i = -half; i < length + half; i++)
            {
                if (start + i < 0 || start + i >= y.Length || from + i < 0 || from + i >= x.Length) continue;
                double g = 1;
                if (i < half && k > 0) g = Math.Sin(Math.PI / 2 * (i + half) / (2 * half));
                if (i >= length - half && k < cuts.Count - 1) g *= Math.Cos(Math.PI / 2 * (i - length + half) / (2 * half));
                y[start + i] += (float)(g * x[from + i]);
            }
            start += length;
        }
        return y;
    }

    /// <summary>Plays a recording from its start at each of the given times, for the given number of seconds at most.</summary>
    public static float[] Events(Ctx c, float[] x, double seconds, params double[] times)
    {
        var y = c.Silence();
        var length = Math.Min(x.Length, (int)(seconds * Rate.Audio));
        const int fade = Rate.Audio / 20;
        foreach (var t in times)
        {
            var start = (int)(t * Rate.Audio);
            for (var i = 0; i < length && start + i < y.Length; i++)
                y[start + i] += x[i] * Math.Min(1, Math.Min(i, length - i) / (float)fade);
        }
        return y;
    }

    /// <summary>Takes the rumble of a street or a building out of a recording of something that has no low frequencies itself.</summary>
    public static float[] WithoutRumble(float[] x, double hz)
    {
        var y = (float[])x.Clone();
        for (var k = 0; k < 3; k++) Biquad.HighPass(hz).Run(y);
        return y;
    }

    /// <summary>Lets the level follow a quantity of an invented PC, for hybrid cases.</summary>
    public static float[] Follow(float[] x, Func<int, double> level)
    {
        var y = (float[])x.Clone();
        Tones.Shape(y, level);
        return y;
    }

    /// <summary>Adds a second sound so that it lies the given number of decibels (A-weighted) above or below the first.</summary>
    public static float[] Mix(float[] main, float[] other, double relativeDb)
    {
        double Level(float[] v) { var b = Loudness.Blocks(v, 1); Array.Sort(b); return b[b.Length / 2]; }
        var y = (float[])main.Clone();
        Buffers.AddTo(y, other, Math.Pow(10, (Level(main) + relativeDb - Level(other)) / 20));
        return y;
    }

    /// <summary>Plays samples (full scale = 1) at a level in dB(A) into a microphone of the library.</summary>
    public static float[] Record(float[] x, double dba, Microphone microphone, Rand r, double mainsHz = 50)
    {
        var pascal = (float[])x.Clone();
        Loudness.SetLevel(pascal, dba);
        return microphone.Capture(pascal, r, mainsHz);
    }

    /// <summary>Through an Opus connection and back.</summary>
    public static float[] Compress(float[] x, int kbps) => Opus.Pass(x, Rate.Audio, kbps);
}

/// <summary>The recordings that these cases may use: only those the catalogue has locked.</summary>
internal sealed class Material(RealAudioLibrary library)
{
    public bool Has(string id) => library.Get(id) is not null;

    public RealAudioEntry Entry(string id)
    {
        var e = library.Get(id) ?? throw new FileNotFoundException(id);
        return e.Split == "locked" ? e : throw new InvalidOperationException($"{id} is not a locked recording");
    }

    /// <summary>Loads a part of a recording at <see cref="Rate.Audio"/> as soon as it is needed.</summary>
    public Func<float[]> Cut(string id, double from = 0, double until = double.MaxValue) => () =>
    {
        Entry(id);
        var (samples, rate) = library.Load(id);
        var a = Math.Min(samples.Length, (int)(from * rate));
        var b = (int)Math.Min(samples.Length, until * rate);
        return Resampler.Convert(samples[a..b], rate / (double)Rate.Audio);
    };
}