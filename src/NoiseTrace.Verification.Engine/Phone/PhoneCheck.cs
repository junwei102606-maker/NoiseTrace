using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Dsp;
using NoiseTrace.Probe;

namespace NoiseTrace.Verification.Engine;

/// <summary>What a check needs besides a connected phone.</summary>
[Flags]
internal enum PhoneNeeds
{
    Link = 0,
    /// <summary>Its microphone sends sound.</summary>
    Sound = 1,
    /// <summary>The native app; a browser page cannot do it.</summary>
    App = 2,
    /// <summary>An app that takes part in the validation (0.12 or later).</summary>
    PartInCheck = 4,
}

/// <summary>
/// One check of the phone. Everything around the measurement is here: the connection, what this kind of client cannot do, a phone that has gone away,
/// and the marks for emulators and test signals. One failure of the connection is reported once; the checks after it are "not run".
/// </summary>
internal abstract class PhoneCheck(CheckInfo info, PhoneServices services, PhoneNeeds needs) : EngineCheck(info)
{
    protected PhoneCheckOptions Lengths => services.Lengths;
    protected PhoneServices Services => services;

    public static new LocalizedText Why(string name, params object?[] args) => new("verify.phone.why." + name, args);
    public static new LocalizedText Do(string name, params object?[] args) => new("verify.phone.do." + name, args);
    public static new LocalizedText Doing(string name, params object?[] args) => new("verify.phone.doing." + name, args);
    /// <summary>A sentence that several checks can have as their result.</summary>
    public static LocalizedText Tell(string name, params object?[] args) => new("verify.phone.tell." + name, args);

    public static VerificationPrompt Ask(string name, bool detects = false, params object?[] args) => new()
    {
        Id = "phone." + name, Kind = PromptKind.Instruction, Title = new($"verify.phone.prompt.{name}.title"), Text = new($"verify.phone.prompt.{name}.text", args), DetectsItself = detects,
    };

    public sealed override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var link = PhoneLink.For(context, services);
        var result = await PrepareAsync(context, link, cancellationToken).ConfigureAwait(false) ?? await MeasureAsync(context, link, cancellationToken).ConfigureAwait(false);
        result = link.Qualify(result, needs.HasFlag(PhoneNeeds.Sound));
        link.FinishIfLast(result);
        return result;
    }

    protected abstract Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken);

    /// <summary>The result when the check cannot run, or null.</summary>
    private async Task<CheckResult?> PrepareAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        if (link.IsGivenUp) return context.Result(this, CheckOutcome.NotRun, Tell("before"));
        if (!link.IsHereNow)
        {
            if (link.WasConnected && !await link.ReturnsAsync(Lengths.ReturnSeconds, cancellationToken).ConfigureAwait(false)) return link.Gone(this);
            if (!link.WasConnected && await link.ConnectAsync(this, cancellationToken).ConfigureAwait(false) is { } trouble) return trouble;
        }
        else if (!link.WasConnected && await link.ConnectAsync(this, cancellationToken).ConfigureAwait(false) is { } trouble)
        {
            return trouble; // the user is recording
        }
        if (needs.HasFlag(PhoneNeeds.App) && link.Client is { IsNativeApp: false }) return context.Result(this, CheckOutcome.NotSupported, Say("browser"), advice: [Do("installApp")]);
        if (needs.HasFlag(PhoneNeeds.PartInCheck) && !link.TakesPart) return context.Result(this, CheckOutcome.NotSupported, Tell("oldApp"), advice: [Do("updateApp")]);
        if (!needs.HasFlag(PhoneNeeds.Sound)) return null;
        if (link.IsSilent && !link.Streams) return context.Result(this, CheckOutcome.NotRun, Tell("silent"), advice: [Do("startMicrophone")]);
        return await link.NeedSoundAsync(this, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stable names for facts, in the words of the protocol.</summary>
    public static string PathName(ProbeCaptureSource source) => source switch
    {
        ProbeCaptureSource.Unprocessed => "unprocessed", ProbeCaptureSource.VoiceRecognition => "voice-recognition", ProbeCaptureSource.TestSignal => "test-signal", ProbeCaptureSource.Other => "mic", _ => "unknown",
    };
}

/// <summary>Connecting the phone, with the QR code and the four digits as always.</summary>
internal sealed class PhoneConnectCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Link)
{
    protected override Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        link.Show("connect");
        var client = link.Client;
        var app = client?.IsNativeApp == true;
        var facts = new Dictionary<string, string>();
        // The version is a text of the phone; only digits and dots are passed on.
        if (client?.BrowserVersion is { } version && version.Length <= 16 && version.All(c => char.IsAsciiDigit(c) || c == '.')) facts[app ? "phone_app" : "phone_browser"] = app ? version : $"{client.Browser} {version}";
        return Task.FromResult(app
            ? context.Result(this, CheckOutcome.Passed, Say("app"), facts: facts)
            : context.Result(this, CheckOutcome.Passed, Say("page"), advice: [Do("installApp")], facts: facts));
    }
}

