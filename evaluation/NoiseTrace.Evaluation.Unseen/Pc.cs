using System.Globalization;
using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Unseen;

internal enum Heat { Cpu, Gpu, Board, Fixed }

internal enum Wheel { Large, Card, Small }

/// <summary>A fan with its control curve and its ordinary sound.</summary>
internal sealed record Fan(string Name, Heat Follows, double MinRpm, double MaxRpm, double From, double To, int Blades, double LevelA)
{
    public Wheel Wheel { get; init; } = Wheel.Large;
    /// <summary>Stands still below <see cref="From"/>.</summary>
    public bool StopsWhenCool { get; init; }
    /// <summary>Speeds the firmware chooses between; empty = continuous.</summary>
    public double[] Steps { get; init; } = [];
    public double RiseSeconds { get; init; } = 2.5;
    public double FallSeconds { get; init; } = 5;
    /// <summary>Audibility of the blade tone of the healthy fan at its fastest, dB.</summary>
    public double ToneDb { get; init; } = -1;
    public bool HasReading { get; init; } = true;
    /// <summary>Fixed course instead of a control curve (somebody turns a knob).</summary>
    public (double Time, double Rpm)[] Manual { get; init; } = [];
}

/// <summary>A drive. What Windows says about it and what it is can differ.</summary>
internal sealed record Drive(string Name, bool Spins)
{
    /// <summary>What the drive reports; null = unknown.</summary>
    public bool? Reported { get; init; } = Spins;
    public double Rpm { get; init; } = 7200;
    public bool RpmReported { get; init; } = true;
    public double SpinLevelA { get; init; } = 20;
    /// <summary>Audibility of an ordinary head movement.</summary>
    public double SeekDb { get; init; } = 9;
    public bool HasReading { get; init; } = true;
    /// <summary>Its share of the work in the script (the activity "copy" and the like).</summary>
    public double Work { get; init; } = 1;
}

/// <summary>
/// A PC as far as it can be heard and read: loads after a script, powers, temperatures, fans that follow them, and what the sensors make of
/// it. All curves have 50 values per second.
/// </summary>
internal sealed class Pc
{
    public string CpuName { get; set; } = "AMD Ryzen 5 5600";
    public string? GpuName { get; set; }
    public string BoardName { get; set; } = "B550 mainboard";
    public double CpuIdleW { get; set; } = 14;
    public double CpuMaxW { get; set; } = 88;
    public double GpuIdleW { get; set; } = 14;
    public double GpuMaxW { get; set; } = 210;
    public double CpuHot { get; set; } = 78;
    public double GpuHot { get; set; } = 70;
    public double Ambient { get; set; } = 23;
    public Fan? CpuFan { get; set; }
    public Fan? GpuFan { get; set; }
    public List<Fan> CaseFans { get; } = [];
    public Fan? Pump { get; set; }
    public List<Drive> Drives { get; } = [];
    public bool Battery { get; set; }
    /// <summary>Sound of the fan in the power supply or of anything else that never changes, dB(A).</summary>
    public double ConstantA { get; set; } = 19;
    /// <summary>Audibility of the harmless mains hum in the room, dB; NaN = none.</summary>
    public double HumDb { get; set; } = double.NaN;
    public double MainsHz { get; set; } = 50;

    /// <summary>Temperatures and board fans can be read (administrator and driver).</summary>
    public bool Deep { get; set; } = true;
    public bool HasSystemPower { get; set; }
    public bool HasFrameRate { get; set; }
    public bool HasPlayback { get; set; } = true;
    public bool GpuAverages { get; set; } = true;
    public double Interval { get; set; } = 1;
    public HashSet<SensorRole> Hidden { get; } = [];
    public List<(SensorRole Role, double Start, double End)> Gaps { get; } = [];

    public int N { get; private set; }
    public double Seconds { get; private set; }
    public float[] CpuLoad = [], GpuLoad = [], CpuW = [], GpuW = [], CpuC = [], GpuC = [], HotC = [], BoardC = [], CpuMhz = [], GpuMhz = [], Fps = [], Playback = [], Ac = [], Charge = [], ChargeW = [], TotalW = [];
    public float[] CpuRpm = [], GpuRpm = [], PumpRpm = [];
    public float[][] CaseRpm = [], DriveBusy = [], DriveMb = [];
    /// <summary>1 while the named activity runs.</summary>
    public Dictionary<string, float[]> During { get; } = [];
    public List<(string Name, double Start, double End)> Steps { get; } = [];
    private ulong _seed;

    public static double Length(string script) => Parse(script).Sum(s => s.Seconds);

    private static List<(string Name, double Seconds, double Strength, bool? Ac)> Parse(string script) =>
        [.. script.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(item =>
        {
            var w = item.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool? ac = w.Contains("@ac") ? true : w.Contains("@bat") ? false : null;
            var numbers = w.Skip(1).Where(x => x[0] != '@').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            return (w[0], numbers[0], numbers.Length > 1 ? numbers[1] : 1.0, ac);
        })];

    /// <summary>Steps of the script with the given name as a 0..1 curve.</summary>
    public float[] When(params string[] names) => Curve.Gate(N, 0.6, [.. Steps.Where(s => names.Contains(s.Name)).Select(s => (s.Start, s.End))]);

