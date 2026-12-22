using System.Text;
using System.Text.Json;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Simulation;
using NoiseTrace.Storage;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Engine.Noise;

namespace NoiseTrace.Verification.Tests.Sound;

/// <summary>The microphone of a simulated PC, as the app would find it.</summary>
internal sealed class PcMicrophone(SimulatedPc pc) : IAudioDeviceService
{
    public List<IAudioSource> Opened { get; } = [];
    public bool AllClosed => Opened.All(s => s.Status.State == AudioSourceState.Stopped);
    private static readonly AudioDeviceInfo Info = new() { Id = "simulator", Name = "Simulated microphone", IsDefault = true, Kind = AudioSourceKind.Simulator, Origin = DataOrigin.Simulated };
    public IReadOnlyList<AudioDeviceInfo> GetDevices() => [Info];
    public AudioDeviceInfo? GetDefaultDevice() => Info;
    public event Action? DevicesChanged { add { } remove { } }
    public Tristate MicrophoneAccessAllowed => Tristate.Yes;
    public bool OpenPrivacySettings() => false;
    public bool OpenSoundSettings() => false;
    public void Dispose() { }
    public IAudioSource Open(string? deviceId, AudioCaptureOptions options)
    {
        var source = pc.CreateAudioSource();
        Opened.Add(source);
        return source;
    }
}

