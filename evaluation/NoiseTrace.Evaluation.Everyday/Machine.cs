using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Everyday;

/// <summary>What sets the speed of a fan.</summary>
internal enum Follows { Cpu, Gpu, Both, Nothing }

/// <summary>One fan (or the group of equal fans behind one reading).</summary>
internal sealed record Fan(SensorRole Role, string Name, int Blades, double Slowest, double Fastest, double LoudnessAtFastest, Follows Follows)
{
    /// <summary>Temperatures at which it starts to speed up and reaches full speed.</summary>
    public double Cool { get; init; } = 45;
    public double Hot { get; init; } = 78;
    /// <summary>Stands still while the part is cool.</summary>
    public bool Stops { get; init; }
    /// <summary>Whether this PC shows its speed at all.</summary>
    public bool Shown { get; init; } = true;
    /// <summary>Blade tone relative to its own rush in the critical band, dB. Healthy fans stay at or below 0.</summary>
    public double BladeTone { get; init; } = -6;
    public double SpeedUp { get; init; } = 2.5;
    public double SlowDown { get; init; } = 6;
    /// <summary>Frequency at which its rush is densest, at 1500 turns per minute.</summary>
    public double RushHz { get; init; } = 420;
}

/// <summary>A drive of the PC.</summary>
/// <param name="Turns">Real turns per minute, 0 for a solid-state drive.</param>
/// <param name="Speed">Megabytes per second when fully busy.</param>
internal sealed record Drive(string Name, double Turns, double Speed)
{
    /// <summary>What Windows says about it; external drives often say nothing.</summary>
    public bool? Spinning { get; init; } = Turns > 0;
    public double? Spindle { get; init; } = Turns > 0 ? Turns : null;
    public bool ShowsActivity { get; init; } = true;
    public bool ShowsThroughput { get; init; } = true;
    /// <summary>Seconds without work after which it stops turning; 0 = never.</summary>
    public double SleepsAfter { get; init; }

    public static Drive Solid(string name = "SSD 1 TB") => new(name, 0, 700);
    public static Drive Disk(double turns, string name = "Hard disk 2 TB") => new(name, turns, turns > 6000 ? 160 : 100);
    public static Drive External(double turns, double sleepsAfter = 0) => new("USB disk", turns, 90) { Spinning = null, Spindle = null, SleepsAfter = sleepsAfter };
}

internal sealed record Pc
{
    public required string Kind { get; init; }
    public required string Cpu { get; init; }
    public required double CpuIdle { get; init; }
    public required double CpuMax { get; init; }
    /// <summary>Temperature after a long time at full power.</summary>
    public required double CpuHot { get; init; }
    public string Gpu { get; init; } = "Integrated graphics";
    /// <summary>Has its own graphics card with its own readings.</summary>
    public bool Card { get; init; }
    public double GpuIdle { get; init; } = 1;
    public double GpuMax { get; init; } = 12;
    public double GpuHot { get; init; } = 60;
    public Fan[] Fans { get; init; } = [];
    /// <summary>One or two drives. The first is busy with <see cref="Work.Disk"/>, the second with <see cref="Work.Second"/>.</summary>
    public Drive[] Drives { get; init; } = [Drive.Solid()];
    public bool Battery { get; init; }
    /// <summary>With the driver, processor temperature and the fans of the board can be read.</summary>
    public bool Driver { get; init; }
    public bool PowerMeter { get; init; } = true;
    public bool Clock { get; init; } = true;
    public double Interval { get; init; } = 1;
    public double HeatSeconds { get; init; } = 70;
    public double Ambient { get; init; } = 26;
    public SensorRole[] Missing { get; init; } = [];

