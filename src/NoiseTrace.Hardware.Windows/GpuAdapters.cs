using System.Globalization;
using NoiseTrace.Hardware.Windows.Interop;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Windows;

/// <summary>A physical graphics adapter as reported by DXGI.</summary>
/// <param name="Name">Model name, e.g. "NVIDIA GeForce RTX 4070".</param>
/// <param name="VendorId">PCI vendor id (0x10DE NVIDIA, 0x1002 AMD, 0x8086 Intel).</param>
/// <param name="DeviceId">PCI device id.</param>
/// <param name="SubsystemId">PCI subsystem id.</param>
/// <param name="Luid">Adapter LUID, used by the performance counters. Changes on every boot.</param>
/// <param name="DedicatedMemoryBytes">Dedicated video memory.</param>
internal sealed record GpuAdapter(string Name, uint VendorId, uint DeviceId, uint SubsystemId, long Luid, ulong DedicatedMemoryBytes)
{
    public const uint VendorNvidia = 0x10DE;
    public const uint VendorMicrosoft = 0x1414;
}

/// <summary>
/// Enumerates graphics adapters in one fixed order that every provider uses as <c>HardwareIndex</c>, so that
/// "GPU 0" is the same device no matter who measured it.
/// </summary>
internal static class GpuAdapters
{
    private static readonly Guid FactoryIid = new("770aae78-f26f-4dba-a829-253c83d1b387");

    /// <summary>
    /// Hardware adapters, most dedicated memory first. DXGI's own order follows the display connection and can change
    /// when a monitor is plugged elsewhere; this one depends only on the hardware. Returns an empty list on failure.
    /// </summary>
    public static unsafe IReadOnlyList<GpuAdapter> Enumerate()
    {
        var list = new List<GpuAdapter>();
        if (CreateDXGIFactory1(in FactoryIid, out var factory) < 0 || factory == 0) return list;
        try
        {
            // IDXGIFactory1::EnumAdapters1 is slot 12, IDXGIAdapter1::GetDesc1 slot 10 of the respective v-tables.
            var enumAdapters = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)factory)[12];
            for (uint i = 0; i < 32; i++)
            {
                nint adapter = 0;
                if (enumAdapters(factory, i, &adapter) < 0 || adapter == 0) break;
                try
                {
                    DXGI_ADAPTER_DESC1 desc = default;
                    var getDesc = (delegate* unmanaged[Stdcall]<nint, DXGI_ADAPTER_DESC1*, int>)(*(void***)adapter)[10];
                    if (getDesc(adapter, &desc) < 0) continue;
                    if ((desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0 || desc.VendorId == GpuAdapter.VendorMicrosoft) continue;
                    if (IsIndirectDisplay(desc.AdapterLuidLow, desc.AdapterLuidHigh)) continue;
                    var luid = ((long)desc.AdapterLuidHigh << 32) | desc.AdapterLuidLow;
                    list.Add(new GpuAdapter(
                        new string(desc.Description).Trim(), desc.VendorId, desc.DeviceId, desc.SubSysId, luid, desc.DedicatedVideoMemory));
                }
                finally
                {
                    System.Runtime.InteropServices.Marshal.Release(adapter);
                }
            }
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.Release(factory);
        }
        return Order(list);
    }

    /// <summary>
    /// Virtual displays (remote desktop tools, Android emulators) appear in DXGI as a second adapter with the name and
    /// PCI identity of the real card. The kernel interface tells them apart.
    /// </summary>
    private static unsafe bool IsIndirectDisplay(uint luidLow, int luidHigh)
    {
        var open = new D3DKMT_OPENADAPTERFROMLUID { LuidLow = luidLow, LuidHigh = luidHigh };
        if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return false;
        uint type = 0;
        var query = new D3DKMT_QUERYADAPTERINFO
        {
            Adapter = open.Adapter,
            Type = KMTQAITYPE_ADAPTERTYPE,
            PrivateDriverData = (nint)(&type),
            PrivateDriverDataSize = sizeof(uint),
        };
        var status = D3DKMTQueryAdapterInfo(in query);
        _ = D3DKMTCloseAdapter(in open.Adapter);
        return status == 0 && (type & ADAPTERTYPE_INDIRECT_DISPLAY) != 0;
    }

    /// <summary>The fixed order: dedicated memory descending, then PCI identity, then LUID.</summary>
    public static IReadOnlyList<GpuAdapter> Order(IEnumerable<GpuAdapter> adapters) =>
        [.. adapters.OrderByDescending(a => a.DedicatedMemoryBytes)
            .ThenBy(a => a.VendorId).ThenBy(a => a.DeviceId).ThenBy(a => a.SubsystemId).ThenBy(a => a.Luid)];

    /// <summary>
    /// Finds the adapter a vendor interface is talking about: by PCI identity when known, otherwise by name.
    /// <paramref name="taken"/> holds the indices already assigned, so two identical cards get different indices.
    /// Returns -1 when nothing matches.
    /// </summary>
    public static int Match(IReadOnlyList<GpuAdapter> adapters, ISet<int> taken, (uint Vendor, uint Device, uint Subsystem)? pci, string? name)
    {
        if (pci is { } id)
        {
            for (var i = 0; i < adapters.Count; i++)
            {
                var a = adapters[i];
                if (!taken.Contains(i) && a.VendorId == id.Vendor && a.DeviceId == id.Device
                    && (id.Subsystem == 0 || a.SubsystemId == id.Subsystem))
                    return i;
            }
        }

        var wanted = SensorId.Slug(name);
        if (wanted.Length == 0) return -1;
        for (var i = 0; i < adapters.Count; i++)
        {
            if (taken.Contains(i)) continue;
            var have = SensorId.Slug(adapters[i].Name);
            if (have == wanted || have.EndsWith("-" + wanted, StringComparison.Ordinal) || wanted.EndsWith("-" + have, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// Reads vendor, device and subsystem out of a PnP identifier such as
    /// <c>PCI\VEN_10DE&amp;DEV_2D04&amp;SUBSYS_15307377&amp;REV_A1\...</c>. Null when it has no such fields.
    /// </summary>
    public static (uint Vendor, uint Device, uint Subsystem)? ParsePnpId(string? id)
    {
        if (id is null || !TryHex(id, "VEN_", 4, out var vendor) || !TryHex(id, "DEV_", 4, out var device)) return null;
        TryHex(id, "SUBSYS_", 8, out var subsystem);
        return (vendor, device, subsystem);
    }

    private static bool TryHex(string text, string marker, int digits, out uint value)
    {
        value = 0;
        var at = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0 || at + marker.Length + digits > text.Length) return false;
        return uint.TryParse(text.AsSpan(at + marker.Length, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }
}
