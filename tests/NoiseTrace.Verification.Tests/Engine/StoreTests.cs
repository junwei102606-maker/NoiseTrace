using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Verification.Engine;

namespace NoiseTrace.Verification.Tests.Engine;

public sealed class StoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("noisetrace-runs-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static VerificationRun Complete(DateTimeOffset? started = null) => new()
    {
        Id = Guid.NewGuid(), Mode = VerificationMode.Full, StartedUtc = started ?? DateTimeOffset.UnixEpoch, Seconds = 12.5, AppVersion = "0.12.0", Origin = DataOrigin.Simulated, Notes = "风扇 \"laut\"",
        System = new SystemFacts
        {
            OsVersion = "Windows 11 26300", GpuNames = ["A", "B"], MemoryMegabytes = 32768, Microphones = [new MicrophoneFacts { Name = "M", SampleRates = [48000], Raw = Core.Audio.Tristate.Yes }],
            Sensors = [new SensorFacts(SensorRole.CpuFanRpm, HardwareKind.Cooling, 0, null, UnavailableReason.NeedsDriver)],
        },
        Checks =
        [
            new CheckResult
            {
                Id = "a", Group = CheckGroup.Audio, Outcome = CheckOutcome.Attention, Summary = new LocalizedText("verify.x", 1, new LocalizedText("inner", 2)), Causes = [new("why")], Advice = [new("do")],
                Measurements = [new("level", -31.25, "dBFS")], Facts = new Dictionary<string, string> { ["format"] = "48000 Hz" }, Origin = DataOrigin.Simulated, Seconds = 1.5, Error = "IOException 0x1",
            },
        ],
        Performance = [new PerformancePoint(1, 2, 3, 4, 5)],
        Noise = new NoiseObservation
        {
            Suspicion = NoiseSuspicion.Pump, Feedback = new UserFeedback { Verdict = FeedbackVerdict.PartlyCorrect, ActualSource = NoiseSource.Pump, Evidence = SourceEvidence.KnownSource },
            Diagnosis = new DiagnosisFacts { Headline = new("h"), Traits = SoundTraits.Hum | SoundTraits.HighTone, BandLevels = new Dictionary<string, float[]> { ["idle"] = [1.5f, float.NaN] }, BandCentersHz = [100, 125] },
        },
    };

    [Fact]
    public void A_run_comes_back_as_it_was_saved()
    {
        var store = new VerificationStore(_folder);
        var changes = 0;
        store.Changed += () => changes++;
        var run = Complete();
        store.Save(run);
        store.Save(run with { Notes = "2" });
        var newer = Complete(DateTimeOffset.UnixEpoch.AddDays(1));
        store.Save(newer);
        store.Save(run);

        var fresh = new VerificationStore(_folder);
        Assert.Equal([newer.Id, run.Id], fresh.List().Select(r => r.Id));
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(run, RunJson.Options), System.Text.Json.JsonSerializer.Serialize(fresh.Get(run.Id), RunJson.Options));
        Assert.Equal(CheckOutcome.Attention, fresh.Get(run.Id)!.Overall);
        Assert.Equal(SoundTraits.Hum | SoundTraits.HighTone, fresh.Get(run.Id)!.Noise!.Diagnosis!.Traits);
        Assert.Equal(4, changes);

        store.Delete(run.Id);
        store.Delete(run.Id);
        Assert.Null(store.Get(run.Id));
        Assert.Single(new VerificationStore(_folder).List());
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void Damaged_and_newer_files_do_no_harm()
    {
        var good = Complete();
        new VerificationStore(_folder).Save(good);
        File.WriteAllText(Path.Combine(_folder, "cut.json"), File.ReadAllText(Directory.GetFiles(_folder)[0])[..200]);
        File.WriteAllText(Path.Combine(_folder, "empty.json"), "");
        File.WriteAllBytes(Path.Combine(_folder, "noise.json"), [0, 1, 2, 3]);
        File.WriteAllText(Path.Combine(_folder, "other.json"), "[1, 2]");
        var id = Guid.NewGuid();
        // A version that knows more: another format, an outcome and a group that do not exist here, and unknown fields.
        File.WriteAllText(Path.Combine(_folder, "newer.json"), $$"""
            { "format": 7, "id": "{{id}}", "mode": "Telepathy", "seconds": 3, "future": { "x": 1 }, "checks": [
              { "id": "z", "group": "Mind", "outcome": "Splendid", "summary": { "key": "k" }, "extra": true }, null ] }
            """, new UTF8Encoding(true));

        var store = new VerificationStore(_folder);
        Assert.Equal(2, store.List().Count);
        Assert.Equal(4, store.Damaged);
        var newer = store.Get(id)!;
        Assert.Equal(CheckOutcome.NotRun, newer.Checks.Single().Outcome); // what nobody understands is never a success
        Assert.Empty(newer.Checks[0].Measurements);
        Assert.Throws<InvalidOperationException>(() => store.Save(newer with { Notes = "x" }));
        store.RecoverInterrupted();
        Assert.Contains("Telepathy", File.ReadAllText(Path.Combine(_folder, "newer.json"))); // untouched
        Assert.Equal(6, Directory.GetFiles(_folder).Length);
    }

    [Fact]
    public void A_write_that_fails_leaves_the_old_file()
    {
        var store = new VerificationStore(_folder);
        var run = Complete();
        store.Save(run);
        using (new FileStream(Directory.GetFiles(_folder)[0], FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => store.Save(run with { Notes = "new" }));
        Assert.Equal(run.Notes, store.Get(run.Id)!.Notes);
        Assert.Equal(run.Notes, new VerificationStore(_folder).Get(run.Id)!.Notes);
        Assert.Single(Directory.GetFiles(_folder));
    }

    /// <summary>NoiseTrace ends in the middle: finished checks stay, files and recordings of the run go, everything else is left alone.</summary>
    [Fact]
    public async Task After_a_crash_the_run_is_marked_and_cleaned_up()
    {
        await using var host = new FakeHost();
        var kept = host.Library.BeginSession(new Core.Sessions.SessionManifest { Id = Guid.NewGuid(), Name = "of the user" }, Core.Signal.AnalysisConfig.ForSampleRate(48000), [], new Core.Sessions.RecordingOptions());
        await kept.CompleteAsync("of the user");

        // The state on the disk in the middle of a run, as the runner leaves it.
        var cut = Complete() with { Seconds = 0, Checks = [Complete().Checks[0], new CheckResult { Id = "b", Group = CheckGroup.Audio, Outcome = CheckOutcome.NotRun, Summary = new(VerificationRunner.NotReachedKey) }] };
        new VerificationStore(host.RunFolder).Save(cut);
        var folder = TemporaryFolder.Create(host.TemporaryDirectory, cut.Id);
        File.WriteAllText(Path.Combine(folder.FullPath, "sound.wav"), "x");
        var library = new TemporaryLibrary(host.Library, folder.FullPath);
        var (orphan, _) = await ComputedSession.WriteAsync(library, host.Clock, "orphan", 2, audio: true, TestContext.Current.CancellationToken);
        var foreign = Directory.CreateDirectory(Path.Combine(host.TemporaryDirectory, "run-of-somebody-else"));

        // Another NoiseTrace is still running with this folder: hands off.
        new VerificationStore(host.RunFolder, sessions: host.Library).RecoverInterrupted();
        Assert.True(File.Exists(Path.Combine(folder.FullPath, "sound.wav")));
        Assert.NotNull(host.Library.GetManifest(orphan.Id));

        // Now it is gone, as after a crash: Windows has closed the marker, and nobody has tidied up.
        ((FileStream)typeof(TemporaryFolder).GetField("_marker", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(folder)!).Dispose();
        new VerificationStore(host.RunFolder).Save(cut);
        var store = new VerificationStore(host.RunFolder, sessions: host.Library);
        var recovered = store.RecoverInterrupted().Single();

        Assert.True(recovered.Interrupted);
        Assert.True(recovered.Seconds > 0);
        Assert.Equal([CheckOutcome.Attention, CheckOutcome.NotRun], recovered.Checks.Select(c => c.Outcome));
        Assert.Equal("verify.run.interrupted", recovered.Checks[1].Summary.Key);
        Assert.True(new VerificationStore(host.RunFolder).Get(cut.Id)!.Interrupted);
        Assert.False(Directory.Exists(folder.FullPath));
        Assert.True(foreign.Exists && Directory.Exists(foreign.FullName)); // without a marker nobody touches it
        Assert.Equal(["of the user"], host.Library.List().Select(m => m.Name));
        Assert.Empty(store.RecoverInterrupted()); // reported once
        await kept.DisposeAsync();
    }

    [Fact]
    public void A_recording_that_cannot_be_deleted_yet_is_not_forgotten()
    {
        var root = Path.Combine(_folder, "Temp");
        var folder = TemporaryFolder.Create(root, Guid.NewGuid());
        var session = Guid.NewGuid();
        SessionLedger.Remember(folder.FullPath, session);
        File.WriteAllText(Path.Combine(folder.FullPath, "x"), "x");
        folder.Dispose();
        Assert.False(File.Exists(Path.Combine(folder.FullPath, "x")));

        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        Assert.Equal(0, TemporaryFolder.RemoveLeftovers(root, null, log)); // no library at hand
        Assert.Equal(0, TemporaryFolder.RemoveLeftovers(root, _ => throw new IOException(), log)); // in use
        Assert.Equal([session], SessionLedger.Read(folder.FullPath));
        var deleted = new List<Guid>();
        Assert.Equal(1, TemporaryFolder.RemoveLeftovers(root, deleted.Add, log));
        Assert.Equal([session], deleted);
        Assert.False(Directory.Exists(folder.FullPath));
    }
}
