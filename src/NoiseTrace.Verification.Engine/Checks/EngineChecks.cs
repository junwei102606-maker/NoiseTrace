using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting;

namespace NoiseTrace.Verification.Engine;

/// <summary>Lengths of the measurements in seconds of the host's clock. Tests shorten them.</summary>
public sealed record EngineCheckOptions
{
    /// <summary>Twenty seconds: enough for the statistics of level and frequency range, for signs of noise suppression, and for a first look at lost sound.</summary>
    public double CaptureSeconds { get; init; } = 20;
    /// <summary>How long a microphone gets until its first sound. The driver itself is given up after eight seconds.</summary>
    public double OpenSeconds { get; init; } = 9;
    public double RefreshSeconds { get; init; } = 12;
    public double RateSeconds { get; init; } = 1.5;
    public double SwitchSeconds { get; init; } = 2;
    /// <summary>Longest time a prompt waits for somebody who may have gone away.</summary>
    public double PromptSeconds { get; init; } = 300;
    /// <summary>How long a step of the user counts, at most 20 s.</summary>
    public double StepSeconds { get; init; } = 20;
    /// <summary>Each of the three short stretches of arithmetic for measuring how late readings are.</summary>
    public double WorkSeconds { get; init; } = 2.5;
    /// <summary>Length of the recording when a check that needs one was chosen alone.</summary>
    public double OwnRecordingSeconds { get; init; } = 60;
    /// <summary>Real seconds.</summary>
    public double StandInSeconds { get; init; } = 3;
    /// <summary>Real seconds.</summary>
    public double SpeedSeconds { get; init; } = 2;
    public int StoredSeconds { get; init; } = 8;
    public int OpenCloseCycles { get; init; } = 12;
    public int DiskMegabytes { get; init; } = 64;
    /// <summary>How far the analysis may be behind the sound.</summary>
    public double MaxDelaySeconds { get; init; } = 1.5;
}

/// <summary>What the checks need besides the host.</summary>
internal sealed record EngineServices(ReportExporter Exporter, ISessionAnalyzer? Analyzer, ILocalizer Localizer, Func<bool>? IsMinimized)
{
    /// <summary>How a temporary recording is called while it is in the library of the user.</summary>
    public string SessionName => Localizer.Get("verify.session.name");
}

