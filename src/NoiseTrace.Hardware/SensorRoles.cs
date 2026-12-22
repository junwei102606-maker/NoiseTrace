using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>
/// Knowledge about <see cref="SensorRole"/>: which kind and hardware a role implies, and how to infer a role from a
/// sensor name when the provider has no better information. The name rules are heuristics over the English names
/// used by firmware tables and monitoring libraries; they are documented here so a wrong guess can be explained.
/// </summary>
public static class SensorRoles
{
    /// <summary>The <see cref="SensorKind"/> a sensor with this role must have.</summary>
    public static SensorKind ExpectedKind(SensorRole role) => role switch
    {
        SensorRole.CpuLoad or SensorRole.GpuLoad or SensorRole.GpuMemoryLoad or SensorRole.MemoryLoad
            or SensorRole.DiskActivity => SensorKind.Load,
        SensorRole.CpuTemperature or SensorRole.GpuTemperature or SensorRole.GpuHotSpotTemperature
            or SensorRole.GpuMemoryTemperature or SensorRole.MotherboardTemperature
            or SensorRole.DiskTemperature => SensorKind.Temperature,
        SensorRole.CpuPower or SensorRole.GpuPower or SensorRole.BatteryRate or SensorRole.SystemPower => SensorKind.Power,
        SensorRole.CpuClock or SensorRole.GpuCoreClock or SensorRole.GpuMemoryClock => SensorKind.Clock,
        SensorRole.CpuFanRpm or SensorRole.GpuFanRpm or SensorRole.CaseFanRpm or SensorRole.PumpRpm => SensorKind.FanRpm,
        SensorRole.GpuFanPercent => SensorKind.FanPercent,
        SensorRole.GpuMemoryUsed => SensorKind.DataMegabytes,
        SensorRole.DiskThroughput => SensorKind.Throughput,
        SensorRole.BatteryLevel or SensorRole.PlaybackLevel => SensorKind.Level,
        SensorRole.AcOnline => SensorKind.State,
        SensorRole.FrameRate => SensorKind.FrameRate,
        _ => SensorKind.Other,
    };

    /// <summary>The hardware a role is normally reported under (used for "unavailable" entries and grouping).</summary>
    public static HardwareKind ExpectedHardware(SensorRole role) => role switch
    {
        SensorRole.CpuLoad or SensorRole.CpuTemperature or SensorRole.CpuPower or SensorRole.CpuClock => HardwareKind.Cpu,
        SensorRole.GpuLoad or SensorRole.GpuTemperature or SensorRole.GpuHotSpotTemperature
            or SensorRole.GpuMemoryTemperature or SensorRole.GpuPower or SensorRole.GpuCoreClock
            or SensorRole.GpuMemoryClock or SensorRole.GpuFanRpm or SensorRole.GpuFanPercent
            or SensorRole.GpuMemoryUsed or SensorRole.GpuMemoryLoad => HardwareKind.Gpu,
        SensorRole.MotherboardTemperature => HardwareKind.Motherboard,
        SensorRole.CpuFanRpm or SensorRole.CaseFanRpm or SensorRole.PumpRpm => HardwareKind.Cooling,
        SensorRole.MemoryLoad => HardwareKind.Memory,
        SensorRole.DiskActivity or SensorRole.DiskTemperature or SensorRole.DiskThroughput => HardwareKind.Storage,
        SensorRole.BatteryLevel or SensorRole.BatteryRate => HardwareKind.Battery,
        SensorRole.AcOnline => HardwareKind.PowerSupply,
        _ => HardwareKind.System,
    };

    /// <summary>
    /// True for rotational-speed roles. Tachometer readings lag the real speed (firmware smoothing, rotor inertia,
    /// chip refresh), so analysis should estimate a lag instead of assuming the value is instantaneous.
    /// </summary>
    public static bool IsRotationalSpeed(SensorRole role) =>
        role is SensorRole.CpuFanRpm or SensorRole.GpuFanRpm or SensorRole.CaseFanRpm or SensorRole.PumpRpm;

