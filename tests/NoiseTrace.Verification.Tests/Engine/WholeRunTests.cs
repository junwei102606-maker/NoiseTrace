using System.Text.Json;
using System.Text.RegularExpressions;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;
using NoiseTrace.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting;
using NoiseTrace.Simulation;
using NoiseTrace.Verification.Engine;
using static NoiseTrace.Verification.Tests.Engine.Bench;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>Whole runs: quick, on the demo PC, skipped, paused and cancelled.</summary>
public class WholeRunTests
{
    [Fact]
    public async Task The_quick_mode_passes_on_a_pc_that_works()
    {
        await using var host = new FakeHost();
        var progress = new Levels();
        var run = await RunAsync(host, new VerificationRequest { Mode = VerificationMode.Quick }, progress: progress);

        // The speed of the test PC decides about this one; the PC of this test is under load.
        Same(CheckOutcome.Passed, run, "performance.basic", "system.windows", "storage.session");
        Assert.True(Of(run, "storage.session").Outcome is CheckOutcome.Passed or CheckOutcome.Attention, Describe(run));
        Assert.Equal(11, run.Checks.Count);
        Assert.Equal(1, host.Devices.Opened); // three checks, one recording
        Assert.Equal(1, host.Loans);
        Assert.InRange(Value(Of(run, "audio.quality"), "level"), -50, -35);
        Assert.Equal(32000, Value(Of(run, "audio.capture"), "sample_rate"));
        Assert.True(Value(Of(run, "signal.spectrum"), "frequency_error") < 0.2);
        Assert.Equal("Test processor", run.System.CpuName);
        Assert.Equal("Microphone of somebody", run.System.Microphones.Single().Name);
        Assert.Contains(run.System.Sensors, s => s is { Role: SensorRole.CpuTemperature, Missing: UnavailableReason.NeedsDriver });
        Assert.Contains(progress.Seen, l => l is > -70 and < -20); // the user can see that somebody listens
        Assert.True(double.IsNaN(progress.Seen[^1]));
        Assert.All(run.Checks, c => Assert.Equal(DataOrigin.Simulated, c.Origin));
    }

    private sealed class Levels : IProgress<VerificationProgress>
    {
        public readonly List<double> Seen = [];
        public void Report(VerificationProgress value) => Seen.Add(value.LevelDb);
    }

    [Fact]
    public async Task Whoever_skips_every_step_gets_not_run_and_no_success()
    {
        await using var host = new FakeHost();
        host.Devices.Add(new FakeMicrophone("mic-2") { IsDefault = false }).Plugged = false;
        var user = new FakeUser();
        var run = await RunAsync(host, Only("audio.samplerates", "audio.continuous", "load.change", "performance.background", "audio.switch", "audio.unplug"), user);
        Same(CheckOutcome.NotRun, run, "audio.continuous");
        Assert.Equal(CheckOutcome.Passed, Of(run, "audio.continuous").Outcome);
        Assert.Equal(["exclusive", "background.wait", "load", "secondMicrophone", "unplug"], user.Asked);
        Assert.DoesNotContain(host.Devices.Options, o => o.ExclusiveMode);
    }

    /// <summary>The demo of the app supplies its own simulated PC. A user who tries the validation there has to see it work, and see that it is simulated.</summary>
    [Fact]
    public async Task The_simulated_pc_of_the_demo_works_as_well()
    {
        await using var host = new FakeHost(speed: 4);
        var pc = new SimulatedPc(clock: host.Clock);
        await using var hardware = pc.CreateHardwareMonitor();
        var demo = new Demo(host, pc, hardware);
        var checks = EngineChecks.Create(new ReportExporter(Texts), new SessionAnalyzer(), Texts, options: Short);
        var run = await new VerificationRunner(checks, () => demo, new VerificationStore(host.RunFolder, host.TemporaryDirectory, host.Library), host.Clock)
            .RunAsync(new VerificationRequest { Mode = VerificationMode.Quick }, new FakeUser(), cancellationToken: TestContext.Current.CancellationToken);
        Speaks(run);
        Assert.True(run.Overall is CheckOutcome.Passed or CheckOutcome.Attention && run.Count(CheckOutcome.Passed) >= 9, Describe(run));
        Assert.Equal(DataOrigin.Simulated, run.Origin);
        Assert.All(run.Checks, c => Assert.Equal(DataOrigin.Simulated, c.Origin));
        Assert.Empty(host.Left);
        TestContext.Current.TestOutputHelper?.WriteLine(Describe(run));
    }

