using System.Text.RegularExpressions;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.VerifyTool;

/// <summary>What kinds of devices are told apart. Ids go into the tables, texts are <c>tool.class.{id}</c>.</summary>
internal static class DeviceClasses
{
    public const string Processor = "processor", Graphics = "graphics", GraphicsModel = "graphics_model", Windows = "windows", Microphone = "microphone", MicrophoneFormat = "microphone_format",
        Phone = "phone", Android = "android", Readings = "readings";

    /// <summary>Value for "the package does not say".</summary>
    public const string NotStated = "not-stated";

    private static readonly CheckGroup[] Sound = [CheckGroup.Audio, CheckGroup.SoundChain, CheckGroup.Noise], PhoneOnly = [CheckGroup.Phone], WithReadings = [CheckGroup.Sensors, CheckGroup.Noise];

    /// <summary>The checks for which the class can make a difference; empty stands for all.</summary>
    public static IReadOnlyList<(string Id, IReadOnlyList<CheckGroup> Groups)> All { get; } =
    [
        (Processor, []), (Graphics, []), (GraphicsModel, []), (Windows, []), (Microphone, Sound), (MicrophoneFormat, Sound), (Phone, PhoneOnly), (Android, PhoneOnly), (Readings, WithReadings),
    ];

    /// <summary>What a run belongs to. A PC with two graphics cards belongs to both.</summary>
    public static IEnumerable<string> Of(string dimension, VerificationRun run)
    {
        var s = run.System;
        return dimension switch
        {
            Processor => [Devices.ProcessorMaker(s.CpuName)],
            Graphics => s.GpuNames.Count == 0 ? [NotStated] : s.GpuNames.Select(Devices.GraphicsMaker).Distinct(),
            GraphicsModel => s.GpuNames.Count == 0 ? [NotStated] : s.GpuNames.Select(Devices.Name).Distinct(StringComparer.OrdinalIgnoreCase),
            Windows => [s.OsVersion.Length > 0 ? Words.Line(s.OsVersion, 60) : NotStated],
            Microphone => [Devices.MicrophoneKind(run)],
            MicrophoneFormat => [Devices.MicrophoneFormat(run)],
            Phone => Devices.Phone(run) is { } phone ? [phone] : [],
            Android => Devices.Fact(run, CheckGroup.Phone, "phone_android") is { } android ? ["Android " + android] : [],
            Readings => Devices.ReadingsOf(s) is { } readings ? [readings] : [],
            _ => [],
        };
    }
}

/// <summary>Sorts devices by what packages say about them.</summary>
internal static partial class Devices
{
    /// <summary>
    /// There is no number that belongs to a PC, on purpose. Packages with the same processor, graphics cards, memory and build are therefore taken for the same
    /// device. Windows and microphones are not part of it, because both change while the PC stays the same.
    /// </summary>
    public static string Key(SystemFacts s)
    {
        var graphics = s.GpuNames.Count > 0 ? string.Join(" + ", s.GpuNames.Take(8).Select(Name).Order(StringComparer.OrdinalIgnoreCase)) : "?";
        return string.Join(" | ", s.CpuName is null ? "?" : Name(s.CpuName), graphics, $"{s.LogicalProcessors} T", s.MemoryMegabytes is { } memory ? $"{memory / 1024} GB" : "?", s.Architecture.Length > 0 ? Words.Line(s.Architecture, 12) : "?",
            s.IsVirtualMachine ? "VM" : s.HasBattery ? "battery" : "desktop");
    }

    /// <summary>Without names, different PCs of the same size look the same.</summary>
    public static bool HasNames(SystemFacts s) => s.CpuName is not null || s.GpuNames.Count > 0;

    /// <summary>"Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz" and "Intel Core i5-9400F" are the same model.</summary>
    public static string Name(string name) => Words.Line(Spaces().Replace(Marks().Replace(name, " "), " ").Trim(), 80) is { Length: > 0 } clean ? clean : DeviceClasses.NotStated;

    public static string ProcessorMaker(string? name) => name is null ? DeviceClasses.NotStated : IntelProcessor().IsMatch(name) ? "Intel" : AmdProcessor().IsMatch(name) ? "AMD" : Qualcomm().IsMatch(name) ? "Qualcomm" : "other";

