namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>Sounds that belong to no reading: hum, loose parts and everything outside the PC.</summary>
internal static class RoomSounds
{
    /// <summary>1 between the given times, with short ramps.</summary>
    public static Func<int, double> During(params (double From, double Until)[] spans) => During(0.08, spans);

    public static Func<int, double> During(double ramp, params (double From, double Until)[] spans) => tick =>
    {
        var t = tick / (double)Rate.Control;
        var level = 0.0;
        foreach (var (from, until) in spans) level = Math.Max(level, Math.Clamp(Math.Min((t - from) / ramp, (until - t) / ramp), 0, 1));
        return level;
    };

    public static Func<int, double> Always { get; } = _ => 1;

    /// <summary>Hum of a transformer, a loudspeaker or a lamp. The mains frequency drifts by some hundredths of a hertz.</summary>
    /// <param name="partials">Strength of the multiples of the mains frequency, starting with the mains frequency itself.</param>
    /// <param name="buzz">Share of the sharp buzzing above 1 kHz that repeats twice per mains period.</param>
    public static float[] Hum(Ctx c, double[] partials, double buzz, Func<int, double> level)
    {
        var x = c.Silence();
        var drift = c.R.Wander(c.Ticks + 2, Rate.Control, 25);
        double Hz(int i) => c.MainsHz + 0.02 * drift[Math.Min(i, c.Ticks)];
        Tones.Series(x, c.R, Hz, level, partials);
        if (buzz > 0) Buffers.AddTo(x, Buzz(c, Hz, level, 1), buzz);
        return x;
    }

    /// <summary>Sharp pulses twice per mains period, as from dimmers, cheap lamp drivers and loose laminations.</summary>
    private static float[] Buzz(Ctx c, Func<int, double> hz, Func<int, double> level, double bright)
    {
        var r = c.R;
        var hits = c.Silence();
        var phase = 0.0;
        for (var t = 0.01; t < c.Pc.Seconds;)
        {
            var tick = (int)(t * Rate.Control);
            var half = 0.5 / hz(tick);
            var l = level(tick);
            if (l > 0) Buffers.AddPulse(hits, t * Rate.Audio, l * (1 + 0.03 * r.Normal()) * ((int)phase % 2 == 0 ? 1 : 0.88));
            phase++;
            t += half;
        }
        var x = Buffers.Resonate(hits, (r.In(1300, 1900) * bright, 4, 0), (r.In(2700, 3800) * bright, 6, -4), (r.In(5200, 7600) * bright, 8, -8));
        var rms = Buffers.Rms(x);
        if (rms > 1e-12) Buffers.Scale(x, 1 / rms);
        return x;
    }

    /// <summary>Lamp driver: buzz at twice the mains frequency with energy far up, plus a faint converter tone.</summary>
    public static float[] Lamp(Ctx c, double toneHz, Func<int, double> level)
    {
        var x = Buzz(c, _ => c.MainsHz, level, 1.5);
        if (toneHz > 0) Tones.Line(x, c.R, c.Ticks, _ => toneHz, i => 0.9 * level(i), 0.0015);
        return x;
    }

    /// <summary>
    /// A loose panel or grille. It only rattles while the vibration of a rotor is near its resonance, and hits irregularly on
    /// that vibration.
    /// </summary>
    public static float[] LoosePanel(Ctx c, Track rpm, double orders, double resonanceHz, double width)
    {
        var r = c.R;
        var hits = c.Silence();
        var mood = r.Wander(c.Ticks + 2, Rate.Control, 1.2);
        for (var t = 0.01; t < c.Pc.Seconds;)
        {
            var tick = (int)(t * Rate.Control);
            var f = rpm.Tick(tick) / 60 * orders;
            if (f < 5) { t += 0.02; continue; }
            var near = Math.Exp(-Math.Pow((f - resonanceHz) / (width * resonanceHz), 2));
            var h = near * Math.Max(0, 1 + 0.5 * mood[tick]) * Math.Max(0, 0.7 + 0.5 * r.Normal());
            if (h > 0.02) Buffers.AddPulse(hits, t * Rate.Audio, h);
            t += 1 / f * (1 + 0.04 * r.Normal());
        }
        return Buffers.Resonate(hits, (resonanceHz, 7, 3), (r.In(620, 900), 6, 0), (r.In(1500, 2300), 7, -3), (r.In(3200, 4500), 8, -8));
    }

