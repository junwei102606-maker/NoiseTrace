using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>The room and the people in it. Nothing here comes from the PC, except what its loudspeakers play.</summary>
internal static class Around
{
    private const double Pa = 2e-5;

#if OLDER
    public const string Environment = "environment", Idle = "idle", Active = "active", Recovery = "recovery";
#else
    public const string Environment = SessionConditions.Environment, Idle = SessionConditions.Idle, Active = SessionConditions.Active, Recovery = SessionConditions.Recovery;
#endif

    public static void Room(Scene s, double levelA, Rng r)
    {
        var shape = Shape.Of(levelA, (20, 32), (63, 22), (125, 14), (250, 8), (500, 4), (1000, 0), (2000, -3), (4000, -6), (8000, -8), (16000, -11)).Rough(1.4, r);
        s.Layers.Add(new NoiseLayer { Name = "room", Place = Place.Room, Trait = SoundCharacter.Airflow, Shape = shape, Db = Curve.Wander(s.N, 0.5, 9, r) });
    }

    /// <summary>Mains hum, harmless or not: multiples of the mains frequency, the second one strongest.</summary>
    public static void Hum(Scene s, double audibility, double mains, Rng r, bool target = false, Place place = Place.Room, float[]? drive = null, double rangeDb = 25, params double[] orders)
    {
        if (orders.Length == 0) orders = [1, 2, 3, 4, 6];
        foreach (var k in orders)
        {
            var below = k == 2 ? 0 : k == 1 ? 2 : 1.2 * k;
            var level = s.ToneLevel(mains * k, audibility - below - (target ? 0 : r.Range(0, 2)), drive, place, !target);
            s.Layers.Add(new ToneLayer
            {
                Name = $"hum {mains * k:0}", Target = target, Place = place, Trait = SoundCharacter.Hum, Hz = Curve.Flat(s.N, mains * k), JitterCents = 0.25, JitterSeconds = 4, WobbleDb = 0.25, Seed = r.Next(),
                Db = drive is null ? Curve.Flat(s.N, level) : Curve.Map(drive, d => d < 0.02 ? -120 : level + rangeDb * (Math.Min(1, d) - 1)),
            });
        }
    }

    /// <summary>A faint steady tone, as inputs and small power converters have it.</summary>
    public static void Faint(Scene s, double hz, double audibility, Rng r, Place place = Place.Pc, float[]? drive = null, double rangeDb = 12)
    {
        var level = s.ToneLevel(hz, audibility, drive, place, true);
        s.Layers.Add(new ToneLayer
        {
            Name = $"faint {hz:0}", Place = place, Trait = hz > 1000 ? SoundCharacter.HighTone : SoundCharacter.LowTone, Hz = Curve.Flat(s.N, hz), JitterCents = 0.6, JitterSeconds = 2, WobbleDb = 0.5, Seed = r.Next(),
            Db = drive is null ? Curve.Flat(s.N, level) : Curve.Map(drive, d => d < 0.02 ? -120 : level + rangeDb * (Math.Min(1, d) - 1)),
        });
    }

    private static void Noise(Scene s, string name, Shape shape, float[] db, bool target = false, SoundCharacter trait = SoundCharacter.Airflow) =>
        s.Layers.Add(new NoiseLayer { Name = name, Target = target, Place = Place.Room, Trait = trait, Shape = shape, Db = db });

    /// <summary>Keys in words with pauses; every key goes down and comes up again. Level: exposure level of one stroke, dB.</summary>
    public static void Typing(Scene s, double level, Rng r, params (double Start, double End)[] spans)
    {
        var down = new Grain(3200, 2.2, 0, (r.Around(420, 0.2), 6, -4), (r.Around(1500, 0.2), 3, -6));
        var up = new Grain(4200, 1.2, 0, (r.Around(800, 0.2), 4, -7));
        List<(double, double)> a = [], b = [];
        foreach (var (start, end) in spans)
            for (var t = start + r.Range(0, 1.5); t < end;)
            {
                var word = r.Below(8) + 2;
                for (var i = 0; i < word && t < end; i++)
                {
                    a.Add((t, level + 2.2 * r.Gauss()));
                    b.Add((t + r.Range(0.06, 0.12), level - 7 + 2 * r.Gauss()));
                    t += r.Range(0.09, 0.26);
                }
                t += r.Chance(0.2) ? r.Range(1.2, 5) : r.Range(0.15, 0.6);
            }
        s.Layers.Add(new ClickLayer { Name = "typing", Place = Place.Room, Trait = SoundCharacter.IrregularClicks, Grain = down, Events = a, Seed = r.Next() });
        s.Layers.Add(new ClickLayer { Name = "typing up", Place = Place.Room, Trait = SoundCharacter.IrregularClicks, Grain = up, Events = b, Seed = r.Next() });
    }

