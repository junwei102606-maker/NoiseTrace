namespace NoiseTrace.Evaluation.Blind.Synthesis;

/// <summary>Sounds that have nothing to do with the PC. All results have an arbitrary level; the scene sets it.</summary>
internal static class World
{
    /// <summary>The never quite constant background of a room: rumble, distant traffic, ventilation.</summary>
    public static float[] RoomTone(Scene s, double unrestDb = 1.2, double slopeDb = -4.5)
    {
        var r = s.Rng.Fork("room-tone");
        (double, double)[] Points(double tilt) =>
            [(30, 0), (100, slopeDb * 1.2 + tilt), (400, slopeDb * 3.2 + tilt), (1600, slopeDb * 5 - tilt), (6400, slopeDb * 7), (20000, slopeDb * 8.5)];
        var a = Dsp.Shaped(s.N, s.Fs, r.Fork("a"), 2, Points(1));
        var b = Dsp.Shaped(s.N, s.Fs, r.Fork("b"), 2, Points(-3));
        var ga = s.Wander(r, unrestDb, 7).Map(v => Math.Pow(10, v / 20));
        var gb = s.Wander(r, unrestDb * 1.4, 18).Map(v => Math.Pow(10, v / 20));
        Dsp.Gain(a, s.Fs, ga);
        Dsp.Gain(b, s.Fs, gb);
        var y = s.Buffer();
        Dsp.Mix(y, a, 0.75);
        Dsp.Mix(y, b, 0.6);
        return y;
    }

    /// <summary>Cars passing now and then.</summary>
    public static float[] Traffic(Scene s, string name, double everySeconds)
    {
        var r = s.Rng.Fork("traffic:" + name);
        var y = Dsp.Shaped(s.N, s.Fs, r, 1.5, (30, 0), (90, 2), (300, -8), (900, -8), (2000, -18), (8000, -38), (20000, -60));
        var passes = new List<(double At, double Width, double Height)>();
        for (var t = -5.0; t < s.Seconds + 5; t += r.Exp(everySeconds)) passes.Add((t, r.U(1.2, 4.5), r.U(0.3, 1)));
        Dsp.Gain(y, s.Fs, s.Fn(t => 0.05 + passes.Sum(p => p.Height * Math.Exp(-0.5 * Math.Pow((t - p.At) / p.Width, 2)))));
        return y;
    }

    /// <summary>Speech-like sound: a buzzing voice through moving resonances, in syllables, sentences and pauses.</summary>
    public static float[] Speech(Scene s, string name, double pitchHz, Curve active, bool muffled)
    {
        var r = s.Rng.Fork("speech:" + name);
        var y = s.Buffer();
        var formants = new[] { (500.0, 5.0), (1500, 8), (2500, 10) };
        var filters = new Biquad[3];
        double level = 0, target = 0, until = 0, phase = 0, pitch = pitchHz;
        var noisy = false;
        var pause = r.U(0.2, 2);
        for (var i = 0; i < y.Length; i++)
        {
            var t = (double)i / s.Fs;
            if (t >= until)
            {
                if (pause > 0)
                {
                    target = 0;
                    until = t + pause;
                    pause = 0;
                }
                else
                {
                    target = active[t] > 0.5 ? Math.Exp(0.35 * r.N()) : 0;
                    noisy = r.Chance(0.2);
                    pitch = pitchHz * Math.Exp(0.12 * r.N());
                    until = t + r.U(0.08, 0.32);
                    if (r.Chance(0.09)) pause = r.U(0.25, 1.8);
                    filters[0] = Biquad.BandPass(s.Fs, r.LogU(280, 850), formants[0].Item2);
                    filters[1] = Biquad.BandPass(s.Fs, r.LogU(850, 2300), formants[1].Item2);
                    filters[2] = Biquad.BandPass(s.Fs, noisy ? r.LogU(3500, 6500) : r.LogU(2300, 3300), noisy ? 1.5 : formants[2].Item2);
                }
            }
            level += (target - level) * 45.0 / s.Fs;
            if (level < 1e-4) continue;
            phase += pitch / s.Fs;
            if (phase >= 1) phase -= 1;
            var source = noisy ? (r.U() - 0.5) * 0.7 : (phase < 0.6 ? Math.Sin(Math.PI * phase / 0.6) : 0) - 0.38;
            y[i] = (float)(level * (filters[0].Step(source) + 0.6 * filters[1].Step(source) + 0.35 * filters[2].Step(source)));
        }
        if (muffled)
        {
            for (var k = 0; k < 2; k++) Biquad.LowPass(s.Fs, 550).Run(y);
        }
        return y;
    }

    /// <summary>Typing and mouse clicks.</summary>
    public static float[] Keyboard(Scene s, string name, Curve active, double perSecond = 5)
    {
        var r = s.Rng.Fork("keyboard:" + name);
        var y = s.Buffer();
        var keys = Enumerable.Range(0, 9).Select(_ => new[] { (r.LogU(250, 600), r.U(0.006, 0.02), 0.5), (r.LogU(1500, 3200), r.U(0.002, 0.005), 1.0), (r.LogU(3500, 7500), r.U(0.001, 0.003), 0.7) }).ToArray();
        for (var t = r.Exp(1); t < s.Seconds - 0.3; t += r.Chance(0.08) ? r.Exp(2.5) : 0.05 + r.Exp(1 / perSecond))
        {
            if (active[t] < 0.5) continue;
            var key = keys[r.I(0, keys.Length - 1)];
            var a = Math.Exp(0.3 * r.N());
            Dsp.AddImpact(y, s.Fs, r, t, a, key);
            Dsp.AddImpact(y, s.Fs, r, t + r.U(0.05, 0.12), a * 0.45, key);
        }
        return y;
    }

