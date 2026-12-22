using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>One reading and how the provider distorts it.</summary>
internal sealed record Reading(Ch Channel, SensorDescriptor Descriptor)
{
    /// <summary>Smallest step of the value.</summary>
    public double Round { get; init; } = 1;
    /// <summary>The value is a mean over this many seconds.</summary>
    public double Average { get; init; }
    /// <summary>Seconds by which the value is late.</summary>
    public double Delay { get; init; } = 0.05;
    /// <summary>The provider itself only refreshes this often.</summary>
    public double Refresh { get; init; }
    public double Noise { get; init; }
}

internal enum Trouble { Gap, Frozen, Zero }

/// <summary>Which readings a monitoring program delivers on this PC, how often and how well.</summary>
internal sealed class SensorPlan
{
    private readonly List<Reading> _readings = [];
    private readonly List<(Ch? Channel, Trouble Kind, double From, double Until)> _troubles = [];

    public double Interval { get; private set; } = 1;
    public string SetName { get; private init; } = "full";
    public IReadOnlyList<Reading> Readings => _readings;
    public IEnumerable<Trouble> Troubles => _troubles.Select(t => t.Kind);
    public bool Delayed { get; private set; }

    // ---- sets --------------------------------------------------------------------------------------------------------------

    /// <summary>Desktop with the driver for board sensors: nearly everything can be read.</summary>
    public static SensorPlan Desktop(Machine m)
    {
        var p = new SensorPlan();
        p.Add(m, Ch.CpuLoad, Ch.CpuTemp, Ch.CpuPower, Ch.CpuClock, Ch.Vcore, Ch.CpuFan, Ch.CaseFan);
        if (m.CaseFan2 is not null) p.Add(m, Ch.CaseFan2);
        if (m.Pump is not null) p.Add(m, Ch.Pump);
        p.Add(m, Ch.BoardTemp, Ch.GpuLoad, Ch.GpuTemp, Ch.GpuHot, Ch.GpuPower, Ch.GpuClock, Ch.GpuMemClock, Ch.GpuFan, Ch.GpuFanPct, Ch.GpuMemUsed);
        p.Add(m, Ch.MemLoad, Ch.Disk, Ch.DiskMb, Ch.DiskTemp, Ch.Network);
        if (m.Drive2.Length > 0) p.Add(m, Ch.Disk2, Ch.Disk2Mb);
        return p;
    }

    /// <summary>Desktop without that driver: only what Windows and the driver of the graphics card tell.</summary>
    public static SensorPlan Plain(Machine m)
    {
        var p = new SensorPlan { SetName = "few" };
        p.Add(m, Ch.CpuLoad, Ch.CpuClock, Ch.GpuLoad, Ch.GpuTemp, Ch.GpuPower, Ch.GpuClock, Ch.GpuFanPct, Ch.MemLoad, Ch.Disk, Ch.DiskMb, Ch.Network);
        if (m.Drive2.Length > 0) p.Add(m, Ch.Disk2, Ch.Disk2Mb);
        return p;
    }

    /// <summary>Only what Windows knows about every PC.</summary>
    public static SensorPlan Basic(Machine m)
    {
        var p = new SensorPlan { SetName = "few" };
        p.Add(m, Ch.CpuLoad, Ch.MemLoad, Ch.Disk, Ch.Network);
        return p;
    }

    /// <summary>Laptop: battery and processor, but hardly ever fan speeds.</summary>
    public static SensorPlan Laptop(Machine m, bool processor = true, bool graphics = false)
    {
        var p = new SensorPlan { SetName = "laptop" };
        p.Add(m, Ch.CpuLoad, Ch.CpuClock);
        if (processor) p.Add(m, Ch.CpuTemp, Ch.CpuPower);
        if (graphics) p.Add(m, Ch.GpuLoad, Ch.GpuTemp, Ch.GpuPower, Ch.GpuClock);
        p.Add(m, Ch.Ac, Ch.BatteryLevel, Ch.BatteryRate, Ch.MemLoad, Ch.Disk, Ch.DiskMb);
        return p;
    }

