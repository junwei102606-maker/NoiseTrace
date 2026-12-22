using System.Globalization;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware.Windows;

/// <summary>Where the power of an "Energy Meter" performance-counter instance belongs.</summary>
internal readonly record struct EnergyChannel(HardwareKind Hardware, int HardwareIndex, string Name, SensorRole Role);

/// <summary>Parsers for the instance names of the Windows performance counters (not localised by Windows).</summary>
internal static class PdhInstances
{
    /// <summary>
    /// Physical disk number of a <c>PhysicalDisk</c> instance ("0 C: D:" gives 0 and "C: D:"). False for "_Total".
    /// </summary>
    public static bool TryParseDisk(ReadOnlySpan<char> instance, out int number, out ReadOnlySpan<char> volumes)
    {
        var end = 0;
        while (end < instance.Length && char.IsAsciiDigit(instance[end])) end++;
        volumes = instance[end..].Trim();
        return int.TryParse(instance[..end], NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>
    /// Adapter LUID from a <c>GPU Adapter Memory</c> or <c>GPU Engine</c> instance
    /// (<c>..luid_0x00000000_0x0000F8C4_phys_0..</c>).
    /// </summary>
    public static bool TryParseLuid(ReadOnlySpan<char> instance, out long luid)
    {
        luid = 0;
        const string marker = "luid_0x";
        var at = instance.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return false;
        var rest = instance[(at + marker.Length)..];
        var split = rest.IndexOf("_0x", StringComparison.OrdinalIgnoreCase);
        if (split <= 0) return false;
        if (!uint.TryParse(rest[..split], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var high)) return false;
        rest = rest[(split + 3)..];
        var end = 0;
        while (end < rest.Length && char.IsAsciiHexDigit(rest[end])) end++;
        if (!uint.TryParse(rest[..end], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var low)) return false;
        luid = ((long)(int)high << 32) | low;
        return true;
    }

    /// <summary>Engine key of a <c>GPU Engine</c> instance: physical adapter and engine number (the process id is ignored).</summary>
    public static bool TryParseEngine(ReadOnlySpan<char> instance, out long luid, out int engine)
    {
        engine = 0;
        if (!TryParseLuid(instance, out luid)) return false;
        if (!TryNumberAfter(instance, "_phys_", out var physical) || !TryNumberAfter(instance, "_eng_", out var number)) return false;
        engine = physical * 4096 + number;
        return true;
    }

    /// <summary>
    /// Classifies an <c>Energy Meter</c> instance. RAPL domains: PKG (whole package), PP0 (cores), PP1 (integrated
    /// graphics), DRAM, PSYS (platform). Unknown channels of other metering hardware are kept under their own name.
    /// Returns null for totals and for per-core channels, which would only duplicate the package.
    /// </summary>
    public static EnergyChannel? ClassifyEnergy(string instance)
    {
        if (string.IsNullOrWhiteSpace(instance) || instance.Equals("_Total", StringComparison.OrdinalIgnoreCase)) return null;
        if (!instance.StartsWith("RAPL_Package", StringComparison.OrdinalIgnoreCase))
            return new EnergyChannel(HardwareKind.System, 0, SensorNames.Power, SensorRole.None);

        TryNumberAfter(instance, "Package", out var package);
        var suffix = instance[(instance.LastIndexOf('_') + 1)..].ToUpperInvariant();
        return suffix switch
        {
            "PKG" => new EnergyChannel(HardwareKind.Cpu, package, SensorNames.PackagePower, SensorRole.CpuPower),
            "PP0" => new EnergyChannel(HardwareKind.Cpu, package, SensorNames.CorePower, SensorRole.None),
            "PP1" => new EnergyChannel(HardwareKind.Cpu, package, SensorNames.IntegratedGraphicsPower, SensorRole.None),
            "DRAM" => new EnergyChannel(HardwareKind.Cpu, package, SensorNames.MemoryPower, SensorRole.None),
            "PSYS" => new EnergyChannel(HardwareKind.System, package, SensorNames.PlatformPower, SensorRole.SystemPower),
            _ => null,
        };
    }

    /// <summary>
    /// Converts a thermal-zone reading to degrees Celsius. Zones that are inactive or not implemented report 0 K or
    /// another impossible value, which becomes NaN.
    /// </summary>
    public static double ZoneCelsius(double kelvin) => kelvin is > 250 and < 450 ? kelvin - 273.15 : double.NaN;

    private static bool TryNumberAfter(ReadOnlySpan<char> text, string marker, out int number)
    {
        number = 0;
        var at = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return false;
        var rest = text[(at + marker.Length)..];
        var end = 0;
        while (end < rest.Length && char.IsAsciiDigit(rest[end])) end++;
        return int.TryParse(rest[..end], NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }
}

/// <summary>
/// Turns the per-process, per-engine GPU utilisation counters into one load figure per adapter the way Task Manager
/// does: sum over processes for each engine, then the busiest engine. Reusable without allocating.
/// </summary>
internal sealed class GpuEngineLoad
{
    private readonly Dictionary<(long Luid, int Engine), double> _engines = [];

    public void Clear() => _engines.Clear();

    public void Add(ReadOnlySpan<char> instance, double percent)
    {
        if (!double.IsFinite(percent) || !PdhInstances.TryParseEngine(instance, out var luid, out var engine)) return;
        System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_engines, (luid, engine), out _) += percent;
    }

    /// <summary>Load of the busiest engine in percent, NaN when the adapter has no engine counters.</summary>
    public double LoadOf(long luid)
    {
        var load = double.NaN;
        foreach (var (key, value) in _engines)
            if (key.Luid == luid && !(value <= load)) load = value;
        return double.IsNaN(load) ? load : Math.Clamp(load, 0, 100);
    }
}
