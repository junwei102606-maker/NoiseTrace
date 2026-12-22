using System.Globalization;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Hardware;

/// <summary>
/// Message codes carried in <see cref="UnavailableSensor.Detail"/> and <see cref="ProviderStatus.Detail"/>.
/// Those fields are plain strings in the Core model, but nothing user-facing is hard-coded in the hardware layer:
/// a detail is a localisation key, optionally followed by tab-separated arguments
/// (<c>"hardware.detail.poll_failed\tAccess is denied"</c>). Render one with <see cref="HardwareText.Detail"/>.
/// </summary>
public static class DetailCode
{
    /// <summary>Separates the key from its arguments, and the arguments from each other.</summary>
    public const char Separator = '\t';

    /// <summary>Every detail key starts with this prefix; anything else is treated as literal text.</summary>
    public const string KeyPrefix = "hardware.";

    /// <summary>Encodes a key and its arguments. Arguments are formatted with the invariant culture.</summary>
    public static string Create(string key, params object?[] args)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (args is null || args.Length == 0) return key;
        var parts = new string[args.Length + 1];
        parts[0] = key;
        for (var i = 0; i < args.Length; i++)
        {
            var text = args[i] switch
            {
                null => "",
                string s => s,
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                var other => other.ToString() ?? "",
            };
            parts[i + 1] = text.Replace(Separator, ' ').Replace('\r', ' ').Replace('\n', ' ');
        }
        return string.Join(Separator, parts);
    }

    /// <summary>
    /// Decodes a detail into displayable text: a key with arguments when it is a message code, a literal when it is
    /// free text (for example a message from a third-party provider), empty when there is no detail.
    /// </summary>
    public static LocalizedText Parse(string? detail)
    {
        if (string.IsNullOrEmpty(detail)) return new LocalizedText();
        if (!detail.StartsWith(KeyPrefix, StringComparison.Ordinal)) return LocalizedText.Literal(detail);
        var parts = detail.Split(Separator);
        if (parts.Length == 1) return new LocalizedText(parts[0]);
        var args = new object?[parts.Length - 1];
        // A leading '@' would make the localizer look the argument up as a key; arguments here are always data.
        for (var i = 1; i < parts.Length; i++) args[i - 1] = parts[i].StartsWith('@') ? " " + parts[i] : parts[i];
        return new LocalizedText(parts[0], args);
    }

    /// <summary>The key part of a detail, or null when the detail is not a message code.</summary>
    public static string? KeyOf(string? detail)
    {
        if (string.IsNullOrEmpty(detail) || !detail.StartsWith(KeyPrefix, StringComparison.Ordinal)) return null;
        var end = detail.IndexOf(Separator);
        return end < 0 ? detail : detail[..end];
    }
}

/// <summary>
/// Localisation keys for everything the hardware layer can tell the user. The texts live in
/// <c>Strings/hardware.*.json</c> (this assembly) and <c>Strings/hardware.windows.*.json</c> (the Windows assembly);
/// register both assemblies with <c>JsonLocalizer.RegisterAssembly</c>.
/// </summary>
public static class HardwareText
{
    /// <summary>Detail: discovery of a provider threw. Argument 0: error message.</summary>
    public const string InitializeFailed = "hardware.detail.initialize_failed";
    /// <summary>Detail: discovery of a provider did not finish in time. Argument 0: timeout in seconds.</summary>
    public const string InitializeTimedOut = "hardware.detail.initialize_timeout";
    /// <summary>Detail: the last poll of a provider threw. Argument 0: error message.</summary>
    public const string PollFailed = "hardware.detail.poll_failed";
    /// <summary>Detail: the last poll of a provider did not return in time. Argument 0: timeout in milliseconds.</summary>
    public const string PollTimedOut = "hardware.detail.poll_timeout";
    /// <summary>Detail: a provider reported no status object.</summary>
    public const string NoStatus = "hardware.detail.no_status";

    /// <summary>Name of a hardware group, e.g. "Graphics card".</summary>
    public static LocalizedText Hardware(HardwareKind kind) => new("hardware.kind." + kind);

    /// <summary>Name of a kind of measurement, e.g. "Temperature".</summary>
    public static LocalizedText Kind(SensorKind kind) => new("hardware.sensorkind." + kind);

    /// <summary>Name of a well-known reading, e.g. "GPU hot spot temperature".</summary>
    public static LocalizedText Role(SensorRole role) => new("hardware.role." + role);

    /// <summary>Short label for why a reading is missing, e.g. "Needs administrator rights".</summary>
    public static LocalizedText Reason(UnavailableReason reason) => new("hardware.reason." + reason);

    /// <summary>One-sentence explanation of a reason, suitable for a tooltip or the sensor coverage panel.</summary>
    public static LocalizedText ReasonHint(UnavailableReason reason) => new("hardware.reason." + reason + ".hint");

    /// <summary>Text for <see cref="UnavailableSensor.Detail"/> or <see cref="ProviderStatus.Detail"/>.</summary>
    public static LocalizedText Detail(string? detail) => DetailCode.Parse(detail);