    public Pc Run(string script, Rng r)
    {
        _seed = r.Next();
        var steps = Parse(script);
        Seconds = steps.Sum(s => s.Seconds);
        N = Curve.Length(Seconds);
        CpuLoad = new float[N]; GpuLoad = new float[N]; Fps = Curve.Flat(N, double.NaN); Playback = new float[N]; Ac = Curve.Flat(N, 1);
        var busy = new float[N];
        CpuMhz = new float[N]; GpuMhz = new float[N];
        const double dt = 1 / Curve.Rate;
        double at = 0, spikeEnd = -1, spike = 0, gate = 0, gateUntil = 0;
        var ac = true;
        float[] slow = Curve.Wander(N, 1, 3.5, r), quick = Curve.Wander(N, 1, 0.25, r), other = Curve.Wander(N, 1, 2, r), third = Curve.Wander(N, 1, 6, r);
        double scene = 0, sceneUntil = 0;
        foreach (var (name, seconds, strength, plugged) in steps)
        {
            ac = plugged ?? ac;
            Steps.Add((name, at, at + seconds));
            for (var i = (int)Math.Ceiling(at * Curve.Rate); i < N && i * dt < at + seconds + (i > (Seconds - 0.05) * Curve.Rate ? 1 : 0); i++)
            {
                var t = i * dt;
                double cpu = 0, gpu = 0, disk = 0, play = 0, fps = double.NaN;
                void Spikes(double perSecond, double low, double high, double longest)
                {
                    if (t > spikeEnd && r.Chance(perSecond * dt)) { spike = r.Range(low, high); spikeEnd = t + r.Range(0.2, longest); }
                    if (t < spikeEnd) cpu += spike;
                }
                // Shots, words, dialogues: sound that comes and goes in stretches.
                double Talk(double on, double off)
                {
                    if (t > gateUntil) { gate = gate > 0 ? 0 : 1; gateUntil = t + (gate > 0 ? r.Range(on * 0.5, on * 1.6) : r.Range(off * 0.4, off * 1.7)); }
                    return gate;
                }
                switch (name)
                {
                    case "idle": cpu = 1.6 + 0.5 * quick[i]; Spikes(0.12, 4, 18, 1.2); gpu = 0.8 + 0.5 * other[i]; break;
                    case "office": cpu = 5 + 2 * slow[i]; Spikes(0.3, 12, 55, 2.4); gpu = 4 + 3 * other[i]; disk = r.Chance(0.6 * dt) ? 60 : 0; break;
                    case "video": cpu = 7 + 2 * slow[i]; Spikes(0.1, 5, 15, 1); gpu = 17 + 4 * other[i]; play = 42 + 12 * other[i] + 14 * quick[i]; break;
                    case "call": cpu = 19 + 5 * slow[i]; gpu = 9 + 3 * other[i]; play = Talk(3.5, 2.6) * (34 + 14 * quick[i]); break;
                    case "game":
                        if (t > sceneUntil) { scene = r.Range(-1, 1); sceneUntil = t + r.Range(4, 11); }
                        cpu = 40 + 9 * scene + 6 * slow[i] + 5 * quick[i]; gpu = 96.5 + 1.3 * quick[i] + 1.5 * scene; fps = (96 - 22 * scene + 7 * slow[i]) * strength;
                        play = 38 + 13 * scene + 16 * quick[i]; disk = r.Chance(0.15 * dt) ? 40 : 0; break;
                    // A game with a frame limit: the graphics card never gets to its limit and follows the picture.
                    case "capped":
                        if (t > sceneUntil) { scene = r.Range(-1, 1); sceneUntil = t + r.Range(3, 9); }
                        cpu = 33 + 6 * scene + 4 * quick[i]; gpu = 58 + 22 * scene + 5 * slow[i]; fps = 60 + 0.4 * quick[i]; play = 35 + 12 * quick[i]; break;
                    case "menu": cpu = 17 + 3 * slow[i]; gpu = 61 + 6 * other[i]; fps = 520 + 60 * slow[i]; play = 22 + 6 * other[i]; break;
                    case "render": cpu = 99 + 0.8 * quick[i]; gpu = 1.5 + other[i]; break;
                    case "compile":
                        if (t > sceneUntil) { scene = r.Range(35, 100); sceneUntil = t + r.Range(1.2, 6); }
                        cpu = scene + 4 * quick[i]; gpu = 2 + other[i]; disk = r.Chance(3 * dt) ? 30 : 0; break;
                    case "compute": gpu = 99 + 0.6 * quick[i]; cpu = 7 + 2 * slow[i]; break;
                    case "both": gpu = 98 + quick[i]; cpu = 97 + 1.5 * quick[i]; break;
                    case "light": cpu = 24 + 5 * slow[i]; gpu = 9 + 4 * other[i]; break;
                    case "copy": disk = 88 + 7 * quick[i]; cpu = 8 + 2 * slow[i]; gpu = 1; break;
                    case "scan": disk = 58 + 14 * other[i] + 8 * quick[i]; cpu = 22 + 7 * slow[i]; gpu = 1; break;
                    case "backup": disk = Talk(6, 2.5) * (70 + 15 * quick[i]) + 4; cpu = 9 + 3 * slow[i]; gpu = 1; break;
                    case "load":  // the start of a game: everything a little, the drive a lot
                        disk = 72 + 16 * quick[i]; cpu = 45 + 15 * slow[i]; gpu = 25 + 10 * other[i]; play = 20 + 5 * quick[i]; break;
                    case "off": break;
                    default: throw new ArgumentException($"Unknown activity {name}.");
                }
                if (name is not ("game" or "menu" or "capped")) (cpu, gpu, disk) = (cpu * strength, gpu * strength, disk * strength);
                else if (name == "game") gpu *= Math.Min(1, 0.35 + 0.65 * strength);
                CpuLoad[i] = (float)Math.Clamp(cpu, 0.2, 100);
                GpuLoad[i] = GpuName is null ? 0 : (float)Math.Clamp(gpu, 0, 100);
                busy[i] = (float)Math.Clamp(disk, 0, 100);
                Playback[i] = (float)Math.Clamp(play, 0, 100);
                Fps[i] = (float)fps;
                Ac[i] = ac ? 1 : 0;
            }
            at += seconds;
        }
        for (var i = N - 1; i > 0 && CpuLoad[i] == 0; i--) (CpuLoad[i], Ac[i]) = (1.5f, ac ? 1 : 0);
        CpuLoad = Curve.Follow(CpuLoad, 0.12, 0.12); GpuLoad = Curve.Follow(GpuLoad, 0.25, 0.2); busy = Curve.Follow(busy, 0.15, 0.25);
        Playback = Curve.Follow(Playback, 0.08, 0.25);
        double cpuRange = CpuMaxW - CpuIdleW, gpuRange = GpuMaxW - GpuIdleW;
        CpuW = Curve.Map(CpuLoad, quick, (l, q) => CpuIdleW + cpuRange * Math.Pow(l / 100, 0.75) * (1 + 0.015 * q));
        GpuW = GpuName is null ? new float[N] : Curve.Map(GpuLoad, other, (l, o) => GpuIdleW + gpuRange * Math.Pow(l / 100, 0.9) * (1 + 0.025 * o));
        CpuMhz = Curve.Map(CpuLoad, quick, (l, q) => l < 12 ? 1100 + 190 * l + 160 * q : 4650 - 4.2 * l + 25 * q);
        GpuMhz = Curve.Map(GpuLoad, quick, (l, q) => l < 6 ? 210 + 40 * l : 1250 + 9.5 * l + 12 * q);
        CpuC = Temperature(CpuW, CpuIdleW, CpuMaxW, Ambient + 12, CpuHot, 0.45, 1.3, 38, third);
        GpuC = Temperature(GpuW, GpuIdleW, GpuMaxW, Ambient + 14, GpuHot, 0.25, 2.5, 24, third);
        HotC = Curve.Map(GpuC, GpuW, (c, w) => c + 4 + 10 * (w - GpuIdleW) / Math.Max(1, gpuRange));
        TotalW = Curve.Map(CpuW, GpuW, (c, g) => (c + g + (Battery ? 7 : 38)) / 0.9);
        BoardC = Curve.Map(Curve.Follow(TotalW, 90, 140), third, (w, q) => Ambient + 8 + 0.035 * w + 0.2 * q);

        CpuRpm = CpuFan is { } cf ? Speed(cf, r) : [];
        GpuRpm = GpuFan is { } gf ? Speed(gf, r) : [];
        PumpRpm = Pump is { } pf ? Speed(pf, r) : [];
        CaseRpm = [.. CaseFans.Select(f => Speed(f, r))];
        DriveBusy = [.. Drives.Select(d => Curve.Map(busy, b => Math.Min(100, d.Work * b + (d.Spins ? 0 : 0.6))))];
        DriveMb = [.. DriveBusy.Select((b, k) => Curve.Map(b, quick, (x, q) => x / 100 * (Drives[k].Spins ? 145 : 900) * (1 + 0.12 * q)))];
        if (Battery)
        {
            Charge = new float[N]; ChargeW = new float[N];
            double level = r.Range(38, 82), rate = Ac[0] > 0 ? 38 : -12;
            for (var i = 0; i < N; i++)
            {
                var goal = Ac[i] > 0 ? Math.Min(46, 56 - 0.35 * level) - 0.12 * (CpuW[i] - CpuIdleW) : -TotalW[i];
                rate += (goal - rate) * 0.02;
                level += rate * dt / 3600 / 56 * 100;
                (Charge[i], ChargeW[i]) = ((float)level, (float)(rate + 0.15 * quick[i]));
            }
        }
        return this;
    }

