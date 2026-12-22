using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>What the user does in the locked cases, and sounds that occur only there.</summary>
internal static class TestActivity
{
    private static Activity Make(Scene s, Func<Rng, IEnumerable<Phase>> phases) => Activity.From(s.Rng.Fork("activity"), s.Seconds, phases(s.Rng.Fork("phases")));

    /// <summary>Rounds of a fast game with menus in between: the menu draws a huge number of simple frames.</summary>
    public static Activity RoundsWithMenu(Scene s, double menuFps, double menuGpu)
    {
        return Make(s, Phases);
        IEnumerable<Phase> Phases(Rng r)
        {
            yield return new Phase(r.U(6, 18), 0.07, 0.03);
            while (true)
            {
                yield return new Phase(r.U(11, 26), 0.22, menuGpu, menuFps, 0, 0.03, 0.02);
                yield return new Phase(r.U(3, 9), 0.5, 0.2, 40, 0.5);
                yield return new Phase(r.U(24, 58), r.U(0.4, 0.62), r.U(0.9, 0.99), r.U(130, 190), 0.02, 0.08, 0.03);
                if (r.Chance(0.35)) yield return new Phase(r.U(8, 24), 0.12, 0.05, 0, 0.05);
            }
        }
    }

    /// <summary>Three benchmark runs with rests; every run has scenes of different weight.</summary>
    public static Activity Benchmark(Scene s) => Make(s, Benchmark);

    private static IEnumerable<Phase> Benchmark(Rng r)
    {
        while (true)
        {
            yield return new Phase(r.U(14, 40), 0.05, 0.02);
            foreach (var g in new[] { r.U(0.5, 0.7), r.U(0.85, 1), r.U(0.65, 0.85) }) yield return new Phase(r.U(9, 24), r.U(0.1, 0.3), g, r.U(45, 170));
        }
    }

    /// <summary>A photo program exports pictures: short bursts on the processor with writing in between.</summary>
    public static Activity Export(Scene s) => Make(s, Export);

    private static IEnumerable<Phase> Export(Rng r)
    {
        yield return new Phase(r.U(12, 30), 0.04, 0.03);
        while (true)
        {
            var pictures = r.I(3, 9);
            for (var k = 0; k < pictures; k++)
            {
                yield return new Phase(r.U(2.5, 7), r.U(0.75, 1), 0.05, 0, 0.05);
                yield return new Phase(r.U(0.8, 2.5), 0.25, 0.03, 0, 0.8);
            }
            yield return new Phase(r.U(15, 38), 0.05, 0.03);
        }
    }

    /// <summary>A language or picture model answers requests: the graphics card works in short surges.</summary>
    public static Activity Surges(Scene s) => Make(s, Surges);

    private static IEnumerable<Phase> Surges(Rng r)
    {
        while (true)
        {
            var requests = r.I(3, 8);
            for (var k = 0; k < requests; k++)
            {
                yield return new Phase(r.U(2, 9), 0.12, r.U(0.75, 1), 0, 0, 0.02, 0.06);
                yield return new Phase(r.U(2, 7), 0.05, 0.04);
            }
            yield return new Phase(r.U(12, 34), 0.04, 0.02);
        }
    }

    /// <summary>A long render on one part; <paramref name="gpu"/> chooses which.</summary>
    public static Activity Render(Scene s, bool gpu)
    {
        return Make(s, Phases);
        IEnumerable<Phase> Phases(Rng r)
        {
            yield return new Phase(r.U(18, 45), 0.05, 0.03);
            while (true)
            {
                yield return new Phase(r.U(45, 95), gpu ? 0.1 : 0.98, gpu ? 0.98 : 0.02, 0, 0.02, 0.02, 0.02);
                yield return new Phase(r.U(25, 60), 0.05, 0.03);
            }
        }
    }

    /// <summary>Stairs of load, as a cautious tester would set them.</summary>
    public static Activity Stairs(Scene s, bool gpu)
    {
        return Make(s, Phases);
        IEnumerable<Phase> Phases(Rng r)
        {
            while (true)
                foreach (var v in new[] { 0.04, 0.3, 0.55, 0.8, 1, 0.65, 0.35 }) yield return new Phase(r.U(11, 21), gpu ? 0.08 : v, gpu ? v : 0.03);
        }
    }

    /// <summary>A virus scan and updates: the disk works in fits and starts, the processor a little.</summary>
    public static Activity Scan(Scene s) => Make(s, Scan);