    /// <summary>Single knocks and creaks at given times or at random.</summary>
    public static float[] Knocks(Ctx c, double perMinute, double hz, Func<int, double> level)
    {
        var r = c.R;
        var hits = c.Silence();
        for (var t = r.Wait(perMinute / 60); t < c.Pc.Seconds; t += 0.05 + r.Wait(perMinute / 60))
        {
            var h = level((int)(t * Rate.Control)) * r.In(0.35, 1);
            if (h <= 0) continue;
            Buffers.AddPulse(hits, t * Rate.Audio, h);
            if (r.Chance(0.5)) Buffers.AddPulse(hits, (t + r.In(0.02, 0.12)) * Rate.Audio, h * r.In(0.2, 0.8));
        }
        return Buffers.Resonate(hits, (hz, 5, 0), (hz * 2.3, 6, -4), (hz * 5.1, 6, -10));
    }

    /// <summary>Air bubbles in a water loop.</summary>
    public static float[] Gurgle(Ctx c, double perSecond, Func<int, double> level)
    {
        var r = c.R;
        var x = c.Silence();
        for (var t = r.Wait(perSecond); t < c.Pc.Seconds - 0.2; t += r.Wait(perSecond))
        {
            var a = level((int)(t * Rate.Control)) * r.In(0.2, 1);
            if (a <= 0) continue;
            // A bubble rings with a rising pitch while it reaches the surface.
            var hz = r.In(350, 1500);
            var tau = r.In(0.006, 0.03);
            var start = (int)(t * Rate.Audio);
            var phase = 0.0;
            for (var i = 0; i < 6 * tau * Rate.Audio && start + i < x.Length; i++)
            {
                var s = i / (double)Rate.Audio;
                phase += 2 * Math.PI * hz * (1 + 3 * s) / Rate.Audio;
                x[start + i] += (float)(a * Math.Exp(-s / tau) * Math.Min(1, s / 0.0012) * Math.Sin(phase));
            }
        }
        return x;
    }

    /// <summary>Compressor of a refrigerator or an air conditioner: motor just below the synchronous speed, hum, start and stop.</summary>
    public static float[] Compressor(Ctx c, double slip, params (double From, double Until)[] spans)
    {
        var r = c.R;
        var level = During(0.5, spans);
        var x = c.Silence();
        var shaft = c.MainsHz * slip;
        Tones.Series(x, r, _ => shaft, level, [0.8, 0.5, 0.25, 0.3, 0.12, 0.15, 0.06, 0.08]);
        Tones.Series(x, r, _ => c.MainsHz, level, [0.05, 0.8, 0, 0.3, 0, 0.12]);
        var flow = Tones.Noise(c, Biquad.HighPass(150), Biquad.Slope(700));
        Tones.Shape(flow, i => 0.5 * level(i));
        Buffers.AddTo(x, flow);
        var hits = c.Silence();
        foreach (var (from, until) in spans)
        {
            for (var k = 0; k < 4; k++)
            {
                Buffers.AddPulse(hits, (from + 0.05 + 0.06 * k) * Rate.Audio, 1.2 * Math.Pow(0.6, k));
                Buffers.AddPulse(hits, (until + 0.09 * k) * Rate.Audio, 1.6 * Math.Pow(0.65, k));
            }
        }
        Buffers.AddTo(x, Buffers.Resonate(hits, (85, 3, 6), (240, 4, 0)));
        return x;
    }

    public static float[] Ventilation(Ctx c, double toneHz, Func<int, double> level)
    {
        var x = Tones.Noise(c, Biquad.HighPass(60), Biquad.Slope(260), Biquad.Slope(3500));
        if (toneHz > 0) Tones.Line(x, c.R, c.Ticks, _ => toneHz, _ => 0.25, 0.002);
        Tones.Shape(x, level);
        return x;
    }

