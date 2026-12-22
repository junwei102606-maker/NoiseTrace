using System.Globalization;
using System.Management;
using Microsoft.Extensions.Logging;

namespace NoiseTrace.Hardware.Windows;

/// <param name="Model">Model name, null when unknown.</param>
/// <param name="Spins">Has turning platters; null when Windows does not know, as with many USB disks.</param>
/// <param name="Rpm">Turns per minute; null when unknown or without platters.</param>
internal readonly record struct DiskInfo(string? Model, bool? Spins, double? Rpm);

/// <summary>What Windows knows about the physical disks, by disk number. Uses inventory data; no disk is opened or woken.</summary>
internal static class DiskInventory
{
    /// <summary>Returns an empty map when WMI is unavailable or slow: the monitor works without it.</summary>
    public static Dictionary<int, DiskInfo> Read(ILogger logger)
    {
        // Two services answer, each in its own time.
        var kinds = Task.Run(() => Query<(int Number, (bool? Spins, double? Rpm) Kind)>(logger, @"\\.\root\Microsoft\Windows\Storage", "SELECT DeviceId, MediaType, SpindleSpeed FROM MSFT_PhysicalDisk", r =>
            r["DeviceId"] is string id && int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? (number, Kind(Convert.ToUInt32(r["MediaType"] ?? 0, CultureInfo.InvariantCulture), Convert.ToUInt32(r["SpindleSpeed"] ?? 0, CultureInfo.InvariantCulture))) : null));
        var models = Query<(int Number, string Model)>(logger, @"\\.\root\cimv2", "SELECT Index, Model FROM Win32_DiskDrive", r =>
            r["Index"] is uint index && r["Model"] is string model && !string.IsNullOrWhiteSpace(model) ? ((int)index, model.Trim()) : null);
        var result = kinds.GetAwaiter().GetResult().ToDictionary(k => k.Number, k => new DiskInfo(null, k.Kind.Spins, k.Kind.Rpm));
        foreach (var (number, model) in models) result[number] = result.GetValueOrDefault(number) with { Model = model };
        return result;
    }

    /// <summary>MediaType is 3 for hard disks, 4 for solid-state drives. SpindleSpeed is 0 or all ones where it is not reported.</summary>
    internal static (bool? Spins, double? Rpm) Kind(uint mediaType, uint spindleSpeed)
    {
        var rpm = spindleSpeed is > 1000 and < 20000 ? spindleSpeed : (double?)null;
        return mediaType switch { 3 => (true, rpm), 4 or 5 => (false, null), _ => (rpm is null ? null : true, rpm) };
    }

    private static List<T> Query<T>(ILogger logger, string scope, string query, Func<ManagementBaseObject, T?> read) where T : struct
    {
        var found = new Dictionary<string, T>();
        try
        {
            var options = new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(3), ReturnImmediately = true };
            using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query), options);
            using var results = searcher.Get();
            foreach (var result in results)
                using (result)
                    if (read(result) is { } value) found[value.ToString()!] = value;
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidCastException or FormatException or OverflowException)
        {
            logger.LogInformation(ex, "Disk inventory is not available ({Query}).", query);
        }
        return [.. found.Values];
    }
}