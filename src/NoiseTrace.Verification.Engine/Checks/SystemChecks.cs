using System.Runtime.InteropServices;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.Verification.Engine;

/// <summary>Reads the description of the PC that goes with every run. No names of people or PCs, no serial numbers, no addresses.</summary>
internal static class SystemFactsReader
{
    /// <summary>First build of Windows 11, which still calls itself version 10.</summary>
    private const int Windows11Build = 22000;

    public static SystemFacts Read(IVerificationHost host)
    {
        var machine = host.Hardware.Machine;
        return new SystemFacts
        {
            OsVersion = OsVersion(),
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            Runtime = RuntimeInformation.FrameworkDescription,
            CpuName = machine.CpuName,
            GpuNames = machine.GpuNames,
            LogicalProcessors = Environment.ProcessorCount,
            MemoryMegabytes = machine.TotalMemoryMegabytes,
            HasBattery = machine.HasBattery,
            IsVirtualMachine = machine.IsVirtualMachine,
            IsElevated = host.Hardware.IsElevated,
            IsPortable = AppPaths.Resolve().IsPortable,
            Microphones = [.. host.AudioDevices.GetDevices().Where(Microphones.IsMicrophone).Select(Describe)],
            Sensors = Sensors(host.Hardware),
        };
    }

    public static string OsVersion()
    {
        var version = Environment.OSVersion.Version;
        return $"Windows {(version.Build >= Windows11Build ? "11" : version.Major)} {version.Build}";
    }

    public static MicrophoneFacts Describe(AudioDeviceInfo d) => new()
    {
        Name = d.Name, FormFactor = d.FormFactor, IsDefault = d.IsDefault, IsActive = d.IsActive, MixFormat = d.MixFormat?.ToString(),
        SampleRates = d.SupportedSampleRates, Raw = d.SupportsRawMode, Effects = d.SystemEffectsEnabled, Origin = d.Origin,
    };

    public static IReadOnlyList<SensorFacts> Sensors(IHardwareMonitor hardware) =>
    [
        .. hardware.Sensors.GroupBy(s => (s.Role, s.Hardware, s.Provider)).Select(g => new SensorFacts(g.Key.Role, g.Key.Hardware, g.Count(), g.Key.Provider, null)),
        .. hardware.Unavailable.Select(u => (u.Role, u.Hardware, u.Reason)).Distinct().Select(u => new SensorFacts(u.Role, u.Hardware, 0, null, u.Reason)),
    ];
}

internal sealed class WindowsCheck(CheckInfo info) : EngineCheck(info)
{
    /// <summary>Windows 10 1809: the oldest one .NET 10 supports, and what the installer asks for.</summary>
    private const int OldestBuild = 17763;

    public override Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var version = Environment.OSVersion.Version;
        var name = SystemFactsReader.OsVersion();
        var elevated = context.Host.Hardware.IsElevated;
        context.Update(r => r with { System = r.System with { OsVersion = name, Architecture = RuntimeInformation.OSArchitecture.ToString(), Runtime = RuntimeInformation.FrameworkDescription, IsElevated = elevated } });
        var verdict = new Verdict();
        if (version.Build < OldestBuild) verdict.Failed(Say("old", name), Why("oldWindows"), Do("updateWindows"));
        // NoiseTrace is an x64 program. On an ARM PC Windows translates it: that works, but nobody has measured the sensors there.
        if (RuntimeInformation.OSArchitecture != RuntimeInformation.ProcessArchitecture) verdict.Attention(Say("translated"), Why("translated"));
        return Task.FromResult(context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", name)), new Measured().Add("windows_build", version.Build), verdict.Causes, verdict.Advice,
            new Dictionary<string, string>
            {
                ["os_architecture"] = RuntimeInformation.OSArchitecture.ToString(), ["process_architecture"] = RuntimeInformation.ProcessArchitecture.ToString(),
                ["administrator"] = elevated ? "yes" : "no",
            }));
    }
}

internal sealed class HardwareCheck(CheckInfo info) : EngineCheck(info)
{
    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var hardware = context.Host.Hardware;
        await hardware.InitializeAsync(cancellationToken).ConfigureAwait(false);
        var m = hardware.Machine;
        context.Update(r => r with { System = r.System with { CpuName = m.CpuName, GpuNames = m.GpuNames, MemoryMegabytes = m.TotalMemoryMegabytes, HasBattery = m.HasBattery, IsVirtualMachine = m.IsVirtualMachine } });

        var missing = new List<LocalizedText>();
        if (m.CpuName is null) missing.Add(new("verify.part.processor"));
        if (m.GpuNames.Count == 0) missing.Add(new("verify.part.graphics"));
        if (m.TotalMemoryMegabytes is null) missing.Add(new("verify.part.memory"));

        var verdict = new Verdict();
        // The names only label reports, so nothing fails without them. All three missing means that Windows was not asked successfully at all.
        if (missing.Count == 3) verdict.Failed(Say("nothing"), Why("windowsSilent"), Do("restart"));
        else if (missing.Count > 0) verdict.Attention(Say("missing", missing[0]), Why("windowsSilent"));
        if (m.IsVirtualMachine) verdict.Attention(Say("virtual"), Why("virtualMachine"), Do("realPc"));
        // The names themselves are not in the sentence: they belong to the facts of the run, which the user can leave out of a package.
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok")),
            new Measured().Add("logical_processors", Environment.ProcessorCount).Add("graphics_cards", m.GpuNames.Count).Add("memory_total", m.TotalMemoryMegabytes / 1024.0, "GB"),
            verdict.Causes, verdict.Advice, new Dictionary<string, string> { ["battery"] = m.HasBattery ? "yes" : "no" });
    }
}