    public static Pc Office(Rng r) => new()
    {
        Kind = "office PC", Cpu = r.Pick("Core i5-12400", "Core i5-10500", "Ryzen 5 5600G", "Core i3-13100"),
        CpuIdle = r.Range(6, 12), CpuMax = r.Range(55, 75), CpuHot = r.Range(62, 72), Driver = r.Chance(0.4), Interval = r.Pick(0.5, 1, 1, 2),
        HeatSeconds = r.Range(45, 80), Ambient = r.Range(23, 28), Clock = r.Chance(0.7), PowerMeter = r.Chance(0.6),
        Fans =
        [
            new(SensorRole.CpuFanRpm, "CPU Fan", r.Pick(7, 7, 9), r.Range(800, 1000), r.Range(2100, 2600), r.Range(37, 41), Follows.Cpu)
                { Cool = r.Range(38, 44), Hot = r.Range(64, 72), BladeTone = r.Range(-7, 1), RushHz = r.Range(380, 520) },
            new(SensorRole.CaseFanRpm, "System Fan #1", r.Pick(7, 9, 11), r.Range(700, 900), r.Range(1000, 1200), r.Range(24, 28), Follows.Cpu)
                { Cool = 45, Hot = 80, BladeTone = r.Range(-7, 0), RushHz = r.Range(280, 400) },
            new(SensorRole.None, "Power supply fan", 7, 750, 900, r.Range(18, 22), Follows.Nothing) { Shown = false, BladeTone = r.Range(-7, 0) },
        ],
    };

    public static Pc Gaming(Rng r) => new()
    {
        Kind = "gaming PC", Cpu = r.Pick("Ryzen 7 5800X3D", "Core i7-13700K", "Ryzen 5 7600X", "Core i5-13600K"),
        CpuIdle = r.Range(18, 32), CpuMax = r.Range(95, 145), CpuHot = r.Range(74, 83), Driver = r.Chance(0.55), Interval = r.Pick(0.5, 1, 1, 2),
        Gpu = r.Pick("GeForce RTX 3060", "GeForce RTX 4070", "Radeon RX 6700 XT", "GeForce RTX 3080"), Card = true,
        GpuIdle = r.Range(10, 22), GpuMax = r.Range(165, 320), GpuHot = r.Range(70, 78), HeatSeconds = r.Range(50, 90), Ambient = r.Range(24, 30), Clock = r.Chance(0.7),
        Fans =
        [
            new(SensorRole.GpuFanRpm, "GPU Fan", r.Pick(9, 11, 13), r.Range(850, 1050), r.Range(1800, 2300), r.Range(40, 44), Follows.Gpu)
                { Cool = r.Range(50, 54), Hot = r.Range(70, 76), Stops = r.Chance(0.6), BladeTone = r.Range(-7, 1), RushHz = r.Range(420, 620) },
            new(SensorRole.CpuFanRpm, "CPU Fan", r.Pick(7, 9, 11), r.Range(600, 800), r.Range(1600, 2000), r.Range(35, 39), Follows.Cpu)
                { Cool = r.Range(46, 54), Hot = r.Range(76, 84), BladeTone = r.Range(-7, 0), RushHz = r.Range(330, 460) },
            new(SensorRole.CaseFanRpm, "System Fan #1", r.Pick(7, 9), r.Range(600, 750), r.Range(1200, 1500), r.Range(33, 37), Follows.Both)
                { Cool = r.Range(46, 52), Hot = r.Range(74, 82), BladeTone = r.Range(-7, 0), RushHz = r.Range(280, 400), SpeedUp = 4, SlowDown = 8 },
            new(SensorRole.None, "Power supply fan", 11, 600, 800, r.Range(18, 23), Follows.Nothing) { Shown = false, BladeTone = r.Range(-7, 0) },
        ],
    };

    public static Pc Laptop(Rng r, bool strong = false) => new()
    {
        Kind = strong ? "gaming laptop" : "laptop", Cpu = r.Pick("Core i7-1260P", "Ryzen 7 7840U", "Core Ultra 5 125U", "Core i5-1135G7"),
        CpuIdle = r.Range(2, 5), CpuMax = strong ? r.Range(55, 75) : r.Range(24, 34), CpuHot = r.Range(78, 90), Battery = true, Driver = false,
        PowerMeter = r.Chance(0.75), Interval = r.Pick(0.5, 1, 2), HeatSeconds = r.Range(18, 35), Ambient = r.Range(26, 31), Clock = r.Chance(0.7),
        Gpu = strong ? "GeForce RTX 4060 Laptop GPU" : "Integrated graphics", Card = strong, GpuIdle = strong ? 6 : 1, GpuMax = strong ? r.Range(80, 105) : 10, GpuHot = strong ? 78 : 60,
        Fans =
        [
            new(SensorRole.CpuFanRpm, "CPU Fan", r.Pick(37, 41, 53, 61), r.Range(1700, 2300), r.Range(4200, 5000), strong ? r.Range(42, 45) : r.Range(36, 41), strong ? Follows.Both : Follows.Cpu)
                { Cool = r.Range(46, 54), Hot = r.Range(78, 88), Stops = !strong && r.Chance(0.6), Shown = r.Chance(0.35), BladeTone = r.Range(-8, 0), RushHz = r.Range(330, 480), SpeedUp = 1.8, SlowDown = 5 },
        ],
    };

