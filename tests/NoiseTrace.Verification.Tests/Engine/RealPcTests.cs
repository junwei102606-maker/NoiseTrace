using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Hardware;
using NoiseTrace.Hardware.Windows;
using NoiseTrace.Reporting;
using NoiseTrace.Storage;
using NoiseTrace.Verification.Engine;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>The validation on the PC the tests run on, in real time, with whatever is connected to it. Prints what it found.</summary>
[Trait("Category", "Hardware"), System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class RealPcTests(ITestOutputHelper output)
{
    private sealed class RealHost(string folder) : IVerificationHost, IAsyncDisposable
    {
        private readonly HardwareMonitor _hardware = WindowsHardware.CreateMonitor();
        private readonly WasapiDeviceService _devices = new();
        private readonly SessionStore _sessions = new(Path.Combine(folder, "library"));

        public DataOrigin Origin => DataOrigin.Real;
        public IAudioDeviceService AudioDevices => _devices;
        public IHardwareMonitor Hardware => _hardware;
        public ISessionStore Sessions => _sessions;
        public ISpeakerOutput? Speaker => null;
        public IClock Clock => MonotonicClock.Shared;
        public string TemporaryDirectory => Path.Combine(folder, "temp");
        public Task<IAsyncDisposable?> BorrowAudioAsync(CancellationToken cancellationToken) => Task.FromResult<IAsyncDisposable?>(new MemoryStream());

        public async ValueTask DisposeAsync()
        {
            await _hardware.DisposeAsync();
            _devices.Dispose();
            _sessions.Dispose();
        }
    }

    private async Task<VerificationRun> RunAsync(VerificationRequest request)
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-real-").FullName;
        try
        {
            await using var host = new RealHost(folder);
            Bench.Texts.RegisterAssembly(typeof(WindowsHardware).Assembly);
            var checks = EngineChecks.Create(new ReportExporter(Bench.Texts), new SessionAnalyzer(), Bench.Texts);
            var run = await new VerificationRunner(checks, () => host, new VerificationStore(Path.Combine(folder, "runs"), host.TemporaryDirectory, host.Sessions)).RunAsync(request, new FakeUser(), cancellationToken: TestContext.Current.CancellationToken);
            output.WriteLine($"{run.Mode}: {run.Overall} after {run.Seconds:0} s, {run.System.OsVersion}, {run.System.Microphones.Count} microphones, {run.System.Sensors.Count(s => s.Missing is null)} kinds of readings");
            output.WriteLine(Bench.Describe(run));
            Bench.Speaks(run);
            Assert.False(Directory.Exists(host.TemporaryDirectory));
            Assert.Empty(host.Sessions.List());
            Assert.All(run.Checks, c => Assert.False(c.Error is not null || c.Origin != DataOrigin.Real && c.Id != "sensors.failure", $"{c.Id}: {c.Error}"));
            return run;
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task Quick_mode()
    {
        var run = await RunAsync(new VerificationRequest { Mode = VerificationMode.Quick });
        Assert.Equal(CheckOutcome.Passed, run.Checks.Single(c => c.Id == "signal.spectrum").Outcome);
        // Without a microphone nothing about sound may look like a success.
        if (!run.System.Microphones.Any(m => m.IsActive)) Assert.All(run.Checks.Where(c => c.Group == CheckGroup.Audio), c => Assert.Equal(CheckOutcome.NotConnected, c.Outcome));
    }

    /// <summary>Nobody is there to help, so the steps of the user are skipped. A minute instead of five.</summary>
    [Fact]
    public async Task Full_mode_without_a_user()
    {
        var run = await RunAsync(new VerificationRequest { Mode = VerificationMode.Full, ContinuousSeconds = 60 });
        foreach (var id in (string[])["load.change", "audio.unplug", "audio.samplerates"]) Assert.NotEqual(CheckOutcome.Passed, run.Checks.Single(c => c.Id == id).Outcome);
    }
}