    // ---- changes -----------------------------------------------------------------------------------------------------------

    public SensorPlan With(Machine m, params Ch[] channels) { Add(m, channels); return this; }

    public SensorPlan Without(params Ch[] channels) { _readings.RemoveAll(r => channels.Contains(r.Channel)); return this; }

    public SensorPlan WithoutFans() => Without(Ch.CpuFan, Ch.GpuFan, Ch.GpuFanPct, Ch.CaseFan, Ch.CaseFan2, Ch.Pump, Ch.PsuFan);

    public SensorPlan WithoutDisk() => Without(Ch.Disk, Ch.DiskMb, Ch.Disk2, Ch.Disk2Mb);

    public SensorPlan Every(double seconds) { Interval = seconds; return this; }

    /// <summary>Counters of Windows as most programs use them: a value is the mean since the last time it was read.</summary>
    public SensorPlan SinceLastTime()
    {
        for (var i = 0; i < _readings.Count; i++) if (_readings[i].Descriptor.Provider == "Windows" && _readings[i].Average >= 1) _readings[i] = _readings[i] with { Average = Interval };
        return this;
    }

    /// <summary>Readings are missing for a while; without a channel all of them.</summary>
    public SensorPlan Gap(double from, double until, Ch? channel = null) { _troubles.Add((channel, Trouble.Gap, from, until)); return this; }

    /// <summary>A reading keeps its last value although the quantity goes on changing.</summary>
    public SensorPlan Freeze(Ch channel, double from, double until) { _troubles.Add((channel, Trouble.Frozen, from, until)); return this; }

    /// <summary>A reading drops to 0 although nothing stopped.</summary>
    public SensorPlan Zero(Ch channel, double from, double until) { _troubles.Add((channel, Trouble.Zero, from, until)); return this; }

    /// <summary>All readings are late, as with programs that poll slowly and cache.</summary>
    public SensorPlan Late(double seconds)
    {
        for (var i = 0; i < _readings.Count; i++) _readings[i] = _readings[i] with { Delay = _readings[i].Delay + seconds };
        Delayed = true;
        return this;
    }

    private void Add(Machine m, params Ch[] channels)
    {
        foreach (var c in channels) _readings.Add(Describe(m, c));
    }