    public static Pc Mini(Rng r) => new()
    {
        Kind = "mini PC", Cpu = r.Pick("Processor N100", "Ryzen 7 5700U", "Core i5-1340P"), CpuIdle = r.Range(3, 6), CpuMax = r.Range(18, 35), CpuHot = r.Range(72, 82),
        Driver = r.Chance(0.4), Interval = r.Pick(0.5, 1, 2), HeatSeconds = r.Range(20, 40), PowerMeter = r.Chance(0.6),
        Fans =
        [
            new(SensorRole.CpuFanRpm, "CPU Fan", r.Pick(29, 33, 41), r.Range(1500, 2000), r.Range(3400, 4200), r.Range(33, 38), Follows.Cpu)
                { Cool = r.Range(44, 50), Hot = r.Range(74, 82), BladeTone = r.Range(-8, 0), RushHz = r.Range(350, 480), SpeedUp = 2 },
        ],
    };

    public static Pc Passive(Rng r) => new()
    {
        Kind = "PC without fans", Cpu = r.Pick("Processor N100", "Core i3-1215U"), CpuIdle = r.Range(3, 6), CpuMax = r.Range(15, 28), CpuHot = r.Range(66, 78),
        Driver = r.Chance(0.5), Interval = r.Pick(0.5, 1), HeatSeconds = r.Range(90, 160), PowerMeter = r.Chance(0.7),
    };

    public static Pc Workstation(Rng r)
    {
        var pc = Gaming(r);
        return pc with { Kind = "workstation", Cpu = r.Pick("Ryzen 9 7950X", "Core i9-13900K", "Threadripper 3960X"), CpuMax = r.Range(150, 210), CpuHot = r.Range(78, 86), HeatSeconds = r.Range(70, 110) };
    }

    public Pc Change(SensorRole role, Func<Fan, Fan> change) => this with { Fans = [.. Fans.Select(f => f.Role == role ? change(f) : f)] };
}

/// <summary>What the user does with the PC: how busy the parts are, 0..1, over time.</summary>
internal sealed class Work
{
    public Work(double seconds, Rng rng)
    {
        Seconds = seconds;
        Random = rng;
        var n = Track.Length(seconds);
        Cpu = rng.Wander(n, 0.012, 3);
        Gpu = rng.Wander(n, 0.012, 4);
        Disk = new double[n];
        Second = new double[n];
        Mains = new double[n];
        Array.Fill(Mains, 1);
        double cpu = rng.Range(0.015, 0.05), gpu = rng.Range(0.0, 0.05);
        for (var i = 0; i < n; i++)
        {
            Cpu[i] = Math.Max(0.004, cpu + Cpu[i]);
            Gpu[i] = Math.Max(0, gpu + Gpu[i]);
        }
        for (var t = rng.Wait(12); t < seconds; t += rng.Wait(12)) Busy(Cpu, t, t + rng.Range(0.2, 1.5), rng.Range(0.06, 0.25));
        for (var t = rng.Wait(15); t < seconds; t += rng.Wait(15)) Busy(Disk, t, t + rng.Range(0.1, 0.6), rng.Range(0.02, 0.3));
    }

    public double Seconds { get; }
    public Rng Random { get; }
    public double[] Cpu { get; }
    public double[] Gpu { get; }
    public double[] Disk { get; }
    public double[] Second { get; }
    /// <summary>1 = plugged in.</summary>
    public double[] Mains { get; }
    /// <summary>Steps of a guided test.</summary>
    public List<(double From, double To, string Condition)> Steps { get; } = [];

