using System.Runtime.InteropServices;
using NoiseTrace.Core.Hardware;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Windows;

/// <summary>One reading of the power state. Unknown parts are null / NaN.</summary>
/// <param name="AcOnline">True on external power, false on battery, null when Windows does not know.</param>
/// <param name="BatteryPresent">True when at least one battery is installed.</param>
/// <param name="BatteryPercent">Charge in percent.</param>
/// <param name="BatteryWatts">Positive while charging, negative while discharging, NaN when not reported.</param>
internal readonly record struct PowerReading(bool? AcOnline, bool BatteryPresent, float BatteryPercent, float BatteryWatts);

internal static class PowerReader
{
    private const byte NoSystemBattery = 128;
    private const byte Unknown = 255;

    public static PowerReading Read()
    {
        if (!GetSystemPowerStatus(out var status)) return new PowerReading(null, false, float.NaN, float.NaN);
        SYSTEM_BATTERY_STATE? battery = null;
        if (CallNtPowerInformation(SystemBatteryState, 0, 0, out var state, (uint)Marshal.SizeOf<SYSTEM_BATTERY_STATE>()) == 0)
            battery = state;
        return Interpret(status, battery);
    }

    public static PowerReading Interpret(in SYSTEM_POWER_STATUS status, SYSTEM_BATTERY_STATE? battery)
    {
        bool? ac = status.ACLineStatus switch { 0 => false, 1 => true, _ => null };
        var present = battery is { } known
            ? known.BatteryPresent != 0
            : status.BatteryFlag != Unknown && (status.BatteryFlag & NoSystemBattery) == 0;
        if (!present) return new PowerReading(ac, false, float.NaN, float.NaN);

        var percent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : float.NaN;
        if (battery is { MaxCapacity: > 0 } state && state.RemainingCapacity <= state.MaxCapacity)
            percent = 100f * state.RemainingCapacity / state.MaxCapacity;
        return new PowerReading(ac, true, percent, battery is { } b ? Watts(b) : float.NaN);
    }

    private static float Watts(in SYSTEM_BATTERY_STATE state)
    {
        if (state.Rate == BATTERY_UNKNOWN_RATE) return float.NaN;
        // The field is declared unsigned but documented as a signed number of milliwatts.
        var milliwatts = (int)state.Rate;
        // A battery that claims to be discharging at exactly 0 W does not measure its rate.
        if (milliwatts == 0 && (state.Discharging != 0 || state.Charging != 0)) return float.NaN;
        return milliwatts / 1000f;
    }
}

/// <summary>Mains / battery state, battery charge and charge rate, from documented Windows calls. No elevation needed.</summary>
public sealed class PowerTelemetryProvider : ITelemetryProvider
{
    private const string Prefix = "power";
    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<UnavailableSensor> _unavailable = [];
    private int _ac = -1, _level = -1, _rate = -1;

    /// <inheritdoc />
    public string Name => "Windows power";

    /// <inheritdoc />
    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    /// <inheritdoc />
    public IReadOnlyList<UnavailableSensor> Unavailable => _unavailable;

    /// <inheritdoc />
    public ProviderStatus Initialize()
    {
        _sensors.Clear();
        _unavailable.Clear();
        _ac = _level = _rate = -1;

        var reading = PowerReader.Read();
        if (reading.AcOnline is null)
            _unavailable.Add(new UnavailableSensor(SensorRole.AcOnline, HardwareKind.PowerSupply, UnavailableReason.NotExposedByFirmware));
        else
            _ac = Add(HardwareKind.PowerSupply, "AC", SensorKind.State, SensorRole.AcOnline, SensorNames.AcPower);

        if (!reading.BatteryPresent)
        {
            _unavailable.Add(new UnavailableSensor(SensorRole.BatteryLevel, HardwareKind.Battery, UnavailableReason.NotPresent, WindowsText.NoBattery));
            _unavailable.Add(new UnavailableSensor(SensorRole.BatteryRate, HardwareKind.Battery, UnavailableReason.NotPresent, WindowsText.NoBattery));
        }
        else
        {
            _level = Add(HardwareKind.Battery, "Battery", SensorKind.Level, SensorRole.BatteryLevel, SensorNames.ChargeLevel);
            // Published even when unknown right now: many batteries report a rate only while they are discharging.
            _rate = Add(HardwareKind.Battery, "Battery", SensorKind.Power, SensorRole.BatteryRate, SensorNames.ChargeRate);
        }
        return new ProviderStatus(Name, _sensors.Count > 0, _sensors.Count);
    }

    /// <inheritdoc />
    public void Poll(Span<float> values)
    {
        values.Fill(float.NaN);
        var reading = PowerReader.Read();
        if (_ac >= 0 && reading.AcOnline is { } online) values[_ac] = online ? 1 : 0;
        if (_level >= 0) values[_level] = reading.BatteryPercent;
        if (_rate >= 0) values[_rate] = reading.BatteryWatts;
    }

    /// <inheritdoc />
    public void Dispose() { }

    private int Add(HardwareKind hardware, string hardwareName, SensorKind kind, SensorRole role, string name)
    {
        _sensors.Add(new SensorDescriptor
        {
            Id = SensorId.Create(Prefix, hardware, 0, kind),
            Hardware = hardware,
            HardwareName = hardwareName,
            Kind = kind,
            Role = role,
            Name = name,
            Unit = SensorDescriptor.UnitFor(kind),
            Provider = Name,
        });
        return _sensors.Count - 1;
    }
}

/// <summary>Physical memory in use, from <c>GlobalMemoryStatusEx</c>.</summary>
public sealed class MemoryTelemetryProvider : ITelemetryProvider
{
    private SensorDescriptor[] _sensors = [];

    /// <inheritdoc />
    public string Name => "Windows memory";

    /// <inheritdoc />
    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    /// <inheritdoc />
    public IReadOnlyList<UnavailableSensor> Unavailable { get; private set; } = [];

    /// <inheritdoc />
    public ProviderStatus Initialize()
    {
        _sensors = [];
        Unavailable = [];
        if (float.IsNaN(ReadLoad()))
        {
            var detail = DetailCode.Create(WindowsText.WindowsError, Marshal.GetLastPInvokeError());
            Unavailable = [new UnavailableSensor(SensorRole.MemoryLoad, HardwareKind.Memory, UnavailableReason.ProviderError, detail)];
            return new ProviderStatus(Name, false, 0, detail);
        }
        _sensors =
        [
            new SensorDescriptor
            {
                Id = SensorId.Create("os", HardwareKind.Memory, 0, SensorKind.Load),
                Hardware = HardwareKind.Memory,
                HardwareName = "RAM",
                Kind = SensorKind.Load,
                Role = SensorRole.MemoryLoad,
                Name = SensorNames.MemoryLoad,
                Unit = SensorDescriptor.UnitFor(SensorKind.Load),
                Provider = Name,
            },
        ];
        return new ProviderStatus(Name, true, 1);
    }

    /// <inheritdoc />
    public void Poll(Span<float> values)
    {
        values.Fill(float.NaN);
        if (_sensors.Length > 0) values[0] = ReadLoad();
    }

    /// <inheritdoc />
    public void Dispose() { }

    private static float ReadLoad()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0) return float.NaN;
        return (float)(100.0 * (status.ullTotalPhys - Math.Min(status.ullAvailPhys, status.ullTotalPhys)) / status.ullTotalPhys);
    }
}