    private float[] Temperature(float[] watt, double idle, double most, double cool, double hot, double share, double quick, double slow, float[] drift)
    {
        var a = Curve.Follow(watt, quick, quick);
        var b = Curve.Follow(watt, slow, slow * 1.3);
        var c = new float[watt.Length];
        for (var i = 0; i < c.Length; i++) c[i] = (float)(cool + (hot - cool) * (share * (a[i] - idle) + (1 - share) * (b[i] - idle)) / (most - idle) + 0.25 * drift[i]);
        return c;
    }

    private float[] Speed(Fan fan, Rng r)
    {
        var heat = fan.Follows switch { Heat.Cpu => CpuC, Heat.Gpu => GpuC, Heat.Board => BoardC, _ => BoardC };
        var goal = new float[N];
        bool on = !fan.StopsWhenCool;
        var step = 0;
        for (var i = 0; i < N; i++)
        {
            if (fan.Manual.Length > 0)
            {
                goal[i] = (float)fan.Manual.Last(m => m.Time <= i / Curve.Rate).Rpm;
                continue;
            }
            if (fan.Follows == Heat.Fixed) { goal[i] = (float)fan.MinRpm; continue; }
            var x = Math.Clamp((heat[i] - fan.From) / (fan.To - fan.From), 0, 1);
            if (fan.StopsWhenCool) on = heat[i] > fan.From + (on ? -5 : 0);
            if (fan.Steps.Length > 0)
            {
                var place = x * (fan.Steps.Length - 1);
                if (place > step + 0.75 && step < fan.Steps.Length - 1) step++;
                if (place < step - 0.75 && step > 0) step--;
                goal[i] = (float)(on ? fan.Steps[step] : 0);
            }
            else goal[i] = (float)(on ? fan.MinRpm + (fan.MaxRpm - fan.MinRpm) * x : 0);
        }
        var speed = Curve.Follow(goal, fan.RiseSeconds, fan.FallSeconds);
        var wander = Curve.Wander(N, 0.0012, 2.5, r);
        for (var i = 0; i < N; i++) speed[i] = goal[i] == 0 && speed[i] < 250 ? 0 : speed[i] * (1 + wander[i]);
        return speed;
    }

