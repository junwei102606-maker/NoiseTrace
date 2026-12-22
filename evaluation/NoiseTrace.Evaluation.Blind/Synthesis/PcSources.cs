namespace NoiseTrace.Evaluation.Blind.Synthesis;

internal sealed record FanSound
{
    public int Blades { get; init; } = 7;
    /// <summary>Strength of the blade tone relative to the rushing of the air, dB.</summary>
    public double ToneDb { get; init; } = -4;
    /// <summary>Tones at whole multiples of the shaft speed other than the blade tone (motor poles, imbalance), dB re blade tone.</summary>
    public double ShaftDb { get; init; } = -14;
    public int MotorPoles { get; init; } = 4;
    public double MotorDb { get; init; } = -16;
    /// <summary>Centre of the rushing sound at full speed.</summary>
    public double AirHz { get; init; } = 700;
    public double AirSlopeDb { get; init; } = 7;
    /// <summary>Slow unsteadiness of tones, dB.</summary>
    public double Flutter { get; init; } = 1.6;
    /// <summary>A second fan of the same kind with a slightly different speed (beating); 0 = none, else relative difference.</summary>
    public double TwinOffset { get; init; }

    public static FanSound Random(Rng r) => new()
    {
        Blades = r.Pick(5, 7, 7, 9, 9, 11), ToneDb = r.U(-9, 2), ShaftDb = r.U(-22, -8), MotorPoles = r.Pick(4, 4, 6),
        MotorDb = r.U(-26, -8), AirHz = r.LogU(350, 1300), AirSlopeDb = r.U(5, 9), Flutter = r.U(0.8, 2.6),
    };
}

internal sealed record CoilSound
{
    public (double Hz, double Db)[] Partials { get; init; } = [(6000, 0)];
    /// <summary>Relative change of the pitch between no drive and full drive.</summary>
    public double PitchShift { get; init; }
    /// <summary>Slow relative wander of the pitch.</summary>
    public double PitchWander { get; init; } = 0.002;
    /// <summary>Unsteadiness of the pitch from cycle to cycle.</summary>
    public double Roughness { get; init; } = 6;
    /// <summary>Hissing part around the partials, dB re the tones.</summary>
    public double HissDb { get; init; } = -14;
    /// <summary>How deeply the frame rate chops the sound, 0..1.</summary>
    public double FrameDepth { get; init; }
    public double FlutterDb { get; init; } = 1.5;
}

/// <summary>Sounds made by the parts of a PC. All results have an arbitrary level; the scene sets it.</summary>
internal static class PcSources
{
    /// <summary>A fan: blade tones, shaft and motor tones and rushing air, all growing steeply with the speed.</summary>
    public static float[] Fan(Scene s, string name, Curve rpm, FanSound p)
    {
        var r = s.Rng.Fork("fan:" + name);
        var y = s.Buffer();
        var reference = Math.Max(rpm.Max, 300);
        Curve Level(double exponent) => rpm.Map(v => v < 80 ? 0 : Math.Pow(v / reference, exponent));

        // Rushing air: the balance shifts to higher frequencies as the fan speeds up.
        var slow = Dsp.Shaped(s.N, s.Fs, r.Fork("air1"), 1.8, (40, -4), (p.AirHz * 0.35, 0), (p.AirHz, -p.AirSlopeDb), (p.AirHz * 5, -4.2 * p.AirSlopeDb), (20000, -8 * p.AirSlopeDb));
        var fast = Dsp.Shaped(s.N, s.Fs, r.Fork("air2"), 1.8, (40, -9), (p.AirHz * 0.5, -1), (p.AirHz * 1.3, 0), (p.AirHz * 5, -1.8 * p.AirSlopeDb), (20000, -5 * p.AirSlopeDb));
        var unrest = s.Wander(r, 0.5, 0.5).Map(v => Math.Pow(10, v / 20));
        Dsp.Gain(slow, s.Fs, Level(2.3) * unrest);
        Dsp.Gain(fast, s.Fs, Level(3.2) * unrest);
        Dsp.Mix(y, slow, 0.7);
        Dsp.Mix(y, fast, 0.7);

        var tones = p.TwinOffset == 0 ? 1 : 2;
        for (var twin = 0; twin < tones; twin++)
        {
            var q = r.Fork("tones" + twin);
            var scale = 1 + twin * p.TwinOffset;
            var wow = q.U(0.0004, 0.002);
            var creep = s.Wander(q, 0.0012, 0.7);
            var wowRate = q.U(0.3, 1.4);
            double Speed(double t) => rpm[t] / 60 * scale * (1 + creep[t] + wow * Math.Sin(2 * Math.PI * wowRate * t));
            void Order(double order, double db, double exponent)
            {
                var level = Level(exponent);
                var flutter = s.Wander(q, p.Flutter, q.U(0.15, 1.2));
                // Struts and grille make some speeds louder than others.
                double f1 = q.U(0.3, 1.2), f2 = q.U(0, 6.28), depth = q.U(0.5, 3);
                Dsp.AddTone(y, s.Fs, q, t => Speed(t) * order, t => level[t] * Math.Pow(10, (db + flutter[t] + depth * Math.Sin(rpm[t] / 100 * f1 + f2)) / 20) * 1.41, 0.8);
            }
            var tone = p.ToneDb - (tones - 1) * 3;
            Order(p.Blades, tone, 2.8);
            Order(p.Blades * 2, tone - q.U(4, 14), 3);
            Order(p.Blades * 3, tone - q.U(8, 20), 3.2);
            Order(p.Blades * 4, tone - q.U(12, 26), 3.4);
            Order(1, tone + p.ShaftDb + 2, 2);
            Order(2, tone + p.ShaftDb - q.U(0, 8), 2.2);
            Order(3, tone + p.ShaftDb - q.U(2, 10), 2.4);
            Order(p.MotorPoles * 2, tone + p.MotorDb, 1.4);
            Order(p.MotorPoles * 6, tone + p.MotorDb - q.U(0, 9), 1.6);
        }
        return y;
    }

