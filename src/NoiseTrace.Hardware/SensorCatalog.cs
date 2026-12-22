using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>
/// The merged sensor list of a monitor: one immutable snapshot built after discovery.
/// </summary>
/// <remarks>
/// Rules applied while merging the per-provider lists (all deterministic for a given input):
/// <list type="number">
/// <item><b>Provider order is priority.</b> When a sensor of a later provider has the same role on the same device
/// (role, hardware kind, hardware index) as a sensor of an earlier provider, the later one is suppressed: it is a
/// fallback for a reading that is already delivered. Sensors without a role, and several sensors with the same role
/// inside one provider (two fans of one GPU), are never suppressed.</item>
/// <item>Duplicate ids are made unique with a numeric suffix.</item>
/// <item>The published list is in display order (<see cref="SensorOrdering"/>).</item>
/// </list>
/// </remarks>
internal sealed class SensorCatalog
{
    public static SensorCatalog Empty { get; } = new([], [], [], 0, 0, DataOrigin.Real);

    private SensorCatalog(SensorDescriptor[] sensors, int[][] targets, UnavailableSensor[] unavailable, int suppressed, int renamed, DataOrigin origin)
    {
        Sensors = sensors;
        Targets = targets;
        Unavailable = unavailable;
        SuppressedCount = suppressed;
        RenamedCount = renamed;
        DerivedOrigin = origin;
    }

    /// <summary>All published sensors in display order.</summary>
    public SensorDescriptor[] Sensors { get; }

    /// <summary>Per provider: local sensor index to index in <see cref="Sensors"/>, or -1 when suppressed.</summary>
    public int[][] Targets { get; }

    public UnavailableSensor[] Unavailable { get; }

    /// <summary>Sensors dropped because an earlier provider already delivers that role for that device.</summary>
    public int SuppressedCount { get; }

    /// <summary>Sensors whose id had to be changed to stay unique.</summary>
    public int RenamedCount { get; }

    /// <summary>Simulated if any published sensor is simulated, otherwise real.</summary>
    public DataOrigin DerivedOrigin { get; }

    public int PublishedCount(int provider)
    {
        var count = 0;
        foreach (var target in Targets[provider])
            if (target >= 0) count++;
        return count;
    }

    /// <param name="perProvider">Sensors of each provider, in provider (priority) order. Null entries are ignored.</param>
    /// <param name="reportedUnavailable">Unavailable entries of all providers.</param>
    public static SensorCatalog Build(
        IReadOnlyList<IReadOnlyList<SensorDescriptor?>> perProvider,
        IEnumerable<UnavailableSensor> reportedUnavailable)
    {
        var kept = new List<(SensorDescriptor Sensor, int Provider, int Local)>();
        var claimed = new HashSet<(SensorRole, HardwareKind, int)>();
        var claimedByCurrent = new List<(SensorRole, HardwareKind, int)>();
        var suppressed = 0;

        for (var p = 0; p < perProvider.Count; p++)
        {
            claimedByCurrent.Clear();
            var sensors = perProvider[p];
            for (var i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor is null) continue;
                if (sensor.Role != SensorRole.None)
                {
                    var slot = (sensor.Role, sensor.Hardware, sensor.HardwareIndex);
                    if (claimed.Contains(slot))
                    {
                        suppressed++;
                        continue;
                    }
                    claimedByCurrent.Add(slot);
                }
                kept.Add((sensor, p, i));
            }
            foreach (var slot in claimedByCurrent) claimed.Add(slot);
        }

        // Unique ids, decided in provider order so the earlier provider keeps the plain id.
        var ids = new List<string>(kept.Count);
        foreach (var item in kept) ids.Add(item.Sensor.Id ?? "");
        var renamed = SensorId.MakeUnique(ids);
        var descriptors = new SensorDescriptor[kept.Count];
        for (var i = 0; i < kept.Count; i++)
            descriptors[i] = ids[i] == kept[i].Sensor.Id ? kept[i].Sensor : kept[i].Sensor with { Id = ids[i] };

        var order = SensorOrdering.DisplayOrder(descriptors);
        var published = new SensorDescriptor[order.Length];
        var targets = new int[perProvider.Count][];
        for (var p = 0; p < targets.Length; p++)
        {
            targets[p] = new int[perProvider[p].Count];
            Array.Fill(targets[p], -1);
        }

        var origin = DataOrigin.Real;
        for (var position = 0; position < order.Length; position++)
        {
            var source = order[position];
            published[position] = descriptors[source];
            targets[kept[source].Provider][kept[source].Local] = position;
            if (descriptors[source].Origin == DataOrigin.Simulated) origin = DataOrigin.Simulated;
        }

        var unavailable = UnavailableSensors.Merge(reportedUnavailable, published);
        return new SensorCatalog(published, targets, unavailable, suppressed, renamed, origin);
    }
}
