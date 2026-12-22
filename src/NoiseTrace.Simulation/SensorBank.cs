using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Dsp.Synthesis;
using NoiseTrace.Hardware;

namespace NoiseTrace.Simulation;

/// <summary>Names of the simulated hardware in the language of the user.</summary>
internal sealed record DeviceNames(string Microphone, string Cpu, string Gpu, string Board, string Memory, string Disk, string Battery, string System);

/// <summary>
/// The sensors of the virtual PC. They look at the true state the way real ones do: averaged over a window, refreshed
/// only now and then, rounded, slightly noisy. Every descriptor carries <see cref="DataOrigin.Simulated"/>.
/// </summary>
internal sealed class SensorBank
{
    private const string Provider = "Simulator";

    private readonly Register[] _registers;

    public SensorBank(VirtualDevice device, DeviceNames names, long seed)
    {
        var random = new NoiseRandom(seed);
        var list = new List<(SensorDescriptor Sensor, Register Register)>();
        var tower = device == VirtualDevice.Tower;

        void Add(string id, HardwareKind hardware, string hardwareName, SensorKind kind, SensorRole role, string name,
            Reading read, double quantum, double windowSeconds = 0, double refreshSeconds = 0, double noise = 0)
        {
            list.Add((new SensorDescriptor
            {
                Id = "sim/" + id,
                Hardware = hardware,
                HardwareName = hardwareName,
                Kind = kind,
                Role = role,
                Name = name,
                Unit = SensorDescriptor.UnitFor(kind),
                Provider = Provider,
                Origin = DataOrigin.Simulated,
                AveragingWindowSeconds = windowSeconds > 0 ? windowSeconds : null,
            }, new Register(read, quantum, windowSeconds, refreshSeconds, noise, random)));
        }

        // Averages, refresh intervals and rounding follow docs/research/hardware-monitoring.md, section 4.
        Add("cpu0/load", HardwareKind.Cpu, names.Cpu, SensorKind.Load, SensorRole.CpuLoad, SensorNames.Load, (in s) => s.CpuLoad, 0.1, windowSeconds: 1);
        Add("cpu0/temperature", HardwareKind.Cpu, names.Cpu, SensorKind.Temperature, SensorRole.CpuTemperature, "CPU Package", (in s) => s.CpuTemperature, 1);
        Add("cpu0/power", HardwareKind.Cpu, names.Cpu, SensorKind.Power, SensorRole.CpuPower, SensorNames.PackagePower, (in s) => s.CpuPower, 0.1, windowSeconds: 1);
        Add("cpu0/clock", HardwareKind.Cpu, names.Cpu, SensorKind.Clock, SensorRole.CpuClock, SensorNames.EffectiveClock, (in s) => s.CpuClock, 1, windowSeconds: 1);

        Add("gpu0/load", HardwareKind.Gpu, names.Gpu, SensorKind.Load, SensorRole.GpuLoad, SensorNames.Load, (in s) => s.GpuLoad, 1, windowSeconds: 1);
        Add("gpu0/temperature", HardwareKind.Gpu, names.Gpu, SensorKind.Temperature, SensorRole.GpuTemperature, "GPU Core", (in s) => s.GpuTemperature, 1);
        Add("gpu0/power", HardwareKind.Gpu, names.Gpu, SensorKind.Power, SensorRole.GpuPower, SensorNames.Power, (in s) => s.GpuPower, 0.1, windowSeconds: 1, refreshSeconds: 0.5);
        Add("gpu0/clock", HardwareKind.Gpu, names.Gpu, SensorKind.Clock, SensorRole.GpuCoreClock, "GPU Core", (in s) => s.GpuClock, 15);
        Add("gpu0/memory", HardwareKind.Gpu, names.Gpu, SensorKind.DataMegabytes, SensorRole.GpuMemoryUsed, SensorNames.DedicatedMemoryUsed, (in s) => s.GpuMemoryMegabytes, 1);
        if (tower)
        {
            Add("gpu0/hotspot", HardwareKind.Gpu, names.Gpu, SensorKind.Temperature, SensorRole.GpuHotSpotTemperature, "GPU Hot Spot",
                (in s) => s.GpuTemperature + 2 + 0.045 * s.GpuPower, 1, windowSeconds: 0.3);
            Add("gpu0/fan", HardwareKind.Gpu, names.Gpu, SensorKind.FanRpm, SensorRole.GpuFanRpm, "GPU Fan", (in s) => s.GpuFanRpm, 10, 1, 1, 0.003);
            Add("gpu0/fanduty", HardwareKind.Gpu, names.Gpu, SensorKind.FanPercent, SensorRole.GpuFanPercent, "GPU Fan", (in s) => s.GpuFanDuty, 1);
            Add("board/fan/cpu", HardwareKind.Motherboard, names.Board, SensorKind.FanRpm, SensorRole.CpuFanRpm, "CPU Fan", (in s) => s.CpuFanRpm, 10, 1, 1, 0.003);
            Add("board/fan/case", HardwareKind.Motherboard, names.Board, SensorKind.FanRpm, SensorRole.CaseFanRpm, "Case Fan #1", (in s) => s.CaseFanRpm, 10, 1, 1, 0.003);
            Add("board/fan/pump", HardwareKind.Motherboard, names.Board, SensorKind.FanRpm, SensorRole.PumpRpm, "Pump", (in s) => s.PumpRpm, 10, 1, 1, 0.003);
        }
        else
        {
            Add("battery/level", HardwareKind.Battery, names.Battery, SensorKind.Level, SensorRole.BatteryLevel, SensorNames.ChargeLevel, (in s) => s.BatteryLevel, 1, refreshSeconds: 2);
            Add("battery/rate", HardwareKind.Battery, names.Battery, SensorKind.Power, SensorRole.BatteryRate, SensorNames.ChargeRate, (in s) => s.BatteryRate, 0.1, refreshSeconds: 2);
            Add("power/ac", HardwareKind.Battery, names.Battery, SensorKind.State, SensorRole.AcOnline, SensorNames.AcPower, (in s) => s.ChargerConnected ? 1 : 0, 1);
        }

        Add("memory/load", HardwareKind.Memory, names.Memory, SensorKind.Load, SensorRole.MemoryLoad, SensorNames.MemoryLoad, (in s) => s.MemoryLoad, 0.1);
        Add("disk0/activity", HardwareKind.Storage, names.Disk, SensorKind.Load, SensorRole.DiskActivity, SensorNames.Activity, (in s) => s.DiskActivity, 0.1, windowSeconds: 1);
        Add("frames", HardwareKind.System, names.System, SensorKind.FrameRate, SensorRole.FrameRate, SensorNames.FrameRate, (in s) => s.FrameRate, 1, windowSeconds: 1);

        var order = SensorOrdering.DisplayOrder([.. list.Select(e => e.Sensor)]);
        Sensors = Array.AsReadOnly([.. order.Select(i => list[i].Sensor)]);
        _registers = [.. order.Select(i => list[i].Register)];
        Unavailable = tower
            ? [
                new UnavailableSensor(SensorRole.GpuMemoryTemperature, HardwareKind.Gpu, UnavailableReason.VendorInterfaceUnavailable),
                new UnavailableSensor(SensorRole.BatteryLevel, HardwareKind.Battery, UnavailableReason.NotPresent),
              ]
            : [
                new UnavailableSensor(SensorRole.CpuFanRpm, HardwareKind.Motherboard, UnavailableReason.NotExposedByFirmware),
                new UnavailableSensor(SensorRole.GpuHotSpotTemperature, HardwareKind.Gpu, UnavailableReason.VendorInterfaceUnavailable),
              ];
    }