    /// <summary>A worn bearing or a cable touching the blades: one or more knocks per turn plus a rough rubbing.</summary>
    public static float[] FanRattle(Scene s, string name, Curve rpm, int perTurn, double centreHz, double irregular)
    {
        var r = s.Rng.Fork("rattle:" + name);
        var y = s.Buffer();
        var modes = Enumerable.Range(0, 4).Select(_ => (centreHz * r.LogU(0.45, 2.2), r.U(0.002, 0.007), r.U(0.4, 1))).ToArray();
        double turn = 0;
        var strength = s.Wander(r, 0.35, 1.5);
        for (double t = 0, next = 0; t < s.Seconds - 0.05; t += 0.001)
        {
            turn += rpm[t] / 60 * 0.001 * perTurn;
            if (turn < next || rpm[t] < 80) continue;
            next = Math.Floor(turn) + 1;
            if (r.Chance(irregular)) continue;
            Dsp.AddImpact(y, s.Fs, r, t + r.N() * 0.0006, Math.Exp(strength[t] + 0.25 * r.N()) * Math.Pow(rpm[t] / rpm.Max, 1.2), modes);
        }
        return y;
    }

    /// <summary>Vibrating windings and capacitors: tones and hiss driven by <paramref name="drive"/> (0..1).</summary>
    public static float[] Coil(Scene s, string name, Curve drive, CoilSound p, Curve? fps = null)
    {
        var r = s.Rng.Fork("coil:" + name);
        var y = s.Buffer();
        var common = s.Wander(r, p.PitchWander, 14);
        foreach (var (hz, db) in p.Partials)
        {
            var own = s.Wander(r, p.PitchWander * 0.4, 5);
            var flutter = s.Wander(r, p.FlutterDb, r.U(0.2, 1.5));
            Dsp.AddTone(y, s.Fs, r, t => hz * (1 + p.PitchShift * (drive[t] - 0.5) + common[t] + own[t]),
                t => 1.41 * drive[t] * Math.Pow(10, (db + flutter[t]) / 20), p.Roughness);
            var hiss = Dsp.White(s.N, r);
            var band = Biquad.BandPass(s.Fs, hz * r.U(0.93, 1.07), r.U(6, 16));
            band.Run(hiss);
            Dsp.Gain(hiss, s.Fs, drive);
            Dsp.Mix(y, hiss, Math.Pow(10, (db + p.HissDb) / 20) / Math.Max(1e-6, Dsp.Rms(hiss) / Math.Max(0.05, drive.V.Average())));
        }
        if (fps is not null && p.FrameDepth > 0) Chop(y, s.Fs, fps, p.FrameDepth, r);
        return y;
    }

