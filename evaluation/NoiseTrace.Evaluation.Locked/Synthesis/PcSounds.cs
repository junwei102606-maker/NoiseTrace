namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>Vibrating coils and capacitors: current pulses hit mechanical resonances, and converters sing at their own rate.</summary>
internal sealed record CoilSound
{
    /// <summary>Resonances of the coils and the board: frequency, sharpness, relative strength.</summary>
    public (double Hz, double Q, double Db)[] Modes { get; init; } = [(3200, 14, 0), (5900, 18, -3), (9100, 20, -8)];
    /// <summary>Strength of the current pulses. NaN = none.</summary>
    public double PulsesDb { get; init; }
    /// <summary>Own tone of the converter against the pulses. NaN = none.</summary>
    public double ToneDb { get; init; } = double.NaN;
    public double ToneHz { get; init; } = 8200;
    /// <summary>Relative shift of that tone from no load to full load.</summary>
    public double ToneShift { get; init; } = 0.05;
    public double ToneJitter { get; init; } = 0.004;
    /// <summary>Second line, as a multiple of the first. 0 = none.</summary>
    public double SecondTone { get; init; }
    /// <summary>How steeply the sound grows with the current.</summary>
    public double Exponent { get; init; } = 1.3;
    /// <summary>Irregularity of the pulses, share of their distance.</summary>
    public double Jitter { get; init; } = 0.015;

    /// <param name="drive">Current 0..1.</param>
    /// <param name="pulses">Current pulses per second at a tick (pictures per second, timer interrupts, twice the mains frequency).</param>
    /// <param name="duty">Share of the time between two pulses in which the current flows.</param>
    public float[] Render(Ctx c, Func<int, double> drive, Func<int, double> pulses, Func<int, double> duty)
    {
        var r = c.R;
        var x = c.Silence();
        double Strength(int tick) => Math.Pow(Math.Clamp(drive(tick), 0, 1.5), Exponent);
        if (!double.IsNaN(PulsesDb))
        {
            // One period consists of several work steps; their pattern stays for a while and changes with the scene.
            const int parts = 5;
            var at = new double[parts];
            var height = new double[parts];
            void Scene()
            {
                for (var p = 0; p < parts; p++) { at[p] = p == 0 ? 0 : r.In(0.04, 0.96); height[p] = p == 0 ? 1 : 0.65 * r.Normal(); }
            }
            Scene();
            var nextScene = r.In(3, 9);
            var excite = c.Silence();
            for (var t = 0.001; t < c.Pc.Seconds;)
            {
                var tick = (int)(t * Rate.Control);
                var rate = pulses(tick);
                var strength = Strength(tick);
                if (rate < 8 || strength < 1e-4) { t += 0.02; continue; }
                if (t > nextScene) { Scene(); nextScene = t + r.In(3, 9); }
                var period = 1 / rate * Math.Max(0.4, 1 + Jitter * r.Normal());
                var on = Math.Clamp(duty(tick), 0.05, 0.95);
                var h = strength * (1 + 0.08 * r.Normal());
                for (var p = 0; p < parts; p++)
                {
                    Buffers.AddPulse(excite, (t + at[p] * on * period) * Rate.Audio, h * height[p]);
                }
                Buffers.AddPulse(excite, (t + on * period) * Rate.Audio, -h);
                t += period;
            }
            var ring = Buffers.Resonate(excite, Modes);
            Normalise(ring, c);
            Buffers.AddTo(x, ring, Math.Pow(10, PulsesDb / 20));
        }
        if (!double.IsNaN(ToneDb))
        {
            var flutter = r.Wander(c.Ticks + 2, Rate.Control, 0.5);
            var tone = c.Silence();
            double Hz(int i) => ToneHz * (1 + ToneShift * (drive(i) - 0.5));
            double Amp(int i) => Strength(i) * (1 + 0.12 * flutter[Math.Min(i, c.Ticks)]);
            Tones.Line(tone, r, c.Ticks, Hz, Amp, ToneJitter);
            if (SecondTone > 0) Tones.Line(tone, r, c.Ticks, i => Hz(i) * SecondTone, i => 0.45 * Amp(i), ToneJitter);
            Normalise(tone, c);
            Buffers.AddTo(x, tone, Math.Pow(10, ToneDb / 20));
        }
        return x;
    }

    /// <summary>Unit strength in the loud seconds, so that the decibel values of the parts can be compared.</summary>
    private static void Normalise(float[] x, Ctx c)
    {
        var size = Rate.Audio;
        var blocks = new double[Math.Max(1, x.Length / size)];
        for (var b = 0; b < blocks.Length; b++) blocks[b] = Buffers.Rms(x.AsSpan(b * size, Math.Min(size, x.Length - b * size)));
        Array.Sort(blocks);
        var loud = blocks[(int)(0.9 * (blocks.Length - 1))];
        if (loud > 1e-9) Buffers.Scale(x, 1 / loud);
    }
}

