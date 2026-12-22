using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Simulation;
using NoiseTrace.Storage;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Engine.Noise;
using NoiseTrace.Verification.Engine.SoundChain;
using NoiseTrace.Verification.Packages;

namespace NoiseTrace.Verification.Tests.Sound;

/// <summary>Test sounds and the noise test under the real runner, up to the package.</summary>
public sealed class RunnerSoundTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly JsonLocalizer Texts = new JsonLocalizer().RegisterAssembly(typeof(VerificationEngine).Assembly).RegisterAssembly(typeof(VerificationPackages).Assembly);
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "noisetrace-chain-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Host(IAudioDeviceService audio, ISpeakerOutput? speaker, IClock clock, ISessionStore sessions, IHardwareMonitor hardware, string temporary) : IVerificationHost
    {
        public DataOrigin Origin => DataOrigin.Simulated;
        public IAudioDeviceService AudioDevices => audio;
        public IHardwareMonitor Hardware => hardware;
        public ISessionStore Sessions => sessions;
        public ISpeakerOutput? Speaker => speaker;
        public IClock Clock => clock;
        public string TemporaryDirectory => temporary;
        public Task<IAsyncDisposable?> BorrowAudioAsync(CancellationToken cancellationToken) => Task.FromResult<IAsyncDisposable?>(new Loan());
        private sealed class Loan : IAsyncDisposable { public ValueTask DisposeAsync() => ValueTask.CompletedTask; }
    }

    private sealed class User(Func<VerificationPrompt, PromptReply> answer) : IVerificationUser
    {
        public Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken) => Task.FromResult(answer(prompt));
    }

    private async Task<(VerificationRun Run, VerificationStore Store)> RunAsync(IAudioDeviceService audio, ISpeakerOutput? speaker, FastClock clock, SessionStore sessions, VerificationRequest request, Func<VerificationPrompt, PromptReply> answer, SimulatedPc pc)
    {
        await using var hardware = pc.CreateHardwareMonitor();
        var host = new Host(audio, speaker, clock, sessions, hardware, Path.Combine(_folder, "Temp"));
        var store = new VerificationStore(Path.Combine(_folder, "Runs"), Path.Combine(_folder, "Temp"), sessions);
        IReadOnlyList<ICheck> checks = [.. SoundChainChecks.All, .. NoiseChecks.Create(new SessionAnalyzer(), Texts, new NoiseTestOptions { EnvironmentSeconds = 2, IdleSeconds = 5, ActiveSeconds = 6, RecoverySeconds = 4, SettleSeconds = 0.3 })];
        var runner = new VerificationRunner(checks, () => host, store, clock);
        Assert.Equal(8, runner.Plan(new VerificationRequest { Mode = VerificationMode.SoundChain, WithTestSounds = true }).Count);
        Assert.Equal(["noise.record", "noise.analysis", "noise.feedback"], runner.Plan(new VerificationRequest { Mode = VerificationMode.Noise }).Select(c => c.Id));
        Assert.True(runner.Plan(new VerificationRequest { Mode = VerificationMode.Noise, Rounds = 5 })[0].ExpectedSeconds > runner.Plan(new VerificationRequest { Mode = VerificationMode.Noise, Rounds = 1 })[0].ExpectedSeconds + 39);
        return (await runner.RunAsync(request, new User(answer), cancellationToken: Token), store);
    }

    [Fact]
    public async Task The_sound_chain_runs_from_the_yes_to_the_package()
    {
        var clock = new FastClock(14);
        var room = new SimulatedRoom(new RoomSettings(), clock);
        using var sessions = new SessionStore(Path.Combine(_folder, "Library"));
        var pc = new SimulatedPc("quiet-baseline", clock: clock);
        var refused = await RunAsync(room, room, clock, sessions, new VerificationRequest { Mode = VerificationMode.SoundChain }, _ => throw new InvalidOperationException("asked without need"), pc);
        Assert.All(refused.Run.Checks, c => Assert.Equal(CheckOutcome.NotRun, c.Outcome));
        Assert.Empty(room.PlayedPeaksDb);

        var (run, _) = await RunAsync(room, room, clock, sessions, new VerificationRequest { Mode = VerificationMode.SoundChain, WithTestSounds = true }, p => new PromptReply { OptionId = p.Id == "chain.start" ? "start" : "ok" }, pc);
        Assert.Equal(8, run.Checks.Count);
        Assert.All(run.Checks, c => Assert.True(c.Outcome == CheckOutcome.Passed, $"{c.Id} {c.Outcome} {c.Summary} {c.Error}"));
        Assert.Equal((0, false), (room.OpenMicrophones, room.IsPlaying));

        var packages = new VerificationPackages(english: Texts);
        var preview = packages.Preview(run, new PackageOptions());
        Assert.DoesNotContain(preview.Lines, l => l.Name.Key.EndsWith(".unknown")); // every fact of these checks is known to be harmless
        Assert.DoesNotContain("X9000", preview.Json); // the names of microphone and loudspeaker stay here
        Assert.DoesNotContain("Y7", preview.Json);
        await packages.ExportAsync(run, new PackageOptions(), Path.Combine(_folder, "a.ntverify"), Token);
        var read = await packages.ReadAsync(Path.Combine(_folder, "a.ntverify"), Token);
        Assert.Equal(run.Checks.Select(c => (c.Id, c.Outcome, c.Measurements.Count)), read.Run!.Checks.Select(c => (c.Id, c.Outcome, c.Measurements.Count)));
        Assert.Equal(DataOrigin.Simulated, read.Run.Origin);
    }

    [Fact]
    public async Task A_noise_test_keeps_its_sound_only_on_request_and_can_be_answered_later()
    {
        var clock = new FastClock(8);
        var pc = new SimulatedPc("gpu-coil-whine", clock: clock) { Controls = new SimulationControls { Workload = Workload.Idle } };
        using var sessions = new SessionStore(Path.Combine(_folder, "Library"));
        var (run, store) = await RunAsync(new PcMicrophone(pc), null, clock, sessions, new VerificationRequest { Mode = VerificationMode.Noise, Suspicion = NoiseSuspicion.Fan, Rounds = 1, KeepAudio = true }, p =>
        {
            if (p.Id == "noise.active") pc.Controls = pc.Controls with { Workload = Workload.Game };
            if (p.Id == "noise.recovery") pc.Controls = pc.Controls with { Workload = Workload.Idle };
            return p.Kind == PromptKind.Feedback || p.Id.EndsWith(".mark") ? PromptReply.Skip : PromptReply.Continue;
        }, pc);
        Assert.All(run.Checks.Take(2), c => Assert.True(c.Outcome is CheckOutcome.Passed or CheckOutcome.Attention, $"{c.Id} {c.Outcome} {c.Summary} {c.Error}"));
        Assert.Equal(CheckOutcome.NeedsConfirmation, run.Checks[2].Outcome);
        Assert.NotNull(run.Noise!.Diagnosis);

        // Days later, from the list of earlier runs.
        var later = NoiseFeedback.Give(store.Get(run.Id)!, new UserFeedback { Verdict = FeedbackVerdict.Wrong, Evidence = SourceEvidence.ComparisonTest }, clock.UtcNow.AddDays(3));
        store.Save(later);
        var stored = new VerificationStore(Path.Combine(_folder, "Runs"), Path.Combine(_folder, "Temp"), sessions).Get(run.Id)!;
        Assert.Equal((CheckOutcome.Attention, FeedbackVerdict.Wrong), (stored.Checks[2].Outcome, stored.Noise!.Feedback!.Verdict));
        Assert.Equal(run.Noise.Diagnosis!.Headline.Key, stored.Noise.Diagnosis!.Headline.Key);

        var packages = new VerificationPackages(null, id => sessions.Load(id).AudioPath, Texts);
        await packages.ExportAsync(stored, new PackageOptions { Audio = true }, Path.Combine(_folder, "a.ntverify"), Token);
        Assert.True((await packages.ReadAsync(Path.Combine(_folder, "a.ntverify"), Token)).HasAudio);
        await packages.ExportAsync(stored, new PackageOptions(), Path.Combine(_folder, "a.ntverify"), Token);
        Assert.False((await packages.ReadAsync(Path.Combine(_folder, "a.ntverify"), Token)).HasAudio);
    }
}