    // ---- what the healthy PC sounds like ----

    private static Shape FanShape(Wheel w, double levelA) => w switch
    {
        Wheel.Large => Shape.Of(levelA, (20, 6), (60, 8), (150, 5), (400, 2), (1000, -3), (2500, -11), (6000, -22), (12000, -34), (20000, -44)),
        Wheel.Card => Shape.Of(levelA, (20, -2), (100, 3), (300, 4), (800, 2), (2000, -4), (5000, -13), (10000, -24), (20000, -38)),
        _ => Shape.Of(levelA, (20, -10), (100, -5), (400, 0), (1200, 3), (3000, 0), (6000, -7), (12000, -18), (20000, -30)),
    };

    private static float[] SpeedDb(float[] rpm, double most, double exponent) => Curve.Map(rpm, v => v < 60 ? -120 : exponent * Math.Log10(v / most));

    /// <summary>Adds the ordinary sound of all parts. Noises first: the levels of tones and clicks are set against them.</summary>
    public void Sound(Scene s)
    {
        var r = new Rng(_seed ^ 0x50F7);
        void Rush(Fan fan, float[] rpm, string name)
        {
            s.Layers.Add(new NoiseLayer { Name = name + " rush", Place = Place.Pc, Trait = SoundCharacter.Airflow, Shape = FanShape(fan.Wheel, fan.LevelA).Rough(0.9, r), Db = SpeedDb(rpm, fan.MaxRpm, 50) });
            var bright = FanShape(fan.Wheel, fan.LevelA);
            for (var i = 0; i < Shape.Points; i++) bright.Db[i] += Math.Clamp(4 * Math.Log2(Shape.Hz[i] / 1000), -20, 12);
            bright.Shift(fan.LevelA - 5 - bright.LevelA());
            s.Layers.Add(new NoiseLayer { Name = name + " hiss", Place = Place.Pc, Trait = SoundCharacter.Airflow, Shape = bright.Rough(0.9, r), Db = SpeedDb(rpm, fan.MaxRpm, 68) });
        }
        var fans = new List<(Fan Fan, float[] Rpm, string Name)>();
        if (CpuFan is { } cf) fans.Add((cf, CpuRpm, "cpu fan"));
        if (GpuFan is { } gf) fans.Add((gf, GpuRpm, "gpu fan"));
        for (var i = 0; i < CaseFans.Count; i++) fans.Add((CaseFans[i], CaseRpm[i], "case fan " + (i + 1)));
        foreach (var (f, rpm, name) in fans) Rush(f, rpm, name);
        if (Pump is { } pump)
            s.Layers.Add(new NoiseLayer { Name = "pump rush", Place = Place.Pc, Trait = SoundCharacter.Airflow, Shape = FanShape(Wheel.Large, pump.LevelA).Rough(1, r), Db = SpeedDb(PumpRpm, pump.MaxRpm, 45) });
        s.Layers.Add(new NoiseLayer { Name = "constant rush", Place = Place.Pc, Trait = SoundCharacter.Airflow, Shape = FanShape(Wheel.Large, ConstantA).Rough(0.8, r), Db = Curve.Flat(N, 0) });
        foreach (var d in Drives.Where(d => d.Spins))
            s.Layers.Add(new NoiseLayer
            {
                Name = "drive rush", Place = Place.Pc, Trait = SoundCharacter.Airflow, Db = Curve.Flat(N, 0),
                Shape = Shape.Of(d.SpinLevelA, (20, 2), (120, 4), (400, 0), (1500, -2), (4000, -4), (8000, -14), (16000, -28)).Rough(1.2, r),
            });

        foreach (var (f, rpm, name) in fans)
        {
            if (rpm.Max() < 200) continue;
            var top = Curve.Quantile(rpm, 0.97);
            var fast = Curve.Map(rpm, v => v > top * 0.93 ? 1 : 0);
            // Blade tone, its octave and a trace of the shaft, all falling steeply with the speed.
            foreach (var (order, below) in new[] { (f.Blades, 0.0), (2 * f.Blades, r.Range(2, 5)), (3 * f.Blades, r.Range(3.5, 8)) })
            {
                var hz = top / 60 * order;
                if (hz < 40 || hz > s.Rate * 0.45) continue;
                var level = s.ToneLevel(hz, f.ToneDb - below, fast, quiet: true);
                s.Layers.Add(new ToneLayer { Name = $"{name} order {order}", Place = Place.Pc, Trait = hz > 1000 ? SoundCharacter.HighTone : SoundCharacter.LowTone, Hz = Curve.Map(rpm, v => v / 60 * order), Db = Curve.Map(rpm, v => v < 200 ? -120 : level + 55 * Math.Log10(v / top)), JitterCents = 3, WobbleDb = 1.4, Seed = r.Next() });
            }
        }
        if (Pump is { } p)
        {
            var top = PumpRpm.Max();
            foreach (var (order, below) in new[] { (6.0, 0.0), (12.0, 3.0) })
            {
                var level = s.ToneLevel(top / 60 * order, p.ToneDb - below, Curve.Map(PumpRpm, v => v > top * 0.93 ? 1 : 0), quiet: true);
                s.Layers.Add(new ToneLayer { Name = $"pump order {order}", Place = Place.Pc, Trait = SoundCharacter.LowTone, Hz = Curve.Map(PumpRpm, v => v / 60 * order), Db = Curve.Map(PumpRpm, v => v < 200 ? -120 : level + 40 * Math.Log10(v / top)), Seed = r.Next() });
            }
        }
        for (var k = 0; k < Drives.Count; k++)
        {
            var d = Drives[k];
            if (!d.Spins) continue;
            foreach (var (order, db) in new[] { (1, -4.0), (2, -2.5), (4, -3.0) })
            {
                var hz = d.Rpm / 60 * order;
                s.Layers.Add(new ToneLayer { Name = $"drive spindle {order}", Place = Place.Pc, Trait = SoundCharacter.LowTone, Hz = Curve.Flat(N, hz), Db = Curve.Flat(N, s.ToneLevel(hz, db + r.Range(-2, 1.5), quiet: true)), JitterCents = 0.3, WobbleDb = 0.4, Seed = r.Next() });
            }
            if (d.SeekDb > -20) s.Layers.Add(Seeks(s, DriveBusy[k], d.SeekDb, r));
        }
        if (!double.IsNaN(HumDb)) Around.Hum(s, HumDb, MainsHz, r);
    }