/// <summary>Which phone it is. All of it is what the phone says about itself.</summary>
internal sealed class PhoneDeviceCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.App)
{
    /// <summary>
    /// Makers that matter for compatibility, as their phones spell themselves. Anything else is "other": a maker is not left out of packages, so no free
    /// text of the phone may get into it.
    /// </summary>
    private static readonly string[] Makers =
    [
        "Google", "Samsung", "Xiaomi", "Redmi", "POCO", "Huawei", "Honor", "OPPO", "OnePlus", "realme", "vivo", "iQOO", "Motorola", "Sony", "Nokia", "HMD Global", "ASUS", "ZTE", "nubia", "Meizu", "Lenovo",
        "Fairphone", "Nothing", "Tecno", "Infinix", "itel", "LGE", "TCL", "Sharp", "Doogee", "Ulefone", "Blackview", "Cubot", "Oukitel", "Wiko", "Hisense", "Amazon", "Genymobile", "unknown",
    ];

    protected override Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        link.Show("device");
        var client = link.Client!;
        var facts = new Dictionary<string, string>();
        if (client.Report is not { } phone)
        {
            // An app before 0.12 tells its name and, in the header of the connection, the version of Android.
            if (client.DeviceName.Length > 0) facts["phone_model"] = client.DeviceName;
            return Task.FromResult(context.Result(this, CheckOutcome.Attention, Say("old"), causes: [Why("oldApp")], advice: [Do("updateApp")], facts: facts));
        }
        if (phone.Model.Length > 0) facts["phone_model"] = phone.Model;
        facts["phone_maker"] = Makers.FirstOrDefault(m => m.Equals(phone.Maker, StringComparison.OrdinalIgnoreCase)) ?? "other";
        if (phone.AndroidVersion.Length > 0) facts["phone_android"] = phone.AndroidVersion;
        if (phone.ApiLevel > 0) facts["phone_api"] = N(phone.ApiLevel);
        if (phone.AppVersion.Length > 0) facts["phone_app"] = phone.AppVersion;
        if (phone.Inputs.Count > 0) facts["phone_inputs"] = string.Join(", ", phone.Inputs);
        if (phone.Paths.Count > 0) facts["phone_paths"] = Describe(phone.Paths);
        facts["phone_battery"] = phone.Battery.ToString();
        facts["phone_power_saving"] = phone.PowerSaving.ToString();
        var measured = new Measured().Add("phone_microphones", phone.Inputs.Count > 0 ? phone.Inputs.Count : null);
        return Task.FromResult(phone.AndroidVersion.Length > 0 && phone.AppVersion.Length > 0
            ? context.Result(this, CheckOutcome.Passed, Say("ok", phone.AndroidVersion, phone.AppVersion), measured, facts: facts)
            : context.Result(this, CheckOutcome.Attention, Say("incomplete"), measured, causes: [Why("strangeApp")], advice: [Do("updateApp")], facts: facts));
    }

    internal static string Describe(IReadOnlyList<ProbeCapturePath> paths) => string.Join("; ", paths.Select(p => $"{PathName(p.Source)} {string.Join("/", p.SampleRates)}"));
}