    /// <summary>
    /// A rattling buzz at the rhythm of the frames: a short burst of vibration per frame, coloured by the board's resonances.
    /// The pitch is the frame rate itself, not the power.
    /// </summary>
    public static float[] FrameBuzz(Scene s, string name, Curve fps, Curve drive, double centreHz)
    {
        var r = s.Rng.Fork("buzz:" + name);
        var y = s.Buffer();
        var modes = Enumerable.Range(0, 5).Select(_ => (centreHz * r.LogU(0.4, 2.5), r.U(0.0006, 0.0025), r.U(0.3, 1))).ToArray();
        var t = 0.0;
        while (t < s.Seconds - 0.02)
        {
            var f = fps[t];
            if (f < 5 || drive[t] < 0.02)
            {
                t += 0.02;
                continue;
            }
            Dsp.AddImpact(y, s.Fs, r, t, drive[t] * (1 + 0.15 * r.N()), modes);
            t += 1 / f * (1 + 0.02 * r.N());
        }
        return y;
    }

    /// <summary>Lets the frame rate modulate a sound.</summary>
    public static void Chop(float[] y, int fs, Curve fps, double depth, Rng r)
    {
        var phase = r.U();
        for (var i = 0; i < y.Length; i++)
        {
            if ((i & 63) == 0 && fps[(double)i / fs] < 5) continue;
            phase += fps[(double)i / fs] / fs;
            var c = 0.5 + 0.5 * Math.Cos(2 * Math.PI * phase);
            y[i] *= (float)(1 - depth + depth * 2 * c * c);
        }
    }

    /// <summary>A pump for water cooling: motor and impeller tones that hardly change, and the odd bubble.</summary>
    public static float[] Pump(Scene s, string name, Curve rpm, int impeller, double bubblesPerMinute, double hissDb = -12)
    {
        var r = s.Rng.Fork("pump:" + name);
        var y = s.Buffer();
        var reference = rpm.Max;
        foreach (var (order, db) in new[] { (1.0, -8.0), (2, -14), (impeller, 0), (impeller * 2, -r.U(3, 12)), (impeller * 3, -r.U(8, 20)), (12, -r.U(6, 18)), (18, -r.U(10, 22)) })
        {
            var flutter = s.Wander(r, 0.9, r.U(0.4, 3));
            Dsp.AddTone(y, s.Fs, r, t => rpm[t] / 60 * order, t => 1.41 * Math.Pow(rpm[t] / reference, 2.2) * Math.Pow(10, (db + flutter[t]) / 20), 0.4);
        }
        var hiss = Dsp.Shaped(s.N, s.Fs, r, 2, (60, -6), (500, 0), (2500, -3), (9000, -18), (20000, -30));
        Dsp.Gain(hiss, s.Fs, rpm.Map(v => Math.Pow(v / reference, 2.5)));
        Dsp.Mix(y, hiss, Dsp.Db(hissDb));
        for (var t = r.Exp(60 / Math.Max(bubblesPerMinute, 1e-3)); t < s.Seconds - 1; t += r.Exp(60 / Math.Max(bubblesPerMinute, 1e-3)))
        {
            var count = r.I(2, 9);
            for (var k = 0; k < count; k++) Dsp.AddImpact(y, s.Fs, r, t + r.U(0, 0.5), r.U(0.4, 1.6), (r.LogU(350, 1100), r.U(0.008, 0.025), 1));
        }
        return y;
    }

    /// <summary>The platters: spindle tones and a whirring hiss.</summary>
    public static float[] Spindle(Scene s, string name, double rpm, double whineDb)
    {
        var r = s.Rng.Fork("spindle:" + name);
        var y = Dsp.Shaped(s.N, s.Fs, r, 2.5, (60, -10), (400, -3), (1500, 0), (5000, -8), (20000, -30));
        var drift = s.Wander(r, 0.0001, 20);
        foreach (var (order, db) in new[] { (1.0, -2.0), (2, -9), (4, -10), (6, -16), (12, whineDb), (24, whineDb - 7) })
        {
            var flutter = s.Wander(r, 0.7, 1.5);
            Dsp.AddTone(y, s.Fs, r, t => rpm / 60 * order * (1 + drift[t]), t => 1.41 * Math.Pow(10, (db + flutter[t]) / 20), 0.1);
        }
        return y;
    }