    private static IEnumerable<Phase> Scan(Rng r)
    {
        yield return new Phase(r.U(10, 22), 0.05, 0.02);
        while (true)
        {
            var parts = r.I(3, 7);
            for (var k = 0; k < parts; k++) yield return new Phase(r.U(2, 9), r.U(0.15, 0.4), 0.02, 0, r.U(0.35, 1));
            yield return new Phase(r.U(10, 40), 0.05, 0.02);
        }
    }

    /// <summary>Processor and graphics card are used independently of each other.</summary>
    public static Activity Independent(Scene s, double both = 0.15)
    {
        return Make(s, Phases);
        IEnumerable<Phase> Phases(Rng r)
        {
            while (true)
            {
                var x = r.U();
                yield return x < 0.3 ? new Phase(r.U(9, 22), 0.05, 0.03)
                    : x < 0.6 ? new Phase(r.U(13, 34), r.U(0.8, 1), 0.03)
                    : x < 1 - both ? new Phase(r.U(13, 34), 0.1, r.U(0.8, 1), r.U(60, 160))
                    : new Phase(r.U(12, 26), 0.9, 0.95, r.U(60, 120));
            }
        }
    }

    /// <summary>Playing and encoding at once: both parts always rise and fall together.</summary>
    public static Activity Streaming(Scene s) => Make(s, Streaming);

    private static IEnumerable<Phase> Streaming(Rng r)
    {
        while (true)
        {
            yield return new Phase(r.U(10, 30), 0.05, 0.04, 0, 0, 0.012, 0.01);
            yield return new Phase(r.U(18, 48), 0.82, 0.95, 120, 0.05, 0.02, 0.015);
        }
    }

    public static Activity Office(Scene s) => Make(s, Office);

    private static IEnumerable<Phase> Office(Rng r)
    {
        while (true)
        {
            yield return new Phase(r.U(9, 40), 0.04, 0.03, 0, 0.01, 0.02);
            yield return new Phase(r.U(0.7, 6), r.U(0.2, 0.8), 0.1, 0, r.U(0.1, 0.6));
        }
    }

    public static Activity Film(Scene s) => Make(s, _ => [new Phase(2000, 0.09, 0.17, 24, 0.01, 0.02, 0.02)]);
    public static Activity Nothing(Scene s) => Make(s, _ => [new Phase(2000, 0.025, 0.015, 0, 0, 0.01, 0.008)]);

    /// <summary>One change of load only.</summary>
    public static Activity Once(Scene s, double at, double cpu, double gpu) => Make(s, _ => [new Phase(at, 0.05, 0.03), new Phase(2000, cpu, gpu, gpu > 0.3 ? 90 : 0)]);
}

internal static class TestSounds
{
    /// <summary>Electric toothbrush, shaver: a buzz near 250 Hz with many harmonics, pressed and moved by a hand.</summary>
    public static float[] HandAppliance(Scene s, string name, double hz, Curve on)
    {
        var r = s.Rng.Fork("appliance:" + name);
        var y = s.Buffer();
        var press = s.Wander(r, 0.02, 0.6);
        var level = on.Lag(0.15, 0.1);
        for (var k = 1; k <= 14; k++)
        {
            int order = k;
            var db = -1.6 * k + 4 * r.N();
            var move = s.Wander(r, 2.5, 0.35);
            Dsp.AddTone(y, s.Fs, r, t => hz * order * (1 + press[t] - 0.25 * (1 - level[t])), t => 1.41 * level[t] * Math.Pow(10, (db + move[t]) / 20), 1.5);
        }
        return y;
    }

    /// <summary>A phone vibrating on a table: groups of a rough buzz.</summary>
    public static float[] PhoneVibration(Scene s, string name, double everySeconds)
    {
        var r = s.Rng.Fork("phone:" + name);
        var spans = new List<(double, double)>();
        for (var t = r.Exp(everySeconds); t < s.Seconds - 6; t += 5 + r.Exp(everySeconds))
            for (var k = 0; k < r.I(1, 4); k++) spans.Add((t + 1.6 * k, t + 1.6 * k + 0.75));
        var y = HandAppliance(s, name, 172, World.During(s, [.. spans]));
        Biquad.HighPass(s.Fs, 150).Run(y);
        return y;
    }