    /// <summary>Head movements of a healthy drive: many small ones in uneven groups while it works.</summary>
    public static ClickLayer Seeks(Scene s, float[] busy, double audibility, Rng r, double perSecond = 26, bool target = false)
    {
        var grain = new Grain(1900, 1.4, -1, (r.Around(310, 0.2), 5, -3), (r.Around(920, 0.2), 3, -3), (r.Around(2600, 0.2), 1.8, -5)) { Variety = 0.2 };
        var seed = r.Next();
        var level = s.ClickLevel(grain, seed, audibility);
        var events = new List<(double, double)>();
        double t = 0, group = 0, pace = 1;
        // Candidates at the highest possible rate; each is kept as often as the work of this moment asks for.
        while ((t += -Math.Log(1 - r.Unit()) / (perSecond * 1.5)) < s.Seconds)
        {
            var b = Curve.At(busy, t) / 100;
            if (t > group) { pace = r.Range(0.1, 1); group = t + r.Range(0.2, 1.4); }
            if (r.Chance(pace * b * b)) events.Add((t, level + r.Range(-7, 2)));
        }
        return new ClickLayer { Name = "drive seeks", Place = Place.Pc, Target = target, Trait = SoundCharacter.IrregularClicks, Grain = grain, Events = events, Seed = seed };
    }

    // ---- what the sensors say ----

    private sealed record Channel(SensorDescriptor Sensor, Func<double, double, double> Read);

    public TelemetrySeries Telemetry()
    {
        var r = new Rng(_seed ^ 0x7E1E);
        var channels = Channels(r).Where(c => !Hidden.Contains(c.Sensor.Role)).ToList();
        var times = new List<double>();
        var start = r.Range(0.05, 0.4);
        for (var k = 0; ; k++)
        {
            // Ticks do not drift; every poll ends a little later than it was due, now and then much later.
            var t = start + k * Interval + r.Range(0.01, 0.06) + (r.Chance(0.012) ? r.Range(0.1, 0.35) * Interval : 0);
            if (t > Seconds) break;
            times.Add(t);
        }
        var values = channels.Select(_ => new float[times.Count]).ToArray();
        for (var i = 0; i < times.Count; i++)
            for (var c = 0; c < channels.Count; c++)
            {
                var t = times[i];
                var v = channels[c].Read(t, i == 0 ? double.NaN : t - times[i - 1]);
                if (Gaps.Any(g => g.Role == channels[c].Sensor.Role && t >= g.Start && t <= g.End)) v = double.NaN;
                values[c][i] = (float)v;
            }
        return new TelemetrySeries { Sensors = [.. channels.Select(c => c.Sensor)], Time = [.. times], Values = values };
    }

    private static double Mean(float[] c, double from, double to)
    {
        int a = (int)Math.Clamp(from * Curve.Rate, 0, c.Length - 1), b = (int)Math.Clamp(to * Curve.Rate, a, c.Length - 1);
        double sum = 0;
        for (var i = a; i <= b; i++) sum += c[i];
        return sum / (b - a + 1);
    }

