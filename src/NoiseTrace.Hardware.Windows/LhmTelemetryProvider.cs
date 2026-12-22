using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware.Windows;

/// <summary>
/// Sensors read through the unmodified LibreHardwareMonitor library: graphics cards through the vendor drivers
/// (no administrator rights needed) and, only when the process is already elevated and the PawnIO driver is already
/// installed, CPU temperature / power and the motherboard's monitoring chip.
/// </summary>
/// <remarks>
/// <para>Read-only: control sensors are skipped and the library's control interfaces are not referenced anywhere in
/// this assembly (a test checks the compiled code). Storage, controller, network, memory and battery groups stay off;
/// memory and battery come from Windows itself.</para>
/// <para>The library answers "no data" with null or 0 instead of an error. Both become NaN here, and a sensor that
/// has no reading during discovery is reported as unavailable.</para>
/// </remarks>
public sealed class LhmTelemetryProvider : ITelemetryProvider, IPollIntervalAware
{
    private const string Prefix = "lhm";

    private static readonly SensorRole[] GpuRoles =
    [
        SensorRole.GpuLoad, SensorRole.GpuTemperature, SensorRole.GpuHotSpotTemperature, SensorRole.GpuMemoryTemperature,
        SensorRole.GpuPower, SensorRole.GpuCoreClock, SensorRole.GpuMemoryClock, SensorRole.GpuFanRpm, SensorRole.GpuMemoryUsed,
    ];

    private readonly ILogger _logger;
    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<UnavailableSensor> _unavailable = [];
    private readonly List<Device> _devices = [];
    private Computer? _computer;

    /// <summary>One updatable piece of hardware and its published sensors (indices into the sensor list).</summary>
    private sealed record Device(IHardware Hardware, ISensor[] Sources, SensorKind[] Kinds, int FirstIndex);

    /// <summary>Creates the provider. Nothing is opened before <see cref="Initialize"/>.</summary>
    public LhmTelemetryProvider(ILogger<LhmTelemetryProvider>? logger = null) =>
        _logger = logger ?? NullLogger<LhmTelemetryProvider>.Instance;

    /// <inheritdoc />
    public string Name => "LibreHardwareMonitor";

    /// <inheritdoc />
    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    /// <inheritdoc />
    public IReadOnlyList<UnavailableSensor> Unavailable => _unavailable;

