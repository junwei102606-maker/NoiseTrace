using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Blind.Synthesis;

/// <summary>A stretch of use: how busy the parts are (0..1), frames per second, disk activity (0..1).</summary>
internal sealed record Phase(double Seconds, double Cpu, double Gpu, double Fps = 0, double Disk = 0, double CpuSpread = 0.05, double GpuSpread = 0.03);

/// <summary>What the user does with the PC during the recording.</summary>
internal sealed record Activity(Curve Cpu, Curve Gpu, Curve Fps, Curve Disk)
{
    /// <summary>Strings phases together until the recording is full and adds the restlessness of real programs.</summary>
    public static Activity From(Rng rng, double seconds, IEnumerable<Phase> phases)
    {
        var list = new List<(double Start, Phase Phase)>();
        double at = 0;
        foreach (var p in phases)
        {
            list.Add((at, p));
            at += p.Seconds;
            if (at > seconds + 1) break;
        }
        Phase Find(double t)
        {
            for (var i = list.Count - 1; i >= 0; i--) if (list[i].Start <= t) return list[i].Phase;
            return list[0].Phase;
        }
        var cpuNoise = Curve.Wander(rng, seconds, 1, 1.6);
        var gpuNoise = Curve.Wander(rng, seconds, 1, 2.2);
        var fpsNoise = Curve.Wander(rng, seconds, 1, 1.2);
        var diskNoise = Curve.Wander(rng, seconds, 1, 0.8);
        // Now and then something else wakes up for a moment.
        var blips = new double[(int)(seconds * Curve.Rate) + 2];
        for (var t = rng.Exp(12); t < seconds; t += rng.Exp(14))
        {
            var length = rng.U(0.2, 1.8);
            var height = rng.U(0.03, 0.25);
            for (var i = (int)(t * Curve.Rate); i < Math.Min(blips.Length, (t + length) * Curve.Rate); i++) blips[i] = height;
        }
        var cpu = new Curve(seconds, t => Find(t).Cpu).MapT((t, v) => Math.Clamp(v + cpuNoise[t] * Find(t).CpuSpread + blips[(int)(t * Curve.Rate)] * (1 - v), 0.01, 1)).Lag(0.12);
        var gpu = new Curve(seconds, t => Find(t).Gpu).MapT((t, v) => Math.Clamp(v + gpuNoise[t] * Find(t).GpuSpread, 0, 1)).Lag(0.15);
        var fps = new Curve(seconds, t => Find(t).Fps).MapT((t, v) => v <= 0 ? 0 : Math.Max(5, v * (1 + 0.05 * fpsNoise[t])));
        var disk = new Curve(seconds, t => Find(t).Disk).MapT((t, v) => Math.Clamp(v * (1 + 0.4 * diskNoise[t]) + (blips[(int)(t * Curve.Rate)] > 0.12 ? 0.1 : 0), 0, 1));
        return new Activity(cpu, gpu, fps, disk);
    }
}

[Flags]
internal enum Show
{
    None = 0,
    CpuLoad = 1, CpuTemperature = 2, CpuPower = 4, CpuClock = 8, CpuFan = 16,
    GpuLoad = 32, GpuTemperature = 64, GpuPower = 128, GpuClock = 256, GpuFan = 512, GpuFanPercent = 1024,
    BoardTemperature = 2048, CaseFan = 4096, Pump = 8192, Disk = 16384, Fps = 32768, MemoryLoad = 65536, Battery = 131072,
    /// <summary>What a program without a driver of its own usually gets to see.</summary>
    Basic = CpuLoad | GpuLoad | GpuTemperature | GpuPower | GpuClock | GpuFanPercent | MemoryLoad | Disk,
    /// <summary>With access to the processor and board sensors, but without the case fans.</summary>
    Desktop = Basic | CpuTemperature | CpuPower | CpuClock | CpuFan | GpuFan | BoardTemperature,
    Full = Desktop | CaseFan,
    /// <summary>Notebooks usually keep their fan speeds to themselves.</summary>
    Notebook = CpuLoad | CpuTemperature | CpuPower | CpuClock | GpuLoad | MemoryLoad | Disk | Battery,
}