    private IEnumerable<Channel> Channels(Rng r)
    {
        SensorDescriptor D(string id, HardwareKind hw, string hwName, SensorKind kind, SensorRole role, string name, string provider, int index = 0, double? window = null) => new()
        {
            Id = id, Hardware = hw, HardwareName = hwName, Kind = kind, Role = role, Name = name, Unit = SensorDescriptor.UnitFor(kind),
            Provider = provider, Origin = DataOrigin.Simulated, HardwareIndex = index, AveragingWindowSeconds = window,
        };
        const string lhm = "LibreHardwareMonitor", win = "Windows";
        double Round(double v, double step) => Math.Round(v / step) * step;
        // Counters are averages since the last poll and have nothing to say at the first one.
        Func<double, double, double> Counter(float[] c, double step) => (t, dt) => double.IsNaN(dt) ? double.NaN : Round(Mean(c, t - dt, t), step);
        Func<double, double, double> Now(float[] c, double step, double noise, double late = 0.15, double low = -1e9, double high = 1e9) => (t, _) => Math.Clamp(Round(Curve.At(c, t - late) + noise * r.Gauss(), step), low, high);

        yield return new(D("pdh/cpu0/load", HardwareKind.Cpu, CpuName, SensorKind.Load, SensorRole.CpuLoad, "Load", win), Counter(CpuLoad, 0.1));
        if (Deep) yield return new(D("lhm/cpu0/temperature/cpu-package", HardwareKind.Cpu, CpuName, SensorKind.Temperature, SensorRole.CpuTemperature, "CPU Package", lhm), Now(CpuC, 1, 0.4));
        yield return new(D("pdh/cpu0/power/package-power", HardwareKind.Cpu, CpuName, SensorKind.Power, SensorRole.CpuPower, "Package power", win), Counter(CpuW, 0.01));
        yield return new(D("pdh/cpu0/clock/effective-clock", HardwareKind.Cpu, CpuName, SensorKind.Clock, SensorRole.CpuClock, "Effective clock", win), Counter(CpuMhz, 1));
        if (GpuName is not null)
        {
            yield return new(D("lhm/gpu0/load/gpu-core", HardwareKind.Gpu, GpuName, SensorKind.Load, SensorRole.GpuLoad, "GPU Core", lhm), Now(GpuLoad, 1, 0.4, 0.15, 0, 100));
            yield return new(D("lhm/gpu0/temperature/gpu-core", HardwareKind.Gpu, GpuName, SensorKind.Temperature, SensorRole.GpuTemperature, "GPU Core", lhm), Now(GpuC, 1, 0.1, 0.4));
            if (!GpuAverages) yield return new(D("lhm/gpu0/temperature/gpu-hot-spot", HardwareKind.Gpu, GpuName, SensorKind.Temperature, SensorRole.GpuHotSpotTemperature, "GPU Hot Spot", lhm), Now(HotC, 1, 0.4, 0.4));
            yield return new(D("lhm/gpu0/power/gpu-package", HardwareKind.Gpu, GpuName, SensorKind.Power, SensorRole.GpuPower, "GPU Package", lhm, 0, GpuAverages ? 1 : null),
                GpuAverages ? (t, _) => Round(Mean(GpuW, t - 1.1, t - 0.1) + 0.6 * r.Gauss(), 0.01) : Now(GpuW, 1, 1.5, 0.2));
            yield return new(D("lhm/gpu0/clock/gpu-core", HardwareKind.Gpu, GpuName, SensorKind.Clock, SensorRole.GpuCoreClock, "GPU Core", lhm), Now(GpuMhz, 15, 4));
            if (GpuFan is { HasReading: true } gf)
            {
                yield return new(D("lhm/gpu0/fan/gpu-fan-1", HardwareKind.Gpu, GpuName, SensorKind.FanRpm, SensorRole.GpuFanRpm, "GPU Fan 1", lhm), Tach(GpuRpm, 1, r));
                if (GpuAverages) yield return new(D("nvml/gpu0/fanpercent/gpu-fan", HardwareKind.Gpu, GpuName, SensorKind.FanPercent, SensorRole.GpuFanPercent, "GPU Fan", "NVML"), (t, _) => Round(Curve.At(GpuRpm, t) / (gf.MaxRpm * 1.25) * 100, 1));
            }
            var used = r.Range(1200, 2600);
            yield return new(D("lhm/gpu0/data/gpu-memory-used", HardwareKind.Gpu, GpuName, SensorKind.DataMegabytes, SensorRole.GpuMemoryUsed, "GPU Memory Used", lhm), (t, _) => Round(used + 55 * Curve.At(GpuLoad, t - 1), 1));
        }
        if (Deep && !Battery) yield return new(D("lhm/motherboard0/temperature/system", HardwareKind.Motherboard, BoardName, SensorKind.Temperature, SensorRole.MotherboardTemperature, "System", lhm), Now(BoardC, 1, 0.15));
        if (CpuFan is { HasReading: true } cf && (Deep || Battery)) yield return new(D("lhm/motherboard0/fan/cpu-fan", HardwareKind.Cooling, BoardName, SensorKind.FanRpm, SensorRole.CpuFanRpm, cf.Name, lhm), Tach(CpuRpm, Battery ? 100 : 0, r));
        if (Pump is { HasReading: true } pump && Deep) yield return new(D("lhm/motherboard0/fan/pump-fan", HardwareKind.Cooling, BoardName, SensorKind.FanRpm, SensorRole.PumpRpm, pump.Name, lhm), Tach(PumpRpm, 0, r));
        for (var i = 0; i < CaseFans.Count; i++)
            if (CaseFans[i].HasReading && Deep) yield return new(D($"lhm/motherboard0/fan/system-fan-{i + 1}", HardwareKind.Cooling, BoardName, SensorKind.FanRpm, SensorRole.CaseFanRpm, CaseFans[i].Name, lhm, i), Tach(CaseRpm[i], 0, r));
        var memory = r.Range(31, 58);
        yield return new(D("windows/memory0/load", HardwareKind.Memory, "Memory", SensorKind.Load, SensorRole.MemoryLoad, "Memory load", win), (t, _) => Round(memory + 0.06 * Curve.At(GpuLoad, t - 2) + 0.05 * Curve.At(CpuLoad, t - 2), 0.1));
        for (var i = 0; i < Drives.Count; i++)
        {
            var d = Drives[i];
            if (!d.HasReading) continue;
            SensorDescriptor Mark(SensorDescriptor x) => x
#if !OLDER
                with { IsSpinningDisk = d.Reported, SpindleRpm = d is { Reported: true, RpmReported: true } ? d.Rpm : null }
#endif
                ;
            yield return new(Mark(D($"pdh/storage{i}/load/activity", HardwareKind.Storage, d.Name, SensorKind.Load, SensorRole.DiskActivity, "Activity", win, i)), Counter(DriveBusy[i], 0.1));
            yield return new(Mark(D($"pdh/storage{i}/throughput/throughput", HardwareKind.Storage, d.Name, SensorKind.Throughput, SensorRole.DiskThroughput, "Throughput", win, i)), Counter(DriveMb[i], 0.01));
        }
        if (Battery)
        {
            yield return new(D("windows/battery0/level/charge-level", HardwareKind.Battery, "Battery", SensorKind.Level, SensorRole.BatteryLevel, "Charge level", win), Now(Charge, 1, 0));
            yield return new(D("windows/battery0/power/charge-rate", HardwareKind.Battery, "Battery", SensorKind.Power, SensorRole.BatteryRate, "Charge rate", win), Now(ChargeW, 0.01, 0.1, 0.8));
            yield return new(D("windows/psu0/state/ac-power", HardwareKind.PowerSupply, "Power supply", SensorKind.State, SensorRole.AcOnline, "AC power", win), (t, _) => Curve.At(Ac, t) > 0.5 ? 1 : 0);
        }
        if (HasFrameRate) yield return new(D("rtss/system0/framerate/frame-rate", HardwareKind.System, "System", SensorKind.FrameRate, SensorRole.FrameRate, "Frame rate", "RTSS"), (t, _) => Fps[(int)Math.Clamp(t * Curve.Rate, 0, N - 1)] is var f && float.IsNaN(f) ? double.NaN : Round(f, 0.1));
        if (HasSystemPower) yield return new(D("pdh/system0/power/platform-power", HardwareKind.System, "System", SensorKind.Power, SensorRole.SystemPower, "Platform power", win), Counter(TotalW, 0.1));
        // Not known to every version that is compared; then it simply does not exist there.
        if (HasPlayback && Enum.TryParse<SensorRole>("PlaybackLevel", out var playback))
            yield return new(D("windows/system0/level/playback", HardwareKind.System, "System", SensorKind.Level, playback, "Playback level", win), Counter(Playback, 0.1));
    }