    private delegate double Reading(in HardwareState state);

    public IReadOnlyList<SensorDescriptor> Sensors { get; }
    public IReadOnlyList<UnavailableSensor> Unavailable { get; }

    public static MachineInfo Machine(VirtualDevice device, DeviceNames names) => new()
    {
        CpuName = names.Cpu,
        GpuNames = [names.Gpu],
        MotherboardName = names.Board,
        TotalMemoryMegabytes = 32768,
        HasBattery = device == VirtualDevice.Laptop,
    };

    /// <summary>Lets every sensor see the state of one tick.</summary>
    public void Step(in HardwareState state)
    {
        foreach (var register in _registers) register.Step(in state);
    }

    /// <summary>Values the sensors show right now, aligned with <see cref="Sensors"/>.</summary>
    public float[] Read()
    {
        var values = new float[_registers.Length];
        for (var i = 0; i < values.Length; i++) values[i] = _registers[i].Value;
        return values;
    }

    /// <summary>Moving average, sample-and-hold, noise and rounding of one sensor.</summary>
    private sealed class Register
    {
        private readonly Reading _read;
        private readonly double _quantum;
        private readonly double _noise;
        private readonly double[] _window;
        private readonly int _refreshTicks;
        private readonly NoiseRandom _random;
        private int _count;
        private int _next;
        private int _untilRefresh;

        public Register(Reading read, double quantum, double windowSeconds, double refreshSeconds, double noise, NoiseRandom random)
        {
            _read = read;
            _quantum = quantum;
            _noise = noise;
            _window = new double[Math.Max(1, (int)Math.Round(windowSeconds / ScenarioEngine.TickSeconds))];
            _refreshTicks = Math.Max(1, (int)Math.Round(refreshSeconds / ScenarioEngine.TickSeconds));
            _random = random;
        }

        public float Value { get; private set; } = float.NaN;

        public void Step(in HardwareState state)
        {
            var now = _read(in state);
            if (double.IsNaN(now))
            {
                _count = _next = 0; // an average must not reach back over a time without readings
            }
            else
            {
                _window[_next] = now;
                _next = (_next + 1) % _window.Length;
                _count = Math.Min(_count + 1, _window.Length);
            }

            if (--_untilRefresh > 0) return;
            _untilRefresh = _refreshTicks;
            if (_count == 0)
            {
                Value = float.NaN;
                return;
            }

            double sum = 0;
            for (var i = 0; i < _count; i++) sum += _window[i];
            var value = sum / _count;
            if (_noise > 0 && value > 0) value *= 1 + _noise * _random.NextGaussian();
            Value = (float)(Math.Round(value / _quantum) * _quantum);
        }
    }
}
