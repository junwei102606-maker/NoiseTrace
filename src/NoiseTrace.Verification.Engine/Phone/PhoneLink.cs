using System.Text.RegularExpressions;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Engine;
using NoiseTrace.Probe;

namespace NoiseTrace.Verification.Engine;

/// <summary>
/// The phone during one run: connects it once for all checks, tells it what is going on, and puts everything back at the end of the run, also after a
/// cancellation. Everything the phone says about itself is taken as said by the phone, not as a fact.
/// </summary>
internal sealed partial class PhoneLink : IAsyncDisposable
{
    public const string Key = "phone.link";

    /// <summary>Of the check that is running: the runner closes the one of every finished check.</summary>
    private CheckContext _context;
    private readonly PhoneServices _services;
    private bool _startedHere, _finished;
    private volatile string? _skipReason;
    private string _step = "";

    private PhoneLink(CheckContext context, PhoneServices services)
    {
        _context = context;
        _services = services;
        if (Validation is { } v) v.StepSkipped += OnSkipped;
    }

    public static PhoneLink For(CheckContext context, PhoneServices services)
    {
        if (context.Get<PhoneLink>(Key) is { } known)
        {
            known._context = context;
            return known;
        }
        var link = new PhoneLink(context, services);
        context.Set(Key, link);
        return link;
    }

    public IProbeServer Server => _services.Server;
    public IProbeValidation? Validation => Server.Validation;
    public PhoneCheckOptions Lengths => _services.Lengths;
    public IClock Clock => _context.Host.Clock;
    public ProbeStatus Status => Server.Status;
    public ProbeClientInfo? Client => Status.Client;

    /// <summary>The phone was there and is not any more, or never came: nobody waits for it again.</summary>
    public bool IsGivenUp { get; set; }
    /// <summary>Nobody started the microphone, or the phone refuses it: the next checks do not ask again.</summary>
    public bool IsSilent { get; set; }
    /// <summary>A phone was connected at some moment of this run.</summary>
    public bool WasConnected { get; private set; }

    public static bool IsHere(ProbeStatus status) => status.State is ProbeState.Connected or ProbeState.Streaming;
    public bool IsHereNow => IsHere(Status);
    public bool Streams => Status.State == ProbeState.Streaming;
    /// <summary>The app takes part in the validation; false for the browser and for apps before 0.12.</summary>
    public bool TakesPart => Validation?.PhoneTakesPart ?? false;

    // ------------------------------------------------------------------ what the phone shows

    /// <summary>Shows a step on the phone. Seconds = 0 when the length is not known.</summary>
    public void Show(string step, double seconds = 0)
    {
        (_step, _skipReason) = (step, null);
        var ids = _context.Run.Checks.Where(c => c.Group == CheckGroup.Phone).ToList();
        var reached = ids.Count(c => c.Summary.Key != VerificationRunner.NotReachedKey);
        // Checks the user did not agree to are planned as well, but never when a phone check runs: the consent is the same for all of them.
        Validation?.Show(new ProbeCheckStep { Step = step, Number = Math.Min(reached + 1, Math.Max(1, ids.Count)), Count = Math.Max(1, ids.Count), Seconds = seconds });
    }

    private void OnSkipped(ProbeCheckSkip skip)
    {
        if (skip.Step == _step) _skipReason = skip.Reason;
    }

    /// <summary>Why the phone will not do the step that is shown ("user", "denied", "microphone", "storage", "other"), or null.</summary>
    public string? SkipReason => _skipReason;

    /// <summary>Tells the phone how the validation ended, when no phone check is left.</summary>
    public void FinishIfLast(CheckResult own)
    {
        var all = _context.Run.Checks.Where(c => c.Group == CheckGroup.Phone && c.Id != own.Id).ToList();
        if (_finished || all.Exists(c => c.Summary.Key == VerificationRunner.NotReachedKey)) return;
        _finished = true;
        all.Add(own);
        int Count(params CheckOutcome[] outcomes) => all.Count(c => outcomes.Contains(c.Outcome));
        Validation?.Show(new ProbeCheckStep
        {
            State = ProbeCheckState.Done, Passed = Count(CheckOutcome.Passed), Attention = Count(CheckOutcome.Attention, CheckOutcome.NeedsConfirmation), Failed = Count(CheckOutcome.Failed),
            Open = Count(CheckOutcome.NotRun, CheckOutcome.NotSupported, CheckOutcome.NotConnected, CheckOutcome.PermissionDenied),
        });
    }

