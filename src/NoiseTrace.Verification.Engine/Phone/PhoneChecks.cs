using NoiseTrace.Core.Localization;
using NoiseTrace.Probe;

namespace NoiseTrace.Verification.Engine;

/// <summary>Lengths of the measurements with the phone, in seconds of the host's clock. Tests shorten them.</summary>
public sealed record PhoneCheckOptions
{
    /// <summary>Finding the phone, installing the app and scanning the code takes a while. Afterwards somebody has gone away.</summary>
    public double ConnectSeconds { get; init; } = 600;
    /// <summary>Longest time any other prompt waits.</summary>
    public double PromptSeconds { get; init; } = 180;
    /// <summary>How long the checks wait for a phone that has vanished. The app tries every two seconds.</summary>
    public double ReturnSeconds { get; init; } = 25;
    public double MicrophoneSeconds { get; init; } = 12;
    public double NetworkSeconds { get; init; } = 12;
    /// <summary>Twenty seconds of sound; over in a second on a good Wi-Fi.</summary>
    public int TestBytes { get; init; } = 4 << 20;
    public double TestSeconds { get; init; } = 8;
    /// <summary>
    /// A little more than a minute: the difference between the clocks of phone and PC is only known after three quarters of a minute, and the course of
    /// the sample clock over one.
    /// </summary>
    public double ContinuitySeconds { get; init; } = 75;
    /// <summary>
    /// Android begins to hold programs back half a minute after the screen went off at the earliest. Longer sleeps come after many minutes, which
    /// nobody wants to wait for here; the texts say so.
    /// </summary>
    public double ScreenOffSeconds { get; init; } = 45;
    public double HiddenSeconds { get; init; } = 20;
    /// <summary>For switching Wi-Fi off and on by hand, and for the phone to find the network again.</summary>
    public double OutageSeconds { get; init; } = 120;
    /// <summary>How often NoiseTrace cuts the connection itself.</summary>
    public int Cuts { get; init; } = 2;
    public double RecordingSeconds { get; init; } = 10;
    /// <summary>Until the noise of putting the phone down has died away; the same as in the acoustic map.</summary>
    public double SettleSeconds { get; init; } = 1.5;
    public double PositionSeconds { get; init; } = 5;
    public int Positions { get; init; } = 3;
    /// <summary>Real seconds between two questions to the phone while the network is measured, and while the clocks are.</summary>
    public double QuickPingSeconds { get; init; } = 0.1;
    public double CalmPingSeconds { get; init; } = 0.5;
}

/// <summary>What the phone checks need besides the host.</summary>
internal sealed record PhoneServices(IProbeServer Server, Func<ProbeServerOptions> StartOptions, ILocalizer Localizer, PhoneCheckOptions Lengths);

/// <summary>The checks of a phone that is used as the microphone.</summary>
/// <remarks>
/// <code>
/// id                seconds  works with               what the user does
/// phone.connect          60  app and browser          scans the code, compares the four digits on this PC
/// phone.device            1  app (the browser does not tell)
/// phone.microphone       13  app and browser          taps "Start microphone" on the phone
/// phone.network          20  app and browser; the speed needs the app from 0.12
/// phone.continuity       76  app and browser          leaves the phone alone
/// phone.latency           1  app and browser          (answered by the same measurement)
/// phone.clock             1  app and browser          (answered by the same measurement)
/// phone.background       70  app                      switches the screen off, then opens another app
/// phone.reconnect        30  app and browser          switches Wi-Fi off and on, or lets NoiseTrace cut the connection
/// phone.recording        15  app from 0.12
/// phone.positions        45  app and browser          lays the phone at two or three places
/// </code>
/// All of them are in the mode Phone, and in Full when <see cref="VerificationRequest.WithPhone"/> is set. Each can be chosen alone and connects the
/// phone itself then. One connection serves all of them. If the phone connection was off, it is switched on for the run and off again afterwards.
/// <para>What an emulator or the test signal of a debug build delivers never passes for a real phone: see <see cref="PhoneLink.Qualify"/>.</para>
/// </remarks>
public static class PhoneChecks
{
    /// <param name="server">The phone connection of the application.</param>
    /// <param name="startOptions">How to switch it on when it is off; the same options as on the page for the phone.</param>
    /// <param name="localizer">Language of the names of positions shown on the phone.</param>
    /// <param name="options">Lengths; null = the normal ones.</param>
    public static IReadOnlyList<ICheck> Create(IProbeServer server, Func<ProbeServerOptions> startOptions, ILocalizer localizer, PhoneCheckOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(startOptions);
        ArgumentNullException.ThrowIfNull(localizer);
        var o = options ?? new PhoneCheckOptions();
        var s = new PhoneServices(server, startOptions, localizer, o);
        const CheckNeeds user = CheckNeeds.User;
        return
        [
            new PhoneConnectCheck(Info("connect", 60, user), s),
            new PhoneDeviceCheck(Info("device", 1), s),
            new PhoneMicrophoneCheck(Info("microphone", o.SettleSeconds + o.MicrophoneSeconds, user), s),
            new PhoneNetworkCheck(Info("network", o.NetworkSeconds + o.TestSeconds), s),
            new PhoneContinuityCheck(Info("continuity", o.ContinuitySeconds + 1), s),
            new PhoneLatencyCheck(Info("latency", 1), s),
            new PhoneClockCheck(Info("clock", 1), s),
            new PhoneBackgroundCheck(Info("background", o.ScreenOffSeconds + o.HiddenSeconds + 5, user), s),
            new PhoneReconnectCheck(Info("reconnect", 30, user), s),
            new PhoneRecordingCheck(Info("recording", o.RecordingSeconds + 5), s),
            new PhonePositionsCheck(Info("positions", o.Positions * (o.SettleSeconds + o.PositionSeconds + 8), user), s),
        ];
    }

    private static CheckInfo Info(string name, double seconds, CheckNeeds more = CheckNeeds.Nothing) => new()
    {
        Id = "phone." + name, Group = CheckGroup.Phone, ExpectedSeconds = seconds, Needs = CheckNeeds.Phone | more, Modes = [VerificationMode.Phone, VerificationMode.Full],
    };
}
