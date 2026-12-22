using LibreHardwareMonitor.Hardware;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware.Windows;

/// <summary>How a LibreHardwareMonitor sensor is published.</summary>
/// <param name="Kind">What it measures.</param>
/// <param name="Role">Well-known meaning, or none.</param>
/// <param name="Preference">
/// When several sensors of one device compete for a role that only one may hold (board power versus chip power), the
/// lowest number wins and the others are published without a role.
/// </param>
/// <param name="PublishWithoutValue">Publish even if there is no reading during discovery.</param>
internal readonly record struct LhmMapping(SensorKind Kind, SensorRole Role, int Preference = 0, bool PublishWithoutValue = false);

/// <summary>
/// The table that turns LibreHardwareMonitor 0.9.6 sensor names into NoiseTrace kinds and roles. Pure functions.
/// Anything not listed is left out on purpose: per-core duplicates, limits and distances, percentages of unknown
/// reference, bus counters. <c>SensorType.Control</c> is never published.
/// </summary>
internal static class LhmSensorMap
{
    /// <summary>Returns null when the sensor is not published.</summary>
    public static LhmMapping? Map(HardwareType hardware, SensorType type, string name) => hardware switch
    {
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => MapGpu(hardware, type, name),
        HardwareType.Cpu => MapCpu(type, name),
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => MapBoard(type, name),
        _ => null,
    };

    private static LhmMapping? MapGpu(HardwareType vendor, SensorType type, string name)
    {
        switch (type)
        {
            case SensorType.Temperature:
                return name switch
                {
                    "GPU Core" => new(SensorKind.Temperature, SensorRole.GpuTemperature),
                    "GPU Hot Spot" => new(SensorKind.Temperature, SensorRole.GpuHotSpotTemperature),
                    "GPU Memory Junction" => new(SensorKind.Temperature, SensorRole.GpuMemoryTemperature),
                    "GPU Memory" => new(SensorKind.Temperature, SensorRole.GpuMemoryTemperature, 1),
                    _ => new(SensorKind.Temperature, SensorRole.None),
                };

            case SensorType.Power:
                return name switch
                {
                    // Whole board first, so the number means the same thing for every vendor.
                    "GPU Total" => new(SensorKind.Power, SensorRole.GpuPower, 0),
                    "GPU Package" => new(SensorKind.Power, SensorRole.GpuPower, 1),
                    "GPU PPT" => new(SensorKind.Power, SensorRole.GpuPower, 2),
                    "GPU Power" => new(SensorKind.Power, SensorRole.GpuPower, 3),
                    "GPU Core" => new(SensorKind.Power, SensorRole.GpuPower, 4),
                    "GPU SoC" => new(SensorKind.Power, SensorRole.None),
                    _ => null,
                };

            case SensorType.Clock:
                return name switch
                {
                    "GPU Core" => new(SensorKind.Clock, SensorRole.GpuCoreClock),
                    "GPU Memory" => new(SensorKind.Clock, SensorRole.GpuMemoryClock),
                    _ => null,
                };

            case SensorType.Fan:
                return new(SensorKind.FanRpm, SensorRole.GpuFanRpm);

            case SensorType.Voltage:
                return name is "GPU Core" or "GPU Core Voltage" ? new(SensorKind.Voltage, SensorRole.None) : null;

            case SensorType.Load:
                return name switch
                {
                    "GPU Core" => new(SensorKind.Load, SensorRole.GpuLoad),
                    // On AMD the sensor of this name is the activity of the memory controller, not the fill level.
                    "GPU Memory" => new(SensorKind.Load, vendor == HardwareType.GpuAmd ? SensorRole.None : SensorRole.GpuMemoryLoad),
                    "GPU Memory Controller" or "GPU Video Engine" or "GPU Media" => new(SensorKind.Load, SensorRole.None),
                    _ => null,
                };

            case SensorType.SmallData:
                return name == "GPU Memory Used" ? new(SensorKind.DataMegabytes, SensorRole.GpuMemoryUsed) : null;

            case SensorType.Factor:
                // AMD's driver counts frames of full-screen applications; it reports nothing while there is none.
                return name == "Fullscreen FPS" ? new(SensorKind.FrameRate, SensorRole.FrameRate, 0, PublishWithoutValue: true) : null;

            default:
                return null;
        }
    }