    public static void Mouse(Scene s, double level, double perMinute, Rng r)
    {
        var g = new Grain(5200, 0.8, 0, (r.Around(2100, 0.2), 2, -3));
        var events = new List<(double, double)>();
        for (var t = -Math.Log(1 - r.Unit()) * 60 / perMinute; t < s.Seconds; t += 0.25 - Math.Log(1 - r.Unit()) * 60 / perMinute)
        {
            events.Add((t, level + 1.5 * r.Gauss()));
            events.Add((t + r.Range(0.07, 0.13), level - 3 + 1.5 * r.Gauss()));
        }
        s.Layers.Add(new ClickLayer { Name = "mouse", Place = Place.Room, Trait = SoundCharacter.IrregularClicks, Grain = g, Events = events, Seed = r.Next() });
    }

    /// <summary>A chair, a cup, a step: single dull sounds.</summary>
    public static void Thumps(Scene s, double level, int count, Rng r)
    {
        var g = new Grain(260, 25, 0, (r.Around(95, 0.3), 45, 0), (r.Around(190, 0.3), 30, -4));
        s.Layers.Add(new ClickLayer
        {
            Name = "thumps", Place = Place.Room, Trait = SoundCharacter.IrregularClicks, Grain = g, Seed = r.Next(),
            Events = [.. Enumerable.Range(0, count).Select(_ => (r.Range(1, s.Seconds - 1), level + 4 * r.Gauss()))],
        });
    }

    /// <summary>Passing cars: slow swells of low noise.</summary>
    public static void Cars(Scene s, double levelA, double perMinute, Rng r)
    {
        var db = Curve.Flat(s.N, -60);
        for (var t = r.Range(0, 60 / perMinute); t < s.Seconds + 5; t += -Math.Log(1 - r.Unit()) * 60 / perMinute + 2)
        {
            double width = r.Range(1.6, 3.8), high = 4 * r.Gauss() - 2;
            for (var i = 0; i < s.N; i++)
            {
                var d = (i / Curve.Rate - t) / width;
                db[i] = (float)Math.Max(db[i], high - 10 * Math.Log10(1 + d * d * d * d * 1.5 + d * d));
            }
        }
        Noise(s, "cars", Shape.Of(levelA, (20, 14), (50, 16), (100, 10), (300, 3), (1000, 0), (2500, -9), (6000, -24), (15000, -45)).Rough(1, r), db, trait: SoundCharacter.Varying);
    }

    public static void Rain(Scene s, double levelA, Rng r) =>
        Noise(s, "rain", Shape.Of(levelA, (20, 0), (200, -4), (1000, -2), (3000, 0), (7000, -1), (14000, -6), (20000, -12)).Rough(1, r), Curve.Wander(s.N, 1.2, 14, r));

    /// <summary>A machine in the room that blows air: conditioner, purifier, hood.</summary>
    public static void Blower(Scene s, double levelA, float[] drive, Rng r, bool target, double toneHz = 0, double toneDb = 0)
    {
        Noise(s, "blower", Shape.Of(levelA, (20, 8), (100, 10), (300, 6), (900, 1), (2500, -7), (7000, -20), (16000, -36)).Rough(1.6, r), Curve.Map(drive, d => d < 0.01 ? -120 : 20 * Math.Log10(d)), target);
        if (toneHz <= 0) return;
        foreach (var (k, below) in new[] { (1.0, 0.0), (2.0, 3.0), (3.0, 6.0) })
        {
            var level = s.ToneLevel(toneHz * k, toneDb - below, drive, Place.Room);
            s.Layers.Add(new ToneLayer { Name = $"blower {k}", Target = target, Place = Place.Room, Trait = toneHz * k > 1000 ? SoundCharacter.HighTone : SoundCharacter.LowTone, Hz = Curve.Map(drive, d => toneHz * k * (0.4 + 0.6 * d)), Db = Curve.Map(drive, d => d < 0.05 ? -120 : level + 40 * Math.Log10(d)), JitterCents = 2, Seed = r.Next() });
        }
    }

