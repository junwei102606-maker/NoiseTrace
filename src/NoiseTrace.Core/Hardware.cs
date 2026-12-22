namespace NoiseTrace.Core.Hardware;

public enum HardwareKind
{
    Cpu,
    Gpu,
    Motherboard,
    Memory,
    Storage,
    Battery,
    PowerSupply,
    Cooling,
    Network,
    System,
}

public enum SensorKind
{
    /// <summary>Percent 0..100.</summary>
    Load,
    /// <summary>Degrees Celsius.</summary>
    Temperature,
    /// <summary>Watts.</summary>
    Power,
    /// <summary>Megahertz.</summary>
    Clock,
    /// <summary>Revolutions per minute.</summary>
    FanRpm,
    /// <summary>Fan duty / control percent 0..100.</summary>
    FanPercent,
    /// <summary>Volts.</summary>
    Voltage,
    /// <summary>Megabytes.</summary>
    DataMegabytes,
    /// <summary>Megabytes per second.</summary>
    Throughput,
    /// <summary>Frames per second.</summary>
    FrameRate,
    /// <summary>Percent 0..100 of a level (battery charge).</summary>
    Level,
    /// <summary>Discrete state encoded as 0/1 (e.g. AC online).</summary>
    State,
    /// <summary>Anything else; see the unit.</summary>
    Other,
}

/// <summary>
/// Well-known meaning of a sensor, so analysis and UI can find "the GPU power sensor" without string matching.
/// A machine may expose several sensors with the same role (multiple fans, multiple GPUs).
/// </summary>
public enum SensorRole
{
    None = 0,
    CpuLoad,
    CpuTemperature,
    CpuPower,
    CpuClock,
    CpuFanRpm,
    GpuLoad,
    GpuTemperature,
    GpuHotSpotTemperature,
    GpuMemoryTemperature,
    GpuPower,
    GpuCoreClock,
    GpuMemoryClock,
    GpuFanRpm,
    GpuFanPercent,
    GpuMemoryUsed,
    GpuMemoryLoad,
    MotherboardTemperature,
    CaseFanRpm,
    PumpRpm,
    MemoryLoad,
    DiskActivity,
    DiskTemperature,
    DiskThroughput,
    BatteryLevel,
    /// <summary>Watts, positive while charging, negative while discharging.</summary>
    BatteryRate,
    /// <summary>1 = running on external power, 0 = on battery.</summary>
    AcOnline,
    FrameRate,
    SystemPower,
    /// <summary>
    /// How loud the PC itself is playing, percent of the output meter. Not a sensor of the hardware but the most important confounder: game sound comes and goes
    /// with the load.
    /// </summary>
    PlaybackLevel,
}

/// <summary>Describes one telemetry channel. Immutable for the lifetime of a monitoring run.</summary>
public sealed record SensorDescriptor
{
    /// <summary>Stable id, unique within a machine, e.g. "nvml/gpu0/power" or "lhm/cpu0/temperature/package".</summary>
    public required string Id { get; init; }
    public required HardwareKind Hardware { get; init; }
    /// <summary>Model name of the hardware the sensor belongs to (may be redacted in exports).</summary>
    public required string HardwareName { get; init; }
    public required SensorKind Kind { get; init; }
    public SensorRole Role { get; init; }
    /// <summary>Sensor name as reported by the provider, e.g. "GPU Package", "Fan #2".</summary>
    public required string Name { get; init; }
    /// <summary>Display unit: "%", "°C", "W", "MHz", "RPM", "V", "MB", "MB/s", "fps", "".</summary>
    public required string Unit { get; init; }
    /// <summary>Which provider produced it (e.g. "NVML", "LibreHardwareMonitor", "Windows").</summary>
    public required string Provider { get; init; }
    public DataOrigin Origin { get; init; } = DataOrigin.Real;
    /// <summary>
    /// When the source reports an average over a window rather than an instantaneous value (e.g. GPU power averaged
    /// over 1 s), the window length in seconds. The value then describes the time span ending at the sample time.
    /// </summary>
    public double? AveragingWindowSeconds { get; init; }
    /// <summary>Zero-based index distinguishing several devices of the same kind (GPU 0, GPU 1; fan 0, fan 1).</summary>
    public int HardwareIndex { get; init; }
    /// <summary>For disks: whether it has turning platters. False for solid-state drives, which cannot be heard; null when unknown.</summary>
    public bool? IsSpinningDisk { get; init; }
    /// <summary>For disks with platters: turns per minute according to the drive, null when it does not say.</summary>
    public double? SpindleRpm { get; init; }

    public static string UnitFor(SensorKind kind) => kind switch
    {
        SensorKind.Load or SensorKind.FanPercent or SensorKind.Level => "%",
        SensorKind.Temperature => "°C",
        SensorKind.Power => "W",
        SensorKind.Clock => "MHz",
        SensorKind.FanRpm => "RPM",
        SensorKind.Voltage => "V",
        SensorKind.DataMegabytes => "MB",
        SensorKind.Throughput => "MB/s",
        SensorKind.FrameRate => "fps",
        _ => "",
    };
}

/// <summary>One poll of all sensors. <see cref="Values"/> is aligned with the monitor's sensor list; NaN = no reading.</summary>
public sealed class TelemetrySample
{
    public TelemetrySample(double time, float[] values)
    {
        Time = time;
        Values = values;
    }