/// <summary>The checks of the PC, the microphone, the sensors, speed and storage.</summary>
/// <remarks>
/// <code>
/// id                      group        modes       seconds  needs             answered by
/// system.windows          System       quick full        1
/// system.hardware         System       quick full        3
/// sensors.list            Sensors      quick full        2
/// sensors.refresh         Sensors      quick full       13
/// audio.devices           Audio        quick full        1
/// audio.capture           Audio        quick full       22  microphone        its own short recording, which nobody keeps
/// audio.quality           Audio        quick full        1  microphone        the short recording
/// audio.buffer            Audio        quick full        1  microphone        the short recording
/// signal.spectrum         Signal       quick full        2
/// performance.basic       Performance  quick full        3
/// storage.session         Storage      quick full        3                    a computed recording
/// audio.samplerates       Audio        full             15  microphone, user
/// audio.continuous        Audio        full        600 + 5  microphone        the long recording, with the steps of all checks below that are planned
/// audio.clock             Audio        full              1  microphone        the long recording
/// audio.sync              Audio        full              1  microphone        the long recording
/// load.change             Sensors      full              1  user              the long recording; without a microphone the readings alone
/// performance.load        Performance  full              1                    the long recording; without a microphone the readings alone
/// performance.background  Performance  full              1  microphone, user  the long recording
/// sensors.failure         Sensors      full              5                    the long recording, or a stand-in marked as simulated
/// storage.replay          Storage      full              4                    the long recording, or a computed one
/// storage.disk            Storage      full              3                    the long recording, or a computed one
/// storage.exports         Storage      full             12                    the long recording, or a computed one
/// audio.switch            Audio        full             15  microphone, user
/// audio.unplug            Audio        full             15  microphone, user
/// performance.memory      Performance  full             15  microphone
/// </code>
/// The order is the order in which they run: first what needs nobody, then what needs the user, and the long recording before everything that uses it.
/// </remarks>
public static class EngineChecks
{
    /// <param name="exporter">For reports and exported files.</param>
    /// <param name="analyzer">Analyses the stored recordings; null leaves that part out.</param>
    /// <param name="localizer">Language of the reports and of the name of temporary recordings.</param>
    /// <param name="isMinimized">
    /// Whether the main window is minimised, asked from any thread. Null when nobody can say; the user is asked then.
    /// </param>
    /// <param name="options">Lengths; null = the normal ones.</param>
    public static IReadOnlyList<ICheck> Create(ReportExporter exporter, ISessionAnalyzer? analyzer, ILocalizer localizer, Func<bool>? isMinimized = null, EngineCheckOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        ArgumentNullException.ThrowIfNull(localizer);
        var o = options ?? new EngineCheckOptions();
        var s = new EngineServices(exporter, analyzer, localizer, isMinimized);
        const CheckNeeds nothing = CheckNeeds.Nothing, microphone = CheckNeeds.Microphone, user = CheckNeeds.User;
        return
        [
            new WindowsCheck(Quick("system.windows", CheckGroup.System, 1)),
            new HardwareCheck(Quick("system.hardware", CheckGroup.System, 3)),
            new SensorListCheck(Quick("sensors.list", CheckGroup.Sensors, 2)),
            new SensorRefreshCheck(Quick("sensors.refresh", CheckGroup.Sensors, o.RefreshSeconds + 1), o),
            new AudioDevicesCheck(Quick("audio.devices", CheckGroup.Audio, 1)),
            new CaptureCheck(Quick("audio.capture", CheckGroup.Audio, o.CaptureSeconds + 2, microphone), o),
            new QualityCheck(Quick("audio.quality", CheckGroup.Audio, 1, microphone), o),
            new BufferCheck(Quick("audio.buffer", CheckGroup.Audio, 1, microphone), o),
            new SpectrumCheck(Quick("signal.spectrum", CheckGroup.Signal, 2)),
            new BasicPerformanceCheck(Quick("performance.basic", CheckGroup.Performance, o.SpeedSeconds + 1), o),
            new SessionStorageCheck(Quick("storage.session", CheckGroup.Storage, 3), o, s),
            new SampleRatesCheck(Full("audio.samplerates", CheckGroup.Audio, 15, microphone | user), o),
            new ContinuousCheck(Full("audio.continuous", CheckGroup.Audio, 605, microphone), o, s),
            new ClockCheck(Full("audio.clock", CheckGroup.Audio, 1, microphone), o, s),
            new SyncCheck(Full("audio.sync", CheckGroup.Audio, 1, microphone), o, s),
            new LoadChangeCheck(Full("load.change", CheckGroup.Sensors, 1, user), o, s),
            new LoadCheck(Full("performance.load", CheckGroup.Performance, 1, nothing), o, s),
            new BackgroundCheck(Full("performance.background", CheckGroup.Performance, 1, microphone | user), o, s),
            new SensorFailureCheck(Full("sensors.failure", CheckGroup.Sensors, o.StandInSeconds + 2, nothing), o),
            new ReplayCheck(Full("storage.replay", CheckGroup.Storage, 4, nothing), o, s),
            new DiskCheck(Full("storage.disk", CheckGroup.Storage, 3, nothing), o, s),
            new ExportsCheck(Full("storage.exports", CheckGroup.Storage, 12, nothing), o, s),
            new SwitchCheck(Full("audio.switch", CheckGroup.Audio, 15, microphone | user), o),
            new UnplugCheck(Full("audio.unplug", CheckGroup.Audio, 15, microphone | user), o),
            new MemoryCheck(Full("performance.memory", CheckGroup.Performance, 15, microphone), o),
        ];
    }

    private static CheckInfo Quick(string id, CheckGroup group, double seconds, CheckNeeds needs = CheckNeeds.Nothing) =>
        new() { Id = id, Group = group, ExpectedSeconds = seconds, Needs = needs, Modes = [VerificationMode.Quick, VerificationMode.Full] };

    private static CheckInfo Full(string id, CheckGroup group, double seconds, CheckNeeds needs) =>
        new() { Id = id, Group = group, ExpectedSeconds = seconds, Needs = needs, Modes = [VerificationMode.Full] };
}