    /// <summary>True when the descriptor's kind matches what its role requires (or it has no role).</summary>
    public static bool IsConsistent(SensorDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return descriptor.Role == SensorRole.None || ExpectedKind(descriptor.Role) == descriptor.Kind;
    }

    /// <summary>
    /// Classifies a fan-speed sensor by its name. Rules, first match wins:
    /// <list type="number">
    /// <item>contains "pump", "aio" or "water" ("Pump Fan", "AIO Pump", "W_PUMP", "Water Pump") : pump;</item>
    /// <item>contains "gpu", "vga" or "graphics" : GPU fan;</item>
    /// <item>contains "cpu" (for example "CPU Fan", "CPU Optional Fan", "CPU_OPT") : CPU fan;</item>
    /// <item>anything else ("System Fan #1", "Chassis Fan #2", "Fan #3", "Rear Fan") : case fan.</item>
    /// </list>
    /// Generic names such as "Fan #1" are classified as case fans although that header may physically drive the
    /// CPU cooler: the name carries no information either way.
    /// </summary>
    /// <param name="sensorName">Name as reported by the provider.</param>
    /// <param name="owner">Hardware that owns the sensor; fans of a GPU are always GPU fans.</param>
    public static SensorRole InferFanRole(string? sensorName, HardwareKind owner = HardwareKind.Motherboard)
    {
        if (owner == HardwareKind.Gpu) return SensorRole.GpuFanRpm;
        if (HasToken(sensorName, "pump") || HasToken(sensorName, "aio") || HasToken(sensorName, "water")) return SensorRole.PumpRpm;
        if (HasToken(sensorName, "gpu") || HasToken(sensorName, "vga") || HasToken(sensorName, "graphics")) return SensorRole.GpuFanRpm;
        if (HasToken(sensorName, "cpu")) return SensorRole.CpuFanRpm;
        return SensorRole.CaseFanRpm;
    }

