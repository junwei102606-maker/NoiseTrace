using System.Globalization;
using System.Runtime.InteropServices;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware.Windows;

/// <summary>
/// Fan duty of NVIDIA cards from NVML, the management library installed with the display driver.
/// LibreHardwareMonitor offers this number only on its control sensors, which NoiseTrace does not touch; NVML has a
/// plain query for it. Only <c>nvmlDeviceGet*</c> functions are resolved, never a setter.
/// </summary>
/// <remarks>NVML reports the speed the driver intends, in percent of the maximum. The measured speed is the RPM sensor.</remarks>
public sealed unsafe class NvmlTelemetryProvider : ITelemetryProvider
{
    private const int MaxFans = 8;

    [StructLayout(LayoutKind.Sequential)]
    private struct PciInfo
    {
        public fixed byte BusIdLegacy[16];
        public uint Domain;
        public uint Bus;
        public uint Device;
        public uint PciDeviceId;
        public uint PciSubSystemId;
        public fixed byte BusId[32];
    }

    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<(nint Device, uint Fan)> _fans = [];
    private UnavailableSensor[] _unavailable = [];
    private nint _library;
    private bool _initialized;
    private delegate* unmanaged[Cdecl]<int> _shutdown;
    private delegate* unmanaged[Cdecl]<nint, uint, uint*, int> _getFanSpeed;

    /// <inheritdoc />
    public string Name => "NVML";

    /// <inheritdoc />
    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    /// <inheritdoc />
    public IReadOnlyList<UnavailableSensor> Unavailable => _unavailable;

    /// <inheritdoc />
    public ProviderStatus Initialize()
    {
        Close();
        var adapters = GpuAdapters.Enumerate();
        if (!adapters.Any(a => a.VendorId == GpuAdapter.VendorNvidia))
        {
            return Fail(adapters.Count == 0 ? UnavailableReason.NotPresent : UnavailableReason.VendorInterfaceUnavailable,
                adapters.Count == 0 ? WindowsText.NoGpu : WindowsText.FanPercentNvidiaOnly);
        }

        if (!TryLoad(out _library)) return Fail(UnavailableReason.VendorInterfaceUnavailable, WindowsText.NvmlMissing);
        if (!TryGet("nvmlInit_v2", out var init) || !TryGet("nvmlShutdown", out var shutdown)
            || !TryGet("nvmlDeviceGetCount_v2", out var getCount) || !TryGet("nvmlDeviceGetHandleByIndex_v2", out var getHandle)
            || !TryGet("nvmlDeviceGetPciInfo_v3", out var getPci) || !TryGet("nvmlDeviceGetNumFans", out var getNumFans)
            || !TryGet("nvmlDeviceGetFanSpeed_v2", out var getFanSpeed))
        {
            Close();
            return Fail(UnavailableReason.VendorInterfaceUnavailable, WindowsText.NvmlMissing);
        }

        var result = ((delegate* unmanaged[Cdecl]<int>)init)();
        if (result != 0)
        {
            Close();
            return Fail(UnavailableReason.VendorInterfaceUnavailable, DetailCode.Create(WindowsText.NvmlFailed, result));
        }
        _initialized = true;
        _shutdown = (delegate* unmanaged[Cdecl]<int>)shutdown;
        _getFanSpeed = (delegate* unmanaged[Cdecl]<nint, uint, uint*, int>)getFanSpeed;

        uint count = 0;
        _ = ((delegate* unmanaged[Cdecl]<uint*, int>)getCount)(&count);
        var taken = new HashSet<int>();
        for (uint i = 0; i < count; i++)
        {
            nint device = 0;
            if (((delegate* unmanaged[Cdecl]<uint, nint*, int>)getHandle)(i, &device) != 0) continue;
            PciInfo pci = default;
            if (((delegate* unmanaged[Cdecl]<nint, PciInfo*, int>)getPci)(device, &pci) != 0) continue;
            var index = GpuAdapters.Match(adapters, taken, (pci.PciDeviceId & 0xFFFF, pci.PciDeviceId >> 16, pci.PciSubSystemId), null);
            if (index < 0) continue;
            taken.Add(index);

            uint fans = 0;
            if (((delegate* unmanaged[Cdecl]<nint, uint*, int>)getNumFans)(device, &fans) != 0) continue;
            for (uint fan = 0; fan < Math.Min(fans, MaxFans); fan++)
            {
                if (float.IsNaN(ReadFan(device, fan))) continue;
                var name = "GPU Fan " + (fan + 1).ToString(CultureInfo.InvariantCulture);
                _fans.Add((device, fan));
                _sensors.Add(new SensorDescriptor
                {
                    Id = SensorId.Create("nvml", HardwareKind.Gpu, index, SensorKind.FanPercent, name),
                    Hardware = HardwareKind.Gpu,
                    HardwareIndex = index,
                    HardwareName = adapters[index].Name,
                    Kind = SensorKind.FanPercent,
                    Role = SensorRole.GpuFanPercent,
                    Name = name,
                    Unit = SensorDescriptor.UnitFor(SensorKind.FanPercent),
                    Provider = Name,
                });
            }
        }

        if (_sensors.Count > 0) return new ProviderStatus(Name, true, _sensors.Count);
        var gpu = adapters.First(a => a.VendorId == GpuAdapter.VendorNvidia).Name;
        Close();
        return Fail(UnavailableReason.VendorInterfaceUnavailable, DetailCode.Create(WindowsText.GpuNotReported, gpu));
    }

    /// <inheritdoc />
    public void Poll(Span<float> values)
    {
        values.Fill(float.NaN);
        for (var i = 0; i < _fans.Count; i++) values[i] = ReadFan(_fans[i].Device, _fans[i].Fan);
    }

    /// <inheritdoc />
    public void Dispose() => Close();

    private ProviderStatus Fail(UnavailableReason reason, string detail)
    {
        _unavailable = [new UnavailableSensor(SensorRole.GpuFanPercent, HardwareKind.Gpu, reason, detail)];
        return new ProviderStatus(Name, false, 0, detail);
    }

    private float ReadFan(nint device, uint fan)
    {
        uint percent = 0;
        return _getFanSpeed(device, fan, &percent) == 0 ? Math.Min(percent, 100u) : float.NaN;
    }

    private void Close()
    {
        _fans.Clear();
        _sensors.Clear();
        _unavailable = [];
        if (_initialized) _ = _shutdown();
        _initialized = false;
        _shutdown = null;
        _getFanSpeed = null;
        if (_library != 0) NativeLibrary.Free(_library);
        _library = 0;
    }

    private bool TryGet(string name, out nint address) => NativeLibrary.TryGetExport(_library, name, out address);

    /// <summary>Loads nvml.dll from the two folders NVIDIA installs it to, never from the search path.</summary>
    private static bool TryLoad(out nint library)
    {
        var system = Path.Combine(Environment.SystemDirectory, "nvml.dll");
        if (File.Exists(system) && NativeLibrary.TryLoad(system, out library)) return true;
        var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll");
        if (File.Exists(legacy) && NativeLibrary.TryLoad(legacy, out library)) return true;
        library = 0;
        return false;
    }
}