    // ------------------------------------------------------------------ connecting

    /// <summary>
    /// Makes sure that a confirmed phone is connected; asks the user when none is. Returns the result to give when nothing comes of it. The four
    /// digits are compared and confirmed by the user on the page, never here.
    /// </summary>
    public async Task<CheckResult?> ConnectAsync(PhoneCheck check, CancellationToken cancellationToken)
    {
        // A recording of the user, perhaps with this very phone, must not be disturbed: some of the checks cut the connection.
        if (await _context.Host.BorrowAudioAsync(cancellationToken).ConfigureAwait(false) is null)
            return GiveUp(_context.Result(check, CheckOutcome.NotRun, new("verify.run.recording"), advice: [new("verify.do.stopRecording")]));
        if (Status.State is ProbeState.Off or ProbeState.Error && await StartAsync(check, cancellationToken).ConfigureAwait(false) is { } trouble) return GiveUp(trouble);
        if (!IsHereNow)
        {
            _context.Report(0.05, PhoneCheck.Doing("connect"));
            var started = Clock.Now;
            while (true)
            {
                var left = Lengths.ConnectSeconds - (Clock.Now - started);
                var end = await _context.AskUntilAsync(PhoneCheck.Ask("connect", detects: true), NoticePhone, left, cancellationToken).ConfigureAwait(false);
                if (IsHereNow) break;
                if (Status.State is ProbeState.Off or ProbeState.Error) return GiveUp(Broken(check, Status.ErrorReason));
                if (end == PromptEnd.Skipped) return GiveUp(_context.Result(check, CheckOutcome.NotRun, PhoneCheck.Tell("skippedConnect")));
                if (end == PromptEnd.TimedOut)
                    return GiveUp(_context.Result(check, CheckOutcome.NotConnected, PhoneCheck.Tell("nobodyCame"), causes: [PhoneCheck.Why("firewall"), PhoneCheck.Why("otherNetwork")],
                        advice: [PhoneCheck.Do("sameNetwork"), PhoneCheck.Do("firewall")]));
                // "Continue" without a phone changes nothing: the question stays until the phone is there or the user skips it.
            }
        }
        WasConnected = true;
        // The app introduces itself a moment later.
        if (Client is { IsNativeApp: true, Report: null }) await Waiting.UntilAsync(Clock, 2, () => Client is not { Report: null }, cancellationToken).ConfigureAwait(false);
        return null;
    }

    private bool NoticePhone()
    {
        var status = Status;
        // A code is good for five minutes; nobody should have to notice that it has run out.
        if (status.State == ProbeState.Listening && Server.PairingRemaining <= TimeSpan.Zero) Server.RegeneratePairing();
        return IsHere(status) || status.State is ProbeState.Off or ProbeState.Error;
    }

    private async Task<CheckResult?> StartAsync(PhoneCheck check, CancellationToken cancellationToken)
    {
        try
        {
            await Server.StartAsync(_services.StartOptions(), cancellationToken).ConfigureAwait(false);
            _startedHere = true;
            return null;
        }
        catch (ProbeServerException e)
        {
            return Broken(check, e.Reason);
        }
        catch (InvalidOperationException) when (Status.State is not (ProbeState.Off or ProbeState.Error))
        {
            return null; // the user was faster
        }
    }

    private CheckResult Broken(PhoneCheck check, ProbeErrorReason reason)
    {
        CheckResult Bad(CheckOutcome outcome, string text, params LocalizedText[] advice) => _context.Result(check, outcome, PhoneCheck.Tell(text), advice: advice) with { Error = $"ProbeServerException {reason}" };
        return reason switch
        {
            ProbeErrorReason.NoLanInterface => Bad(CheckOutcome.NotConnected, "noNetwork", PhoneCheck.Do("sameNetwork")),
            ProbeErrorReason.NetworkChanged or ProbeErrorReason.AddressUnavailable => Bad(CheckOutcome.Failed, "networkChanged", PhoneCheck.Do("again")),
            ProbeErrorReason.PortInUse => Bad(CheckOutcome.Failed, "portInUse", PhoneCheck.Do("otherPort")),
            ProbeErrorReason.TooManyFailedAttempts => Bad(CheckOutcome.Failed, "locked", PhoneCheck.Do("again")),
            _ => Bad(CheckOutcome.Failed, "notStarted", new LocalizedText("verify.do.restart")),
        };
    }