    public static void Birds(Scene s, double level, Rng r) => s.Layers.Add(new WaveLayer
    {
        Name = "birds", Place = Place.Room, Trait = SoundCharacter.Varying, Make = Fixed(r, (rate, q) =>
        {
            var x = new float[(int)(s.Seconds * rate)];
            for (var t = q.Range(0, 5); t < s.Seconds; t += q.Range(0.8, 9))
            {
                double hz = q.Range(2600, 5200), a = Pa * 1.41 * Math.Pow(10, (level + 4 * q.Gauss()) / 20), turns = q.Range(1, 5), sweep = q.Range(0.05, 0.25);
                var calls = q.Below(6) + 1;
                for (var c = 0; c < calls; c++)
                {
                    int start = (int)((t + c * 0.16) * rate), n = (int)(q.Range(0.05, 0.12) * rate);
                    double phase = 0;
                    for (var i = 0; i < n && start + i < x.Length; i++)
                    {
                        var u = i / (double)n;
                        phase += 2 * Math.PI * hz * (1 + sweep * Math.Sin(turns * 3.14 * u)) / rate;
                        x[start + i] += (float)(a * Math.Sin(3.1416 * u) * Math.Sin(phase));
                    }
                }
            }
            return x;
        }),
    });

    /// <summary>Freezes the random numbers, so that the same scene sounds the same every time it is rendered.</summary>
    private static Func<int, float[]> Fixed(Rng r, Func<int, Rng, float[]> make)
    {
        var seed = r.Next();
        return rate => make(rate, new Rng(seed));
    }

    /// <summary>
    /// Somebody talking, made of glottal pulses and noise through moving formants. No language, but the rhythm, pitch and pauses of one.
    /// Level: average while talking, dB SPL.
    /// </summary>
    public static void Voice(Scene s, double level, bool high, Rng r, bool target = false, float[]? gate = null, params (double Start, double End)[] spans)
    {
        if (spans.Length == 0) spans = [(0.5, s.Seconds)];
        s.Layers.Add(new WaveLayer { Name = "voice", Target = target, Place = Place.Room, Trait = SoundCharacter.Varying, Db = gate is null ? null : Curve.Map(gate, g => g > 0.05 ? 0 : -60), Make = Fixed(r, (rate, q) => Speech(s.Seconds, rate, level, high, q, spans)) });
    }

    private static readonly (double A, double B, double C)[] Vowels = [(730, 1090, 2440), (530, 1840, 2480), (270, 2290, 3010), (570, 840, 2410), (300, 870, 2240), (490, 1350, 1690), (640, 1190, 2390)];

    private static float[] Speech(double seconds, int rate, double level, bool high, Rng q, (double Start, double End)[] spans)
    {
        var x = new float[(int)(seconds * rate)];
        double pitch = high ? q.Range(180, 230) : q.Range(95, 130), scale = high ? 1.15 : 1;
        var state = new double[4, 2];
        foreach (var (start, end) in spans)
            for (var t = start; t < end;)
            {
                // One breath: a falling melody over some syllables, then a pause.
                double breath = q.Range(1.1, 3.4), begin = t;
                var from = _vowel(q);
                while (t < Math.Min(begin + breath, end))
                {
                    var to = _vowel(q);
                    double consonant = q.Range(0.03, 0.09), vowel = q.Range(0.09, 0.22), stress = q.Range(0.55, 1.1);
                    var hiss = q.Chance(0.45);
                    int a = (int)(t * rate), n = (int)((consonant + vowel) * rate), nc = (int)(consonant * rate);
                    double phase = 0, low = 0;
                    var coefficients = new (double B, double A1, double A2)[4];
                    for (var i = 0; i < n && a + i < x.Length; i++)
                    {
                        var u = i / (double)n;
                        if (i % 128 == 0)
                        {
                            var m = Math.Min(1, u * 2.2);
                            double[] f = [from.A + (to.A - from.A) * m, from.B + (to.B - from.B) * m, from.C + (to.C - from.C) * m, 3500];
                            for (var k = 0; k < 4; k++)
                            {
                                double w = 2 * Math.PI * Math.Min(f[k] * scale, rate * 0.45) / rate, rr = Math.Exp(-Math.PI * (60 + 45 * k) / rate);
                                coefficients[k] = (1 - rr, -2 * rr * Math.Cos(w), rr * rr);
                            }
                        }
                        double e;
                        if (i < nc) e = hiss ? 0.5 * q.Gauss() * Math.Sin(3.14 * i / nc) : 0;
                        else
                        {
                            var hz = pitch * (1.12 - 0.22 * (t - begin) / breath) * (1 + 0.05 * stress * Math.Sin(3.14 * u));
                            phase += hz / rate;
                            if (phase >= 1) phase -= 1;
                            var g = phase < 0.42 ? Math.Sin(3.1416 * phase / 0.42) : phase < 0.56 ? -2.2 * (1 - (phase - 0.42) / 0.14) : 0;
                            low += (g - low) * 0.5;
                            e = (low + 0.04 * q.Gauss()) * stress * Math.Sin(3.1416 * Math.Pow((i - nc) / (double)(n - nc), 0.6));
                        }
                        double y = 0;
                        for (var k = 0; k < 4; k++)
                        {
                            var (b, a1, a2) = coefficients[k];
                            var v = b * e - a1 * state[k, 0] - a2 * state[k, 1];
                            state[k, 1] = state[k, 0]; state[k, 0] = v;
                            y += v * (k switch { 0 => 1, 1 => -0.6, 2 => 0.35, _ => 0.2 });
                        }
                        x[a + i] += (float)(y + (i < nc && hiss ? 0.03 * e : 0));
                    }
                    from = to;
                    t += consonant + vowel;
                }
                t += q.Range(0.25, 1.3);
            }
        Biquad.HighPass(high ? 140 : 80, rate).Run(x);
        return Scale(x, level, 0.5);

        static (double A, double B, double C) _vowel(Rng q) => Vowels[q.Below(Vowels.Length)];
    }

