using System.Diagnostics;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Storage.Tests;

[Collection(nameof(Alone))]
public sealed class LongSessionTests
{
    /// <summary>
    /// Two hours at the real rates of a 48 kHz session (11.7 frames and columns, 250 envelope values, one sample of 40
    /// sensors per second), written as fast as the disk takes them. Prints size, writing and loading time.
    /// </summary>
    [Fact]
    public async Task Two_hours()
    {
        const int seconds = 7200, sensors = 40;
        var frames = (int)(seconds * Sample.Config.FrameRate);
        using var library = new TempLibrary();
        var recorder = library.Store.BeginSession(Sample.Manifest(), Sample.Config, Sample.Sensors(sensors), new RecordingOptions());
        var health = (ISessionRecorderDiagnostics)recorder;
        var kept = Enumerable.Range(0, 64).Select(i => Sample.Frame(i, 8)).ToArray(); // content does not matter for speed
        var column = Sample.Column(3);
        var envelope = new float[250];
        Array.Fill(envelope, 0.25f);

        var writing = Stopwatch.StartNew();
        var frame = 0;
        for (var second = 0; second < seconds; second++)
        {
            for (; frame < frames && Sample.FrameTime(frame) < second + 1; frame++)
            {
                kept[frame % 64].Time = Sample.FrameTime(frame);
                recorder.AppendFeature(kept[frame % 64]);
                recorder.AppendSpectrogramColumn(Sample.FrameTime(frame), column);
            }
            recorder.AppendEnvelope(second, envelope, envelope);
            recorder.AppendTelemetry(Sample.Telemetry(second, sensors));
            if (health.QueueFill > 0.5) Assert.True(health.WaitForDrain(TimeSpan.FromSeconds(30)));
        }
        var manifest = await recorder.CompleteAsync();
        writing.Stop();
        Assert.False(health.Loss.Any);
        Assert.Equal(seconds, manifest.DurationSeconds, 0);

        library.Store.Load(manifest.Id); // once for the JIT
        GC.Collect();
        var allocated = GC.GetTotalAllocatedBytes();
        var loading = Stopwatch.StartNew();
        var data = library.Store.Load(manifest.Id);
        loading.Stop();
        allocated = GC.GetTotalAllocatedBytes() - allocated;
        Assert.Equal(frame, data.Features!.Count);
        Assert.Equal(frame, data.Spectrogram!.Columns);
        Assert.Equal(seconds * 250, data.Envelope!.Count);
        Assert.Equal(seconds, data.Telemetry.Count);
        Assert.Equal(sensors, data.Telemetry.Values.Length);

        // Recovery has to read all of it.
        File.WriteAllBytes(library.FileOf(manifest.Id, "manifest.json"), SessionJson.Serialize(manifest with { State = SessionState.Recording }));
        library.Reopen();
        var recovering = Stopwatch.StartNew();
        Assert.Equal([manifest.Id], library.Store.RecoverInterrupted());
        recovering.Stop();

        var path = Path.Combine(library.Base, "x.ntsession");
        var exporting = Stopwatch.StartNew();
        await library.Store.ExportAsync(manifest.Id, path, new SessionExportOptions());
        exporting.Stop();

        var megabytes = manifest.SizeBytes / 1048576.0;
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"2 h: {megabytes:0.0} MB on disk ({megabytes / 2:0.0} MB per hour), written in {writing.Elapsed.TotalSeconds:0.00} s, loaded in {loading.ElapsedMilliseconds} ms " +
            $"({allocated / 1048576.0:0} MB allocated), recovered in {recovering.ElapsedMilliseconds} ms, exported in {exporting.Elapsed.TotalSeconds:0.0} s");
        foreach (var file in new DirectoryInfo(library.Store.GetSessionDirectory(manifest.Id)).GetFiles())
            TestContext.Current.TestOutputHelper.WriteLine($"  {file.Name,-16} {file.Length / 1048576.0 / 2,6:0.00} MB per hour");
        Assert.InRange(megabytes / 2, 10, 40);
        Assert.InRange(loading.ElapsedMilliseconds, 0, 3000); // far above the measured time, so that a busy machine passes
    }

    [Fact]
    public async Task A_thousand_sessions_are_listed_at_once()
    {
        using var library = new TempLibrary();
        var id = (await Sample.RecordAsync(library.Store, 3)).Id;
        var manifest = SessionJson.ReadManifestFile(library.FileOf(id, "manifest.json"))!;
        for (var i = 0; i < 1000; i++)
        {
            var copy = manifest with { Id = Guid.NewGuid(), Name = "s" + i };
            Directory.CreateDirectory(library.Store.GetSessionDirectory(copy.Id));
            File.WriteAllBytes(library.FileOf(copy.Id, "manifest.json"), SessionJson.Serialize(copy));
        }
        var first = Stopwatch.StartNew();
        Assert.Equal(1001, library.Reopen().List().Count);
        first.Stop();
        var second = Stopwatch.StartNew();
        Assert.Equal(1001, library.Reopen().List().Count);
        second.Stop();
        TestContext.Current.TestOutputHelper!.WriteLine($"1000 sessions: {first.ElapsedMilliseconds} ms to index, {second.ElapsedMilliseconds} ms to open with the index");
        Assert.InRange(second.ElapsedMilliseconds, 0, 3000);
    }

    [Fact]
    public async Task Redacting_a_large_report_is_quick()
    {
        using var library = new TempLibrary();
        var id = (await Sample.RecordAsync(library.Store, 3, sensors: Sample.Sensors(40))).Id;
        var filler = new Filler();
        var report = filler.Create<AnalysisReport>();
        library.Store.SaveAnalysis(id, report with { Associations = [.. Enumerable.Range(0, 4000).Select(i => report.Associations[i % 3])] });
        var clock = Stopwatch.StartNew();
        await library.Store.ExportAsync(id, Path.Combine(library.Base, "x.ntsession"), new SessionExportOptions { Redaction = RedactionOptions.Everything });
        TestContext.Current.TestOutputHelper!.WriteLine($"Redacted export of 4000 associations: {clock.ElapsedMilliseconds} ms");
        Assert.InRange(clock.ElapsedMilliseconds, 0, 5000);
    }
}