internal sealed record PcSpec
{
    public double Ambient { get; init; } = 24;
    public double CpuIdleW { get; init; } = 18;
    public double CpuMaxW { get; init; } = 110;
    public double GpuIdleW { get; init; } = 14;
    public double GpuMaxW { get; init; } = 210;
    public double CpuKelvinPerWatt { get; init; } = 0.42;
    public double CpuSinkSeconds { get; init; } = 55;
    public double GpuKelvinPerWatt { get; init; } = 0.23;
    public double GpuSinkSeconds { get; init; } = 65;
    public (double Min, double Max) CpuFan { get; init; } = (720, 1850);
    public (double From, double To) CpuFanCurve { get; init; } = (45, 80);
    public (double Min, double Max) GpuFan { get; init; } = (1050, 2300);
    public (double From, double To) GpuFanCurve { get; init; } = (52, 80);
    /// <summary>The graphics card stops its fans when it is cool.</summary>
    public bool GpuFanStops { get; init; } = true;
    public (double Min, double Max) CaseFan { get; init; } = (650, 1150);
    public (double From, double To) CaseFanCurve { get; init; } = (45, 78);
    public double Hysteresis { get; init; } = 3;
    public double SpinUpSeconds { get; init; } = 1.6;
    public double SpinDownSeconds { get; init; } = 4;
}

/// <summary>
/// Power, heat and fan control of an invented PC. Heat lags behind power, fans lag behind heat and do not follow every wiggle.
/// </summary>
internal sealed class Pc
{
    public Pc(Scene scene, PcSpec spec, Activity activity)
    {
        Scene = scene;
        Spec = spec;
        Activity = activity;
        var r = scene.Rng.Fork("pc");
        // The processor may draw more than its long-term limit for the first half minute of a load.
        var limit = activity.Cpu.Lag(18, 25).Map(v => 1.18 - 0.22 * v);
        CpuPower = (activity.Cpu.Map(v => spec.CpuIdleW + (spec.CpuMaxW - spec.CpuIdleW) * Math.Pow(v, 0.8)) * limit).Lag(0.05);
        var restless = scene.Wander(r, 0.03, 0.7);
        GpuPower = (activity.Gpu.Map(v => spec.GpuIdleW + (spec.GpuMaxW - spec.GpuIdleW) * Math.Pow(v, 1.15)) * restless.Map(v => 1 + v)).Lag(0.08);
        SystemPower = CpuPower.Zip(GpuPower, (a, b) => (a + b + 38) / 0.9);

        var caseHeat = SystemPower.Map(w => w * 0.022).Lag(170, 170, SystemPower.V[..Math.Min(500, SystemPower.V.Length)].Average() * 0.022);
        CpuTemperature = Heat(CpuPower, spec.CpuKelvinPerWatt, 0.45, 1.8, spec.CpuSinkSeconds, spec.Ambient).Zip(caseHeat, (a, b) => Throttle(a + b, 88));
        GpuTemperature = Heat(GpuPower, spec.GpuKelvinPerWatt, 0.3, 3, spec.GpuSinkSeconds, spec.Ambient).Zip(caseHeat, (a, b) => Throttle(a + b, 80));
        BoardTemperature = caseHeat.Map(v => spec.Ambient + 8 + v);
        CpuFan = Control(r.Fork("cpu-fan"), CpuTemperature, spec.CpuFanCurve, spec.CpuFan, false);
        GpuFan = Control(r.Fork("gpu-fan"), GpuTemperature, spec.GpuFanCurve, spec.GpuFan, spec.GpuFanStops);
        CaseFan = Control(r.Fork("case-fan"), CpuTemperature.Zip(GpuTemperature, Math.Max).Lag(6), spec.CaseFanCurve, spec.CaseFan, false);
        PsuFan = Control(r.Fork("psu-fan"), SystemPower.Lag(25), (140, 420), (600, 1500), false);
        PumpRpm = scene.Wander(r.Fork("pump"), 9, 5).Map(v => 2750 + v);
    }

    public Scene Scene { get; }
    public PcSpec Spec { get; }
    public Activity Activity { get; set; }
    public Curve CpuPower { get; set; }
    public Curve GpuPower { get; set; }
    public Curve SystemPower { get; set; }
    public Curve CpuTemperature { get; set; }
    public Curve GpuTemperature { get; set; }
    public Curve BoardTemperature { get; set; }
    public Curve CpuFan { get; set; }
    public Curve GpuFan { get; set; }
    public Curve CaseFan { get; set; }
    public Curve PsuFan { get; set; }
    public Curve PumpRpm { get; set; }

    private static Curve Heat(Curve power, double kelvinPerWatt, double fastShare, double fastSeconds, double sinkSeconds, double ambient)
    {
        // Starts warm from whatever happened before the recording.
        var start = power.V[..Math.Min(250, power.V.Length)].Average();
        var fast = power.Lag(fastSeconds, fastSeconds, start);
        var slow = power.Lag(sinkSeconds, sinkSeconds * 1.15, start);
        return fast.Zip(slow, (f, s) => ambient + kelvinPerWatt * (fastShare * f + (1 - fastShare) * s));
    }