    /// <summary>Brings the louder part of a waveform to a level in dB SPL.</summary>
    public static float[] Scale(float[] x, double level, double share = 1)
    {
        const int block = 2048;
        var powers = Enumerable.Range(0, x.Length / block).Select(i => (double)Vec.SumOfSquares(x.AsSpan(i * block, block)) / block).OrderDescending().ToArray();
        var kept = powers.Take(Math.Max(1, (int)(powers.Length * share))).Where(p => p > 0).DefaultIfEmpty(1).Average();
        Vec.Multiply(x, (float)(Pa * Math.Pow(10, level / 20) / Math.Sqrt(kept)), x);
        return x;
    }

    /// <summary>Bass, chords, a tune and a drum. The key, the speed and the sounds are different every time.</summary>
    public static void Music(Scene s, double level, Rng r, bool target = false, float[]? gate = null, Place place = Place.Room) => s.Layers.Add(new WaveLayer
    {
        Name = "music", Target = target, Place = place, Trait = SoundCharacter.Varying, Db = gate is null ? null : Curve.Map(gate, g => g > 0.02 ? 20 * Math.Log10(Math.Min(1, g)) : -70), Make = Fixed(r, (rate, q) =>
        {
            var x = new float[(int)(s.Seconds * rate)];
            double beat = 60 / q.Range(76, 132), key = 55 * Math.Pow(2, q.Below(12) / 12.0);
            int[] minor = [0, 2, 3, 5, 7, 8, 10], roots = [0, 5, 3, 4, 0, 2, 3, 6];
            double Note(int degree) => key * Math.Pow(2, (minor[(degree % 7 + 7) % 7] + 12 * Math.Floor(degree / 7.0)) / 12);
            void Tone(double t, double hz, double decay, double a, int harmonics, double slope)
            {
                for (var h = 1; h <= harmonics && hz * h < rate * 0.42; h++)
                {
                    int start = (int)(t * rate), n = Math.Min((int)(decay * 3.5 * rate), x.Length - start);
                    if (n <= 0) return;
                    double w = 2 * Math.PI * hz * h * (1 + 0.0006 * q.Gauss()) / rate, amp = a / Math.Pow(h, slope), keep = Math.Exp(-h / (decay * rate * 1.2));
                    var (ds, dc) = Math.SinCos(w);
                    double sn = 0, cs = 1;
                    for (var i = 0; i < n; i++)
                    {
                        x[start + i] += (float)(amp * sn * Math.Min(1, i / (0.004 * rate)));
                        (sn, cs) = (sn * dc + cs * ds, cs * dc - sn * ds);
                        amp *= keep;
                    }
                }
            }
            var tune = 7;
            for (var b = 0; b * beat < s.Seconds; b++)
            {
                var root = roots[b / 4 % roots.Length];
                var t = b * beat;
                if (b % 4 == 0) foreach (var d in new[] { 7, 9, 11 }) Tone(t, Note(root + d), beat * 2.2, 0.16, 5, 1.2);
                if (b % 2 == 0 || q.Chance(0.4)) Tone(t, Note(root), beat * 0.7, 0.4, 4, 1.4);
                for (var k = 0; k < 2; k++)
                    if (q.Chance(0.55)) { tune = Math.Clamp(tune + q.Below(5) - 2, 4, 14); Tone(t + k * beat / 2, 2 * Note(tune), beat * q.Range(0.4, 1.1), 0.2, 6, 1.1); }
                int drum = (int)(t * rate), m = (int)(0.12 * rate);
                for (var i = 0; i < m && drum + i < x.Length; i++) x[drum + i] += (float)(b % 2 == 0 ? 0.7 * Math.Exp(-i / (0.05 * rate)) * Math.Sin(2 * Math.PI * (52 * i / (double)rate + 6 * (1 - Math.Exp(-i / (0.012 * rate))))) : 0.22 * q.Gauss() * Math.Exp(-i / (0.03 * rate)));
            }
            return Scale(x, level);
        }),
    });

