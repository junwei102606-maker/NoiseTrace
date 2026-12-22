using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>Combines the "cannot be read" lists of several providers into one honest list.</summary>
public static class UnavailableSensors
{
    /// <summary>
    /// Merges unavailable-sensor reports:
    /// <list type="bullet">
    /// <item>an entry is dropped when any sensor in <paramref name="sensors"/> delivers that role (another provider
    /// could read it after all);</item>
    /// <item>entries for the same role and hardware collapse into one, keeping the most specific reason
    /// (see <see cref="ReasonPriority"/>) and the first non-empty detail given for that reason;</item>
    /// <item>the result is sorted by hardware group and role, so it is stable between runs.</item>
    /// </list>
    /// </summary>
    public static UnavailableSensor[] Merge(IEnumerable<UnavailableSensor> reported, IReadOnlyList<SensorDescriptor> sensors)
    {
        ArgumentNullException.ThrowIfNull(reported);
        ArgumentNullException.ThrowIfNull(sensors);

        var delivered = new HashSet<SensorRole>();
        foreach (var sensor in sensors)
            if (sensor.Role != SensorRole.None) delivered.Add(sensor.Role);

        var merged = new Dictionary<(SensorRole Role, HardwareKind Hardware), UnavailableSensor>();
        foreach (var entry in reported)
        {
            if (entry is null) continue;
            if (entry.Role != SensorRole.None && delivered.Contains(entry.Role)) continue;

            var key = (entry.Role, entry.Hardware);
            if (!merged.TryGetValue(key, out var existing))
            {
                merged[key] = entry;
                continue;
            }

            var existingPriority = ReasonPriority(existing.Reason);
            var entryPriority = ReasonPriority(entry.Reason);
            if (entryPriority > existingPriority)
                merged[key] = entry;
            else if (entryPriority == existingPriority && string.IsNullOrEmpty(existing.Detail) && !string.IsNullOrEmpty(entry.Detail))
                merged[key] = existing with { Detail = entry.Detail };
        }

        var result = new UnavailableSensor[merged.Count];
        merged.Values.CopyTo(result, 0);
        Array.Sort(result, static (a, b) =>
        {
            var c = SensorOrdering.HardwareRank(a.Hardware).CompareTo(SensorOrdering.HardwareRank(b.Hardware));
            if (c != 0) return c;
            c = SensorOrdering.RoleRank(a.Role).CompareTo(SensorOrdering.RoleRank(b.Role));
            if (c != 0) return c;
            c = ((int)a.Role).CompareTo((int)b.Role);
            return c != 0 ? c : ((int)a.Hardware).CompareTo((int)b.Hardware);
        });
        return result;
    }

    /// <summary>
    /// How specific a reason is when two providers disagree about why a reading is missing (higher wins).
    /// Facts about the machine ("there is no such hardware", "this is a virtual machine") beat prerequisites the
    /// user could satisfy, which in turn beat generic failures.
    /// </summary>
    public static int ReasonPriority(UnavailableReason reason) => reason switch
    {
        UnavailableReason.NotPresent => 100,
        UnavailableReason.VirtualMachine => 90,
        UnavailableReason.NotSupportedOnPlatform => 80,
        UnavailableReason.DriverBlocked => 70,
        UnavailableReason.NeedsDriver => 60,
        UnavailableReason.NeedsElevation => 50,
        UnavailableReason.NotExposedByFirmware => 40,
        UnavailableReason.VendorInterfaceUnavailable => 30,
        UnavailableReason.ExternalAppNotRunning => 20,
        UnavailableReason.ProviderError => 10,
        _ => 0,
    };
}
