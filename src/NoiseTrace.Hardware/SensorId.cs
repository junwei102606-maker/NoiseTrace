using System.Text;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>
/// Builds the stable ids used in <see cref="SensorDescriptor.Id"/>.
/// Format: <c>provider/hardwareN/kind[/name-slug]</c>, e.g. <c>lhm/gpu0/temperature/gpu-hot-spot</c>,
/// <c>pdh/cpu0/load</c>. Ids are lower-case ASCII and never depend on the UI language or the system locale,
/// so settings and recorded sessions can refer to a sensor across runs.
/// </summary>
public static class SensorId
{
    /// <summary>Builds an id from its parts.</summary>
    /// <param name="providerPrefix">Short provider prefix such as "lhm", "pdh", "power".</param>
    /// <param name="hardware">Kind of hardware the sensor belongs to.</param>
    /// <param name="hardwareIndex">Zero-based device index (negative values are treated as 0).</param>
    /// <param name="kind">What is measured.</param>
    /// <param name="name">Optional sensor name; needed when a device has several sensors of the same kind.</param>
    public static string Create(string providerPrefix, HardwareKind hardware, int hardwareIndex, SensorKind kind, string? name = null)
    {
        var builder = new StringBuilder(48);
        var prefix = Slug(providerPrefix);
        builder.Append(prefix.Length == 0 ? "sensor" : prefix)
            .Append('/').Append(HardwareSegment(hardware)).Append(Math.Max(0, hardwareIndex))
            .Append('/').Append(KindSegment(kind));
        var slug = Slug(name);
        if (slug.Length > 0) builder.Append('/').Append(slug);
        return builder.ToString();
    }

    /// <summary>Id segment for a hardware kind ("cpu", "gpu", "motherboard" ...).</summary>
    public static string HardwareSegment(HardwareKind hardware) => hardware switch
    {
        HardwareKind.Cpu => "cpu",
        HardwareKind.Gpu => "gpu",
        HardwareKind.Motherboard => "motherboard",
        HardwareKind.Memory => "memory",
        HardwareKind.Storage => "storage",
        HardwareKind.Battery => "battery",
        HardwareKind.PowerSupply => "psu",
        HardwareKind.Cooling => "cooling",
        HardwareKind.Network => "network",
        HardwareKind.System => "system",
        _ => "hardware",
    };

    /// <summary>Id segment for a sensor kind ("load", "temperature", "fan" ...).</summary>
    public static string KindSegment(SensorKind kind) => kind switch
    {
        SensorKind.Load => "load",
        SensorKind.Temperature => "temperature",
        SensorKind.Power => "power",
        SensorKind.Clock => "clock",
        SensorKind.FanRpm => "fan",
        SensorKind.FanPercent => "fanpercent",
        SensorKind.Voltage => "voltage",
        SensorKind.DataMegabytes => "data",
        SensorKind.Throughput => "throughput",
        SensorKind.FrameRate => "framerate",
        SensorKind.Level => "level",
        SensorKind.State => "state",
        _ => "other",
    };

    /// <summary>
    /// Reduces free text to a lower-case ASCII slug: letters and digits are kept, every other run of characters
    /// becomes a single '-'. "Fan #2" gives "fan-2", "GPU Hot Spot" gives "gpu-hot-spot". Returns "" for null,
    /// empty or text without any ASCII letter or digit.
    /// </summary>
    public static string Slug(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var builder = new StringBuilder(text.Length);
        var pendingSeparator = false;
        foreach (var c in text)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                if (pendingSeparator && builder.Length > 0) builder.Append('-');
                pendingSeparator = false;
                builder.Append(char.ToLowerInvariant(c));
            }
            else
            {
                pendingSeparator = true;
            }
        }
        return builder.ToString();
    }

    /// <summary>
    /// Makes a list of ids unique in place while keeping the first occurrence of each id unchanged: later
    /// duplicates receive the suffix "-2", "-3" ... in list order, so the result is deterministic for a given input.
    /// </summary>
    /// <returns>The number of ids that had to be changed.</returns>
    public static int MakeUnique(IList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var changed = 0;
        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            if (seen.Add(id)) continue;
            var n = 2;
            string candidate;
            do
            {
                candidate = id + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                n++;
            }
            while (!seen.Add(candidate));
            ids[i] = candidate;
            changed++;
        }
        return changed;
    }
}