    /// <summary>What a game plays: shots, blasts, steps, an engine that revs, and a pad of music. Its level follows the playback curve.</summary>
    public static void GameSound(Scene s, double level, float[] playback, Rng r, bool target)
    {
        s.Layers.Add(new WaveLayer
        {
            Name = "game sound", Target = target, Place = Place.Room, Trait = SoundCharacter.Varying, Db = Curve.Map(playback, p => p < 2 ? -90 : 26 * Math.Log10(p / 40)), Make = Fixed(r, (rate, q) =>
            {
                var x = new float[(int)(s.Seconds * rate)];
                double phase = 0, engine = 90, goal = 90, pad = q.Range(130, 220);
                double lp = 0;
                for (var i = 0; i < x.Length; i++)
                {
                    if (i % (rate * 2) == 0) goal = q.Range(55, 210);
                    engine += (goal - engine) / (0.8 * rate);
                    phase += engine / rate;
                    if (phase > 1) phase -= 1;
                    var t = i / (double)rate;
                    lp += (q.Gauss() - lp) * 0.02;
                    x[i] = (float)(0.10 * (phase - 0.5) + 0.35 * lp + 0.03 * (Math.Sin(2 * Math.PI * pad * t) + Math.Sin(2 * Math.PI * pad * 1.498 * t) + Math.Sin(2 * Math.PI * pad * 2.378 * t)));
                }
                for (var t = q.Range(0, 2); t < s.Seconds; t += q.Chance(0.6) ? q.Range(0.08, 0.2) : q.Range(0.8, 5))
                {
                    double a = q.Range(0.2, 1), tau = q.Range(0.02, 0.18), low = 0, k = q.Range(0.08, 0.5);
                    int start = (int)(t * rate), n = Math.Min((int)(5 * tau * rate), x.Length - start);
                    for (var i = 0; i < n; i++) { low += (q.Gauss() - low) * k; x[start + i] += (float)(a * low * Math.Exp(-i / (tau * rate))); }
                }
                return Scale(x, level, 0.7);
            }),
        });
    }

    /// <summary>
    /// The steps of the validation centre: a first stretch with the microphone a few metres away, idle, then active and recovery by turns.
    /// The script needs one entry per step.
    /// </summary>
    public static void Steps(Scene s, Pc pc, double far, Rng r)
    {
        var first = pc.Steps[0].End;
        s.Distance = Curve.Map(Curve.Gate(s.N, 1.6, (-10, first)), g => far * g);
        s.GuidedTestId = "real-noise";
        for (var i = 0; i < pc.Steps.Count; i++)
        {
            var (_, start, end) = pc.Steps[i];
            var (condition, label) = i == 0 ? (Environment, "Room") : i == 1 ? (Idle, "Idle") : i % 2 == 0 ? (Active, "Active") : (Recovery, "Idle again");
            s.Segment(condition, start + (i == 0 ? 0.5 : 2), end - (i == 0 ? 3 : 0.5), label);
        }
        // Somebody carries the microphone back.
        var grain = new Grain(420, 14, 0, (r.Around(150, 0.2), 25, -2));
        s.Layers.Add(new ClickLayer { Name = "handling", Place = Place.Room, Trait = SoundCharacter.IrregularClicks, Grain = grain, Seed = r.Next(), Events = [.. Enumerable.Range(0, 7).Select(_ => (first + r.Range(-2.2, 1.2), r.Range(36, 46)))] });
    }

    /// <summary>A guided comparison of two conditions, one segment per step of the script.</summary>
    public static void Compare(Scene s, Pc pc, string id, Func<int, string, (string Condition, string Label)> name, double settle = 2)
    {
        s.GuidedTestId = id;
        for (var i = 0; i < pc.Steps.Count; i++)
        {
            var (step, start, end) = pc.Steps[i];
            var (condition, label) = name(i, step);
            s.Segment(condition, start + (i == 0 ? 0.5 : settle), end - 0.4, label);
        }
    }
}