    private sealed class Demo(FakeHost host, SimulatedPc pc, SimulatedHardwareMonitor hardware) : IVerificationHost, IAudioDeviceService
    {
        public DataOrigin Origin => DataOrigin.Simulated;
        public IAudioDeviceService AudioDevices => this;
        public IHardwareMonitor Hardware => hardware;
        public ISessionStore Sessions => host.Library;
        public ISpeakerOutput? Speaker => null;
        public IClock Clock => host.Clock;
        public string TemporaryDirectory => host.TemporaryDirectory;
        public Task<IAsyncDisposable?> BorrowAudioAsync(CancellationToken cancellationToken) => host.BorrowAudioAsync(cancellationToken);
        public IReadOnlyList<AudioDeviceInfo> GetDevices() => [pc.CreateAudioSource().Device];
        public AudioDeviceInfo? GetDefaultDevice() => GetDevices()[0];
        public event Action? DevicesChanged { add { } remove { } }
        public IAudioSource Open(string? deviceId, AudioCaptureOptions options) => pc.CreateAudioSource();
        public Tristate MicrophoneAccessAllowed => Tristate.Yes;
        public bool OpenPrivacySettings() => false;
        public bool OpenSoundSettings() => false;
        public void Dispose() { }
    }

    /// <summary>Cancelled at many moments of the full programme: nothing may be open or left behind, wherever it hits.</summary>
    [Fact]
    public async Task Cancelling_at_any_moment_leaves_nothing_behind()
    {
        await Task.WhenAll(Enumerable.Range(0, 12).Select(async i =>
        {
            await using var host = new FakeHost();
            host.Devices.Add(new FakeMicrophone("mic-2") { IsDefault = false });
            using var cancel = new CancellationTokenSource();
            var user = new FakeUser { Otherwise = PromptReply.Continue };
            string[] stages = ["system.hardware", "sensors.refresh", "audio.capture", "signal.spectrum", "storage.session", "audio.samplerates", "audio.continuous", "sensors.failure", "storage.replay", "storage.exports", "audio.switch", "audio.unplug"];
            var ids = stages.Take(i + 1).Skip(Math.Max(0, i - 1)).ToArray(); // the one before and the one that is hit
            var run = await RunAsync(host, Only(ids), user, cancellation: cancel.Token, progress: new Act(p => p.Current?.Id == stages[i], () => cancel.CancelAfter(20 + 7 * i)));
            Assert.All(run.Checks, c => Assert.NotEqual(CheckOutcome.Failed, c.Outcome));
            if (run.Cancelled) Assert.Equal("verify.run.cancelled", run.Checks[^1].Summary.Key);
        }));
    }

    /// <summary>A pause asked for in the middle of every check: when it begins, no microphone is open, and afterwards everything goes on.</summary>
    [Fact]
    public async Task Pausing_at_any_moment_closes_the_microphone()
    {
        await using var host = new FakeHost();
        host.Devices.Add(new FakeMicrophone("mic-2") { IsDefault = false });
        VerificationRunner runner = null!;
        var open = new List<int>();
        var asked = new HashSet<string>();
        var progress = new Always(p =>
        {
            if (p.IsPaused)
            {
                open.Add(host.Devices.Open_);
                runner.Resume();
            }
            else if (p.Current is { } c && asked.Add(c.Id))
            {
                runner.Pause();
            }
        });
        string[] ids = ["sensors.refresh", "audio.capture", "audio.quality", "audio.samplerates", "audio.continuous", "audio.clock", "storage.exports", "audio.switch", "performance.memory"];
        runner = Bench.Runner(host);
        var run = await runner.RunAsync(Only(ids), new FakeUser { Otherwise = PromptReply.Continue }, progress, TestContext.Current.CancellationToken);
        Assert.True(open.Count >= 5, $"{open.Count} pauses");
        Assert.All(open, n => Assert.Equal(0, n));
        Same(CheckOutcome.Passed, run, "performance.memory");
        Assert.Empty(host.Left);
    }

    private sealed class Always(Action<VerificationProgress> action) : IProgress<VerificationProgress>
    {
        public void Report(VerificationProgress value) => action(value);
    }

    [Fact]
    public async Task An_unanswered_prompt_ends_with_the_run()
    {
        await using var host = new FakeHost(speed: 25);
        using var cancel = new CancellationTokenSource();
        var user = new FakeUser().Does("unplug", () => cancel.CancelAfter(50));
        var run = await RunAsync(host, Only("audio.unplug"), user, cancellation: cancel.Token);
        Assert.True(run.Cancelled);

        // And by itself after a while, when nobody is there.
        run = await RunAsync(host, Only("audio.unplug"), new FakeUser().Does("unplug", () => { }), Short with { PromptSeconds = 5 });
        Assert.Equal((CheckOutcome.NotRun, "verify.result.audio.unplug.skipped"), (run.Checks[0].Outcome, run.Checks[0].Summary.Key));
    }
}