    /// <summary>A tachometer counts pulses: the reading lags and comes in steps that grow with the speed. Laptops round to hundreds.</summary>
    private static Func<double, double, double> Tach(float[] rpm, double step, Rng r) => (t, _) =>
    {
        var v = Mean(rpm, t - 1.4, t - 0.4);
        if (v < 100) return 0;
        if (step > 0) return Math.Round(v * (1 + 0.002 * r.Gauss()) / step) * step;
        return Math.Round(675000 / Math.Round(675000 / v + 0.35 * r.Gauss()));
    };
}

/// <summary>The kinds of PC the cases are built from. Every one is varied by its random numbers.</summary>
internal static class Build
{
    private static Drive Ssd(Rng r) => new(r.Pick("Samsung SSD 970 EVO", "WD Blue SN570", "Crucial P3", "KIOXIA EXCERIA"), false);

    public static Pc Office(Rng r)
    {
        var pc = new Pc
        {
            CpuName = r.Pick("Intel Core i5-10400", "AMD Ryzen 5 4600G", "Intel Core i5-12500", "Intel Core i3-10100"), BoardName = r.Pick("B460 mainboard", "H610 mainboard", "Q570 mainboard"),
            CpuIdleW = r.Range(6, 12), CpuMaxW = r.Range(58, 90), CpuHot = r.Range(66, 79), Ambient = r.Range(20, 25), ConstantA = r.Range(16, 21),
            CpuFan = new Fan("CPU Fan", Heat.Cpu, r.Range(750, 1100), r.Range(1900, 2500), 45, 80, r.Pick(7, 9, 11), r.Range(33, 38)) { ToneDb = r.Range(-3, 1.5) }, Deep = r.Chance(0.6),
        };
        pc.CaseFans.Add(new Fan("System Fan #1", Heat.Fixed, r.Range(700, 950), 1200, 0, 1, r.Pick(7, 9), r.Range(24, 28)) { ToneDb = r.Range(-4, 1) });
        pc.Drives.Add(Ssd(r));
        return pc;
    }

    public static Pc Gaming(Rng r)
    {
        var pc = new Pc
        {
            CpuName = r.Pick("AMD Ryzen 7 5800X3D", "Intel Core i5-13600K", "AMD Ryzen 5 7600X", "Intel Core i7-12700F"), GpuName = r.Pick("NVIDIA GeForce RTX 3070", "NVIDIA GeForce RTX 4070", "AMD Radeon RX 6800", "NVIDIA GeForce RTX 3060 Ti", "AMD Radeon RX 7700 XT"),
            BoardName = r.Pick("B650 mainboard", "Z690 mainboard", "B550 mainboard"), CpuIdleW = r.Range(18, 30), CpuMaxW = r.Range(95, 150), GpuIdleW = r.Range(9, 24), GpuMaxW = r.Range(170, 270),
            CpuHot = r.Range(72, 84), GpuHot = r.Range(64, 74), Ambient = r.Range(20, 26), ConstantA = r.Range(17, 22),
            CpuFan = new Fan("CPU Fan", Heat.Cpu, r.Range(550, 800), r.Range(1400, 1750), 45, 80, r.Pick(7, 9), r.Range(35, 41)) { ToneDb = r.Range(-4, 1.5) },
            GpuFan = new Fan("GPU Fan", Heat.Gpu, r.Range(850, 1100), r.Range(1700, 2300), 48, 68, r.Pick(9, 11, 13), r.Range(39, 46)) { Wheel = Wheel.Card, StopsWhenCool = r.Chance(0.6), ToneDb = r.Range(-4, 1.5) },
        };
        pc.CaseFans.Add(new Fan("System Fan #1", Heat.Fixed, r.Range(650, 900), 1300, 0, 1, r.Pick(7, 9), r.Range(25, 29)) { ToneDb = r.Range(-4, 0) });
        pc.CaseFans.Add(new Fan("System Fan #2", Heat.Cpu, r.Range(600, 800), r.Range(1100, 1400), 50, 85, 9, r.Range(29, 34)) { RiseSeconds = 5, FallSeconds = 9, ToneDb = r.Range(-4, 0) });
        pc.GpuAverages = pc.GpuName!.StartsWith("NVIDIA", StringComparison.Ordinal);
        pc.Drives.Add(Ssd(r));
        return pc;
    }

