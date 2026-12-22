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
using NoiseTrace.Reporting;
using NoiseTrace.Verification.Engine;
using static NoiseTrace.Verification.Tests.Engine.Bench;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>Readings that are missing, hang or fail, and disks that are full.</summary>
public class SensorAndStorageTests
{
    [Fact]
    public async Task Missing_and_hanging_sensors_are_explained()
    {
        string[] ids = ["sensors.list", "sensors.refresh", "performance.load"];
        await using var host = new FakeHost(speed: 25, microphone: false);

        host.Hardware_ = new FakeHardware(host.Clock) { Sensors = [], Providers = [], Unavailable = [new(SensorRole.CpuLoad, HardwareKind.Cpu, UnavailableReason.VirtualMachine)] };
        var run = await RunAsync(host, ids);
        Assert.Equal([CheckOutcome.NotSupported, CheckOutcome.NotSupported, CheckOutcome.Attention], run.Checks.Select(c => c.Outcome));
        Assert.Equal("hardware.reason.VirtualMachine.hint", run.Checks[0].Causes.Single().Key);

        host.Hardware_ = new FakeHardware(host.Clock) { Sensors = [FakeHardware.Standard[0]], Unavailable = [new(SensorRole.GpuPower, HardwareKind.Gpu, UnavailableReason.NeedsElevation)] };
        run = await RunAsync(host, ids);
        Assert.Equal((CheckOutcome.Attention, "verify.result.sensors.list.loadOnly"), (run.Checks[0].Outcome, run.Checks[0].Summary.Key));
        Assert.Contains(run.Checks[0].Advice, a => a.Key == "verify.do.administrator");

        host.Hardware_ = new FakeHardware(host.Clock) { Hangs = true };
        run = await RunAsync(host, ids);
        Assert.Equal((CheckOutcome.Failed, "verify.result.sensors.refresh.silent"), (run.Checks[1].Outcome, run.Checks[1].Summary.Key));

        host.Hardware_ = new FakeHardware(host.Clock) { Frozen = true };
        Assert.Equal("verify.result.sensors.refresh.frozen", (await RunAsync(host, ids)).Checks[1].Summary.Key);

        host.Hardware_ = new FakeHardware(host.Clock) { InitializeError = new UnauthorizedAccessException("C:\\Users\\Somebody") };
        run = await RunAsync(host, ids);
        Assert.All(run.Checks, c => Assert.Equal(CheckOutcome.Failed, c.Outcome));
        Assert.StartsWith("UnauthorizedAccessException 0x80070005", run.Checks[0].Error);
        Assert.Equal(0, host.Hardware_.Starts);
    }

    [Fact]
    public async Task A_monitor_that_was_running_keeps_running()
    {
        await using var host = new FakeHost(speed: 25);
        await host.Hardware_.StartAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        var checks = EngineChecks.Create(new ReportExporter(Texts), null, Texts, options: Short);
        var run = await new VerificationRunner(checks, () => host, new VerificationStore(host.RunFolder), host.Clock).RunAsync(Only("sensors.refresh"), new FakeUser(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(host.Hardware_.IsRunning);
        Assert.Equal(1, host.Hardware_.Starts);
        Assert.Equal(2, Value(run.Checks[0], "reading_interval"), 1.0); // and at its own pace
    }

    [Fact]
    public async Task A_reading_that_fails_for_real_replaces_the_stand_in()
    {
        await using var host = new FakeHost();
        var run = await RunAsync(host, Only("audio.continuous", "sensors.failure"), progress: new Act(p => p.LevelDb > -90, () => _ = Task.Run(async () =>
        {
            host.Hardware_.PowerLost = false;
            await Task.Delay(200);
            host.Hardware_.PowerLost = true;
            await Task.Delay(250);
            host.Hardware_.PowerLost = false;
        })));
        Assert.True(Of(run, "sensors.failure").Summary.Key == "verify.result.sensors.failure.observed", Describe(run));

        run = await RunAsync(host, "sensors.failure");
        Assert.True(run.Checks[0] is { Outcome: CheckOutcome.Passed, Summary.Key: "verify.result.sensors.failure.standIn", Origin: DataOrigin.Simulated }, Describe(run));
        Assert.True(Value(run.Checks[0], "readings_lost") > 0);
    }

    [Fact]
    public async Task A_full_disk_is_named_as_the_cause()
    {
        await using var host = new FakeHost(speed: 25);
        host.Library.Full = true;
        var run = await RunAsync(host, "storage.session", "audio.continuous", "storage.exports");
        foreach (var c in run.Checks) Assert.True(c.Outcome == CheckOutcome.Failed && c.Causes.Any(t => t.Key == "verify.why.diskFull") && c.Error!.Contains("0x80070070"), Describe(run));
        Assert.True(Value(run.Checks[1], "recorded") > 10); // the sound itself was measured all the same

        host.Library.Full = false;
        host.Library.FullAfterFrames = 20;
        run = await RunAsync(host, "audio.continuous");
        Assert.True(run.Checks[0] is { Outcome: CheckOutcome.Failed, Summary.Key: "verify.result.audio.continuous.notStored" }, Describe(run));
    }

    [Fact]
    public async Task One_export_that_fails_does_not_hide_the_others()
    {
        await using var host = new FakeHost();
        host.Library.ExportFails = true;
        var run = await RunAsync(host, "storage.exports");
        var c = run.Checks[0];
        Assert.Equal(CheckOutcome.Failed, c.Outcome);
        Assert.Equal((9.0, 8.0), (Value(c, "exports"), Value(c, "exports_ok")));
        Assert.StartsWith("ntsession: IOException 0x80070070", c.Facts["files_bad"]);
        Assert.Contains("PDF", c.Facts["files_ok"]);
    }

    [Fact]
    public void Broken_files_are_recognised()
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-files-").FullName;
        try
        {
            string With(string text) { var p = Path.Combine(folder, "f"); File.WriteAllText(p, text); return p; }
            Assert.Null(ExportedFiles.Html(With("<!DOCTYPE html><html>NoiseTrace</html>\n")));
            Assert.Equal("end", ExportedFiles.Html(With("<!DOCTYPE html><html>NoiseTrace")));
            Assert.Equal("start", ExportedFiles.Pdf(With("%PDF")));
            Assert.Equal("end", ExportedFiles.Pdf(With("%PDF-1.7" + new string('x', 3000))));
            Assert.Equal("rows", ExportedFiles.Csv(With("a,b\n1,2\n"), 2));
            Assert.Null(ExportedFiles.Csv(With("a,b\n1,2\n"), 1));
            Assert.Equal("start", ExportedFiles.Png(With(new string('x', 200)), 1, 1));
            Assert.ThrowsAny<JsonException>(() => ExportedFiles.Json(With("{ \"a\": ")));
            Assert.ThrowsAny<InvalidDataException>(() => ExportedFiles.Zip(With("PK")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
