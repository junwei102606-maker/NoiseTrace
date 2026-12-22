using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Hardware.Windows.Interop;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Windows;

/// <summary>
/// Windows performance counters: CPU load and clock, CPU power where the firmware exposes an energy meter, GPU load
/// and memory of any WDDM adapter (a fallback behind the vendor interfaces), disk activity and throughput, ACPI
/// thermal zones. Works without administrator rights and on every Windows display language.
/// </summary>
/// <remarks>
/// Rate counters report the average since the previous poll. When that span is not representative (the first poll
/// after a pause, a resume from sleep, two polls in quick succession) they deliver NaN for one sample instead.
/// </remarks>
public sealed class PdhTelemetryProvider : ITelemetryProvider, IPollIntervalAware
{
    private const string Prefix = "pdh";
    private const double BytesPerMegabyte = 1024.0 * 1024.0;

    /// <summary>A package cannot draw more than this; larger readings are counter glitches.</summary>
    private const double MaxPlausibleWatts = 2000;

    private readonly ILogger _logger;
    private readonly GpuEngineLoad _engineLoad = new();
    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<bool> _isRate = [];
    private readonly List<UnavailableSensor> _unavailable = [];
    private readonly Dictionary<int, (int Activity, int Throughput)> _disks = [];
    private readonly Dictionary<string, int> _energyChannels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _zones = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(long Luid, int Load, int Memory)> _gpus = [];

    private PdhQuery? _query;
    private nint _cpuTime, _cpuPerformance, _cpuFrequency, _gpuEngine, _gpuMemory, _diskIdle, _diskBytes, _energyPower, _energyTotal, _zone;
    private double _zoneScale = 1;
    private int _cpuLoadSensor = -1, _cpuClockSensor = -1;
    private TimeSpan _interval = HardwareMonitorOptions.StandardInterval;
    private long _lastCollect;

    /// <summary>Creates the provider. Nothing is opened before <see cref="Initialize"/>.</summary>
    public PdhTelemetryProvider(ILogger<PdhTelemetryProvider>? logger = null) =>
        _logger = logger ?? NullLogger<PdhTelemetryProvider>.Instance;

    /// <inheritdoc />
    public string Name => "Windows";

    /// <inheritdoc />
    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    /// <inheritdoc />
    public IReadOnlyList<UnavailableSensor> Unavailable => _unavailable;