    public static string GraphicsMaker(string name) => Nvidia().IsMatch(name) ? "NVIDIA" : AmdGraphics().IsMatch(name) ? "AMD" : IntelGraphics().IsMatch(name) ? "Intel" : Qualcomm().IsMatch(name) ? "Qualcomm" : "other";

    /// <summary>The input that was really used, as the checks say it, otherwise the default one of Windows.</summary>
    public static string MicrophoneKind(VerificationRun run) => Fact(run, CheckGroup.Audio, "form_factor") ?? (Used(run) is { } m ? Words.Line(m.FormFactor ?? "Unknown", 40) : Listed(run));

    public static string MicrophoneFormat(VerificationRun run) => Fact(run, CheckGroup.Audio, "format") ?? (Used(run) is { MixFormat: { } format } ? Words.Line(format, 60) : Used(run) is null ? Listed(run) : DeviceClasses.NotStated);

    public const string NoMicrophone = "none";

    private static MicrophoneFacts? Used(VerificationRun run) => run.System.Microphones.FirstOrDefault(m => m is { IsActive: true, IsDefault: true }) ?? run.System.Microphones.FirstOrDefault(m => m.IsActive);

    /// <summary>"None" only when somebody looked. A cancelled run says nothing about it.</summary>
    private static string Listed(VerificationRun run) => run.System.Microphones.Count > 0 || run.Checks.Any(c => c.Id == "audio.devices" && c.Outcome is not CheckOutcome.NotRun) ? NoMicrophone : DeviceClasses.NotStated;

    /// <summary>The model goes into a package only when the user allows names of devices; the maker says at least something.</summary>
    public static string? Phone(VerificationRun run) =>
        Fact(run, CheckGroup.Phone, "phone_model") ?? Fact(run, CheckGroup.Phone, "phone_maker") ?? (run.Checks.Any(c => c.Group == CheckGroup.Phone && c.Outcome is not (CheckOutcome.NotRun or CheckOutcome.NotConnected)) ? DeviceClasses.NotStated : null);

    public static string? Fact(VerificationRun run, CheckGroup group, string key) =>
        run.Checks.Where(c => c.Group == group).Select(c => c.Facts.GetValueOrDefault(key)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) is { } value ? Words.Line(value, 60) : null;

    /// <summary>How much can be read, in four steps that decide what a diagnosis can say. Null when the package has no list.</summary>
    public static string? ReadingsOf(SystemFacts s)
    {
        if (s.Sensors.Count == 0) return null;
        bool Has(params ReadOnlySpan<SensorRole> roles)
        {
            foreach (var x in s.Sensors)
                if (x is { Missing: null, Count: > 0 } && roles.Contains(x.Role)) return true;
            return false;
        }
        return Has(SensorRole.CpuFanRpm, SensorRole.GpuFanRpm, SensorRole.CaseFanRpm, SensorRole.PumpRpm) ? "fans"
            : Has(SensorRole.CpuTemperature, SensorRole.CpuPower, SensorRole.GpuTemperature, SensorRole.GpuPower, SensorRole.GpuFanPercent, SensorRole.MotherboardTemperature) ? "temperature"
            : Has(SensorRole.CpuLoad, SensorRole.GpuLoad, SensorRole.MemoryLoad, SensorRole.DiskActivity) ? "load" : "nothing";
    }

    [GeneratedRegex(@"\((?:R|TM|C)\)|[®™©]|\bCPU\b|@\s*[\d.]+\s*GHz|\b\d+-Core Processor\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\b(?:Intel|Xeon|Pentium|Celeron)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelProcessor();

    [GeneratedRegex(@"\b(?:AMD|Ryzen|Athlon|EPYC|Threadripper)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AmdProcessor();

    [GeneratedRegex(@"\b(?:Qualcomm|Snapdragon|Adreno|Oryon)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Qualcomm();

    [GeneratedRegex(@"\b(?:NVIDIA|GeForce|Quadro|RTX|GTX)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Nvidia();

    [GeneratedRegex(@"\b(?:AMD|ATI|Radeon)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AmdGraphics();

    [GeneratedRegex(@"\b(?:Intel|Iris|UHD Graphics)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelGraphics();
}