    /// <summary>A tap that drips not quite regularly; every drop has its own pitch.</summary>
    public static float[] Drip(Scene s, string name, double period, double irregular)
    {
        var r = s.Rng.Fork("drip:" + name);
        var y = s.Buffer();
        for (var t = r.U(0, period); t < s.Seconds - 0.5; t += period * Math.Max(0.2, 1 + irregular * r.N()))
        {
            var hz = r.LogU(700, 1900);
            Dsp.AddImpact(y, s.Fs, r, t, Math.Exp(0.3 * r.N()), (hz, 0.012, 1), (hz * 2.1, 0.005, 0.4));
            if (r.Chance(0.6)) Dsp.AddImpact(y, s.Fs, r, t + r.U(0.05, 0.11), 0.4, (hz * 1.4, 0.009, 1));
        }
        return y;
    }

    /// <summary>The short chirp of a smoke alarm with an empty battery, once in a while.</summary>
    public static float[] AlarmChirp(Scene s, string name, double period)
    {
        var r = s.Rng.Fork("chirp:" + name);
        var starts = new List<double>();
        for (var t = r.U(2, period); t < s.Seconds - 1; t += period) starts.Add(t);
        var y = s.Buffer();
        foreach (var t0 in starts)
        {
            var a = (int)(t0 * s.Fs);
            var n = (int)(0.16 * s.Fs);
            for (var i = 0; i < n && a + i < y.Length; i++) y[a + i] = (float)(Math.Sin(2 * Math.PI * 3150 * i / s.Fs) * Math.Min(1, Math.Min(i, n - i) / (0.004 * s.Fs)));
        }
        return y;
    }

    /// <summary>A pump or lift machine elsewhere in the house: hum with harmonics, on and off on its own schedule.</summary>
    public static float[] HousePump(Scene s, string name, double mainsHz, Curve on)
    {
        var r = s.Rng.Fork("house-pump:" + name);
        var level = on.Lag(0.6, 1.2);
        var y = PcSources.Hum(s, name, mainsHz * r.U(0.955, 0.985), level, (1, 0), (2, -r.U(1, 8)), (3, -r.U(4, 12)), (4, -r.U(6, 16)), (6, -r.U(10, 20)));
        var hiss = Dsp.Shaped(s.N, s.Fs, r, 2, (50, 0), (250, -4), (900, -12), (3000, -28), (20000, -60));
        Dsp.Gain(hiss, s.Fs, level);
        Dsp.Mix(y, hiss, 0.4);
        return y;
    }

    /// <summary>Vacuum cleaner next door: a loud rushing noise with a motor tone that sinks and rises with the floor.</summary>
    public static float[] Vacuum(Scene s, string name, Curve on)
    {
        var r = s.Rng.Fork("vacuum:" + name);
        var level = on.Lag(0.5, 0.9);
        var y = Dsp.Shaped(s.N, s.Fs, r, 2, (60, -14), (250, -3), (900, 0), (2500, -9), (8000, -26), (20000, -50));
        var push = s.Wander(r, 0.02, 1.2);
        var loud = s.Wander(r, 0.18, 1.5).Map(v => Math.Exp(v));
        Dsp.AddTone(y, s.Fs, r, t => 415 * (1 + push[t]) * (0.3 + 0.7 * level[t]), _ => 0.9, 3);
        Dsp.AddTone(y, s.Fs, r, t => 830 * (1 + push[t]) * (0.3 + 0.7 * level[t]), _ => 0.4, 3);
        Dsp.Gain(y, s.Fs, level * loud);
        return y;
    }

    /// <summary>Rain on the window: hiss whose strength drifts, and single drops.</summary>
    public static float[] Rain(Scene s, string name)
    {
        var r = s.Rng.Fork("rain:" + name);
        var y = Dsp.Shaped(s.N, s.Fs, r, 1.5, (60, -12), (400, -6), (1500, 0), (5000, 0), (12000, -6), (20000, -14));
        Dsp.Gain(y, s.Fs, s.Wander(r, 0.35, 16).Map(v => Math.Exp(v)));
        for (var t = r.Exp(0.2); t < s.Seconds - 0.1; t += r.Exp(0.14))
            Dsp.AddImpact(y, s.Fs, r, t, 2.5 * Math.Exp(0.6 * r.N()), (r.LogU(500, 4500), r.U(0.002, 0.008), 1));
        return y;
    }