    /// <summary>Near its limit a chip slows down, so the temperature hardly rises any further.</summary>
    private static double Throttle(double t, double limit) => t <= limit ? t : limit + 9 * Math.Tanh((t - limit) / 18);

    /// <summary>Temperature to fan speed with hysteresis, limited slew and the small unrest of a real motor.</summary>
    public Curve Control(Rng r, Curve temperature, (double From, double To) range, (double Min, double Max) rpm, bool stops)
    {
        var held = temperature.V[0];
        var running = !stops || held > range.From + 4;
        var target = temperature.Map(t =>
        {
            if (t > held) held = t;
            else if (t < held - Spec.Hysteresis) held = t + Spec.Hysteresis;
            if (stops)
            {
                if (held > range.From + 4) running = true;
                else if (held < range.From - 5) running = false;
            }
            if (!running) return 0;
            var x = Math.Clamp((held - range.From) / (range.To - range.From), 0, 1);
            return rpm.Min + (rpm.Max - rpm.Min) * x;
        });
        var wander = Scene.Wander(r, r.U(0.0015, 0.005), r.U(2, 9));
        return target.Lag(Spec.SpinUpSeconds, Spec.SpinDownSeconds).Zip(wander, (v, w) => v < 60 ? 0 : v * (1 + w));
    }