/// <summary>A rotor with blades, or a pump: air noise, blade tone with harmonics, unbalance, motor tone, bearing and rattle.</summary>
internal sealed record RotorSound
{
    public int Blades { get; init; } = 9;
    /// <summary>Levels are relative to the air noise at the highest speed.</summary>
    public double ToneDb { get; init; } = -10;
    public double Rolloff { get; init; } = 6;
    public double UnbalanceDb { get; init; } = -14;
    /// <summary>Tone of the motor in vibrations per turn. 0 = inaudible.</summary>
    public int MotorOrder { get; init; }
    public double MotorDb { get; init; } = -12;
    /// <summary>Grinding of a worn bearing. NaN = healthy.</summary>
    public double BearingDb { get; init; } = double.NaN;
    /// <summary>Something touches the rotor. NaN = nothing.</summary>
    public double TicksDb { get; init; } = double.NaN;
    public int TicksPerTurn { get; init; } = 1;
    public (double Hz, double Q, double Db)[] Resonances { get; init; } = [];
    /// <summary>Level grows with 10 × this × log10 of the speed.</summary>
    public double Power { get; init; } = 5.5;
    public int Rotors { get; init; } = 1;
    /// <summary>Relative difference in speed between equal rotors; makes them beat.</summary>
    public double Detune { get; init; } = 0.006;
    public double Wander { get; init; } = 0.0025;
    public bool Air { get; init; } = true;

    public float[] Render(Ctx c, Track rpm)
    {
        var r = c.R;
        var top = Math.Max(rpm.High(), 1);
        double Grow(int i, double power) => rpm.Tick(i) < 60 ? 0 : Math.Pow(rpm.Tick(i) / top, power / 2);
        var x = c.Silence();
        if (Air)
        {
            var air = r.White(x.Length);
            // Air noise gets brighter with the speed.
            Biquad a = Biquad.Slope(500), b = Biquad.Slope(3800), h = Biquad.HighPass(70, 0.6);
            for (var tick = 0; tick * Rate.SamplesPerTick < x.Length; tick++)
            {
                if (tick % 10 == 0) a.Retune(Biquad.Slope(120 + 0.42 * Math.Max(300, rpm.Tick(tick))));
                var end = Math.Min(x.Length, (tick + 1) * Rate.SamplesPerTick);
                for (var i = tick * Rate.SamplesPerTick; i < end; i++) air[i] = (float)h.Step(b.Step(a.Step(air[i])));
            }
            var gust = r.Wander(c.Ticks + 2, Rate.Control, 0.8);
            Tones.Shape(air, i => Grow(i, Power) * (1 + 0.04 * gust[Math.Min(i, c.Ticks)]));
            ScaleToTop(air, i => rpm.Tick(i) > 0.93 * top);
            Buffers.AddTo(x, air);
        }

        for (var k = 0; k < Rotors; k++)
        {
            var share = 1 / Math.Sqrt(Rotors);
            var off = 1 + (Rotors == 1 ? 0 : Detune * (k - (Rotors - 1) / 2.0));
            var w = r.Wander(c.Ticks + 2, Rate.Control, 0.7);
            var turn = new double[c.Ticks + 2];
            for (var i = 0; i < turn.Length; i++) turn[i] = rpm.Tick(i) / 60 * off * (1 + Wander * w[i]);
            var partials = new double[9];
            for (var h = 0; h < partials.Length; h++) partials[h] = 1.414 * Math.Pow(10, (-Rolloff * h + r.In(-3, 3)) / 20);
            var tone = Math.Pow(10, ToneDb / 20) * share;
            Tones.Series(x, r, i => turn[i] * Blades, i => tone * Grow(i, Power + 0.5), partials);
            var low = Math.Pow(10, UnbalanceDb / 20) * share;
            Tones.Series(x, r, i => turn[i], i => low * Grow(i, 4), [1.414, 0.6, 0.3, 0.2]);
            if (MotorOrder > 0)
            {
                var motor = Math.Pow(10, MotorDb / 20) * share;
                Tones.Series(x, r, i => turn[i] * MotorOrder, i => motor * Grow(i, 2.5), [1.414, 0.7, 0.25, 0.1]);
            }
            if (!double.IsNaN(BearingDb)) Buffers.AddTo(x, Bearing(c, turn, Math.Pow(10, BearingDb / 20) * share, i => Grow(i, 2.2)));
            if (!double.IsNaN(TicksDb)) Buffers.AddTo(x, Ticks(c, turn, Math.Pow(10, TicksDb / 20), i => Grow(i, 1.6)));
        }
        foreach (var (hz, q, db) in Resonances) Biquad.Peak(hz, q, db).Run(x);
        return x;
    }