    /// <inheritdoc />
    public ProviderStatus Initialize()
    {
        Reset();
        try
        {
            _query = new PdhQuery();
            _cpuTime = Add(@"\Processor Information(_Total)\% Processor Time", SensorRole.CpuLoad);
            _cpuPerformance = Add(@"\Processor Information(_Total)\% Processor Performance", SensorRole.CpuClock);
            _cpuFrequency = Add(@"\Processor Information(_Total)\Processor Frequency", SensorRole.CpuClock);
            _gpuEngine = Add(@"\GPU Engine(*)\Utilization Percentage");
            _gpuMemory = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
            _diskIdle = Add(@"\PhysicalDisk(*)\% Idle Time", SensorRole.DiskActivity);
            _diskBytes = Add(@"\PhysicalDisk(*)\Disk Bytes/sec", SensorRole.DiskThroughput);
            _energyPower = Add(@"\Energy Meter(*)\Power");
            _energyTotal = Add(@"\Energy Meter(*)\Energy");
            _zone = Add(@"\Thermal Zone Information(*)\High Precision Temperature");
            _zoneScale = 0.1;
            if (_zone == 0)
            {
                _zone = Add(@"\Thermal Zone Information(*)\Temperature");
                _zoneScale = 1;
            }

            // Rate counters need two samples before they have a value.
            _query.Collect();
            Thread.Sleep(100);
            _query.Collect();
            _lastCollect = Stopwatch.GetTimestamp();

            DiscoverCpu();
            DiscoverGpus();
            DiscoverDisks();
            DiscoverEnergy();
            DiscoverZones();
            return new ProviderStatus(Name, _sensors.Count > 0, _sensors.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Windows performance counters are not available.");
            var message = ex.Message;
            Reset();
            foreach (var role in (SensorRole[])[SensorRole.CpuLoad, SensorRole.CpuClock, SensorRole.DiskActivity, SensorRole.DiskThroughput])
                _unavailable.Add(new UnavailableSensor(role, SensorRoles.ExpectedHardware(role), UnavailableReason.ProviderError, message));
            return new ProviderStatus(Name, false, 0, DetailCode.Create(HardwareText.InitializeFailed, message));
        }
    }

    /// <inheritdoc />
    public void SetPollInterval(TimeSpan interval)
    {
        _interval = interval;
        for (var i = 0; i < _sensors.Count; i++)
            if (_isRate[i]) _sensors[i] = _sensors[i] with { AveragingWindowSeconds = interval.TotalSeconds };
    }

    /// <inheritdoc />
    public void Poll(Span<float> values)
    {
        values.Fill(float.NaN);
        if (_query is null) return;

        var status = _query.Collect();
        if (status != 0) throw new InvalidOperationException($"PdhCollectQueryData failed (0x{status:X8}).");
        var now = Stopwatch.GetTimestamp();
        var span = Stopwatch.GetElapsedTime(_lastCollect, now).TotalSeconds;
        _lastCollect = now;
        var ratesValid = span >= 0.1 && span <= 3 * _interval.TotalSeconds + 1;

        if (ratesValid)
        {
            Set(values, _cpuLoadSensor, Math.Clamp(PdhQuery.Read(_cpuTime), 0, 100));
            Set(values, _cpuClockSensor, ReadCpuClock());
            ReadGpuLoad(values);
            ReadDisks(values);
            ReadEnergy(values);
        }

        ReadGpuMemory(values);
        foreach (ref readonly var item in _query.ReadAll(_zone))
            if (_zones.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(PdhQuery.NameOf(item), out var sensor))
                Set(values, sensor, PdhInstances.ZoneCelsius(PdhQuery.ValueOf(item) * _zoneScale));
    }

    /// <inheritdoc />
    public void Dispose() => Reset();

    // ------------------------------------------------------------------ discovery

    private void Reset()
    {
        _query?.Dispose();
        _query = null;
        _cpuTime = _cpuPerformance = _cpuFrequency = _gpuEngine = _gpuMemory = _diskIdle = _diskBytes = _energyPower = _energyTotal = _zone = 0;
        _cpuLoadSensor = _cpuClockSensor = -1;
        _sensors.Clear();
        _isRate.Clear();
        _unavailable.Clear();
        _disks.Clear();
        _energyChannels.Clear();
        _zones.Clear();
        _gpus.Clear();
        _engineLoad.Clear();
    }

    /// <summary>Adds a counter; a missing one is logged and, when it backs a role, reported as unavailable.</summary>
    private nint Add(string path, SensorRole role = SensorRole.None)
    {
        var status = _query!.Add(path, out var counter);
        if (status == 0) return counter;
        _logger.LogInformation("Performance counter {Path} is not available (0x{Status:X8}).", path, status);
        if (role != SensorRole.None)
            _unavailable.Add(new UnavailableSensor(role, SensorRoles.ExpectedHardware(role), UnavailableReason.ProviderError,
                DetailCode.Create(WindowsText.CounterMissing, $"0x{status:X8}")));
        return 0;
    }

    private int AddSensor(
        HardwareKind hardware, int index, string hardwareName, SensorKind kind, SensorRole role, string name, bool isRate, string? idSuffix = null)
    {
        _sensors.Add(new SensorDescriptor
        {
            Id = SensorId.Create(Prefix, hardware, index, kind, idSuffix),
            Hardware = hardware,
            HardwareIndex = index,
            HardwareName = hardwareName,
            Kind = kind,
            Role = role,
            Name = name,
            Unit = SensorDescriptor.UnitFor(kind),
            Provider = Name,
            AveragingWindowSeconds = isRate ? _interval.TotalSeconds : null,
        });
        _isRate.Add(isRate);
        return _sensors.Count - 1;
    }

    private void DiscoverCpu()
    {
        var cpu = MachineInfoReader.ReadCpuName() ?? "CPU";
        if (_cpuTime != 0)
            _cpuLoadSensor = AddSensor(HardwareKind.Cpu, 0, cpu, SensorKind.Load, SensorRole.CpuLoad, SensorNames.Load, isRate: true);
        if (_cpuPerformance != 0 && _cpuFrequency != 0)
            _cpuClockSensor = AddSensor(HardwareKind.Cpu, 0, cpu, SensorKind.Clock, SensorRole.CpuClock, SensorNames.EffectiveClock, isRate: true);
    }

    private void DiscoverGpus()
    {
        var withEngines = new HashSet<long>();
        foreach (ref readonly var item in _query!.ReadAll(_gpuEngine))
            if (PdhInstances.TryParseLuid(PdhQuery.NameOf(item), out var luid)) withEngines.Add(luid);
        var withMemory = new HashSet<long>();
        foreach (ref readonly var item in _query.ReadAll(_gpuMemory))
            if (PdhInstances.TryParseLuid(PdhQuery.NameOf(item), out var luid)) withMemory.Add(luid);

        var adapters = GpuAdapters.Enumerate();
        for (var i = 0; i < adapters.Count; i++)
        {
            var adapter = adapters[i];
            var load = withEngines.Contains(adapter.Luid)
                ? AddSensor(HardwareKind.Gpu, i, adapter.Name, SensorKind.Load, SensorRole.GpuLoad, SensorNames.Utilisation, isRate: true)
                : -1;
            var memory = withMemory.Contains(adapter.Luid)
                ? AddSensor(HardwareKind.Gpu, i, adapter.Name, SensorKind.DataMegabytes, SensorRole.GpuMemoryUsed, SensorNames.DedicatedMemoryUsed, isRate: false)
                : -1;
            if (load >= 0 || memory >= 0) _gpus.Add((adapter.Luid, load, memory));
        }
    }

    private void DiscoverDisks()
    {
        var found = new SortedDictionary<int, string>();
        foreach (ref readonly var item in _query!.ReadAll(_diskIdle != 0 ? _diskIdle : _diskBytes))
            if (PdhInstances.TryParseDisk(PdhQuery.NameOf(item), out var number, out var volumes)) found[number] = volumes.ToString();

        var known = found.Count > 0 ? DiskInventory.Read(_logger) : [];
        foreach (var (number, volumes) in found)
        {
            var disk = known.GetValueOrDefault(number);
            var model = disk.Model ?? "Disk " + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var name = volumes.Length > 0 ? $"{model} ({volumes})" : model;
            var activity = _diskIdle != 0
                ? AddSensor(HardwareKind.Storage, number, name, SensorKind.Load, SensorRole.DiskActivity, SensorNames.Activity, isRate: true)
                : -1;
            var throughput = _diskBytes != 0
                ? AddSensor(HardwareKind.Storage, number, name, SensorKind.Throughput, SensorRole.DiskThroughput, SensorNames.Throughput, isRate: true)
                : -1;
            foreach (var sensor in (int[])[activity, throughput])
                if (sensor >= 0) _sensors[sensor] = _sensors[sensor] with { IsSpinningDisk = disk.Spins, SpindleRpm = disk.Rpm };
            _disks[number] = (activity, throughput);
        }
        _unavailable.Add(new UnavailableSensor(SensorRole.DiskTemperature, HardwareKind.Storage,
            UnavailableReason.NotSupportedOnPlatform, WindowsText.DiskTemperatureNotRead));
    }

    private void DiscoverEnergy()
    {
        // Channels the processor does not implement exist but never count (for example DRAM on desktop parts), so a
        // channel is accepted only when its energy total has moved away from zero.
        var live = new List<string>();
        foreach (ref readonly var item in _query!.ReadAll(_energyTotal))
            if (PdhQuery.ValueOf(item) > 0) live.Add(PdhQuery.NameOf(item).ToString());
        live.Sort(StringComparer.OrdinalIgnoreCase);

        var cpu = MachineInfoReader.ReadCpuName() ?? "CPU";
        if (_energyPower != 0)
        {
            foreach (var instance in live)
            {
                if (PdhInstances.ClassifyEnergy(instance) is not { } channel) continue;
                var owner = channel.Hardware == HardwareKind.Cpu ? cpu : instance;
                _energyChannels[instance] = AddSensor(channel.Hardware, channel.HardwareIndex, owner, SensorKind.Power,
                    channel.Role, channel.Name, isRate: true, idSuffix: instance[(instance.LastIndexOf('_') + 1)..]);
            }
        }

        _unavailable.Add(new UnavailableSensor(SensorRole.CpuPower, HardwareKind.Cpu, UnavailableReason.NotExposedByFirmware, WindowsText.NoEnergyMeter));
        _unavailable.Add(new UnavailableSensor(SensorRole.SystemPower, HardwareKind.System, UnavailableReason.NotExposedByFirmware, WindowsText.NoPlatformMeter));
    }

    private void DiscoverZones()
    {
        var names = new List<string>();
        foreach (ref readonly var item in _query!.ReadAll(_zone))
            if (!double.IsNaN(PdhInstances.ZoneCelsius(PdhQuery.ValueOf(item) * _zoneScale))) names.Add(PdhQuery.NameOf(item).ToString());
        names.Sort(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < names.Count; i++)
        {
            if (names[i].Equals("_Total", StringComparison.OrdinalIgnoreCase)) continue;
            // Deliberately without a role: the zone is whatever the firmware author decided, not the CPU temperature.
            _zones[names[i]] = AddSensor(HardwareKind.System, i, "ACPI " + names[i].TrimStart('\\'), SensorKind.Temperature,
                SensorRole.None, SensorNames.Temperature, isRate: false, idSuffix: names[i]);
        }
    }

    // ------------------------------------------------------------------ polling

    private static void Set(Span<float> values, int sensor, double value)
    {
        if (sensor >= 0 && sensor < values.Length) values[sensor] = double.IsFinite(value) ? (float)value : float.NaN;
    }

    /// <summary>
    /// Delivered frequency: the nominal clock times "% Processor Performance". Windows weights the total by how busy
    /// each core is, so this is the clock at which work was executed, the figure Task Manager shows.
    /// </summary>
    private double ReadCpuClock()
    {
        var mhz = PdhQuery.Read(_cpuFrequency) * PdhQuery.Read(_cpuPerformance) / 100;
        return mhz > 0 ? mhz : double.NaN;
    }

    private void ReadGpuLoad(Span<float> values)
    {
        if (_gpus.Count == 0) return;
        _engineLoad.Clear();
        foreach (ref readonly var item in _query!.ReadAll(_gpuEngine))
            _engineLoad.Add(PdhQuery.NameOf(item), PdhQuery.ValueOf(item));
        foreach (var gpu in _gpus) Set(values, gpu.Load, _engineLoad.LoadOf(gpu.Luid));
    }

    private void ReadGpuMemory(Span<float> values)
    {
        if (_gpus.Count == 0) return;
        foreach (ref readonly var item in _query!.ReadAll(_gpuMemory))
        {
            if (!PdhInstances.TryParseLuid(PdhQuery.NameOf(item), out var luid)) continue;
            foreach (var gpu in _gpus)
                if (gpu.Luid == luid) Set(values, gpu.Memory, PdhQuery.ValueOf(item) / BytesPerMegabyte);
        }
    }

    private void ReadDisks(Span<float> values)
    {
        // "% Disk Time" is a queue length in disguise and exceeds 100; 100 minus idle time is the busy fraction.
        foreach (ref readonly var item in _query!.ReadAll(_diskIdle))
            if (PdhInstances.TryParseDisk(PdhQuery.NameOf(item), out var number, out _) && _disks.TryGetValue(number, out var disk))
                Set(values, disk.Activity, Math.Clamp(100 - PdhQuery.ValueOf(item), 0, 100));
        foreach (ref readonly var item in _query.ReadAll(_diskBytes))
            if (PdhInstances.TryParseDisk(PdhQuery.NameOf(item), out var number, out _) && _disks.TryGetValue(number, out var disk))
                Set(values, disk.Throughput, PdhQuery.ValueOf(item) / BytesPerMegabyte);
    }

    private void ReadEnergy(Span<float> values)
    {
        if (_energyChannels.Count == 0) return;
        var channels = _energyChannels.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (ref readonly var item in _query!.ReadAll(_energyPower))
        {
            if (!channels.TryGetValue(PdhQuery.NameOf(item), out var sensor)) continue;
            var watts = PdhQuery.ValueOf(item) / 1000;
            Set(values, sensor, watts is > 0 and < MaxPlausibleWatts ? watts : double.NaN);
        }
    }
}