    /// <summary>
    /// Display name of a sensor: a localisable key when <see cref="SensorDescriptor.Name"/> is one of the names in
    /// <see cref="SensorNames"/>, otherwise the provider's own name as a literal.
    /// </summary>
    public static LocalizedText SensorName(SensorDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return SensorNames.TryGetKey(descriptor.Name, out var key) ? new LocalizedText(key) : LocalizedText.Literal(descriptor.Name);
    }

    /// <summary>All keys that must exist in every language (used by the string-table tests).</summary>
    public static IEnumerable<string> RequiredKeys()
    {
        foreach (var value in Enum.GetValues<HardwareKind>()) yield return Hardware(value).Key;
        foreach (var value in Enum.GetValues<SensorKind>()) yield return Kind(value).Key;
        foreach (var value in Enum.GetValues<SensorRole>()) yield return Role(value).Key;
        foreach (var value in Enum.GetValues<UnavailableReason>())
        {
            yield return Reason(value).Key;
            yield return ReasonHint(value).Key;
        }
        yield return InitializeFailed;
        yield return InitializeTimedOut;
        yield return PollFailed;
        yield return PollTimedOut;
        yield return NoStatus;
        foreach (var key in SensorNames.Keys) yield return key;
    }
}

/// <summary>
/// Fixed English sensor names used by NoiseTrace's own providers, with their localisation keys. Providers put the
/// English name into <see cref="SensorDescriptor.Name"/> (recordings stay language-neutral); the UI translates it
/// with <see cref="HardwareText.SensorName"/>. Device-specific text (model, drive letters, zone names) belongs in
/// <see cref="SensorDescriptor.HardwareName"/>, never in the sensor name.
/// </summary>
public static class SensorNames
{
    /// <summary>Busy fraction of a device.</summary>
    public const string Load = "Load";
    /// <summary>Delivered CPU frequency averaged over all cores.</summary>
    public const string EffectiveClock = "Effective clock";
    /// <summary>Power of the whole CPU package.</summary>
    public const string PackagePower = "Package power";
    /// <summary>Power of the CPU cores only.</summary>
    public const string CorePower = "Core power";
    /// <summary>Power of the integrated graphics part of a CPU package.</summary>
    public const string IntegratedGraphicsPower = "Integrated graphics power";
    /// <summary>Power of the memory attached to a CPU package.</summary>
    public const string MemoryPower = "Memory power";
    /// <summary>Power of the whole platform as metered by the firmware.</summary>
    public const string PlatformPower = "Platform power";
    /// <summary>Power on a metering channel that has no better name.</summary>
    public const string Power = "Power";
    /// <summary>Utilisation of the busiest engine of a graphics adapter.</summary>
    public const string Utilisation = "Utilisation";
    /// <summary>Dedicated video memory in use.</summary>
    public const string DedicatedMemoryUsed = "Dedicated memory used";
    /// <summary>Fraction of time a disk was busy.</summary>
    public const string Activity = "Activity";
    /// <summary>Bytes read and written per second.</summary>
    public const string Throughput = "Throughput";
    /// <summary>Temperature of a firmware-defined zone.</summary>
    public const string Temperature = "Temperature";
    /// <summary>Whether the machine runs on external power.</summary>
    public const string AcPower = "AC power";
    /// <summary>Battery state of charge.</summary>
    public const string ChargeLevel = "Charge level";
    /// <summary>Battery charge (+) or discharge (-) rate.</summary>
    public const string ChargeRate = "Charge rate";
    /// <summary>Physical memory in use.</summary>
    public const string MemoryLoad = "Memory load";
    /// <summary>Frames presented per second.</summary>
    public const string FrameRate = "Frame rate";

    private static readonly Dictionary<string, string> KeyByName = new(StringComparer.Ordinal)
    {
        [Load] = "hardware.name.load",
        [EffectiveClock] = "hardware.name.effective_clock",
        [PackagePower] = "hardware.name.package_power",
        [CorePower] = "hardware.name.core_power",
        [IntegratedGraphicsPower] = "hardware.name.integrated_graphics_power",
        [MemoryPower] = "hardware.name.memory_power",
        [PlatformPower] = "hardware.name.platform_power",
        [Power] = "hardware.name.power",
        [Utilisation] = "hardware.name.utilisation",
        [DedicatedMemoryUsed] = "hardware.name.dedicated_memory_used",
        [Activity] = "hardware.name.activity",
        [Throughput] = "hardware.name.throughput",
        [Temperature] = "hardware.name.temperature",
        [AcPower] = "hardware.name.ac_power",
        [ChargeLevel] = "hardware.name.charge_level",
        [ChargeRate] = "hardware.name.charge_rate",
        [MemoryLoad] = "hardware.name.memory_load",
        [FrameRate] = "hardware.name.frame_rate",
    };

    /// <summary>Localisation keys of all names.</summary>
    public static IReadOnlyCollection<string> Keys => KeyByName.Values;

    /// <summary>Looks up the localisation key of a sensor name.</summary>
    public static bool TryGetKey(string? name, out string key)
    {
        if (name is not null && KeyByName.TryGetValue(name, out var found))
        {
            key = found;
            return true;
        }
        key = "";
        return false;
    }
}