    private static Reading Describe(Machine m, Ch c)
    {
        const string lhm = "LibreHardwareMonitor", nv = "NVML", win = "Windows";
        var nvidia = m.Gpu.StartsWith("NVIDIA", StringComparison.Ordinal);
        var gpuSource = nvidia ? nv : lhm;
        var gpuId = nvidia ? "nvml/gpu0/" : "lhm/gpu0/";
        Reading Make(string id, HardwareKind hw, string hwName, SensorKind kind, SensorRole role, string name, string provider, int index = 0) =>
            new(c, new SensorDescriptor
            {
                Id = id, Hardware = hw, HardwareName = hwName, Kind = kind, Role = role, Name = name, Unit = SensorDescriptor.UnitFor(kind),
                Provider = provider, Origin = DataOrigin.Simulated, HardwareIndex = index,
            });
        Reading Gpu(string id, SensorKind kind, SensorRole role, string name) => Make(gpuId + id, HardwareKind.Gpu, m.Gpu, kind, role, name, gpuSource);
        Reading Cpu(string id, SensorKind kind, SensorRole role, string name) => Make("lhm/cpu0/" + id, HardwareKind.Cpu, m.Cpu, kind, role, name, lhm);
        Reading Fan(string id, SensorRole role, string name, int index) =>
            Make("lhm/board/" + id, HardwareKind.Motherboard, m.Board, SensorKind.FanRpm, role, name, lhm, index) with { Noise = 4, Refresh = 1 };
        return c switch
        {
            Ch.CpuLoad => Make("win/cpu0/load", HardwareKind.Cpu, m.Cpu, SensorKind.Load, SensorRole.CpuLoad, "CPU Total", win) with { Round = 0.1, Average = 1 },
            Ch.CpuTemp => Cpu("temperature/package", SensorKind.Temperature, SensorRole.CpuTemperature, "CPU Package"),
            Ch.CpuPower => Cpu("power/package", SensorKind.Power, SensorRole.CpuPower, "CPU Package") with { Round = 0.1, Average = 1 },
            Ch.CpuClock => Make("win/cpu0/clock", HardwareKind.Cpu, m.Cpu, SensorKind.Clock, SensorRole.CpuClock, "CPU Clock", win) with { Average = 0.3 },
            Ch.Vcore => Make("lhm/board/voltage/vcore", HardwareKind.Motherboard, m.Board, SensorKind.Voltage, SensorRole.None, "Vcore", lhm) with { Round = 0.008 },
            Ch.CpuFan => Fan("fan/0", SensorRole.CpuFanRpm, "CPU Fan", 0),
            Ch.CaseFan => Fan("fan/1", SensorRole.CaseFanRpm, "Chassis Fan #1", 0),
            Ch.CaseFan2 => Fan("fan/2", SensorRole.CaseFanRpm, "Chassis Fan #2", 1),
            Ch.Pump => Fan("fan/4", SensorRole.PumpRpm, "AIO Pump", 0) with { Noise = 12 },
            Ch.PsuFan => Make("lhm/psu0/fan", HardwareKind.PowerSupply, "Digital PSU 850W", SensorKind.FanRpm, SensorRole.None, "PSU Fan", lhm) with { Noise = 5 },
            Ch.SystemPower => Make("lhm/psu0/power", HardwareKind.PowerSupply, "Digital PSU 850W", SensorKind.Power, SensorRole.SystemPower, "Total Output", lhm) with { Average = 0.5 },
            Ch.BoardTemp => Make("lhm/board/temperature/system", HardwareKind.Motherboard, m.Board, SensorKind.Temperature, SensorRole.MotherboardTemperature, "System", lhm),
            Ch.GpuLoad => Gpu("load", SensorKind.Load, SensorRole.GpuLoad, "GPU Core") with { Average = 0.6 },
            Ch.GpuTemp => Gpu("temperature", SensorKind.Temperature, SensorRole.GpuTemperature, "GPU Core"),
            Ch.GpuHot => Gpu("temperature/hotspot", SensorKind.Temperature, SensorRole.GpuHotSpotTemperature, "GPU Hot Spot"),
            Ch.GpuPower => nvidia
                ? Gpu("power", SensorKind.Power, SensorRole.GpuPower, "GPU Power") with { Round = 0.1, Average = 1 }
                : Gpu("power", SensorKind.Power, SensorRole.GpuPower, "GPU Package") with { Average = 0.2 },
            Ch.GpuClock => Gpu("clock/core", SensorKind.Clock, SensorRole.GpuCoreClock, "GPU Core"),
            Ch.GpuMemClock => Gpu("clock/memory", SensorKind.Clock, SensorRole.GpuMemoryClock, "GPU Memory"),
            Ch.GpuFan => Gpu("fan/0/rpm", SensorKind.FanRpm, SensorRole.GpuFanRpm, "GPU Fan 1") with { Noise = 6, Refresh = 1 },
            Ch.GpuFanPct => Gpu("fan/0/percent", SensorKind.FanPercent, SensorRole.GpuFanPercent, "GPU Fan 1") with { Refresh = 1 },
            Ch.GpuMemUsed => Gpu("memory/used", SensorKind.DataMegabytes, SensorRole.GpuMemoryUsed, "GPU Memory Used"),
            Ch.Fps => Make("rtss/framerate", HardwareKind.System, "RTSS", SensorKind.FrameRate, SensorRole.FrameRate, "Framerate", "RTSS") with { Round = 0.1, Average = 1 },
            Ch.Disk => Make("win/disk0/activity", HardwareKind.Storage, m.Drive, SensorKind.Load, SensorRole.DiskActivity, "Active Time", win) with { Round = 0.1, Average = 1 },
            Ch.DiskMb => Make("win/disk0/throughput", HardwareKind.Storage, m.Drive, SensorKind.Throughput, SensorRole.DiskThroughput, "Read + Write", win) with { Round = 0.01, Average = 1 },
            Ch.DiskTemp => Make("lhm/disk0/temperature", HardwareKind.Storage, m.Drive, SensorKind.Temperature, SensorRole.DiskTemperature, "Temperature", lhm) with { Refresh = 10 },
            Ch.Disk2 => Make("win/disk1/activity", HardwareKind.Storage, m.Drive2, SensorKind.Load, SensorRole.DiskActivity, "Active Time", win, 1) with { Round = 0.1, Average = 1 },
            Ch.Disk2Mb => Make("win/disk1/throughput", HardwareKind.Storage, m.Drive2, SensorKind.Throughput, SensorRole.DiskThroughput, "Read + Write", win, 1) with { Round = 0.01, Average = 1 },
            Ch.Ac => Make("win/power/ac", HardwareKind.Battery, "Battery", SensorKind.State, SensorRole.AcOnline, "External Power", win),
            Ch.BatteryLevel => Make("win/battery/level", HardwareKind.Battery, "Battery", SensorKind.Level, SensorRole.BatteryLevel, "Charge", win),
            Ch.BatteryRate => Make("win/battery/rate", HardwareKind.Battery, "Battery", SensorKind.Power, SensorRole.BatteryRate, "Charge Rate", win) with { Round = 0.1, Refresh = 2, Delay = 0.6 },
            Ch.MemLoad => Make("win/memory/load", HardwareKind.Memory, "Memory", SensorKind.Load, SensorRole.MemoryLoad, "Memory", win),
            Ch.Network => Make("win/network/throughput", HardwareKind.Network, "Ethernet", SensorKind.Throughput, SensorRole.None, "Received + Sent", win) with { Round = 0.01, Average = 1 },
            _ => throw new ArgumentOutOfRangeException(nameof(c), c, "No reading defined"),
        };
    }