    /// <summary>
    /// Generic role inference from hardware, kind and name, for providers without a dedicated mapping table.
    /// Returns <see cref="SensorRole.None"/> unless the name clearly identifies the primary reading of its kind,
    /// so secondary sensors (individual cores, voltage regulators) never masquerade as the primary one.
    /// </summary>
    public static SensorRole Infer(HardwareKind hardware, SensorKind kind, string? name)
    {
        switch (hardware)
        {
            case HardwareKind.Cpu:
                return kind switch
                {
                    SensorKind.Load when IsBlank(name) || HasToken(name, "total") => SensorRole.CpuLoad,
                    SensorKind.Temperature when HasToken(name, "package") => SensorRole.CpuTemperature,
                    SensorKind.Power when HasToken(name, "package") => SensorRole.CpuPower,
                    SensorKind.Clock when IsBlank(name) || HasToken(name, "effective") || HasToken(name, "average") => SensorRole.CpuClock,
                    SensorKind.FanRpm => SensorRole.CpuFanRpm,
                    _ => SensorRole.None,
                };

            case HardwareKind.Gpu:
                return kind switch
                {
                    SensorKind.Temperature when HasToken(name, "hot") || HasToken(name, "hotspot") => SensorRole.GpuHotSpotTemperature,
                    SensorKind.Temperature when HasToken(name, "memory") || HasToken(name, "vram") => SensorRole.GpuMemoryTemperature,
                    SensorKind.Temperature when IsBlank(name) || HasToken(name, "core") || IsOnly(name, "gpu") => SensorRole.GpuTemperature,
                    SensorKind.Power when IsBlank(name) || HasToken(name, "package") || HasToken(name, "total") || HasToken(name, "board") => SensorRole.GpuPower,
                    SensorKind.Clock when HasToken(name, "memory") => SensorRole.GpuMemoryClock,
                    SensorKind.Clock when IsBlank(name) || HasToken(name, "core") => SensorRole.GpuCoreClock,
                    SensorKind.FanRpm => SensorRole.GpuFanRpm,
                    SensorKind.FanPercent => SensorRole.GpuFanPercent,
                    SensorKind.Load when HasToken(name, "memory") && !HasToken(name, "controller") => SensorRole.GpuMemoryLoad,
                    SensorKind.Load when IsBlank(name) || HasToken(name, "core") || IsOnly(name, "gpu") => SensorRole.GpuLoad,
                    SensorKind.DataMegabytes when HasToken(name, "used") => SensorRole.GpuMemoryUsed,
                    _ => SensorRole.None,
                };

            case HardwareKind.Motherboard:
                return kind switch
                {
                    SensorKind.Temperature when IsBoardTemperatureName(name) => SensorRole.MotherboardTemperature,
                    SensorKind.FanRpm => InferFanRole(name, hardware),
                    _ => SensorRole.None,
                };

            case HardwareKind.Cooling:
                return kind == SensorKind.FanRpm ? InferFanRole(name, hardware) : SensorRole.None;

            case HardwareKind.Memory:
                return kind == SensorKind.Load && (IsBlank(name) || !HasToken(name, "virtual")) ? SensorRole.MemoryLoad : SensorRole.None;

            case HardwareKind.Storage:
                return kind switch
                {
                    SensorKind.Load => SensorRole.DiskActivity,
                    SensorKind.Temperature => SensorRole.DiskTemperature,
                    SensorKind.Throughput => SensorRole.DiskThroughput,
                    _ => SensorRole.None,
                };

            case HardwareKind.Battery:
                return kind switch
                {
                    SensorKind.Level => SensorRole.BatteryLevel,
                    SensorKind.Power => SensorRole.BatteryRate,
                    _ => SensorRole.None,
                };

            case HardwareKind.PowerSupply:
                return kind switch
                {
                    SensorKind.State => SensorRole.AcOnline,
                    SensorKind.Power when HasToken(name, "total") || HasToken(name, "system") => SensorRole.SystemPower,
                    _ => SensorRole.None,
                };

            case HardwareKind.System:
                return kind switch
                {
                    SensorKind.FrameRate => SensorRole.FrameRate,
                    SensorKind.Power when HasToken(name, "system") || HasToken(name, "platform") || HasToken(name, "psys") => SensorRole.SystemPower,
                    _ => SensorRole.None,
                };

            default:
                return SensorRole.None;
        }
    }

    /// <summary>
    /// True when a temperature sensor of a motherboard chip is named after the board itself rather than after
    /// another component: "Motherboard", "System", "Mainboard", "Board", "PCH", "Chipset", "SYSTIN".
    /// </summary>
    public static bool IsBoardTemperatureName(string? name) =>
        HasToken(name, "motherboard") || HasToken(name, "mainboard") || HasToken(name, "system") || HasToken(name, "board")
        || HasToken(name, "pch") || HasToken(name, "chipset") || HasToken(name, "systin");

    /// <summary>
    /// True when <paramref name="text"/> contains <paramref name="token"/> as a whole word, ignoring case.
    /// Words are runs of ASCII letters; digits and punctuation separate words, so "CPU_FAN1" contains "cpu" and
    /// "fan", while "Aio" is not found in "Radio".
    /// </summary>
    public static bool HasToken(string? text, string token)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(token)) return false;
        var span = text.AsSpan();
        var start = 0;
        while (start <= span.Length - token.Length)
        {
            var index = span[start..].IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return false;
            index += start;
            var end = index + token.Length;
            var startsWord = index == 0 || !char.IsAsciiLetter(span[index - 1]);
            var endsWord = end == span.Length || !char.IsAsciiLetter(span[end]);
            if (startsWord && endsWord) return true;
            start = index + 1;
        }
        return false;
    }

    private static bool IsBlank(string? name) => string.IsNullOrWhiteSpace(name);

    private static bool IsOnly(string? name, string token) =>
        name is not null && name.AsSpan().Trim().Equals(token, StringComparison.OrdinalIgnoreCase);
}