    private static LhmMapping? MapCpu(SensorType type, string name)
    {
        switch (type)
        {
            case SensorType.Temperature:
                // Distances to the throttling limit are not temperatures.
                if (name.Contains("Distance", StringComparison.OrdinalIgnoreCase)) return null;
                return name switch
                {
                    "CPU Package" => new(SensorKind.Temperature, SensorRole.CpuTemperature, 0),
                    "Core (Tctl/Tdie)" => new(SensorKind.Temperature, SensorRole.CpuTemperature, 1),
                    "Core (Tdie)" => new(SensorKind.Temperature, SensorRole.CpuTemperature, 2),
                    // Some AMD parts report Tctl with a fixed offset for fan control, so it is the last resort.
                    "Core (Tctl)" => new(SensorKind.Temperature, SensorRole.CpuTemperature, 4),
                    "Core Max" => new(SensorKind.Temperature, SensorRole.CpuTemperature, 3),
                    "CCDs Max (Tdie)" => new(SensorKind.Temperature, SensorRole.None),
                    _ => null,
                };

            case SensorType.Power:
                return name switch
                {
                    "CPU Package" or "Package" => new(SensorKind.Power, SensorRole.CpuPower),
                    "CPU Cores" or "CPU Memory" => new(SensorKind.Power, SensorRole.None),
                    "CPU Platform" => new(SensorKind.Power, SensorRole.SystemPower),
                    _ => null,
                };

            case SensorType.Voltage:
                return name is "CPU Core" or "Core (SVI2 TFN)" ? new(SensorKind.Voltage, SensorRole.None) : null;

            default:
                // Load and clock come from the Windows counters, which work for every processor.
                return null;
        }
    }

    private static LhmMapping? MapBoard(SensorType type, string name)
    {
        switch (type)
        {
            case SensorType.Fan:
                return new(SensorKind.FanRpm, SensorRoles.InferFanRole(name));

            case SensorType.Temperature:
                if (name.Contains("Unused", StringComparison.OrdinalIgnoreCase)) return null;
                if (!SensorRoles.IsBoardTemperatureName(name)) return new(SensorKind.Temperature, SensorRole.None);
                var preference = SensorRoles.HasToken(name, "motherboard") || SensorRoles.HasToken(name, "mainboard") ? 0
                    : SensorRoles.HasToken(name, "system") ? 1
                    : 2;
                return new(SensorKind.Temperature, SensorRole.MotherboardTemperature, preference);

            default:
                return null;
        }
    }

    /// <summary>Roles that at most one sensor per device may hold. Fans are the exception: a card can have three.</summary>
    public static bool IsExclusive(SensorRole role) => role != SensorRole.None && !SensorRoles.IsRotationalSpeed(role);

    /// <summary>
    /// Applies <see cref="LhmMapping.Preference"/> to the sensors of one device: for each exclusive role the first
    /// sensor with the lowest preference keeps it, the others become role-less.
    /// </summary>
    public static SensorRole[] ResolveRoles(IReadOnlyList<LhmMapping> mappings)
    {
        var winner = new Dictionary<SensorRole, int>();
        for (var i = 0; i < mappings.Count; i++)
        {
            var role = mappings[i].Role;
            if (!IsExclusive(role)) continue;
            if (!winner.TryGetValue(role, out var current) || mappings[i].Preference < mappings[current].Preference) winner[role] = i;
        }
        var roles = new SensorRole[mappings.Count];
        for (var i = 0; i < roles.Length; i++)
        {
            var role = mappings[i].Role;
            roles[i] = !IsExclusive(role) || winner[role] == i ? role : SensorRole.None;
        }
        return roles;
    }

    /// <summary>
    /// The library reports "no data" as null, 0 or an impossible number depending on the sensor. This returns NaN for
    /// all of them. Zero is kept only where it is a real state: an idle engine, a stopped fan, empty memory.
    /// </summary>
    public static float Normalise(SensorKind kind, float? raw)
    {
        if (raw is not { } value || !float.IsFinite(value)) return float.NaN;
        return kind switch
        {
            SensorKind.Temperature => value is > 0 and < 125 ? value : float.NaN,
            SensorKind.Power => value is > 0 and < 3000 ? value : float.NaN,
            SensorKind.Clock or SensorKind.Voltage => value > 0 ? value : float.NaN,
            SensorKind.FanRpm => value is >= 0 and < 30000 ? value : float.NaN,
            SensorKind.Load or SensorKind.FanPercent => value >= 0 ? Math.Min(value, 100) : float.NaN,
            _ => value >= 0 ? value : float.NaN,
        };
    }

    /// <summary>
    /// Averaging window of the NVIDIA power reading. NVIDIA documents a one-second average for the Ampere generation
    /// and newer (PCI device ids from 0x2200; 0x20xx is the data-centre GA100) and instantaneous power before that.
    /// </summary>
    public static double? NvidiaPowerWindowSeconds(uint deviceId) => deviceId >= 0x2200 ? 1.0 : null;
}