    public void Busy(double[] part, double from, double to, double level, double wobble = 0.1)
    {
        var first = Math.Max(0, (int)(from * Track.Rate));
        var last = Math.Min(part.Length - 1, (int)(to * Track.Rate));
        if (last <= first) return;
        var noise = Random.Wander(last - first + 1, wobble, 1.5);
        for (var i = first; i <= last; i++)
        {
            var edge = Math.Min(1, Math.Min(i - first + 1, last - i + 1) / (0.25 * Track.Rate));
            part[i] = Math.Max(part[i], Math.Clamp(level * (1 + noise[i - first]), 0, 1) * edge);
        }
    }

    /// <summary>Repeated stretches of load with irregular lengths.</summary>
    public Work Bursts(double[] part, double first, (double Low, double High) on, (double Low, double High) off, (double Low, double High) level)
    {
        for (var t = first; t < Seconds - 4;)
        {
            var end = t + Random.Range(on.Low, on.High);
            Busy(part, t, end, Random.Range(level.Low, level.High));
            t = end + Random.Range(off.Low, off.High);
        }
        return this;
    }

    /// <summary>Opening programs, scrolling, saving: short bursts, mostly processor and disk together.</summary>
    public Work Desk(double every = 9)
    {
        for (var t = Random.Wait(every); t < Seconds; t += 1 + Random.Wait(every))
        {
            var length = Random.Range(1, 8);
            Busy(Cpu, t, t + length, Random.Range(0.12, 0.6), 0.25);
            if (Random.Chance(0.5)) Busy(Gpu, t, t + length, Random.Range(0.05, 0.3), 0.2);
            if (Random.Chance(0.6)) Busy(Disk, t, t + Random.Range(0.5, 3), Random.Range(0.15, 0.8), 0.3);
        }
        return this;
    }

    /// <summary>Drive activity that does not come with processor load, such as copying.</summary>
    public Work Files(double first, (double Low, double High) on, (double Low, double High) off, double low = 0.4, double high = 0.95, bool second = false) =>
        Bursts(second ? Second : Disk, first, on, off, (low, high));

    public Work Game(double from, double to, double gpu = 0.95, double cpu = 0.4)
    {
        Busy(Gpu, from, to, gpu, 0.04);
        Busy(Cpu, from, to, cpu, 0.18);
        Busy(Disk, from, from + Random.Range(2, 6), 0.6, 0.3);
        // Now and then a menu or a loading screen.
        for (var t = from + Random.Range(18, 40); t < to - 10; t += Random.Range(20, 55))
        {
            var length = Random.Range(1.5, 6);
            var part = Random.Range(0.25, 0.6);
            for (var i = (int)(t * Track.Rate); i < (t + length) * Track.Rate; i++) Gpu[i] *= part;
            Busy(Cpu, t, t + length, Random.Range(0.4, 0.75), 0.15);
            Busy(Disk, t, t + length, Random.Range(0.3, 0.8), 0.3);
        }
        return this;
    }

    /// <summary>A guided test: the same two situations in turn.</summary>
    public Work Guided(string quiet, string busy, int repeats, Action<double, double> whileBusy)
    {
        const double pause = 4;
        var each = (Seconds - 3) / (2 * repeats) - pause;
        var t = 3.0;
        for (var i = 0; i < 2 * repeats; i++)
        {
            Steps.Add((t, t + each, i % 2 == 0 ? quiet : busy));
            // The load starts a little before the step is counted and ends shortly after it, as a person would do it.
            if (i % 2 == 1) whileBusy(t - Random.Range(1, 2.5), t + each + Random.Range(0.3, 1.2));
            t += each + pause;
        }
        return this;
    }

    public void Unplug(double from, double to)
    {
        for (var i = Math.Max(0, (int)(from * Track.Rate)); i < Math.Min(Mains.Length, to * Track.Rate); i++) Mains[i] = 0;
    }
}