/// <summary>The microphone of the phone: whether sound arrives, which way it took, and what the phone does to it.</summary>
internal sealed class PhoneMicrophoneCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Sound)
{
    /// <summary>As for a microphone at the PC: the noises people complain about end at 14 kHz.</summary>
    private const double NeededHz = 14000;
    /// <summary>
    /// The number of samples against the clock of this PC, over ten seconds and with a network in between, is good to about one percent. A phone that
    /// states a wrong rate is off by eight or more (44100 for 48000).
    /// </summary>
    private const double WrongRate = 0.03;

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        link.Show("listen", Lengths.MicrophoneSeconds);
        context.Report(0.05, Doing("listen"));
        // The first moments after the user has tapped "Start" are uneven: buffers fill, and the phone is still being laid down.
        await Waiting.UntilAsync(link.Clock, Lengths.SettleSeconds, () => !link.IsHereNow, cancellationToken).ConfigureAwait(false);
        await using var sound = await PhoneSound.OpenAsync(context, link.Server, cancellationToken).ConfigureAwait(false);
        var (before, from) = (link.Status, link.Clock.Now);
        await Waiting.UntilAsync(link.Clock, Lengths.MicrophoneSeconds, () => !link.IsHereNow, cancellationToken, f => context.Report(0.05 + 0.95 * f, Doing("listen"), sound.LevelDb)).ConfigureAwait(false);
        var (after, to) = (link.Status, link.Clock.Now);
        if (!link.IsHereNow && !await link.ReturnsAsync(Lengths.ReturnSeconds, cancellationToken).ConfigureAwait(false)) return link.Gone(this);
        return Judge(context, link.Client!, after, sound.Collector, PhoneCount.Between(before, from, after, to));
    }

    internal CheckResult Judge(CheckContext context, ProbeClientInfo client, ProbeStatus status, SoundCollector sound, PhoneCount count)
    {
        var health = sound.Health;
        var path = client.CaptureSource;
        var facts = new Dictionary<string, string>
        {
            ["capture_source"] = PathName(path), ["format"] = $"{status.SampleRate} Hz / {(status.Format == ProbeSampleFormat.Int16 ? "16-bit" : "32-bit float")} / 1 ch",
            ["effects"] = $"echo cancellation {client.EchoCancellation}, noise suppression {client.NoiseSuppression}, automatic gain {client.AutoGainControl}",
        };
        if (client.Report is { } phone)
        {
            if (phone.Paths.Count > 0) facts["phone_paths"] = PhoneDeviceCheck.Describe(phone.Paths);
            if (phone.BufferMs is { } buffer) facts["phone_buffer"] = $"{buffer} ms";
        }
        // Per second of the clock of this PC. What was announced as lost has been counted by the phone and belongs to its rate.
        var rate = count.Elapsed > 0 ? (count.Received + count.Lost) / count.Elapsed * status.SampleRate : double.NaN;
        var measured = new Measured().Add("sample_rate", status.SampleRate, "Hz").Add("phone_real_rate", Math.Round(rate), "Hz").Add("level", sound.Level(0.5), "dBFS").Add("noise_floor", sound.Level(0.1), "dBFS")
            .Add("peak", health.PeakDb, "dBFS").Add("clipped", health[InputHealthIssue.Clipping].Value * 100, "%").Add("bandwidth", health.EffectiveBandwidthHz, "Hz");
        var verdict = new Verdict();
        bool Is(InputHealthIssue issue, bool sure = false) => health[issue].State == InputHealthState.Detected || !sure && health[issue].State == InputHealthState.Suspected;
        if (count.Received <= 0)
        {
            verdict.Failed(Say("nothing"), Why("microphoneTaken"), Do("freeMicrophone"));
        }
        else if (path == ProbeCaptureSource.TestSignal)
        {
            // A debug build can send a computed signal instead. It shows that the way works, and nothing about the microphone.
            verdict.Attention(Say("testSignal"), Why("testSignal"), Do("releaseApp"));
        }
        else if (Is(InputHealthIssue.NoSignal))
        {
            // Android delivers perfect silence, not an error, when the microphone switch in the quick settings is off.
            verdict.Failed(Say("mute"), Why("microphoneSwitch"), Do("microphoneSwitch"));
        }
        else
        {
            if (Math.Abs(rate / status.SampleRate - 1) > WrongRate && count.Share < 0.01) verdict.Failed(Say("wrongRate", status.SampleRate, N(rate)), Why("strangeApp"), Do("updateApp"));
            if (Is(InputHealthIssue.Clipping, sure: true)) verdict.Attention(Say("clipping"), Why("tooLoud"), Do("fartherAway"));
            if (client.EchoCancellation == Tristate.Yes || client.NoiseSuppression == Tristate.Yes || client.AutoGainControl == Tristate.Yes) verdict.Attention(Say("processed"), Why("phoneProcesses"), Do("compareOnly"));
            else if (Is(InputHealthIssue.NoiseSuppression, sure: true) || Is(InputHealthIssue.AutomaticGain, sure: true)) verdict.Attention(Say("regulated"), Why("phoneProcesses"), Do("compareOnly"));
            if (health.EffectiveBandwidthHz < NeededHz) verdict.Attention(Say("narrow", N(health.EffectiveBandwidthHz / 1000, "0.#")), Why("phoneProcesses"), Do("cableOrOther"));
            if (Is(InputHealthIssue.LevelTooLow)) verdict.Attention(Say("quiet"), Why("caseOrFar"), Do("closer"));
        }
        return context.Result(this, verdict.Outcome, verdict.Summary(path == ProbeCaptureSource.Unprocessed ? Say("okRaw") : client.IsNativeApp ? Say("ok") : Say("okPage")), measured, verdict.Causes, verdict.Advice, facts);
    }
}