    /// <summary>Head movements: rattling while the disk works, now and then a tick of its own housekeeping.</summary>
    public static float[] Seeks(Scene s, string name, Curve activity, double perSecond, double ownTickSeconds, double brightHz = 1600)
    {
        var r = s.Rng.Fork("seeks:" + name);
        var y = s.Buffer();
        var modes = Enumerable.Range(0, 5).Select(_ => (brightHz * r.LogU(0.25, 2.6), r.U(0.0015, 0.008), r.U(0.3, 1))).ToArray();
        for (double t = 0.2; t < s.Seconds - 0.1;)
        {
            var a = activity[t];
            if (a < 0.03)
            {
                t += 0.05;
                continue;
            }
            // Bursts of closely spaced movements, then a rest.
            var burst = r.I(2, 4 + (int)(12 * a));
            for (var k = 0; k < burst && t < s.Seconds - 0.1; k++)
            {
                Dsp.AddImpact(y, s.Fs, r, t, Math.Exp(0.5 * r.N()), modes);
                t += r.U(0.006, 0.022) + r.Exp(0.6 / (perSecond * a));
            }
            t += r.Exp(1.8 / (perSecond * a) + 0.03);
        }
        if (ownTickSeconds > 0)
            for (var t = r.U(0, ownTickSeconds); t < s.Seconds - 0.2; t += ownTickSeconds * r.U(0.96, 1.04))
                Dsp.AddImpact(y, s.Fs, r, t, 1.3 * Math.Exp(0.2 * r.N()), modes);
        return y;
    }

    /// <summary>Hum of transformers and motors: mains frequency and multiples, very steady.</summary>
    public static float[] Hum(Scene s, string name, double mainsHz, Curve level, params (int Order, double Db)[] harmonics)
    {
        var r = s.Rng.Fork("hum:" + name);
        var y = s.Buffer();
        var grid = s.Wander(r, 0.00025, 30); // the grid is not perfectly constant either
        foreach (var (order, db) in harmonics)
        {
            var flutter = s.Wander(r, 0.3, 4);
            Dsp.AddTone(y, s.Fs, r, t => mainsHz * order * (1 + grid[t]), t => 1.41 * level[t] * Math.Pow(10, (db + flutter[t]) / 20));
        }
        return y;
    }

    /// <summary>
    /// A switching supply at small load: it works in bursts at an audible rate that depends on how much is drawn, and its
    /// sound swells twice per mains cycle.
    /// </summary>
    public static float[] BurstMode(Scene s, string name, Curve level, Curve rate, double mainsHz, double ripple)
    {
        var r = s.Rng.Fork("burst:" + name);
        var y = s.Buffer();
        var jitter = s.Wander(r, 0.003, 0.4);
        for (var k = 1; k <= 3; k++)
        {
            var db = k == 1 ? 0 : -r.U(6, 16);
            var order = k;
            var flutter = s.Wander(r, 1.4, 0.7);
            Dsp.AddTone(y, s.Fs, r, t => rate[t] * order * (1 + jitter[t]), t => 1.41 * level[t] * Math.Pow(10, (db + flutter[t]) / 20), 14);
        }
        var phase = 0.0;
        for (var i = 0; i < y.Length; i++)
        {
            phase += 2 * Math.PI * 2 * mainsHz / s.Fs;
            y[i] *= (float)(1 + ripple * Math.Sin(phase));
        }
        return y;
    }

    /// <summary>A loose panel that starts to sing when a machine shakes it at the right speed.</summary>
    public static float[] PanelRattle(Scene s, string name, Curve shakeHz, Curve strength, double panelHz)
    {
        var r = s.Rng.Fork("panel:" + name);
        var y = s.Buffer();
        var modes = Enumerable.Range(0, 5).Select(_ => (panelHz * r.LogU(0.5, 3), r.U(0.004, 0.015), r.U(0.3, 1))).ToArray();
        for (var t = 0.1; t < s.Seconds - 0.2;)
        {
            var a = strength[t];
            if (a < 0.03 || shakeHz[t] < 3)
            {
                t += 0.05;
                continue;
            }
            Dsp.AddImpact(y, s.Fs, r, t, a * Math.Exp(0.5 * r.N()), modes);
            t += 1 / shakeHz[t] * (1 + 0.06 * r.N()) * (r.Chance(0.2) ? 2 : 1);
        }
        return y;
    }
}