/// <summary>The PC doing its work: power, heat and fan speeds over time, and what the usual tools read from it.</summary>
internal sealed class MachineRun
{
    public MachineRun(Pc pc, Work work, Rng rng)
    {
        (Pc, Work) = (pc, work);
        var n = work.Cpu.Length;
        CpuPower = PowerOf(work.Cpu, pc.CpuIdle, pc.CpuMax, 0.75, rng.Wander(n, 0.03, 2));
        GpuPower = PowerOf(work.Gpu, pc.GpuIdle, pc.GpuMax, 1, rng.Wander(n, 0.02, 1));
        CpuHeat = Heat(CpuPower, (pc.CpuHot - pc.Ambient) / pc.CpuMax);
        GpuHeat = Heat(GpuPower, (pc.GpuHot - pc.Ambient) / pc.GpuMax);
        Speeds = [.. pc.Fans.Select(f => Speed(f, rng))];
        Turns = [.. pc.Drives.Select((d, i) => Spin(d, Busy(i)))];
    }

    public Pc Pc { get; }
    public Work Work { get; }
    public double[] CpuPower { get; }
    public double[] GpuPower { get; }
    public double[] CpuHeat { get; }
    public double[] GpuHeat { get; }
    /// <summary>Turns per minute of every fan.</summary>
    public double[][] Speeds { get; }
    /// <summary>Turns per minute of every drive.</summary>
    public double[][] Turns { get; }

    public double[] Busy(int drive) => drive == 0 ? Work.Disk : Work.Second;

    private static double[] Spin(Drive drive, double[] busy)
    {
        var target = new double[busy.Length];
        var idle = drive.SleepsAfter > 0 ? drive.SleepsAfter : 0;
        for (var i = 0; i < busy.Length; i++)
        {
            idle = busy[i] > 0.02 ? 0 : idle + 1 / Track.Rate;
            target[i] = drive.SleepsAfter > 0 && idle >= drive.SleepsAfter ? 0 : drive.Turns;
        }
        return Track.Follow(target, 1.6, 3, target[0]);
    }

    private static double[] PowerOf(double[] load, double idle, double full, double bend, double[] noise) =>
        [.. load.Select((x, i) => (idle + (full - idle) * Math.Pow(x, bend)) * (1 + noise[i]))];

    private double[] Heat(double[] power, double perWatt)
    {
        // The chip itself follows within seconds, the cooler within a minute or so.
        var start = Track.Mean(power, 0, 2);
        var chip = Track.Follow(power, 2.5, 2.5, start);
        var cooler = Track.Follow(power, Pc.HeatSeconds, Pc.HeatSeconds, start);
        return [.. chip.Select((x, i) => Pc.Ambient + perWatt * (0.45 * x + 0.55 * cooler[i]))];
    }

    private double[] Speed(Fan fan, Rng rng)
    {
        var target = new double[CpuHeat.Length];
        var running = !fan.Stops;
        for (var i = 0; i < target.Length; i++)
        {
            var heat = fan.Follows switch { Follows.Cpu => CpuHeat[i], Follows.Gpu => GpuHeat[i], Follows.Both => Math.Max(CpuHeat[i], Pc.Card ? GpuHeat[i] : 0), _ => 0 };
            if (fan.Stops) running = running ? heat > fan.Cool - 6 : heat > fan.Cool;
            target[i] = running ? fan.Slowest + (fan.Fastest - fan.Slowest) * Math.Clamp((heat - fan.Cool) / (fan.Hot - fan.Cool), 0, 1) : 0;
        }
        var speed = Track.Follow(target, fan.SpeedUp, fan.SlowDown, target[0]);
        var wander = rng.Wander(speed.Length, 0.003, 1.5);
        for (var i = 0; i < speed.Length; i++) speed[i] = speed[i] < 250 ? 0 : speed[i] * (1 + wander[i]);
        return speed;
    }

