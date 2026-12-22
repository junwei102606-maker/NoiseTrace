using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>
/// Display order of sensors: grouped by hardware (CPU, GPU, motherboard, cooling, memory, storage, battery, power
/// supply, system, network), then by device index, then the primary readings of each device first (load,
/// temperature, power, clock, fans), then by name using natural number ordering ("Fan #2" before "Fan #10").
/// The order is total and depends only on the descriptors, so it is identical on every run of the same machine.
/// </summary>
public sealed class SensorOrdering : IComparer<SensorDescriptor>
{
    /// <summary>Shared instance.</summary>
    public static SensorOrdering Instance { get; } = new();

    private SensorOrdering() { }

    /// <inheritdoc />
    public int Compare(SensorDescriptor? x, SensorDescriptor? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var c = HardwareRank(x.Hardware).CompareTo(HardwareRank(y.Hardware));
        if (c != 0) return c;
        c = x.HardwareIndex.CompareTo(y.HardwareIndex);
        if (c != 0) return c;
        c = RoleRank(x.Role).CompareTo(RoleRank(y.Role));
        if (c != 0) return c;
        c = KindRank(x.Kind).CompareTo(KindRank(y.Kind));
        if (c != 0) return c;
        c = CompareNatural(x.Name, y.Name);
        if (c != 0) return c;
        return string.CompareOrdinal(x.Id, y.Id);
    }

    /// <summary>
    /// Returns the indices of <paramref name="sensors"/> in display order, leaving the list itself untouched
    /// (recorded value arrays stay aligned with the original list). The sort is stable.
    /// </summary>
    public static int[] DisplayOrder(IReadOnlyList<SensorDescriptor> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var order = new int[sensors.Count];
        for (var i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var c = Instance.Compare(sensors[a], sensors[b]);
            return c != 0 ? c : a.CompareTo(b);
        });
        return order;
    }

    /// <summary>Position of a hardware group on screen (lower comes first).</summary>
    public static int HardwareRank(HardwareKind hardware) => hardware switch
    {
        HardwareKind.Cpu => 0,
        HardwareKind.Gpu => 1,
        HardwareKind.Motherboard => 2,
        HardwareKind.Cooling => 3,
        HardwareKind.Memory => 4,
        HardwareKind.Storage => 5,
        HardwareKind.Battery => 6,
        HardwareKind.PowerSupply => 7,
        HardwareKind.System => 8,
        HardwareKind.Network => 9,
        _ => 10,
    };

    /// <summary>Position of a role inside its device (lower comes first); sensors without a role come last.</summary>
    public static int RoleRank(SensorRole role) => role switch
    {
        SensorRole.CpuLoad or SensorRole.GpuLoad or SensorRole.MemoryLoad or SensorRole.DiskActivity
            or SensorRole.AcOnline or SensorRole.FrameRate => 0,
        SensorRole.CpuTemperature or SensorRole.GpuTemperature or SensorRole.MotherboardTemperature
            or SensorRole.DiskTemperature or SensorRole.BatteryLevel => 1,
        SensorRole.GpuHotSpotTemperature => 2,
        SensorRole.GpuMemoryTemperature => 3,
        SensorRole.CpuPower or SensorRole.GpuPower or SensorRole.BatteryRate or SensorRole.SystemPower => 4,
        SensorRole.CpuClock or SensorRole.GpuCoreClock => 5,
        SensorRole.GpuMemoryClock => 6,
        SensorRole.CpuFanRpm => 7,
        SensorRole.GpuFanRpm or SensorRole.PumpRpm => 8,
        SensorRole.GpuFanPercent or SensorRole.CaseFanRpm => 9,
        SensorRole.GpuMemoryUsed or SensorRole.DiskThroughput => 10,
        SensorRole.GpuMemoryLoad => 11,
        SensorRole.PlaybackLevel => 12,
        _ => 100,
    };

    /// <summary>Position of a kind among sensors that share a device and a role rank (lower comes first).</summary>
    public static int KindRank(SensorKind kind) => kind switch
    {
        SensorKind.State => 0,
        SensorKind.Load => 1,
        SensorKind.Temperature => 2,
        SensorKind.Power => 3,
        SensorKind.Clock => 4,
        SensorKind.FanRpm => 5,
        SensorKind.FanPercent => 6,
        SensorKind.Voltage => 7,
        SensorKind.DataMegabytes => 8,
        SensorKind.Throughput => 9,
        SensorKind.FrameRate => 10,
        SensorKind.Level => 11,
        _ => 12,
    };

    /// <summary>
    /// Ordinal, case-insensitive comparison in which runs of digits compare by numeric value,
    /// so "Core #2" sorts before "Core #10".
    /// </summary>
    public static int CompareNatural(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var startX = i;
                var startY = j;
                while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                var digitsX = x.AsSpan(startX, i - startX).TrimStart('0');
                var digitsY = y.AsSpan(startY, j - startY).TrimStart('0');
                if (digitsX.Length != digitsY.Length) return digitsX.Length.CompareTo(digitsY.Length);
                var c = digitsX.SequenceCompareTo(digitsY);
                if (c != 0) return c;
            }
            else
            {
                var cx = char.ToUpperInvariant(x[i]);
                var cy = char.ToUpperInvariant(y[j]);
                if (cx != cy) return cx.CompareTo(cy);
                i++;
                j++;
            }
        }
        var rest = (x.Length - i).CompareTo(y.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(x, y);
    }
}