    /// <summary>Clock seconds (live) or session seconds (recorded) at which the poll completed.</summary>
    public double Time { get; }
    public float[] Values { get; }
}

/// <summary>Why a class of readings is missing. Rendered to the user as an explanation, never as a zero.</summary>
public enum UnavailableReason
{
    /// <summary>The hardware simply does not exist on this machine (e.g. no battery on a desktop).</summary>
    NotPresent,
    /// <summary>Needs administrator rights.</summary>
    NeedsElevation,
    /// <summary>Needs a kernel driver that is not installed (and that NoiseTrace will not install by itself).</summary>
    NeedsDriver,
    /// <summary>The vendor interface is missing or failed (old driver, unsupported GPU).</summary>
    VendorInterfaceUnavailable,
    /// <summary>The firmware / embedded controller does not expose this value to the OS (common on laptops).</summary>
    NotExposedByFirmware,
    /// <summary>The platform (e.g. a virtual machine) hides hardware sensors.</summary>
    VirtualMachine,
    ProviderError,
    NotSupportedOnPlatform,
    /// <summary>The required driver is installed but the OS refuses to load it (blocklist, memory integrity policy).</summary>
    DriverBlocked,
    /// <summary>The value comes from another program that is not running (e.g. frame rate from RTSS).</summary>
    ExternalAppNotRunning,
}

/// <summary>A reading the user might expect that could not be obtained, with the reason.</summary>
public sealed record UnavailableSensor(SensorRole Role, HardwareKind Hardware, UnavailableReason Reason, string? Detail = null);

public sealed record ProviderStatus(string Provider, bool Available, int SensorCount, string? Detail = null);

/// <summary>Identity of the machine. Considered sensitive: exports can redact it.</summary>
public sealed record MachineInfo
{
    public string? CpuName { get; init; }
    public IReadOnlyList<string> GpuNames { get; init; } = [];
    public string? MotherboardName { get; init; }
    public string? SystemManufacturer { get; init; }
    public string? SystemModel { get; init; }
    public string? OsDescription { get; init; }
    public long? TotalMemoryMegabytes { get; init; }
    /// <summary>True when a battery is present (laptop / UPS-less heuristic).</summary>
    public bool HasBattery { get; init; }
    public bool IsVirtualMachine { get; init; }
}

public enum PowerEventKind { AcConnected, AcDisconnected, Suspending, Resumed, DisplayOff, DisplayOn }

public sealed record PowerEvent(double Time, PowerEventKind Kind);

/// <summary>
/// Read-only telemetry source. Implementations must never write to hardware (no fan control, no voltage or power
/// limit changes) and must report a missing reading as NaN / <see cref="UnavailableSensor"/>, never as 0.
/// </summary>
public interface ITelemetryProvider : IDisposable
{
    string Name { get; }

    /// <summary>Discovers sensors. Must not throw; report failure through the status instead.</summary>
    ProviderStatus Initialize();

    IReadOnlyList<SensorDescriptor> Sensors { get; }

    /// <summary>Readings the provider knows it cannot deliver on this machine.</summary>
    IReadOnlyList<UnavailableSensor> Unavailable { get; }

    /// <summary>Fills <paramref name="values"/> (aligned with <see cref="Sensors"/>); NaN where no value is available.</summary>
    void Poll(Span<float> values);
}

/// <summary>Aggregates providers and publishes time-stamped samples at a fixed interval.</summary>
public interface IHardwareMonitor : IAsyncDisposable
{
    DataOrigin Origin { get; }
    MachineInfo Machine { get; }
    bool IsElevated { get; }
    bool IsRunning { get; }
    TimeSpan Interval { get; }
    IReadOnlyList<SensorDescriptor> Sensors { get; }
    IReadOnlyList<UnavailableSensor> Unavailable { get; }
    IReadOnlyList<ProviderStatus> Providers { get; }
    TelemetrySample? Latest { get; }

    /// <summary>Raised on a background thread after every poll.</summary>
    event Action<TelemetrySample>? SampleAvailable;

    /// <summary>AC plug/unplug and sleep/resume notifications (independent of the poll interval).</summary>
    event Action<PowerEvent>? PowerEventOccurred;

    /// <summary>Performs discovery (may take a few seconds). Safe to call more than once.</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task StartAsync(TimeSpan interval, CancellationToken cancellationToken = default);

    Task StopAsync();
}

/// <summary>Columnar storage of recorded telemetry.</summary>
public sealed class TelemetrySeries
{
    public IReadOnlyList<SensorDescriptor> Sensors { get; init; } = [];
    public double[] Time { get; init; } = [];
    /// <summary>[sensor][sample]; NaN = no reading.</summary>
    public float[][] Values { get; init; } = [];
    public int Count => Time.Length;

    public int IndexOf(string sensorId)
    {
        for (var i = 0; i < Sensors.Count; i++)
            if (Sensors[i].Id == sensorId) return i;
        return -1;
    }

    public IEnumerable<int> IndicesWithRole(SensorRole role)
    {
        for (var i = 0; i < Sensors.Count; i++)
            if (Sensors[i].Role == role) yield return i;
    }
}