    /// <summary>Cars passing one after another.</summary>
    public static float[] Traffic(Ctx c, double perMinute)
    {
        var r = c.R;
        var x = c.Silence();
        for (var t = -3 + r.Wait(perMinute / 60); t < c.Pc.Seconds; t += 1 + r.Wait(perMinute / 60))
        {
            var width = r.In(1.4, 3.8);
            var a = r.In(0.3, 1);
            var from = Math.Max(0, (int)((t - 4 * width) * Rate.Audio));
            var until = Math.Min(x.Length, (int)((t + 5 * width) * Rate.Audio));
            if (until - from < 100) continue;
            var car = r.White(until - from);
            Biquad low = Biquad.HighPass(90), tyre = Biquad.BandPass(r.In(650, 1000), 0.8), top = Biquad.Slope(1300);
            var engine = r.In(38, 75);
            for (var i = 0; i < car.Length; i++)
            {
                var s = (from + i) / (double)Rate.Audio - t;
                var near = 1 / (1 + Math.Pow(s / width, 2) * (s < 0 ? 1.4 : 0.8));
                car[i] = (float)((tyre.Step(low.Step(car[i])) * 1.6 + 0.12 * top.Step(car[i]) + 0.09 * Math.Sin(2 * Math.PI * engine * (s - 0.02 * s * s / width))) * near * near * a);
            }
            for (var i = 0; i < car.Length; i++) x[from + i] += car[i];
        }
        return x;
    }

    /// <summary>People talking: vocal cords, vowels as moving formants, hissing consonants, pauses.</summary>
    /// <param name="share">Share of the time somebody talks.</param>
    public static float[] Voices(Ctx c, double share, Func<int, double> level)
    {
        var r = c.R;
        var x = c.Silence();
        (double, double, double)[] vowels = [(730, 1090, 2440), (270, 2290, 3010), (300, 870, 2240), (530, 1840, 2480), (570, 840, 2410), (660, 1720, 2410), (490, 1350, 1690)];
        double[] pitches = [r.In(95, 130), r.In(170, 225)];
        for (var t = r.In(0, 3); t < c.Pc.Seconds - 1;)
        {
            var speaker = r.Int(0, 1);
            var phrase = r.In(1.2, 5);
            var end = Math.Min(t + phrase, c.Pc.Seconds - 0.5);
            var tone = pitches[speaker] * r.In(0.95, 1.15);
            var scale = speaker == 0 ? 1 : 1.15;
            Biquad f1 = default, f2 = default, f3 = default, hiss = Biquad.BandPass(r.In(4500, 6500), 1.2);
            var from = vowels[r.Int(0, vowels.Length - 1)];
            var phase = 0.0;
            var phraseStart = t;
            while (t < end)
            {
                var seconds = r.In(0.11, 0.26);
                var to = vowels[r.Int(0, vowels.Length - 1)];
                var consonant = r.Chance(0.55) ? r.In(0.03, 0.09) : 0;
                var loud = r.In(0.5, 1) * level((int)(t * Rate.Control));
                var start = (int)(t * Rate.Audio);
                var count = (int)(seconds * Rate.Audio);
                for (var i = 0; i < count && start + i < x.Length; i++)
                {
                    var s = i / (double)Rate.Audio;
                    if (i % 240 == 0)
                    {
                        var k = Math.Min(1, s / 0.07);
                        f1.Retune(Biquad.BandPass(scale * (from.Item1 + (to.Item1 - from.Item1) * k), 7));
                        f2.Retune(Biquad.BandPass(scale * (from.Item2 + (to.Item2 - from.Item2) * k), 11));
                        f3.Retune(Biquad.BandPass(scale * (from.Item3 + (to.Item3 - from.Item3) * k), 14));
                    }
                    var f0 = tone * (1.08 - 0.2 * (t + s - phraseStart) / phrase + 0.04 * Math.Sin(9 * (t + s)));
                    phase += f0 / Rate.Audio;
                    phase -= Math.Floor(phase);
                    var cords = phase < 0.6 ? Math.Sin(Math.PI * phase / 0.6) * phase - 0.19 : -0.19;
                    var open = s < consonant ? 0 : Math.Min(1, (s - consonant) / 0.02) * Math.Min(1, (seconds - s) / 0.03);
                    var voiced = cords * open;
                    var noise = s < consonant ? 0.10 * (r.Next() - 0.5) : 0;
                    x[start + i] += (float)(loud * (2.2 * f1.Step(voiced) + 1.1 * f2.Step(voiced) + 0.6 * f3.Step(voiced) + 1.5 * hiss.Step(noise)));
                }
                from = to;
                t += seconds;
            }
            t += phrase * (1 / share - 1) * r.In(0.4, 1.6);
        }
        return x;
    }