    /// <summary>Rough noise that is modulated by the turning of the shaft and of the ball cage and that comes and goes.</summary>
    private static float[] Bearing(Ctx c, double[] turn, double strength, Func<int, double> grow)
    {
        var r = c.R;
        var x = r.White(c.Samples);
        Biquad low = Biquad.HighPass(r.In(900, 1500)), high = Biquad.LowPass(r.In(4500, 7000)), body = Biquad.Peak(r.In(2000, 3400), 3, 9);
        var mood = r.Wander(c.Ticks + 2, Rate.Control, 4);
        double shaft = 0, cage = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var tick = i / Rate.SamplesPerTick;
            shaft += turn[tick] / Rate.Audio;
            cage += 0.39 * turn[tick] / Rate.Audio;
            var m = 0.45 + 0.4 * Math.Max(0, Fast(shaft)) + 0.35 * Math.Max(0, Fast(cage)) * Math.Max(0, Fast(2 * shaft + 0.2));
            x[i] = (float)(body.Step(high.Step(low.Step(x[i]))) * m);
        }
        Tones.Shape(x, i => grow(i) * Math.Max(0.35, 1 + 0.3 * mood[Math.Min(i, c.Ticks)]));
        Buffers.Scale(x, strength / Math.Max(Buffers.Rms(x), 1e-9));
        return x;
    }

    /// <summary>Sine of whole turns, from a parabola; exact enough to modulate noise.</summary>
    private static double Fast(double turns)
    {
        var t = turns - Math.Floor(turns);
        return t < 0.5 ? 16 * t * (0.5 - t) : -16 * (t - 0.5) * (1 - t);
    }

    private float[] Ticks(Ctx c, double[] turn, double strength, Func<int, double> grow)
    {
        var r = c.R;
        var hits = c.Silence();
        var phase = 0.0;
        var next = 0.0;
        var mood = r.Wander(c.Ticks + 2, Rate.Control, 3);
        for (var i = 0; i < hits.Length; i++)
        {
            var tick = i / Rate.SamplesPerTick;
            phase += turn[tick] * TicksPerTurn / Rate.Audio;
            if (phase < next) continue;
            next = Math.Floor(phase) + 1 + 0.03 * r.Normal();
            var h = grow(tick) * Math.Max(0, 1 + 0.35 * r.Normal() + 0.3 * mood[tick]);
            Buffers.AddPulse(hits, i, h);
        }
        var x = Buffers.Resonate(hits, (r.In(450, 900), 6, -2), (r.In(1700, 2600), 9, 0), (r.In(3800, 5200), 12, -5));
        Buffers.Scale(x, strength / Math.Max(Buffers.Rms(x), 1e-9));
        return x;
    }

    private static void ScaleToTop(float[] x, Func<int, bool> atTop)
    {
        double sum = 0;
        long n = 0;
        for (var tick = 0; tick * Rate.SamplesPerTick < x.Length; tick++)
        {
            if (!atTop(tick)) continue;
            var start = tick * Rate.SamplesPerTick;
            var end = Math.Min(x.Length, start + Rate.SamplesPerTick);
            for (var i = start; i < end; i++) sum += x[i] * (double)x[i];
            n += end - start;
        }
        if (n > 0) Buffers.Scale(x, 1 / Math.Max(Math.Sqrt(sum / n), 1e-12));
    }
}

/// <summary>A hard disk: platters, bearing hiss, head movements, parking.</summary>
internal sealed record DiskSound
{
    public double Rpm { get; init; } = 7200;
    /// <summary>Tone of the platters; the reference are the head movements at full work.</summary>
    public double SpindleDb { get; init; } = -10;
    /// <summary>Drop per harmonic of the spindle.</summary>
    public double Rolloff { get; init; } = 7;
    public double HissDb { get; init; } = -16;
    /// <summary>NaN = head movements cannot be heard.</summary>
    public double SeekDb { get; init; }
    /// <summary>Seconds between two parkings of the heads while the disk has nothing to do. 0 = never.</summary>
    public double ParkEvery { get; init; }
    public double ParkDb { get; init; } = 4;
    /// <summary>A disk that is screwed to thin metal: resonance of the cage near the spindle or its harmonics.</summary>
    public (double Hz, double Q, double Db)[] Cage { get; init; } = [];
    /// <summary>A second disk of the same kind; the small difference in speed makes the hum swell.</summary>
    public double TwinHz { get; init; }