    /// <summary>Music through a wall: only the bass and the beat arrive.</summary>
    public static float[] WallMusic(Scene s, string name, double beatsPerMinute)
    {
        var r = s.Rng.Fork("music:" + name);
        var y = s.Buffer();
        var beat = 60 / beatsPerMinute;
        double[] notes = [41.2, 49, 55, 61.7, 73.4, 82.4];
        var tune = Enumerable.Range(0, 8).Select(_ => notes[r.I(0, 5)]).ToArray();
        for (int k = 0; k * beat < s.Seconds - 1; k++)
        {
            var bar = k / 4;
            if (bar % 24 is 7 or 20) continue; // a break
            Dsp.AddImpact(y, s.Fs, r, k * beat, 1.2, (52, 0.05, 1), (105, 0.02, 0.4));
            Dsp.AddImpact(y, s.Fs, r, k * beat + beat / 2, 0.8, (tune[k % 8], 0.16, 1), (tune[k % 8] * 2, 0.1, 0.5), (tune[k % 8] * 3, 0.06, 0.2));
        }
        return y;
    }

    /// <summary>Washing machine: the drum turns to and fro, then a long spin that speeds up in stages.</summary>
    public static float[] Washing(Scene s, string name, double spinAt)
    {
        var r = s.Rng.Fork("washing:" + name);
        var speed = s.Fn(t => t < spinAt ? (t % 14 < 9 ? 0.9 : 0) : Math.Min(18, 4 + Math.Floor((t - spinAt) / 14) * 4)).Lag(1.2, 1);
        var y = s.Buffer();
        foreach (var (order, db) in new[] { (1.0, 0.0), (2, -7), (11, -8), (22, -14) })
        {
            var flutter = s.Wander(r, 1.5, 0.8);
            Dsp.AddTone(y, s.Fs, r, t => speed[t] * order, t => 1.41 * Math.Pow(speed[t] / 18, 1.2) * Math.Pow(10, (db + flutter[t]) / 20), 0.5);
        }
        var rush = Dsp.Shaped(s.N, s.Fs, r, 2, (40, 0), (200, -3), (800, -8), (3000, -24), (20000, -60));
        Dsp.Gain(rush, s.Fs, speed.Map(v => Math.Pow(v / 18, 1.4)));
        Dsp.Mix(y, rush, 0.8);
        return y;
    }

    /// <summary>A dog in the yard.</summary>
    public static float[] Dog(Scene s, string name, double everySeconds)
    {
        var r = s.Rng.Fork("dog:" + name);
        var y = s.Buffer();
        for (var t = r.Exp(everySeconds); t < s.Seconds - 4; t += 2 + r.Exp(everySeconds))
        {
            for (var k = 0; k < r.I(1, 7); k++)
            {
                double f0 = r.U(380, 620), length = r.U(0.09, 0.2), at = t + k * r.U(0.32, 0.5), phase = 0;
                int a = (int)(at * s.Fs), n = (int)(length * s.Fs);
                for (var i = 0; i < n && a + i < y.Length; i++)
                {
                    var x = (double)i / n;
                    phase += f0 * (1 + 0.35 * Math.Sin(Math.PI * x)) / s.Fs;
                    var p = phase % 1;
                    y[a + i] += (float)((p < 0.4 ? 1 - 5 * p * (0.4 - p) * 5 : -0.6) * Math.Sin(Math.PI * x) * 0.7 + 0.25 * (r.U() - 0.5) * Math.Sin(Math.PI * x));
                }
            }
        }
        Biquad.LowPass(s.Fs, 2600).Run(y);
        return y;
    }

    /// <summary>A lamp driver or ballast: buzz on twice the mains frequency with strong high harmonics.</summary>
    public static float[] LampBuzz(Scene s, string name, double mainsHz, Curve on)
    {
        var r = s.Rng.Fork("lamp:" + name);
        return PcSources.Hum(s, name, mainsHz * 2, on, [.. Enumerable.Range(1, 22).Select(k => (k, -0.7 * k + 3 * r.N()))]);
    }

    /// <summary>Tones of an animal repeller or a bad monitor: a high tone that sweeps up and down by itself.</summary>
    public static float[] Sweeper(Scene s, string name, double hz, double width, double period)
    {
        var r = s.Rng.Fork("sweep:" + name);
        var y = s.Buffer();
        Dsp.AddTone(y, s.Fs, r, t => hz * (1 + width * Math.Sin(2 * Math.PI * t / period)), _ => 1, 1);
        return y;
    }

    /// <summary>A fan controller that cannot settle: the speed swings although the load is constant.</summary>
    public static Curve Hunting(Scene s, double middle, double swing, double period)
    {
        var r = s.Rng.Fork("hunting");
        var wander = s.Wander(r, 0.08, 20);
        double phase = 0;
        return s.Fn(_ => middle + swing * Math.Sin(phase += 2 * Math.PI / (period * Curve.Rate))).Zip(wander, (v, w) => v * (1 + 0.05 * w));
    }
}