    public static Pc Laptop(Rng r)
    {
        var steps = new[] { 0, r.Range(2200, 2600), r.Range(2800, 3100), r.Range(3300, 3700), r.Range(4000, 4500) };
        var pc = new Pc
        {
            CpuName = r.Pick("Intel Core i5-1235U", "AMD Ryzen 7 5700U", "Intel Core i7-1165G7", "AMD Ryzen 5 5625U"), BoardName = "Laptop", CpuIdleW = r.Range(2, 4), CpuMaxW = r.Range(18, 32), CpuHot = r.Range(78, 90), Ambient = r.Range(22, 28),
            CpuFan = new Fan("CPU Fan", Heat.Cpu, 0, steps[4], 46, 84, r.Pick(29, 31, 37), r.Range(38, 44)) { Wheel = Wheel.Small, Steps = steps, RiseSeconds = 1.6, FallSeconds = 3, HasReading = false, ToneDb = r.Range(-4, 1) },
            Battery = true, ConstantA = r.Range(4, 9), Deep = r.Chance(0.4),
        };
        pc.Drives.Add(Ssd(r));
        return pc;
    }

    public static Pc GamingLaptop(Rng r)
    {
        var pc = Laptop(r);
        (pc.CpuName, pc.GpuName) = (r.Pick("Intel Core i7-12700H", "AMD Ryzen 7 6800H"), r.Pick("NVIDIA GeForce RTX 3060 Laptop GPU", "NVIDIA GeForce RTX 4060 Laptop GPU"));
        (pc.CpuIdleW, pc.CpuMaxW, pc.GpuIdleW, pc.GpuMaxW, pc.GpuHot) = (r.Range(6, 11), r.Range(65, 100), r.Range(6, 11), r.Range(85, 125), r.Range(70, 80));
        pc.CpuFan = new Fan("CPU Fan", Heat.Cpu, r.Range(1900, 2300), r.Range(4300, 5200), 48, 86, r.Pick(59, 71, 81), r.Range(42, 47)) { Wheel = Wheel.Small, HasReading = r.Chance(0.5), ToneDb = r.Range(-6, -1) };
        pc.GpuFan = new Fan("GPU Fan", Heat.Gpu, r.Range(1900, 2300), r.Range(4200, 5000), 46, 78, r.Pick(59, 71, 81), r.Range(42, 47)) { Wheel = Wheel.Small, HasReading = false, ToneDb = r.Range(-6, -1) };
        return pc;
    }

    public static Pc Mini(Rng r)
    {
        var pc = new Pc
        {
            CpuName = r.Pick("Intel N100", "AMD Ryzen 7 5800H", "Intel Core i5-1340P"), BoardName = "Mini PC", CpuIdleW = r.Range(4, 7), CpuMaxW = r.Range(22, 48), CpuHot = r.Range(72, 86), Ambient = r.Range(21, 26), ConstantA = r.Range(5, 10),
            CpuFan = new Fan("CPU Fan", Heat.Cpu, r.Range(1500, 2100), r.Range(3200, 4100), 44, 82, r.Pick(9, 11, 23), r.Range(34, 39)) { Wheel = Wheel.Small, ToneDb = r.Range(-4, 1.5) }, Deep = r.Chance(0.4),
        };
        pc.Drives.Add(Ssd(r));
        return pc;
    }

    /// <summary>A home server or an older PC whose disk is its loudest part.</summary>
    public static Pc WithDisk(Rng r)
    {
        var pc = Office(r);
        var rpm = r.Pick(5400.0, 7200.0, 7200.0);
        pc.Drives.Add(new Drive(r.Pick("ST2000DM008", "WDC WD40EFAX", "TOSHIBA DT01ACA100", "ST4000VN006"), true) { Rpm = rpm, SpinLevelA = r.Range(21, 26), SeekDb = r.Range(7, 11), Work = 1, RpmReported = r.Chance(0.7) });
        pc.Drives[0] = pc.Drives[0] with { Work = 0.06 };
        return pc;
    }

    public static Pc Water(Rng r)
    {
        var pc = Gaming(r);
        pc.Pump = new Fan("Pump Fan", Heat.Fixed, r.Range(2350, 2900), 3000, 0, 1, 6, r.Range(21, 25)) { ToneDb = r.Range(-3, 1) };
        pc.CpuFan = pc.CpuFan! with { Follows = Heat.Cpu, RiseSeconds = 7, FallSeconds = 14, From = 48, LevelA = r.Range(32, 36) };
        return pc;
    }

    public static Pc Silent(Rng r)
    {
        var pc = Office(r);
        pc.CpuFan = null;
        pc.CaseFans.Clear();
        pc.ConstantA = r.Range(3, 8);
        pc.CpuHot = r.Range(70, 85);
        return pc;
    }
}