    public float[] Render(Ctx c, Track spin, Track seeks)
    {
        var r = c.R;
        var x = c.Silence();
        var hz = Rpm / 60;
        double[] partials = [1.414, 0, 0, 0, 0, 0, 0, 0];
        for (var h = 1; h < partials.Length; h++) partials[h] = 1.414 * Math.Pow(10, (-Rolloff * h + r.In(-4, 4)) / 20);
        var spindle = Math.Pow(10, SpindleDb / 20);
        Tones.Series(x, r, i => hz * spin.Tick(i), i => spindle * Math.Pow(spin.Tick(i), 2), partials);
        if (TwinHz > 0) Tones.Series(x, r, i => (hz + TwinHz) * spin.Tick(i), i => 0.8 * spindle * Math.Pow(spin.Tick(i), 2), partials);
        if (!double.IsNaN(HissDb))
        {
            var hiss = Tones.Noise(c, Biquad.HighPass(800), Biquad.LowPass(6500), Biquad.Peak(r.In(2500, 4200), 2, 6));
            Tones.Shape(hiss, i => Math.Pow(spin.Tick(i), 2.5));
            Buffers.AddTo(x, hiss, Math.Pow(10, HissDb / 20));
        }

        var hits = c.Silence();
        var any = false;
        if (!double.IsNaN(SeekDb))
        {
            var perSeek = Math.Pow(10, SeekDb / 20);
            for (var t = 0.05; t < c.Pc.Seconds - 0.05;)
            {
                var rate = seeks.At(t);
                if (rate < 0.5 || spin.At(t) < 0.95) { t += 0.02; continue; }
                // The arm is accelerated and braked; long ways take longer and hit harder.
                var way = Math.Pow(r.Next(), 1.6);
                var seconds = 0.0025 + 0.011 * Math.Sqrt(way);
                var h = perSeek * (0.25 + 0.9 * Math.Sqrt(way)) * (r.Chance(0.5) ? 1 : -1);
                Buffers.AddPulse(hits, t * Rate.Audio, h);
                Buffers.AddPulse(hits, (t + seconds) * Rate.Audio, -0.85 * h);
                any = true;
                t += seconds + r.Wait(rate);
            }
        }
        if (ParkEvery > 0)
        {
            var idle = 0.0;
            var parked = false;
            for (var tick = 0; tick < c.Ticks - 10; tick++)
            {
                if (seeks.Tick(tick) > 0.5 || spin.Tick(tick) < 0.95) { idle = 0; if (parked && spin.Tick(tick) >= 0.95) Click(tick, 0.5); parked = false; continue; }
                idle += 1.0 / Rate.Control;
                if (idle < ParkEvery) continue;
                // Windows keeps waking such disks up, so they park again and again.
                Click(tick, parked ? 0.6 : 1);
                parked = !parked;
                idle = parked ? ParkEvery - r.In(0.6, 2.5) : r.In(0, 0.5);
            }
        }
        for (var tick = 1; tick < c.Ticks - 20; tick++)
        {
            if (spin.Tick(tick - 1) >= 0.999 && spin.Tick(tick) < 0.999 || spin.Tick(tick - 1) < 0.999 && spin.Tick(tick) >= 0.999) Click(tick, 1);
        }
        if (any) Buffers.AddTo(x, Buffers.Resonate(hits, (r.In(210, 330), 4, -6), (r.In(700, 1000), 6, 0), (r.In(1500, 2300), 7, -3), (r.In(3300, 4600), 9, -9)), 0.35);
        foreach (var (f, q, db) in Cage) Biquad.Peak(f, q, db).Run(x);
        return x;

        void Click(int tick, double strength)
        {
            var at = (tick / (double)Rate.Control + r.In(0, 0.018)) * Rate.Audio;
            var h = Math.Pow(10, ParkDb / 20) * strength * r.In(0.85, 1.15);
            Buffers.AddPulse(hits, at, h);
            Buffers.AddPulse(hits, at + r.In(0.006, 0.011) * Rate.Audio, -0.7 * h);
            Buffers.AddPulse(hits, at + r.In(0.018, 0.03) * Rate.Audio, 0.35 * h);
            any = true;
        }
    }

    /// <summary>Speed of a disk that goes to sleep and wakes up at the given times.</summary>
    public static Func<double, double, double> Sleep(params (double Down, double Up)[] pauses) => (t, _) =>
    {
        foreach (var (down, up) in pauses)
        {
            if (t < down || t > up + 7) continue;
            return t < up ? Math.Max(0, 1 - (t - down) / 11) : Math.Max(Math.Max(0, 1 - (up - down) / 11), Math.Min(1, 1 - Math.Exp(-(t - up) / 1.7) + 0.02 * (t - up) / 7));
        }
        return 1;
    };
}