    private CheckResult GiveUp(CheckResult result)
    {
        IsGivenUp = true;
        return result;
    }

    /// <summary>Waits for a phone that was connected and has vanished. False when it does not come back in time.</summary>
    public async Task<bool> ReturnsAsync(double seconds, CancellationToken cancellationToken)
    {
        _context.Report(double.NaN, PhoneCheck.Doing("return"));
        return IsHereNow || await Waiting.UntilAsync(Clock, seconds, () => IsHereNow, cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ sound

    /// <summary>Makes sure that the phone sends sound; asks the user to start its microphone when it does not. Returns the result to give otherwise.</summary>
    public async Task<CheckResult?> NeedSoundAsync(PhoneCheck check, CancellationToken cancellationToken)
    {
        // Between two blocks, or just after the phone came back, nothing is wrong yet.
        if (Streams || _hasStreamed && await Waiting.UntilAsync(Clock, 3, () => Streams, cancellationToken).ConfigureAwait(false)) return Sounds();
        Show("microphone");
        var started = Clock.Now;
        while (true)
        {
            var end = await _context.AskUntilAsync(PhoneCheck.Ask("microphone", detects: true), () => Streams || SkipReason is not null || !IsHereNow && Status.State != ProbeState.Reconnecting,
                Lengths.PromptSeconds - (Clock.Now - started), cancellationToken).ConfigureAwait(false);
            if (Streams) return Sounds();
            if (end == PromptEnd.Continued) continue; // without sound: the question stays
            if (!IsHereNow) return Gone(check);
            IsSilent = true;
            return SkipReason == "denied"
                ? _context.Result(check, CheckOutcome.PermissionDenied, PhoneCheck.Tell("denied"), advice: [PhoneCheck.Do("allowMicrophone")])
                : _context.Result(check, CheckOutcome.NotRun, PhoneCheck.Tell("silent"), advice: [PhoneCheck.Do("startMicrophone")]);
        }

        CheckResult? Sounds()
        {
            _hasStreamed = true;
            return null;
        }
    }

    private bool _hasStreamed;
    public CheckResult Gone(PhoneCheck check)
    {
        IsGivenUp = true;
        // It was there and should have stayed: a failure, not a phone that nobody has connected.
        return _context.Result(check, CheckOutcome.Failed, PhoneCheck.Tell("gone"), causes: [PhoneCheck.Why("weakWifi"), PhoneCheck.Why("appClosed")],
            advice: [PhoneCheck.Do("nearRouter"), PhoneCheck.Do("again")]);
    }

    // ------------------------------------------------------------------ honesty

    /// <summary>Names under which the emulators of Google and others report themselves, for apps that do not say it on their own.</summary>
    [GeneratedRegex(@"\b(sdk_g?phone\w*|sdk_x86\w*|emulator|android sdk built for|goldfish|ranchu|genymotion|google_sdk|vbox\w*|cuttlefish)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmulatorNames();

    public static bool IsEmulator(ProbeClientInfo client) =>
        client.Report?.IsEmulator == true || EmulatorNames().IsMatch(client.DeviceName) || EmulatorNames().IsMatch(client.Report?.Model ?? "") || EmulatorNames().IsMatch(client.UserAgent);

    /// <summary>
    /// Adds what every result of a phone has to say: which kind of client it was, that an emulator is no phone, and that a test signal is no sound. A
    /// result from an emulator is at best <see cref="CheckOutcome.Attention"/>, whatever was measured.
    /// </summary>
    public CheckResult Qualify(CheckResult result, bool usesSound)
    {
        if (Client is { } now) _last = now;
        if (_last is not { } client) return result;
        // Only an app that takes part in validations says whether it runs on a phone. For the others, "no" would be a guess.
        var facts = new Dictionary<string, string>(result.Facts) { ["phone_client"] = client.IsNativeApp ? "app" : "browser", ["emulator"] = IsEmulator(client) ? "yes" : client.Report is null ? "unknown" : "no" };
        if (usesSound && client.CaptureSource == ProbeCaptureSource.TestSignal)
        {
            result = result with { Origin = DataOrigin.Simulated };
            facts["capture_source"] = PhoneCheck.PathName(ProbeCaptureSource.TestSignal);
            // The whole run is marked as well: whoever sees only the summary has to know it.
            _context.Update(r => r with { Origin = DataOrigin.Simulated });
        }
        if (IsEmulator(client))
        {
            result = result with { Causes = [PhoneCheck.Why("emulator"), .. result.Causes], Advice = [PhoneCheck.Do("realPhone"), .. result.Advice] };
            if (result.Outcome == CheckOutcome.Passed) result = result with { Outcome = CheckOutcome.Attention, Summary = PhoneCheck.Tell("emulator", result.Summary) };
        }
        return result with { Facts = facts };
    }

    private ProbeClientInfo? _last;

    // ------------------------------------------------------------------ the end

    public async ValueTask DisposeAsync()
    {
        if (Validation is { } v)
        {
            v.StepSkipped -= OnSkipped;
            v.SetPingInterval(null);
            v.SetCheckMap(null);
            v.SetCheckRecordings(null);
            if (!_finished) v.Show(new ProbeCheckStep { State = ProbeCheckState.Cancelled });
            v.Show(null);
        }
        // Switched on for this run only: nothing keeps listening in the network that the user has not asked for.
        if (_startedHere) await Server.StopAsync().ConfigureAwait(false);
    }
}

/// <summary>The sound of the phone, taken the same way as in ordinary use. Open only while something is measured.</summary>
internal sealed class PhoneSound : IAudioConsumer, IAsyncDisposable
{
    private readonly CheckContext _context;
    private readonly IProbeServer _server;
    private readonly Lock _gate = new();
    private readonly List<double> _ages = [];
    private bool _disposed;

    private PhoneSound(CheckContext context, IProbeServer server)
    {
        _context = context;
        _server = server;
        Collector = new SoundCollector(context.Host.Clock);
    }

    public AudioMonitor Monitor { get; } = new();
    public SoundCollector Collector { get; private set; }
    public double LevelDb => Monitor.Meter.Latest.FastRmsDb;
    public bool HasSound => Collector.Read(c => c.Timeline.Blocks > 0);
    /// <summary>How old the first sample of every block was when NoiseTrace could use it, seconds.</summary>
    public double[] Ages { get { lock (_gate) return [.. _ages]; } }

    public static async Task<PhoneSound> OpenAsync(CheckContext context, IProbeServer server, CancellationToken cancellationToken)
    {
        var sound = new PhoneSound(context, server);
        context.Set(RunKeys.Monitor, sound.Monitor);
        sound.Monitor.AddConsumer(sound);
        try
        {
            await sound.Monitor.StartAsync(server.CreateAudioSource, cancellationToken).ConfigureAwait(false);
            await Waiting.UntilAsync(context.Host.Clock, 3, () => sound.HasSound, cancellationToken).ConfigureAwait(false);
            return sound;
        }
        catch
        {
            await sound.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public void Process(in AudioBlock block)
    {
        var now = _context.Host.Clock.Now;
        lock (_gate) _ages.Add(now - block.Timestamp);
        Collector.Process(block);
    }

    /// <summary>The phone came back with a new session, for example after a long outage: the old source has ended.</summary>
    public async Task ReopenAsync(CancellationToken cancellationToken)
    {
        if (Monitor.Status.State == AudioSourceState.Stopped) await Monitor.StartAsync(_server.CreateAudioSource, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await Monitor.DisposeAsync().ConfigureAwait(false);
        _context.Report(double.NaN); // the level disappears from the display: nobody listens any more
    }
}

/// <summary>What the server counted between two moments, in seconds of sound.</summary>
internal sealed record PhoneCount(double Elapsed, double Received, double Lost, double Resent, long Gaps, int Reconnects, bool SameSession)
{
    /// <summary>
    /// Sound that should have arrived and did not. The announced losses, or what the clock says when more is missing: a phone that simply stops sending
    /// announces nothing. One second is allowed for what is still under way.
    /// </summary>
    public double Missing => Math.Max(Lost, Elapsed - Received - 1);
    public double Share => Elapsed > 0 ? Math.Max(0, Missing) / Elapsed : 0;

    public static PhoneCount Between(ProbeStatus before, double from, ProbeStatus after, double to)
    {
        var rate = after.SampleRate > 0 ? after.SampleRate : 48000.0;
        var same = after.Session == before.Session;
        // A new session starts counting at zero.
        double D(double a, double b) => same ? a - b : a;
        return new PhoneCount(to - from, D(after.SecondsReceived, before.SecondsReceived), D(after.FramesLost, before.FramesLost) / rate, D(after.FramesResent, before.FramesResent) / rate,
            (long)D(after.Gaps, before.Gaps), (int)D(after.Reconnects, before.Reconnects), same);
    }
}