    /// <summary>Adds the sensors a monitoring program would show, each with its own delay, step size and noise.</summary>
    public void AddSensors(Show show, double missing = 0.004, IReadOnlyList<(double, double)>? stuckFan = null, int unusedFanHeaders = 0)
    {
        var s = Scene;
        var r = s.Rng.Fork("sensor-set");
        SensorBehaviour B(double quantum, double noise, double lagLow, double lagHigh, double average = 0) =>
            new() { Quantum = quantum, Noise = noise, LagSeconds = r.U(lagLow, lagHigh), AverageSeconds = average, Missing = missing };
        void Add(Show flag, string id, HardwareKind h, SensorKind k, SensorRole role, string name, Curve c, SensorBehaviour b, int index = 0, double? window = null)
        {
            if (show.HasFlag(flag)) s.AddSensor(Sensors.Describe(id, h, k, role, name, index, window), c, b);
        }

        Add(Show.CpuLoad, "cpu0/load", HardwareKind.Cpu, SensorKind.Load, SensorRole.CpuLoad, "Total", Activity.Cpu * 100, B(0.1, 0.8, 0.2, 1, 1));
        Add(Show.CpuTemperature, "cpu0/temperature", HardwareKind.Cpu, SensorKind.Temperature, SensorRole.CpuTemperature, "Package", CpuTemperature, B(r.Pick(0.125, 0.5, 1), 0.3, 0.2, 1.2));
        Add(Show.CpuPower, "cpu0/power", HardwareKind.Cpu, SensorKind.Power, SensorRole.CpuPower, "Package", CpuPower, B(0.01, 0.4, 0.2, 0.9, 1), 0, 1);
        Add(Show.CpuClock, "cpu0/clock", HardwareKind.Cpu, SensorKind.Clock, SensorRole.CpuClock, "Average", Activity.Cpu.Lag(1.5).Map(v => 1300 + 3300 * Math.Min(1, 2.2 * v) - 350 * v), B(25, 70, 0.2, 1));
        Add(Show.GpuLoad, "gpu0/load", HardwareKind.Gpu, SensorKind.Load, SensorRole.GpuLoad, "Core", Activity.Gpu * 100, B(1, 0.6, 0.3, 1.2, 1));
        Add(Show.GpuTemperature, "gpu0/temperature", HardwareKind.Gpu, SensorKind.Temperature, SensorRole.GpuTemperature, "Core", GpuTemperature, B(1, 0.15, 0.2, 1));
        Add(Show.GpuPower, "gpu0/power", HardwareKind.Gpu, SensorKind.Power, SensorRole.GpuPower, "Board", GpuPower, B(0.01, 0.5, 0.2, 1.4, 1), 0, 1);
        Add(Show.GpuClock, "gpu0/clock", HardwareKind.Gpu, SensorKind.Clock, SensorRole.GpuCoreClock, "Core", Activity.Gpu.Lag(0.8).Map(v => v < 0.04 ? 210 : 1500 + 1100 * Math.Min(1, 1.6 * v) - 160 * v), B(15, 6, 0.2, 0.9));
        var gpuFanLag = r.U(0.6, 2.2);
        Add(Show.GpuFan, "gpu0/fan-rpm", HardwareKind.Gpu, SensorKind.FanRpm, SensorRole.GpuFanRpm, "Fan 1", GpuFan, B(r.Pick(1, 10, 30), 7, gpuFanLag, gpuFanLag));
        Add(Show.GpuFanPercent, "gpu0/fan-percent", HardwareKind.Gpu, SensorKind.FanPercent, SensorRole.GpuFanPercent, "Fan 1", GpuFan * (100 / (Spec.GpuFan.Max * 1.35)), B(1, 0, 0.3, 1.5));
        var fan = 0;
        Add(Show.CpuFan, "board0/fan1", HardwareKind.Motherboard, SensorKind.FanRpm, SensorRole.CpuFanRpm, "Fan #1", CpuFan,
            B(r.Pick(1, 5, 15), 6, 0.6, 2.8) with { Stuck = stuckFan ?? [] }, fan++);
        Add(Show.CaseFan, "board0/fan2", HardwareKind.Motherboard, SensorKind.FanRpm, SensorRole.CaseFanRpm, "Fan #2", CaseFan, B(r.Pick(1, 5, 15), 5, 0.6, 2.8), fan++);
        for (var i = 0; i < unusedFanHeaders; i++)
            s.AddSensor(Sensors.Describe($"board0/fan{fan + 2}", HardwareKind.Motherboard, SensorKind.FanRpm, SensorRole.CaseFanRpm, $"Fan #{fan + 2}", fan++), s.Constant(0), new SensorBehaviour());
        Add(Show.Pump, "cooling0/pump", HardwareKind.Cooling, SensorKind.FanRpm, SensorRole.PumpRpm, "Pump", PumpRpm, B(r.Pick(1, 30), 8, 0.6, 2.5));
        Add(Show.BoardTemperature, "board0/temperature", HardwareKind.Motherboard, SensorKind.Temperature, SensorRole.MotherboardTemperature, "Temperature #1", BoardTemperature, B(r.Pick(0.5, 1), 0.1, 0.5, 2));
        var memory = r.U(28, 55);
        Add(Show.MemoryLoad, "memory0/load", HardwareKind.Memory, SensorKind.Load, SensorRole.MemoryLoad, "Memory", (Activity.Gpu + Activity.Cpu).Lag(14).Map(v => memory + 9 * v), B(0.1, 0.1, 0.1, 0.8));
        Add(Show.Disk, "drive0/activity", HardwareKind.Storage, SensorKind.Load, SensorRole.DiskActivity, "Activity", Activity.Disk * 100, B(0.1, 0.5, 0.2, 1.2, 1));
        Add(Show.Disk, "drive0/throughput", HardwareKind.Storage, SensorKind.Throughput, SensorRole.DiskThroughput, "Throughput", Activity.Disk.Map(v => 160 * v * v), B(0.1, 0.3, 0.2, 1.2, 1));
        Add(Show.Fps, "frames", HardwareKind.System, SensorKind.FrameRate, SensorRole.FrameRate, "Frame rate", Activity.Fps, B(1, 1, 0.3, 1, 1));
    }

    /// <summary>Mains and battery. <paramref name="ac"/> is 1 while the charger is connected.</summary>
    public void AddBattery(Curve ac, double level, double chargeWatts)
    {
        var s = Scene;
        var state = ac.Map(v => v > 0.5 ? 1 : 0);
        var rate = state.Zip(SystemPower, (a, w) => a > 0.5 ? chargeWatts : -Math.Max(6, 0.25 * w)).Lag(1.5);
        double charge = level;
        var levelCurve = rate.Map(w => charge += w / (55 * 3600 * Curve.Rate) * 100);
        s.AddSensor(Sensors.Describe("battery0/ac", HardwareKind.Battery, SensorKind.State, SensorRole.AcOnline, "External power"), state, new SensorBehaviour { LagSeconds = 0.4, Quantum = 1 });
        s.AddSensor(Sensors.Describe("battery0/rate", HardwareKind.Battery, SensorKind.Power, SensorRole.BatteryRate, "Rate"), rate, new SensorBehaviour { LagSeconds = 2.2, Quantum = 0.1, Noise = 0.2, AverageSeconds = 2 });
        s.AddSensor(Sensors.Describe("battery0/level", HardwareKind.Battery, SensorKind.Level, SensorRole.BatteryLevel, "Charge"), levelCurve, new SensorBehaviour { Quantum = 1 });
    }
}