    public TelemetrySeries Read(Rng rng)
    {
        var times = new List<double>();
        for (var t = rng.Range(0.05, 0.4); t < Work.Seconds - 0.05; t += Pc.Interval) times.Add(Math.Round(t + rng.Range(0, 0.015), 4));
        var sensors = new List<SensorDescriptor>();
        var values = new List<float[]>();

        void Add(HardwareKind hardware, string model, SensorKind kind, SensorRole role, string name, string provider, Func<double, double> read,
            double step, double? window = null, int index = 0, bool? spinning = null, double? spindle = null)
        {
            if (Pc.Missing.Contains(role)) return;
            var segment = hardware switch { HardwareKind.PowerSupply => "psu", _ => hardware.ToString().ToLowerInvariant() };
            var prefix = provider switch { "LibreHardwareMonitor" => "lhm", "NVML" => "nvml", _ => "win" };
            sensors.Add(new SensorDescriptor
            {
                Id = $"{prefix}/{segment}{index}/{kind.ToString().ToLowerInvariant()}/{name.ToLowerInvariant().Replace(' ', '-').Replace("#", "")}",
                Hardware = hardware, HardwareName = model, Kind = kind, Role = role, Name = name, Unit = SensorDescriptor.UnitFor(kind), Provider = provider,
                Origin = DataOrigin.Simulated, HardwareIndex = index, AveragingWindowSeconds = window,
#if !OLDER
            IsSpinningDisk = spinning, SpindleRpm = spindle, // versions up to 0.10.0 do not know these
#endif
            });
            // Every reading is a little older than its time stamp, and now and then one is missing.
            var late = rng.Range(0.02, 0.25);
            values.Add([.. times.Select(t => rng.Chance(0.002) ? float.NaN : (float)(Math.Round(read(t - late) / step) * step))]);
        }

        double Percent(double[] track, double t, double window) => Math.Clamp(100 * Track.Mean(track, t - window, t) + rng.Range(-0.6, 0.6), 0, 100);

        Add(HardwareKind.Cpu, Pc.Cpu, SensorKind.Load, SensorRole.CpuLoad, "Load", "Windows", t => Percent(Work.Cpu, t, Pc.Interval), 0.1);
        if (Pc.Clock)
            Add(HardwareKind.Cpu, Pc.Cpu, SensorKind.Clock, SensorRole.CpuClock, "Effective clock", "Windows", t => 1400 + 3000 * Math.Pow(Track.Mean(Work.Cpu, t - Pc.Interval, t), 0.4) + rng.Range(-60, 60), 1);
        if (Pc.PowerMeter || Pc.Driver)
            Add(HardwareKind.Cpu, Pc.Cpu, SensorKind.Power, SensorRole.CpuPower, "Package power", Pc.Driver ? "LibreHardwareMonitor" : "Windows", t => Track.Mean(CpuPower, t - Pc.Interval, t) + rng.Range(-0.2, 0.2), 0.01);
        if (Pc.Driver)
        {
            Add(HardwareKind.Cpu, Pc.Cpu, SensorKind.Temperature, SensorRole.CpuTemperature, "CPU Package", "LibreHardwareMonitor", t => Track.At(CpuHeat, t) + rng.Range(-0.8, 0.8), 1);
            Add(HardwareKind.Motherboard, "Mainboard", SensorKind.Temperature, SensorRole.MotherboardTemperature, "Motherboard", "LibreHardwareMonitor", t => Pc.Ambient + 7 + 0.05 * (Track.Mean(CpuHeat, t - 60, t) - Pc.Ambient), 1);
        }
        var maker = Pc.Gpu.StartsWith("GeForce", StringComparison.Ordinal) ? "NVML" : "LibreHardwareMonitor";
        if (Pc.Card)
        {
            Add(HardwareKind.Gpu, Pc.Gpu, SensorKind.Load, SensorRole.GpuLoad, "GPU Core", maker, t => Percent(Work.Gpu, t, 0.5), 1);
            Add(HardwareKind.Gpu, Pc.Gpu, SensorKind.Temperature, SensorRole.GpuTemperature, "GPU Core", maker, t => Track.At(GpuHeat, t) + rng.Range(-0.3, 0.3), 1);
            Add(HardwareKind.Gpu, Pc.Gpu, SensorKind.Power, SensorRole.GpuPower, "GPU Package", maker, t => Track.Mean(GpuPower, t - 1, t) + rng.Range(-0.8, 0.8), 0.1, 1);
            Add(HardwareKind.Gpu, Pc.Gpu, SensorKind.Clock, SensorRole.GpuCoreClock, "GPU Core", maker, t => 15 * Math.Round((Track.At(Work.Gpu, t) > 0.15 ? 1905 + rng.Range(-40, 40) : 300 + 900 * Track.At(Work.Gpu, t) / 0.15) / 15), 1);
            Add(HardwareKind.Gpu, Pc.Gpu, SensorKind.DataMegabytes, SensorRole.GpuMemoryUsed, "GPU Memory Used", maker, t => 900 + 4200 * Track.Mean(Work.Gpu, t - 20, t) + rng.Range(-8, 8), 1);
        }
        else
        {
            Add(HardwareKind.Gpu, Pc.Gpu, SensorKind.Load, SensorRole.GpuLoad, "Utilisation", "Windows", t => Percent(Work.Gpu, t, Pc.Interval), 0.1);
        }
        for (var i = 0; i < Pc.Fans.Length; i++)
        {
            var (fan, speed) = (Pc.Fans[i], Speeds[i]);
            var ofCard = fan.Role == SensorRole.GpuFanRpm;
            if (!fan.Shown || (!ofCard && !Pc.Driver && !Pc.Battery)) continue;
            // Boards count clock ticks between two pulses, which makes the steps coarser at high speed.
            Add(ofCard ? HardwareKind.Gpu : HardwareKind.Cooling, ofCard ? Pc.Gpu : "Mainboard", SensorKind.FanRpm, fan.Role, fan.Name, "LibreHardwareMonitor",
                t => Track.Mean(speed, t - 0.8, t) is var rpm && rpm < 200 ? 0 : 1350000 / Math.Round(1350000 / (rpm + rng.Range(-4, 4))), 1);
            if (ofCard)
                Add(HardwareKind.Gpu, Pc.Gpu, SensorKind.FanPercent, SensorRole.GpuFanPercent, "GPU Fan", maker, t => 100 * Track.At(speed, t) / (fan.Fastest * 1.15), 1);
        }
        for (var i = 0; i < Pc.Drives.Length; i++)
        {
            var (drive, busy) = (Pc.Drives[i], Busy(i));
            if (drive.ShowsActivity)
                Add(HardwareKind.Storage, drive.Name, SensorKind.Load, SensorRole.DiskActivity, "Activity", "Windows", t => Percent(busy, t, Pc.Interval), 0.1, null, i, drive.Spinning, drive.Spindle);
            if (drive.ShowsThroughput)
                Add(HardwareKind.Storage, drive.Name, SensorKind.Throughput, SensorRole.DiskThroughput, "Throughput", "Windows", t => Track.Mean(busy, t - Pc.Interval, t) * drive.Speed * rng.Range(0.5, 1), 0.1, null, i, drive.Spinning, drive.Spindle);
        }
        var memory = rng.Range(28, 60);
        Add(HardwareKind.Memory, "Memory", SensorKind.Load, SensorRole.MemoryLoad, "Memory load", "Windows", t => memory + 6 * Track.Mean(Work.Cpu, t - 25, t) + rng.Range(-0.1, 0.1), 0.1);
        if (Pc.Battery)
        {
            var level = rng.Range(45, 85);
            var rate = rng.Range(18, 38);
            double Rate(double t) => Track.At(Work.Mains, t) > 0.5 ? rate + rng.Range(-0.5, 0.5) : -(5 + Track.Mean(CpuPower, t - 3, t) + (Pc.Card ? Track.Mean(GpuPower, t - 3, t) : 0));
            Add(HardwareKind.Battery, "Battery", SensorKind.Level, SensorRole.BatteryLevel, "Charge level", "Windows", t => level + rate * (2 * Track.Mean(Work.Mains, 0, t) - 1) * t / 3600 / 55 * 100, 1);
            Add(HardwareKind.Battery, "Battery", SensorKind.Power, SensorRole.BatteryRate, "Charge rate", "Windows", Rate, 0.1);
            Add(HardwareKind.PowerSupply, "Power adapter", SensorKind.State, SensorRole.AcOnline, "AC power", "Windows", t => Track.At(Work.Mains, t), 1);
        }
        return new TelemetrySeries { Sensors = sensors, Time = [.. times], Values = [.. values] };
    }
}