    // ---- reading -----------------------------------------------------------------------------------------------------------

    public TelemetrySeries Read(PcState pc, Rand random)
    {
        var r = random.Fork("sensors");
        var times = new List<double>();
        // Polls are nearly regular; now and then one takes longer because a driver answers slowly.
        for (var t = r.In(0.05, 0.6 * Interval); t < pc.Seconds;)
        {
            times.Add(Math.Round(t, 3));
            t += Interval * (1 + 0.012 * r.Normal()) + (r.Chance(0.012) ? r.In(0.1, 0.8) * Interval : 0);
        }
        var values = new float[_readings.Count][];
        for (var s = 0; s < values.Length; s++)
        {
            var reading = _readings[s];
            var track = pc[reading.Channel];
            var row = values[s] = new float[times.Count];
            var phase = r.In(0, Math.Max(reading.Refresh, 0.001));
            double seen = -99, value = 0;
            var last = float.NaN;
            for (var i = 0; i < row.Length; i++)
            {
                var end = times[i] - reading.Delay;
                if (reading.Refresh > 0) end = Math.Floor((end - phase) / reading.Refresh) * reading.Refresh + phase;
                if (end != seen)
                {
                    value = reading.Average > 0 ? track.Mean(end, reading.Average) : track.At(end);
                    if (value > 0 && reading.Noise > 0) value = Math.Max(0, value + reading.Noise * r.Normal());
                    seen = end;
                }
                var shown = (float)(Math.Round(value / reading.Round) * reading.Round);
                if (reading.Channel == Ch.Fps && shown < 10) shown = float.NaN; // no program that draws pictures
                var trouble = _troubles.FirstOrDefault(x => (x.Channel is null || x.Channel == reading.Channel) && times[i] >= x.From && times[i] < x.Until);
                if (trouble.Until > 0)
                    shown = trouble.Kind switch { Trouble.Gap => float.NaN, Trouble.Zero => 0, _ => last };
                row[i] = shown;
                last = shown;
            }
        }
        return new TelemetrySeries { Sensors = [.. _readings.Select(x => x.Descriptor with { AveragingWindowSeconds = x.Descriptor.Role == SensorRole.GpuPower && x.Average >= 1 ? 1 : null })], Time = [.. times], Values = values };
    }
}