    /// <summary>Typing and mouse clicks in stretches.</summary>
    public static float[] Keyboard(Ctx c, double share, Func<int, double> level)
    {
        var r = c.R;
        var hits = c.Silence();
        for (var t = r.In(0.5, 4); t < c.Pc.Seconds - 1;)
        {
            var stretch = r.In(1.5, 9);
            var speed = r.In(3.5, 8);
            for (var end = Math.Min(t + stretch, c.Pc.Seconds - 0.5); t < end; t += 0.05 + r.Wait(speed))
            {
                var a = r.In(0.45, 1) * level((int)(t * Rate.Control));
                Buffers.AddPulse(hits, t * Rate.Audio, a);
                Buffers.AddPulse(hits, (t + r.In(0.002, 0.007)) * Rate.Audio, -0.6 * a);
                Buffers.AddPulse(hits, (t + r.In(0.06, 0.12)) * Rate.Audio, 0.4 * a);
            }
            t += stretch * (1 / share - 1) * r.In(0.3, 1.7);
        }
        return Buffers.Resonate(hits, (r.In(260, 380), 3, 0), (r.In(1600, 2300), 5, -2), (r.In(3600, 5200), 6, -5));
    }

    public static float[] Rain(Ctx c, Func<int, double> level)
    {
        var r = c.R;
        var x = Tones.Noise(c, Biquad.HighPass(500), Biquad.Slope(5200));
        var hits = c.Silence();
        for (var t = 0.1; t < c.Pc.Seconds; t += r.Wait(14)) Buffers.AddPulse(hits, t * Rate.Audio, r.Next() * r.Next());
        var drops = Buffers.Resonate(hits, (r.In(700, 1100), 5, 0), (r.In(2300, 3300), 6, -3));
        Buffers.AddTo(x, drops, 0.5 / Math.Max(Buffers.Rms(drops), 1e-9));
        var swell = r.Wander(c.Ticks + 2, Rate.Control, 14);
        Tones.Shape(x, i => level(i) * Math.Max(0.3, 1 + 0.25 * swell[Math.Min(i, c.Ticks)]));
        return x;
    }

    /// <summary>Music through a wall: bass drum and bass line.</summary>
    public static float[] Neighbour(Ctx c, double beatsPerMinute, Func<int, double> level)
    {
        var r = c.R;
        var x = c.Silence();
        double[] line = [r.In(48, 60), r.In(60, 75), r.In(70, 85), r.In(52, 66)];
        var beat = 60 / beatsPerMinute;
        var n = 0;
        for (var t = 0.2; t < c.Pc.Seconds - beat; t += beat, n++)
        {
            var a = level((int)(t * Rate.Control));
            if (a <= 0) continue;
            var start = (int)(t * Rate.Audio);
            var note = line[n / 4 % line.Length];
            for (var i = 0; i < beat * Rate.Audio && start + i < x.Length; i++)
            {
                var s = i / (double)Rate.Audio;
                var drum = Math.Exp(-s / 0.09) * Math.Sin(2 * Math.PI * (52 * s + 3 * (1 - Math.Exp(-s / 0.03)))) * Math.Min(1, s / 0.004);
                var bass = 0.6 * Math.Exp(-s / 0.4) * Math.Min(1, s / 0.02) * (Math.Sin(2 * Math.PI * note * s) + 0.35 * Math.Sin(4 * Math.PI * note * s));
                x[start + i] += (float)(a * (drum + bass));
            }
        }
        var murmur = Tones.Noise(c, Biquad.HighPass(120), Biquad.LowPass(420));
        Tones.Shape(murmur, i => 0.1 * level(i));
        Buffers.AddTo(x, murmur);
        return x;
    }