/// <summary>The noise test on a simulated PC: the guided recording, the analysis that must not know what was expected, and the feedback.</summary>
public sealed class NoiseCheckTests : IDisposable
{
    private const double Speed = 10;
    private const string Secret = "zebrafish-7731"; // stands for whatever a user writes about his suspicion
    private static readonly NoiseTestOptions Short = new() { EnvironmentSeconds = 3, IdleSeconds = 8, ActiveSeconds = 10, RecoverySeconds = 6, SettleSeconds = 0.5, DetectSeconds = 4 };
    private static readonly JsonLocalizer Texts = new JsonLocalizer().RegisterAssembly(typeof(VerificationEngine).Assembly);
    private static readonly DateTimeOffset Later = new(2027, 1, 5, 9, 0, 0, TimeSpan.Zero);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "noisetrace-noise-" + Guid.NewGuid().ToString("N"));
    private readonly SessionStore _store;
    private readonly FastClock _clock = new(Speed);

    public NoiseCheckTests() => _store = new SessionStore(_folder);

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static VerificationRequest Request(NoiseSuspicion suspicion, int rounds = 1) =>
        new() { Mode = VerificationMode.Noise, Suspicion = suspicion, CustomSuspicion = Secret, Rounds = rounds };

    [Fact]
    public async Task The_whole_test_records_analyses_and_only_then_asks()
    {
        var pc = new SimulatedPc("gpu-coil-whine", clock: _clock) { Controls = new SimulationControls { Workload = Workload.Idle } };
        var microphone = new PcMicrophone(pc);
        await using var hardware = pc.CreateHardwareMonitor();
        var host = new FakeHost(microphone, null, _clock, _store, hardware);
        FakeRun run = null!;
        var analysedWhenAsked = false;
        run = new FakeRun(host, Request(NoiseSuspicion.GpuWhine, rounds: 2), async (p, over) =>
        {
            switch (p.Id)
            {
                case "noise.active":
                    // The user starts the game and does not click anything: the rising load is enough.
                    Assert.True(p.DetectsItself);
                    pc.Controls = pc.Controls with { Workload = Workload.Game };
                    await Task.Delay(Timeout.Infinite, over);
                    break;
                case "noise.recovery": pc.Controls = pc.Controls with { Workload = Workload.Idle }; break;
                case "noise.active.mark": return run.Asked.Count(a => a.Id == p.Id) % 3 == 0 ? PromptReply.Skip : new PromptReply { OptionId = "heard" };
                case "noise.feedback":
                    // What the user knows is asked for only when the result has been stored and can no longer change.
                    analysedWhenAsked = run.Run.Noise is { Diagnosis: not null, DiagnosedUtc: not null, Feedback: null, SessionId: { } id } && _store.Load(id).Analysis is not null;
                    Assert.Equal(PromptKind.Feedback, p.Kind);
                    Assert.Same(run.Run.Noise!.Diagnosis, p.Diagnosis);
                    return new PromptReply { Feedback = new UserFeedback { Verdict = FeedbackVerdict.Correct, ActualSource = NoiseSource.GpuElectronics, Evidence = SourceEvidence.Guess } };
            }
            return PromptReply.Continue;
        });
        var results = await run.CarryOutAsync(NoiseChecks.Create(new SessionAnalyzer(), Texts, Short), Token);

        Assert.True(analysedWhenAsked);
        Assert.Contains(results[0].Outcome, new[] { CheckOutcome.Passed, CheckOutcome.Attention }); // a busy build server may lose a block
        Assert.Contains(results[1].Outcome, new[] { CheckOutcome.Passed, CheckOutcome.Attention });
        Assert.Equal(CheckOutcome.NeedsConfirmation, results[2].Outcome); // a guess confirms nothing
        Assert.All(results, r => Assert.Equal(DataOrigin.Simulated, r.Origin));
        var noise = run.Run.Noise!;
        Assert.True(noise.Feedback!.GivenUtc >= noise.DiagnosedUtc);
        Assert.Equal(["environment", "idle", "active", "recovery"], noise.Diagnosis!.BandLevels.Keys);
        Assert.All(noise.Diagnosis.BandLevels.Values, b => Assert.Equal(noise.Diagnosis.BandCentersHz.Count, b.Length));

        var session = _store.Load(noise.SessionId!.Value);
        Assert.Equal(["environment#1", "idle#1", "active#1", "recovery#1", "active#2", "recovery#2"], session.Segments.Select(s => s.Id));
        Assert.Equal("Noise test", session.Manifest.Name);
        Assert.False(session.Manifest.HasAudio); // nobody asked for it
        Assert.Equal(4, session.Events.Count(e => e is { Kind: EventKind.NoiseStarted, Origin: EventOrigin.User }));
        Assert.True(microphone.AllClosed);
        Assert.True(double.IsNaN(run.Reports[^1].Level));
        Assert.False(hardware.IsRunning); // it was not running before
        Assert.Equal(0, host.Borrowed);
    }

    /// <summary>The recording is the same whatever the user expects: no name, label, id, note or tag gives it away.</summary>
    [Fact]
    public async Task The_suspicion_leaves_no_trace_in_the_recording()
    {
        var options = new NoiseTestOptions { EnvironmentSeconds = 0.8, IdleSeconds = 1.5, ActiveSeconds = 1.5, RecoverySeconds = 0.8, SettleSeconds = 0.2 };
        var seen = new HashSet<string>();
        foreach (var suspicion in Enum.GetValues<NoiseSuspicion>())
        {
            var pc = new SimulatedPc("quiet-baseline", clock: _clock);
            await using var hardware = pc.CreateHardwareMonitor();
            var run = new FakeRun(new FakeHost(new PcMicrophone(pc), null, _clock, _store, hardware), Request(suspicion), _ => PromptReply.Continue);
            await NoiseChecks.Create(new SessionAnalyzer(), Texts, options)[0].RunAsync(run, Token);
            Assert.Equal(suspicion, run.Run.Noise!.Suspicion); // kept, but elsewhere
            Assert.Equal(suspicion == NoiseSuspicion.Custom ? Secret : "", run.Run.Noise.CustomText);

            var session = _store.Load(run.Run.Noise.SessionId!.Value);
            var m = session.Manifest;
            Assert.Equal(("", 0), (m.Notes, m.Tags.Count));
            seen.Add(string.Join("|", m.Name, m.Kind, m.GuidedTestId, m.Remarks.Count, string.Join(",", session.Segments.Select(s => $"{s.Id} {s.Condition} {s.Label} {s.PositionId}")), session.Events.Count(e => e.Label is not null)));
            foreach (var file in Directory.EnumerateFiles(Path.Combine(_folder, m.Id.ToString("D"))))
            {
                var text = Encoding.UTF8.GetString(ReadShared(file));
                Assert.DoesNotContain(Secret, text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("suspicion", text, StringComparison.OrdinalIgnoreCase);
                if (suspicion is NoiseSuspicion.GpuWhine or NoiseSuspicion.HardDisk or NoiseSuspicion.NormalPc or NoiseSuspicion.PowerSupply)
                    Assert.DoesNotContain("active." + suspicion, text, StringComparison.OrdinalIgnoreCase);
            }
        }
        Assert.Single(seen);
    }

    private static byte[] ReadShared(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>One recording, every suspicion: the analysis is given the same and says the same, to the last digit.</summary>
    [Theory]
    [InlineData("gpu-coil-whine")]
    [InlineData("idle-hum")]
    public async Task The_suspicion_does_not_reach_the_analysis(string scenario)
    {
        var rendered = ScenarioRenderer.Render(scenario, new RenderOptions
        {
            Seconds = 100, Seed = 7, ControlsAt = t => new SimulationControls { Workload = t is > 40 and < 70 ? Workload.Game : Workload.Idle },
        }, Token);
        var c = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(rendered.SampleRate), rendered.Audio);
        var id = Guid.NewGuid();
        SessionSegment Segment(string condition, double start, double end) => new() { Id = condition + "#1", Condition = condition, Start = start, End = end, Label = new("verify.noise.condition." + condition) };
        var session = new SessionData
        {
            Manifest = new SessionManifest { Id = id, Name = "Noise test", Kind = SessionKind.GuidedTest, GuidedTestId = NoiseRecordCheck.TestId, Origin = DataOrigin.Simulated, DurationSeconds = 100 },
            Features = c.ToFeatureSeries(), Spectrogram = c.ToSpectrogram(), Envelope = c.ToEnvelope(), Telemetry = rendered.ToTelemetrySeries(),
            Segments = [Segment(SessionConditions.Idle, 2, 38), Segment(SessionConditions.Active, 42, 68), Segment(SessionConditions.Recovery, 72, 98)],
        };

        var reports = new HashSet<string>();
        var diagnoses = new HashSet<string>();
        foreach (var suspicion in Enum.GetValues<NoiseSuspicion>())
        {
            var store = new OneSession(session);
            var analyzer = new Watched(new SessionAnalyzer());
            var run = new FakeRun(new FakeHost(null!, null, _clock, store), Request(suspicion), _ => throw new InvalidOperationException("nobody may be asked"));
            run.Update(r => r with { Noise = new NoiseObservation { Suspicion = suspicion, CustomText = Secret, SessionId = id } });
            var result = await new NoiseAnalysisCheck(analyzer).RunAsync(run, Token);
            Assert.NotEqual(CheckOutcome.Failed, result.Outcome);
            Assert.Same(session, analyzer.Session); // nothing was added on the way
            Assert.Equal(JsonSerializer.Serialize(new AnalysisOptions()), JsonSerializer.Serialize(analyzer.Options));
            reports.Add(JsonSerializer.Serialize(store.Saved! with { GeneratedUtc = default }, SessionJson.CompactOptions));
            diagnoses.Add(JsonSerializer.Serialize(run.Run.Noise!.Diagnosis, SessionJson.CompactOptions));
            Assert.Equal((suspicion, Secret), (run.Run.Noise.Suspicion, run.Run.Noise.CustomText)); // nor does the analysis change what was expected
        }
        Assert.Single(reports);
        Assert.Single(diagnoses);
        Assert.DoesNotContain(Secret, reports.Single());
    }

    /// <summary>The checks can only pass the library and the id of the recording on; the compiler guards the rest.</summary>
    [Fact]
    public void The_analysis_has_no_parameter_for_an_expectation()
    {
        var method = typeof(NoiseAnalysisCheck).GetMethod(nameof(NoiseAnalysisCheck.Diagnose), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal([typeof(ISessionAnalyzer), typeof(ISessionStore), typeof(Guid), typeof(CancellationToken)], method.GetParameters().Select(p => p.ParameterType));
    }

    [Theory]
    [InlineData("noise.environment")]
    [InlineData("noise.idle")]
    [InlineData("noise.active")]
    [InlineData("noise.recovery")]
    public async Task Cancelling_in_the_middle_leaves_nothing_behind(string prompt)
    {
        var pc = new SimulatedPc("quiet-baseline", clock: _clock);
        var microphone = new PcMicrophone(pc);
        await using var hardware = pc.CreateHardwareMonitor();
        var host = new FakeHost(microphone, null, _clock, _store, hardware);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var run = new FakeRun(host, Request(NoiseSuspicion.Unknown), (p, over) =>
        {
            if (p.Id != prompt) return Task.FromResult(PromptReply.Continue);
            cancel.CancelAfter(100); // while waiting for the user or in the first seconds of the measurement
            return Task.FromResult(PromptReply.Continue);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.CarryOutAsync(NoiseChecks.Create(new SessionAnalyzer(), Texts, Short with { SettleSeconds = 1 }), cancel.Token));
        Assert.NotEmpty(microphone.Opened);
        Assert.True(microphone.AllClosed);
        Assert.False(hardware.IsRunning);
        Assert.Equal(0, host.Borrowed);
        Assert.Empty(_store.List());
        Assert.Empty(Directory.EnumerateDirectories(_folder));
    }

    [Fact]
    public async Task The_charger_is_noticed_and_a_step_that_is_broken_off_is_repeated()
    {
        var pc = new SimulatedPc("laptop-charger-buzz", clock: _clock) { Controls = new SimulationControls { ChargerConnected = true, Workload = Workload.Idle } };
        await using var hardware = pc.CreateHardwareMonitor();
        var tries = 0;
        var run = new FakeRun(new FakeHost(new PcMicrophone(pc), null, _clock, _store, hardware), Request(NoiseSuspicion.Charger), async (p, over) =>
        {
            if (p.Id == "noise.environment") return PromptReply.Skip;
            if (p.Id is "noise.idle" or "noise.recovery") pc.Controls = pc.Controls with { ChargerConnected = false };
            else if (p.Id == "noise.active")
            {
                pc.Controls = pc.Controls with { ChargerConnected = true };
                if (tries++ == 0) _ = Task.Run(async () => { await Task.Delay(600, Token); pc.Controls = pc.Controls with { ChargerConnected = false }; }, Token); // pulled out again too early
            }
            // Nobody clicks anything during the whole test.
            await Task.Delay(Timeout.Infinite, over);
            return PromptReply.Continue;
        });
        var result = await NoiseChecks.Create(new SessionAnalyzer(), Texts, Short with { ActiveSeconds = 12 })[0].RunAsync(run, Token);
        Assert.Contains(result.Outcome, new[] { CheckOutcome.Passed, CheckOutcome.Attention });
        Assert.Equal(2, tries);
        var session = _store.Load(run.Run.Noise!.SessionId!.Value);
        Assert.Equal(["idle#1", "active#1", "recovery#1"], session.Segments.Select(s => s.Id));
        var ac = session.Telemetry.IndicesWithRole(SensorRole.AcOnline).First();
        foreach (var segment in session.Segments)
        foreach (var i in Enumerable.Range(0, session.Telemetry.Count).Where(i => session.Telemetry.Time[i] > segment.Start + 0.5 && session.Telemetry.Time[i] < segment.End - 0.5))
            Assert.Equal(segment.Condition == SessionConditions.Active ? 1 : 0, session.Telemetry.Values[ac][i]);
    }

    [Fact]
    public async Task A_pause_closes_the_microphone_and_the_recording_goes_on_afterwards()
    {
        var pc = new SimulatedPc("quiet-baseline", clock: _clock);
        var microphone = new PcMicrophone(pc);
        await using var hardware = pc.CreateHardwareMonitor();
        var paused = new TaskCompletionSource();
        var closed = false;
        var run = new FakeRun(new FakeHost(microphone, null, _clock, _store, hardware), Request(NoiseSuspicion.Unknown), async (p, over) =>
        {
            if (p.Id == "noise.active") await Task.Delay(400, over);
            return PromptReply.Continue;
        });
        var asked = 0;
        run.Pause = () =>
        {
            if (run.Asked.All(a => a.Id != "noise.active") || asked++ > 0) return Task.CompletedTask;
            _ = Task.Run(async () => { await Task.Delay(300, Token); closed = microphone.AllClosed; paused.SetResult(); }, Token);
            return paused.Task;
        };
        await NoiseChecks.Create(new SessionAnalyzer(), Texts, Short)[0].RunAsync(run, Token);
        Assert.True(closed);
        Assert.Equal(2, microphone.Opened.Count);
        var session = _store.Load(run.Run.Noise!.SessionId!.Value);
        Assert.Equal(["environment#1", "idle#1", "active#1", "recovery#1"], session.Segments.Select(s => s.Id));
        Assert.Contains(session.Events, e => e.Kind == EventKind.DataGap && e.Time > session.Segments[1].End && e.Time < session.Segments[2].Start);
        // Sound and segments still share one time axis: every measured stretch is full of frames.
        foreach (var s in session.Segments) Assert.InRange(session.Features!.Time.Count(t => t >= s.Start && t <= s.End) / (s.Duration * session.Features.Config.FrameRate), 0.75, 1.1);
    }

    [Fact]
    public async Task What_happens_to_the_microphone_is_told_and_half_a_test_is_not_kept()
    {
        async Task<(CheckResult Result, FakeRun Run)> Record(Action<SimulatedRoom, FastClock> trouble, Func<VerificationPrompt, PromptReply>? answers = null, double recovery = 6)
        {
            var clock = new FastClock(Speed);
            var room = new SimulatedRoom(new RoomSettings(), clock);
            trouble(room, clock);
            await using var hardware = new SimulatedPc("quiet-baseline", clock: clock).CreateHardwareMonitor();
            var host = new FakeHost(room, null, clock, _store, hardware);
            var run = new FakeRun(host, Request(NoiseSuspicion.Unknown), answers ?? (_ => PromptReply.Continue));
            var result = await NoiseChecks.Create(new SessionAnalyzer(), Texts, Short with { RecoverySeconds = recovery })[0].RunAsync(run, Token);
            Assert.Equal((0, 0), (room.OpenMicrophones, host.Borrowed));
            return (result, run);
        }

        var early = await Record((r, c) => r.UnpluggedAt = c.Now + 8);
        Assert.Equal((CheckOutcome.NotConnected, "verify.noise.microphoneGone"), (early.Result.Outcome, early.Result.Summary.Key));
        Assert.Null(early.Run.Run.Noise!.SessionId);
        var late = await Record((r, c) => r.UnpluggedAt = c.Now + 35, recovery: 60);
        Assert.Equal((CheckOutcome.NotConnected, "verify.noise.microphoneGoneKept"), (late.Result.Outcome, late.Result.Summary.Key));
        Assert.Equal(["environment", "idle", "active"], _store.Load(late.Run.Run.Noise!.SessionId!.Value).Segments.Select(s => s.Condition));
        Assert.Equal(CheckOutcome.PermissionDenied, (await Record((r, _) => r.Problem = AudioIssue.PermissionDenied)).Result.Outcome);
        Assert.Equal("verify.noise.microphoneBusy", (await Record((r, _) => r.Problem = AudioIssue.DeviceInUseExclusively)).Result.Summary.Key);
        Assert.Equal(CheckOutcome.NotConnected, (await Record((r, _) => r.HasMicrophone = false)).Result.Outcome);
        var skipped = await Record((_, _) => { }, p => p.Id == "noise.active" ? PromptReply.Skip : PromptReply.Continue);
        Assert.Equal((CheckOutcome.NotRun, "verify.noise.tooLittle"), (skipped.Result.Outcome, skipped.Result.Summary.Key));
        Assert.Single(_store.List()); // only the one that has something to compare
    }

    [Fact]
    public async Task Nobody_answers_and_the_microphone_is_not_open_for_ever()
    {
        var pc = new SimulatedPc("quiet-baseline", clock: _clock);
        var microphone = new PcMicrophone(pc);
        await using var hardware = pc.CreateHardwareMonitor();
        var run = new FakeRun(new FakeHost(microphone, null, _clock, _store, hardware), Request(NoiseSuspicion.Unknown), async (_, over) =>
        {
            await Task.Delay(Timeout.Infinite, over);
            return PromptReply.Continue;
        });
        var result = await NoiseChecks.Create(new SessionAnalyzer(), Texts, Short with { PatienceSeconds = 5 })[0].RunAsync(run, Token);
        Assert.Equal(CheckOutcome.NotRun, result.Outcome);
        Assert.True(microphone.AllClosed);
        Assert.Empty(_store.List());
    }

    // ------------------------------------------------------------------ feedback

    private static VerificationRun Diagnosed() => new()
    {
        Id = Guid.NewGuid(), Mode = VerificationMode.Noise,
        Noise = new NoiseObservation
        {
            Suspicion = NoiseSuspicion.Fan, DiagnosedUtc = Later,
            Diagnosis = new DiagnosisFacts { Headline = new("analysis.headline.nothing"), Sources = [new(NoiseSource.CpuFan, SupportLevel.Moderate)] },
        },
        Checks = [new CheckResult { Id = NoiseFeedback.CheckId, Group = CheckGroup.Noise, Outcome = CheckOutcome.NeedsConfirmation, Summary = new("verify.noise.feedback.none") }],
    };

    [Fact]
    public void Feedback_can_be_given_and_changed_later_and_never_touches_the_diagnosis()
    {
        var run = Diagnosed();
        var first = NoiseFeedback.Give(run, new UserFeedback { Verdict = FeedbackVerdict.Wrong, ActualSource = NoiseSource.Pump, Evidence = SourceEvidence.Guess, ActualText = " maybe the pump " }, Later.AddDays(1));
        Assert.Same(run.Noise!.Diagnosis, first.Noise!.Diagnosis);
        Assert.Equal((run.Noise.DiagnosedUtc, NoiseSuspicion.Fan), (first.Noise.DiagnosedUtc, first.Noise.Suspicion));
        Assert.Equal((CheckOutcome.NeedsConfirmation, false, "maybe the pump"), (first.Checks[0].Outcome, first.Noise.Feedback!.IsReference, first.Noise.Feedback.ActualText));
        var second = NoiseFeedback.Give(first, new UserFeedback { Verdict = FeedbackVerdict.Wrong, ActualSource = NoiseSource.Pump, Evidence = SourceEvidence.Technician }, Later.AddDays(9));
        Assert.Same(run.Noise.Diagnosis, second.Noise!.Diagnosis);
        Assert.Equal((CheckOutcome.Attention, true, Later.AddDays(9)), (second.Checks[0].Outcome, second.Noise.Feedback!.IsReference, second.Noise.Feedback.GivenUtc));
        // A clock that was set back does not turn the order around.
        Assert.Equal(Later, NoiseFeedback.Give(run, new UserFeedback { Verdict = FeedbackVerdict.CannotTell }, Later.AddDays(-3)).Noise!.Feedback!.GivenUtc);
    }

    [Fact]
    public async Task There_is_no_feedback_before_a_diagnosis()
    {
        var run = Diagnosed() with { Noise = new NoiseObservation { SessionId = Guid.NewGuid() } };
        Assert.Throws<InvalidOperationException>(() => NoiseFeedback.Give(run, new UserFeedback { Verdict = FeedbackVerdict.Correct }, Later));
        var fake = new FakeRun(new FakeHost(null!, null, _clock), Request(NoiseSuspicion.Fan), _ => throw new InvalidOperationException("asked too early"));
        fake.Update(_ => run);
        Assert.Equal(CheckOutcome.NotRun, (await new NoiseFeedbackCheck().RunAsync(fake, Token)).Outcome);
        Assert.Equal(CheckOutcome.NotRun, (await new NoiseAnalysisCheck(new SessionAnalyzer()).RunAsync(new FakeRun(new FakeHost(null!, null, _clock), Request(NoiseSuspicion.Fan), _ => PromptReply.Skip), Token)).Outcome);
    }

    [Theory]
    [InlineData(FeedbackVerdict.Correct, SourceEvidence.KnownSource, CheckOutcome.Passed)]
    [InlineData(FeedbackVerdict.Correct, SourceEvidence.Guess, CheckOutcome.NeedsConfirmation)]
    [InlineData(FeedbackVerdict.Correct, SourceEvidence.None, CheckOutcome.NeedsConfirmation)]
    [InlineData(FeedbackVerdict.PartlyCorrect, SourceEvidence.ComparisonTest, CheckOutcome.Attention)]
    [InlineData(FeedbackVerdict.Wrong, SourceEvidence.Guess, CheckOutcome.NeedsConfirmation)]
    [InlineData(FeedbackVerdict.CannotTell, SourceEvidence.Technician, CheckOutcome.NeedsConfirmation)]
    public void Only_a_tested_answer_counts(FeedbackVerdict verdict, SourceEvidence evidence, CheckOutcome expected) =>
        Assert.Equal(expected, NoiseFeedback.Judge(new UserFeedback { Verdict = verdict, Evidence = evidence }).Outcome);

    [Fact]
    public void Every_instruction_exists_in_both_languages()
    {
        var keys = new List<string>();
        foreach (var step in new[] { "environment", "idle", "idle.first", "idle.Charger", "recovery", "recovery.Charger" }.Concat(Enum.GetValues<NoiseSuspicion>().SelectMany(s => new[] { $"active.{s}", $"active.{s}.again" })))
            keys.AddRange([$"verify.noise.step.{step}.title", $"verify.noise.step.{step}.text"]);
        keys.AddRange(new[] { SessionConditions.Environment, SessionConditions.Idle, SessionConditions.Active, SessionConditions.Recovery }.Select(c => "verify.noise.condition." + c));
        foreach (var verdict in Enum.GetValues<FeedbackVerdict>())
        foreach (var evidence in Enum.GetValues<SourceEvidence>()) keys.Add(NoiseFeedback.Judge(new UserFeedback { Verdict = verdict, Evidence = evidence }).Summary.Key);
        foreach (var check in NoiseChecks.Create(new SessionAnalyzer(), Texts)) keys.AddRange([check.Info.Title.Key, check.Info.Description.Key]);
        foreach (var language in new[] { "en", "zh-CN" })
        foreach (var key in keys) Assert.True(Texts.HasKey(key, language), $"{language}: {key}");
    }

    /// <summary>A library that holds one recording and remembers the report that was stored for it.</summary>
    private sealed class OneSession(SessionData session) : ISessionStore
    {
        public AnalysisReport? Saved { get; private set; }
        public string RootPath => throw new NotSupportedException();
        public event Action? LibraryChanged { add { } remove { } }
        public SessionData Load(Guid id) => id == session.Manifest.Id ? session : throw new FileNotFoundException();
        public void SaveAnalysis(Guid id, AnalysisReport report) => Saved = report;
        public ISessionRecorder BeginSession(SessionManifest manifest, AnalysisConfig analysis, IReadOnlyList<SensorDescriptor> sensors, RecordingOptions options) => throw new NotSupportedException();
        public IReadOnlyList<SessionManifest> List() => throw new NotSupportedException();
        public SessionManifest? GetManifest(Guid id) => throw new NotSupportedException();
        public void UpdateDetails(Guid id, string name, string notes, IReadOnlyList<string>? tags = null) => throw new NotSupportedException();
        public void SaveEvents(Guid id, IReadOnlyList<TimelineEvent> events) => throw new NotSupportedException();
        public void Delete(Guid id) => throw new NotSupportedException();
        public Task ExportAsync(Guid id, string destinationPath, SessionExportOptions options, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Guid> ImportAsync(string sourcePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IReadOnlyList<Guid> RecoverInterrupted() => throw new NotSupportedException();
        public long GetTotalSizeBytes() => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class Watched(ISessionAnalyzer inner) : ISessionAnalyzer
    {
        public SessionData? Session { get; private set; }
        public AnalysisOptions? Options { get; private set; }
        public AnalysisReport Analyze(SessionData session, AnalysisOptions options, CancellationToken cancellationToken = default)
        {
            (Session, Options) = (session, options);
            return inner.Analyze(session, options, cancellationToken);
        }
    }
}