    /// <summary>A clock on the wall.</summary>
    public static float[] Clock(Scene s, string name, double period, double toneHz)
    {
        var r = s.Rng.Fork("clock:" + name);
        var y = s.Buffer();
        (double, double, double)[] tick = [(toneHz, 0.003, 1), (toneHz * 1.7, 0.002, 0.8), (toneHz * 0.41, 0.006, 0.4)];
        (double, double, double)[] tock = [(toneHz * 0.86, 0.004, 1), (toneHz * 1.55, 0.002, 0.7), (toneHz * 0.38, 0.006, 0.5)];
        var k = 0;
        for (var t = r.U(0, period); t < s.Seconds - 0.1; t += period, k++)
            Dsp.AddImpact(y, s.Fs, r, t + r.N() * 0.0004, 1 + 0.06 * r.N(), (k & 1) == 0 ? tick : tock);
        return y;
    }

    /// <summary>Songbird outside the window: short phrases of quick sweeps with long rests.</summary>
    public static float[] Bird(Scene s, string name, double centreHz, double everySeconds)
    {
        var r = s.Rng.Fork("bird:" + name);
        var y = s.Buffer();
        for (var t = r.Exp(everySeconds); t < s.Seconds - 3; t += 1 + r.Exp(everySeconds))
        {
            var notes = r.I(3, 11);
            var at = t;
            for (var k = 0; k < notes; k++)
            {
                var length = r.U(0.04, 0.16);
                double from = centreHz * r.LogU(0.75, 1.35), to = from * r.LogU(0.7, 1.4), loud = r.U(0.3, 1);
                int start = (int)(at * s.Fs), n = (int)(length * s.Fs);
                double phase = 0;
                for (var i = 0; i < n && start + i < y.Length; i++)
                {
                    var x = (double)i / n;
                    phase += 2 * Math.PI * (from + (to - from) * x) / s.Fs;
                    y[start + i] += (float)(loud * Math.Sin(phase) * Math.Sin(Math.PI * x));
                }
                at += length + r.U(0.03, 0.2);
            }
        }
        return y;
    }

    /// <summary>Knocks, steps, doors: single dull impacts in loose groups.</summary>
    public static float[] Knocks(Scene s, string name, double groupEverySeconds, double centreHz)
    {
        var r = s.Rng.Fork("knocks:" + name);
        var y = s.Buffer();
        for (var t = r.Exp(groupEverySeconds); t < s.Seconds - 3; t += 0.5 + r.Exp(groupEverySeconds))
        {
            var count = r.I(1, 6);
            var at = t;
            for (var k = 0; k < count; k++)
            {
                Dsp.AddImpact(y, s.Fs, r, at, Math.Exp(0.4 * r.N()), (centreHz * r.LogU(0.8, 1.2), 0.03, 1), (centreHz * r.LogU(2, 3.5), 0.012, 0.5), (centreHz * r.LogU(6, 11), 0.004, 0.2));
                at += r.U(0.15, 0.7);
            }
        }
        return y;
    }

    /// <summary>Refrigerator or freezer: hum on twice the mains frequency while the compressor runs, with a thud when it starts and stops.</summary>
    public static float[] Compressor(Scene s, string name, double mainsHz, Curve running)
    {
        var r = s.Rng.Fork("compressor:" + name);
        var level = running.Map(v => v > 0.5 ? 1 : 0).Lag(0.5, 0.35);
        var y = PcSources.Hum(s, name, mainsHz, level, (1, -r.U(4, 10)), (2, 0), (3, -r.U(10, 18)), (4, -r.U(4, 12)), (6, -r.U(8, 18)), (8, -r.U(12, 24)));
        // The motor itself turns a little slower than the grid.
        var slip = r.U(0.955, 0.985);
        var flutter = s.Wander(r, 1, 1.2);
        for (var k = 1; k <= 5; k++)
        {
            double order = k, db = -6 - 4 * k - r.U(0, 5);
            Dsp.AddTone(y, s.Fs, r, t => mainsHz * slip * order, t => 1.41 * level[t] * Math.Pow(10, (db + flutter[t]) / 20), 0.3);
        }
        var hiss = Dsp.Shaped(s.N, s.Fs, r, 2, (60, 0), (300, -4), (1200, -10), (5000, -24), (20000, -40));
        Dsp.Gain(hiss, s.Fs, level);
        Dsp.Mix(y, hiss, 0.5);
        for (var i = 1; i < running.V.Length; i++)
            if (running.V[i] > 0.5 != running.V[i - 1] > 0.5)
                for (var k = 0; k < 4; k++) Dsp.AddImpact(y, s.Fs, r, i / Curve.Rate + 0.06 * k, 4 * Math.Exp(-0.7 * k), (r.U(45, 90), 0.05, 1), (r.U(200, 420), 0.02, 0.4));
        return y;
    }

    /// <summary>On and off for the given stretches of time.</summary>
    public static Curve During(Scene s, params (double From, double To)[] spans) => s.Fn(t => spans.Any(x => t >= x.From && t < x.To) ? 1 : 0);
}