    /// <inheritdoc />
    public ProviderStatus Initialize()
    {
        Close();
        var virtualMachine = MachineInfoReader.IsVirtualMachine();
        var gate = DriverGate.Evaluate(ElevationInfo.IsElevated, PawnIoDetector.Detect(), virtualMachine);
        var adapters = GpuAdapters.Enumerate();
        try
        {
            _computer = new Computer
            {
                IsGpuEnabled = true,
                IsCpuEnabled = gate.IsOpen,
                IsMotherboardEnabled = gate.IsOpen,
            };
            _computer.Open();

            foreach (var hardware in _computer.Hardware) Update(hardware);
            if (gate.IsOpen)
            {
                // Energy counters need two readings before they give a power.
                Thread.Sleep(200);
                foreach (var hardware in _computer.Hardware) Update(hardware);
            }

            Discover(adapters);
            ReportMissing(gate, adapters, virtualMachine);
            return new ProviderStatus(Name, _sensors.Count > 0, _sensors.Count, gate.IsOpen ? null : WindowsText.GpuOnly);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "LibreHardwareMonitor could not be opened.");
            Close();
            foreach (var role in GpuRoles)
                _unavailable.Add(new UnavailableSensor(role, HardwareKind.Gpu, UnavailableReason.ProviderError, WindowsText.GpuGroupFailed));
            ReportGate(gate.IsOpen ? new DriverGate(false, UnavailableReason.ProviderError, null) : gate);
            return new ProviderStatus(Name, false, 0, DetailCode.Create(HardwareText.InitializeFailed, ex.Message));
        }
    }

    /// <inheritdoc />
    public void SetPollInterval(TimeSpan interval)
    {
        // The energy counters of the processor are averaged by the library over the time between two updates.
        for (var i = 0; i < _sensors.Count; i++)
            if (_sensors[i] is { Kind: SensorKind.Power, Hardware: HardwareKind.Cpu } sensor)
                _sensors[i] = sensor with { AveragingWindowSeconds = interval.TotalSeconds };
    }

    /// <inheritdoc />
    public void Poll(Span<float> values)
    {
        values.Fill(float.NaN);
        Exception? failure = null;
        var succeeded = 0;
        foreach (var device in _devices)
        {
            try
            {
                device.Hardware.Update();
                for (var i = 0; i < device.Sources.Length; i++)
                    values[device.FirstIndex + i] = LhmSensorMap.Normalise(device.Kinds[i], device.Sources[i].Value);
                succeeded++;
            }
            catch (Exception ex)
            {
                // One failing device must not take the others down with it.
                failure = ex;
            }
        }
        if (failure is null) return;
        if (succeeded == 0) throw new InvalidOperationException(failure.Message, failure);
        _logger.LogDebug(failure, "A hardware device failed an update; its sensors have no value in this sample.");
    }

    /// <inheritdoc />
    public void Dispose() => Close();

    private void Close()
    {
        _devices.Clear();
        _sensors.Clear();
        _unavailable.Clear();
        var computer = _computer;
        _computer = null;
        try
        {
            computer?.Close();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "LibreHardwareMonitor did not close cleanly.");
        }
    }

    private static void Update(IHardware hardware)
    {
        hardware.Update();
        foreach (var sub in hardware.SubHardware) sub.Update();
    }

    // ------------------------------------------------------------------ discovery

    private void Discover(IReadOnlyList<GpuAdapter> adapters)
    {
        var takenGpus = new HashSet<int>();
        var cpuIndex = 0;
        var fanIndex = 0;
        foreach (var hardware in _computer!.Hardware)
        {
            switch (hardware.HardwareType)
            {
                case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel:
                    var index = GpuAdapters.Match(adapters, takenGpus, GpuAdapters.ParsePnpId((hardware as GenericGpu)?.DeviceId), hardware.Name);
                    // A card DXGI does not list still gets a place behind the known ones.
                    if (index < 0)
                    {
                        index = adapters.Count;
                        while (takenGpus.Contains(index)) index++;
                    }
                    takenGpus.Add(index);
                    var nvidiaDevice = hardware.HardwareType == HardwareType.GpuNvidia && index < adapters.Count ? adapters[index].DeviceId : 0;
                    AddDevice(hardware, hardware.Name, _ => (HardwareKind.Gpu, index), LhmSensorMap.NvidiaPowerWindowSeconds(nvidiaDevice));
                    break;

                case HardwareType.Cpu:
                    var cpu = cpuIndex++;
                    AddDevice(hardware, hardware.Name, _ => (HardwareKind.Cpu, cpu), null);
                    break;

                case HardwareType.Motherboard:
                    foreach (var chip in hardware.SubHardware)
                        AddDevice(chip, hardware.Name, kind => kind == SensorKind.FanRpm ? (HardwareKind.Cooling, fanIndex++) : (HardwareKind.Motherboard, 0), null);
                    break;
            }
        }
    }

    private void AddDevice(IHardware hardware, string hardwareName, Func<SensorKind, (HardwareKind Kind, int Index)> place, double? powerWindow)
    {
        var sources = new List<ISensor>();
        var mappings = new List<LhmMapping>();
        foreach (var sensor in hardware.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Index))
        {
            if (LhmSensorMap.Map(hardware.HardwareType, sensor.SensorType, sensor.Name) is not { } mapping) continue;
            if (!mapping.PublishWithoutValue && float.IsNaN(LhmSensorMap.Normalise(mapping.Kind, sensor.Value))) continue;
            // The library would otherwise keep a day of history per sensor in memory.
            sensor.ValuesTimeWindow = TimeSpan.Zero;
            sources.Add(sensor);
            mappings.Add(mapping);
        }
        if (sources.Count == 0) return;

        var roles = LhmSensorMap.ResolveRoles(mappings);
        _devices.Add(new Device(hardware, [.. sources], [.. mappings.Select(m => m.Kind)], _sensors.Count));
        for (var i = 0; i < sources.Count; i++)
        {
            var kind = mappings[i].Kind;
            var (hardwareKind, index) = place(kind);
            _sensors.Add(new SensorDescriptor
            {
                Id = SensorId.Create(Prefix, hardwareKind, index, kind, sources[i].Name),
                Hardware = hardwareKind,
                HardwareIndex = index,
                HardwareName = hardwareName,
                Kind = kind,
                Role = roles[i],
                Name = sources[i].Name,
                Unit = SensorDescriptor.UnitFor(kind),
                Provider = Name,
                AveragingWindowSeconds = kind == SensorKind.Power ? powerWindow : null,
            });
        }
    }

    private void ReportMissing(DriverGate gate, IReadOnlyList<GpuAdapter> adapters, bool virtualMachine)
    {
        var delivered = _sensors.Select(s => s.Role).ToHashSet();

        var gpuName = adapters.Count > 0 ? adapters[0].Name : null;
        foreach (var role in GpuRoles)
        {
            if (delivered.Contains(role)) continue;
            _unavailable.Add(
                virtualMachine ? new UnavailableSensor(role, HardwareKind.Gpu, UnavailableReason.VirtualMachine)
                : gpuName is null ? new UnavailableSensor(role, HardwareKind.Gpu, UnavailableReason.NotPresent, WindowsText.NoGpu)
                : new UnavailableSensor(role, HardwareKind.Gpu, UnavailableReason.VendorInterfaceUnavailable,
                    DetailCode.Create(WindowsText.GpuNotReported, gpuName)));
        }

        if (!gate.IsOpen)
        {
            ReportGate(gate);
            return;
        }

        foreach (var role in (SensorRole[])[SensorRole.CpuTemperature, SensorRole.CpuPower])
            if (!delivered.Contains(role))
                _unavailable.Add(new UnavailableSensor(role, HardwareKind.Cpu, UnavailableReason.NotSupportedOnPlatform, WindowsText.CpuNotSupported));
        foreach (var role in (SensorRole[])[SensorRole.CpuFanRpm, SensorRole.CaseFanRpm, SensorRole.PumpRpm, SensorRole.MotherboardTemperature])
            if (!delivered.Contains(role))
                _unavailable.Add(new UnavailableSensor(role, SensorRoles.ExpectedHardware(role), UnavailableReason.NotExposedByFirmware, WindowsText.BoardNotRecognised));
    }

    private void ReportGate(DriverGate gate)
    {
        foreach (var role in DriverGate.Roles)
            _unavailable.Add(new UnavailableSensor(role, SensorRoles.ExpectedHardware(role), gate.Reason, gate.Detail));
    }
}