    /// <summary>Vacuum cleaner or drill: a fast motor with a strong whine and a lot of air.</summary>
    public static float[] Motor(Ctx c, double hz, Func<int, double> level)
    {
        var w = c.R.Wander(c.Ticks + 2, Rate.Control, 1.5);
        var x = Tones.Noise(c, Biquad.HighPass(180), Biquad.Slope(2500));
        Tones.Shape(x, level);
        Tones.Series(x, c.R, i => hz * (0.85 + 0.15 * level(i)) * (1 + 0.012 * w[Math.Min(i, c.Ticks)]), i => 0.5 * level(i), [1, 0.6, 0.3, 0.4, 0.15, 0.1]);
        return x;
    }

    /// <summary>A clock on the desk.</summary>
    public static float[] Clock(Ctx c, double interval)
    {
        var hits = c.Silence();
        var n = 0;
        for (var t = c.R.In(0.1, 0.9); t < c.Pc.Seconds - 0.1; t += interval, n++)
        {
            Buffers.AddPulse(hits, t * Rate.Audio, n % 2 == 0 ? 1 : 0.8);
            Buffers.AddPulse(hits, (t + 0.012) * Rate.Audio, 0.4);
        }
        return Buffers.Resonate(hits, (c.R.In(1900, 2600), 9, 0), (c.R.In(4200, 5600), 11, -3));
    }

    /// <summary>Thin tone of a small converter that is no part of the PC (phone charger, monitor, network box), with chirps.</summary>
    public static float[] Converter(Ctx c, double hz, double chirpsPerMinute, Func<int, double> level)
    {
        var r = c.R;
        var bend = new double[c.Ticks + 2];
        for (var t = r.Wait(chirpsPerMinute / 60); t < c.Pc.Seconds; t += r.Wait(chirpsPerMinute / 60))
        {
            var from = (int)(t * Rate.Control);
            var size = r.In(-0.12, 0.12);
            for (var i = 0; i < 40 && from + i < bend.Length; i++) bend[from + i] += size * Math.Exp(-i / 12.0);
        }
        var x = c.Silence();
        Tones.Line(x, r, c.Ticks, i => hz * (1 + bend[Math.Min(i, c.Ticks)]), level, 0.003);
        return x;
    }

    /// <summary>Someone touches the microphone or the desk.</summary>
    public static float[] Handling(Ctx c, double perMinute)
    {
        var r = c.R;
        var x = c.Silence();
        for (var t = r.Wait(perMinute / 60); t < c.Pc.Seconds - 1.5; t += 0.5 + r.Wait(perMinute / 60))
        {
            var length = (int)(r.In(0.15, 1.1) * Rate.Audio);
            var rub = r.White(length);
            Biquad low = Biquad.LowPass(r.In(300, 1500)), high = Biquad.HighPass(35);
            var a = r.In(0.3, 1);
            var start = (int)(t * Rate.Audio);
            for (var i = 0; i < length; i++)
            {
                var p = i / (double)length;
                x[start + i] += (float)(high.Step(low.Step(rub[i])) * a * Math.Pow(Math.Sin(Math.PI * p), 1.5) * (1 + 0.6 * Math.Sin(40 * p)));
            }
        }
        return x;
    }

    /// <summary>What remains in a quiet room: rumble from the building, distant streets, a little hiss.</summary>
    public static float[] Quiet(Ctx c)
    {
        var r = c.R;
        var x = Tones.Noise(c, Biquad.HighPass(28), Biquad.Slope(70));
        Buffers.AddTo(x, Tones.Noise(c, Biquad.HighPass(100), Biquad.Slope(450)), 0.16);
        Buffers.AddTo(x, Tones.Noise(c, Biquad.HighPass(1000), Biquad.Slope(6000)), 0.035);
        var w = r.Wander(c.Ticks + 2, Rate.Control, 8);
        var fast = r.Wander(c.Ticks + 2, Rate.Control, 0.7);
        Tones.Shape(x, i => Math.Max(0.4, 1 + 0.09 * w[Math.Min(i, c.Ticks)] + 0.05 * fast[Math.Min(i, c.Ticks)]));
        return x;
    }
}
