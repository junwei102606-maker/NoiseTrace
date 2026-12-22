using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Storage.Recording;

namespace NoiseTrace.Storage.Tests;

/// <summary>
/// Programs that the crash tests start in a process of their own and then kill. They are marked explicit, so a normal
/// test run does not execute them.
/// </summary>
public sealed class CrashChild
{
    internal const string RootVariable = "NOISETRACE_CRASH_ROOT";
    internal const int TickMilliseconds = 10;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60); // ends by itself if the parent dies

    /// <summary>Records in real time. After every tick the number of finished ticks is noted in a shared file.</summary>
    [Fact(Explicit = true)]
    public void Record()
    {
        if (Environment.GetEnvironmentVariable(RootVariable) is not { } root) return;
        using var map = MemoryMappedFile.CreateFromFile(Path.Combine(root, "progress"), FileMode.Open);
        using var view = map.CreateViewAccessor();
        using var store = new SessionStore(Path.Combine(root, "library"));
        var recorder = store.BeginSession(Sample.Manifest(), Sample.Config, Sample.Sensors(), new RecordingOptions { SaveAudio = true });
        var clock = Stopwatch.StartNew();
        for (var tick = 0; clock.Elapsed < Lifetime; tick++)
        {
            Append(recorder, tick);
            view.Write(8 + 8L * (tick + 1), clock.Elapsed.TotalMilliseconds);
            view.Write(0, tick + 1L);
            while (clock.ElapsedMilliseconds < (tick + 1L) * TickMilliseconds) Thread.Sleep(1);
        }
    }

    /// <summary>One frame, one column, three envelope values and 10 ms of audio; telemetry and markers now and then.</summary>
    internal static void Append(ISessionRecorder recorder, int tick)
    {
        recorder.AppendFeature(Sample.Frame(tick));
        recorder.AppendSpectrogramColumn(Sample.FrameTime(tick), Sample.Column(tick));
        Sample.Envelope(recorder, tick * 3L, 3);
        recorder.AppendAudio(Sample.Pcm(tick * 480L, 480));
        if (tick % 10 == 0) recorder.AppendTelemetry(Sample.Telemetry(tick / 10));
        if (tick % 20 == 0) recorder.AddEvent(new TimelineEvent { Time = tick, Kind = EventKind.Custom, Label = "mark " + tick });
    }

    /// <summary>Creates, completes, renames, analyses, deletes and discards short sessions as fast as it can.</summary>
    [Fact(Explicit = true)]
    public async Task Churn()
    {
        if (Environment.GetEnvironmentVariable(RootVariable) is not { } root) return;
        using var map = MemoryMappedFile.CreateFromFile(Path.Combine(root, "progress"), FileMode.Open);
        using var view = map.CreateViewAccessor();
        using var store = new SessionStore(Path.Combine(root, "library"));
        var clock = Stopwatch.StartNew();
        for (var round = 0; clock.Elapsed < Lifetime; round++)
        {
            var kept = await Sample.RecordAsync(store, 12, audio: true, Sample.Manifest("round " + round));
            view.Write(0, round + 1L); // from here on the session must survive
            store.UpdateDetails(kept.Id, "round " + round, "edited");
            store.SaveAnalysis(kept.Id, new Core.Analysis.AnalysisReport { Headline = new Core.Localization.LocalizedText("h" + round) });
            var removed = await Sample.RecordAsync(store, 12, audio: true, Sample.Manifest("removed"));
            store.Delete(removed.Id);
            await using var discarded = store.BeginSession(Sample.Manifest("discarded"), Sample.Config, Sample.Sensors(), new RecordingOptions());
            Sample.Append(discarded, 12, false);
            await discarded.DiscardAsync();
        }
    }
}

public sealed class CrashTests
{
    // ------------------------------------------------------------------ a killed process

    private sealed class Child : IDisposable
    {
        private readonly Process _process;

        public Child(string method)
        {
            Base = Path.Combine(Path.GetTempPath(), "noisetrace-crash-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Base, "library"));
            using (var file = File.Create(Path.Combine(Base, "progress"))) file.SetLength(1 << 16);
            var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
            var start = new ProcessStartInfo(dotnet) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var argument in (string[])["exec", typeof(CrashChild).Assembly.Location, "-noLogo", "-explicit", "only", "-method", $"{typeof(CrashChild).FullName}.{method}"])
                start.ArgumentList.Add(argument);
            start.Environment[CrashChild.RootVariable] = Base;
            _process = Process.Start(start)!;
            _process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (_output) _output.Add(e.Data); };
            _process.BeginOutputReadLine();
        }

        private readonly List<string> _output = [];
        public string Base { get; }
        public string Library => Path.Combine(Base, "library");

        public void WaitForProgress(long wanted)
        {
            var limit = Stopwatch.StartNew();
            while (ReadProgress().Count < wanted)
            {
                if (_process.HasExited || limit.Elapsed > TimeSpan.FromSeconds(40))
                    lock (_output) Assert.Fail("The child did not get going: " + string.Join('\n', _output));
                Thread.Sleep(5);
            }
        }

        /// <summary>Ticks finished, and how many of them were finished two seconds before the last one.</summary>
        public (long Count, long TwoSecondsEarlier) ReadProgress()
        {
            using var file = new FileStream(Path.Combine(Base, "progress"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            var count = BitConverter.ToInt64(bytes);
            if (count <= 0 || 8 + 8 * count >= bytes.Length) return (count, 0);
            var last = BitConverter.ToDouble(bytes, (int)(8 + 8 * count));
            var earlier = count;
            while (earlier > 0 && BitConverter.ToDouble(bytes, (int)(8 + 8 * earlier)) > last - 2000) earlier--;
            return (count, earlier);
        }

        public void Kill()
        {
            _process.Kill();
            Assert.True(_process.WaitForExit(10_000));
        }

        public void Dispose()
        {
            if (!_process.HasExited) Kill();
            _process.Dispose();
            try { Directory.Delete(Base, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Killing_the_process_costs_at_most_two_seconds()
    {
        // Eight processes at once, each killed at another moment.
        var random = new Random(11);
        var delays = Enumerable.Range(0, 8).Select(i => i * 450 + random.Next(400)).ToArray();
        await Parallel.ForEachAsync(delays, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = TestContext.Current.CancellationToken }, async (delay, token) =>
        {
            using var child = new Child(nameof(CrashChild.Record));
            child.WaitForProgress(1);
            await Task.Delay(delay, token);
            child.Kill();
            var (appended, safe) = child.ReadProgress();

            using var store = new SessionStore(child.Library);
            var id = Assert.Single(store.List()).Id;
            Assert.Equal(SessionState.Recording, store.GetManifest(id)!.State);
            Assert.Equal([id], store.RecoverInterrupted());
            Assert.Empty(store.RecoverInterrupted());
            var data = store.Load(id);
            Assert.Equal(SessionState.Recovered, data.Manifest.State);

            var frames = data.Features!.Count;
            TestContext.Current.SendDiagnosticMessage($"killed after {appended} ticks: {frames} frames kept, at least {safe} required");
            Assert.InRange(frames, safe, appended + 1);
            Sample.AssertFrames(data.Features, frames);
            Assert.InRange(data.Spectrogram!.Columns, safe, appended + 1);
            Sample.AssertColumns(data.Spectrogram, data.Spectrogram.Columns);
            Assert.InRange(data.Envelope!.Count, safe * 3, (appended + 1) * 3);
            for (var i = 0; i < data.Envelope.Count; i++)
                if (data.Envelope.Broadband[i] != Sample.Broadband(i) || data.Envelope.HighBand[i] != Sample.HighBand(i)) Assert.Fail($"Envelope value {i}");
            Assert.InRange(data.Telemetry.Count, (safe + 9) / 10, appended / 10 + 1);
            Assert.InRange(data.Events.Count, (safe + 19) / 20, appended / 20 + 1);
            Assert.Equal(Enumerable.Range(0, data.Events.Count).Select(i => "mark " + i * 20), data.Events.Select(e => e.Label));
            Assert.Equal(data.Events.Count, data.Manifest.EventCount);

            using var wav = new WavReader(data.AudioPath!);
            Assert.InRange(wav.Length, safe * 480, (appended + 1) * 480);
            var pcm = wav.ReadToEnd();
            for (var i = 0; i < pcm.Length; i++)
                if (Math.Abs(pcm[i] - Sample.Pcm(i)) > 1.01f / 32768) Assert.Fail($"Sample {i}");
            var newest = Math.Max(frames > 0 ? data.Features.Time[^1] : 0, data.Telemetry.Count > 0 ? data.Telemetry.Time[^1] : 0);
            Assert.InRange(data.Manifest.DurationSeconds, newest, newest + 0.05);
            Assert.DoesNotContain(Directory.GetFiles(store.GetSessionDirectory(id)), f => f.EndsWith(".tmp", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task Killing_the_process_during_library_operations_never_damages_a_finished_session()
    {
        var random = new Random(5);
        var delays = Enumerable.Range(0, 8).Select(_ => random.Next(1500)).ToArray();
        await Parallel.ForEachAsync(delays, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = TestContext.Current.CancellationToken }, async (delay, token) =>
        {
            using var child = new Child(nameof(CrashChild.Churn));
            child.WaitForProgress(1);
            await Task.Delay(delay, token);
            child.Kill();
            var finished = child.ReadProgress().Count;

            using var store = new SessionStore(child.Library);
            store.RecoverInterrupted();
            var sessions = store.List();
            Assert.All(sessions, s => Assert.NotEqual(SessionState.Recording, s.State));
            foreach (var round in Enumerable.Range(0, (int)finished))
            {
                var session = Assert.Single(sessions, s => s.Name == "round " + round);
                var data = store.Load(session.Id);
                Assert.Equal(SessionState.Complete, data.Manifest.State);
                Sample.AssertFrames(data.Features!, 12);
                Assert.Equal(3, data.Events.Count);
                if (round < finished - 1) Assert.Equal("h" + round, data.Analysis!.Headline.Key);
            }
            // At most the session that was being written, deleted or discarded is left over, and it is usable or gone.
            Assert.InRange(sessions.Count, finished, finished + 1);
            foreach (var session in sessions)
            {
                var data = store.Load(session.Id);
                Assert.NotNull(data.Features);
                Assert.NotNull(data.Spectrogram);
                Assert.NotNull(data.Envelope);
                Assert.Equal(3, data.Telemetry.Sensors.Count);
            }
            // A folder whose session had not begun yet stays for an hour (another process might be creating it).
            foreach (var directory in Directory.GetDirectories(child.Library))
                if (!File.Exists(Path.Combine(directory, "manifest.json"))) Directory.SetLastWriteTimeUtc(directory, DateTime.UtcNow.AddHours(-2));
            using var later = new SessionStore(child.Library);
            Assert.Equal(sessions.Count, Directory.GetDirectories(child.Library).Length);
        });
    }

    // ------------------------------------------------------------------ damaged files

    /// <summary>A session as a crash leaves it: everything flushed once, then some more, manifest still "Recording".</summary>
    private static async Task<Guid> AbandonAsync(TempLibrary library, int ticks, bool flush = true, SessionKind kind = SessionKind.FreeRecording)
    {
        var recorder = (SessionRecorder)library.Store.BeginSession(Sample.Manifest() with { Kind = kind }, Sample.Config, Sample.Sensors(), new RecordingOptions { SaveAudio = true });
        for (var tick = 0; tick < ticks; tick++) CrashChild.Append(recorder, tick);
        if (flush) await recorder.FlushAsync();
        recorder.SimulateCrash();
        return recorder.SessionId;
    }

    /// <summary>The sound file is still there and can be read again; half of it in the library would only mislead.</summary>
    [Fact]
    public async Task An_interrupted_import_of_a_sound_file_is_removed()
    {
        using var library = new TempLibrary();
        var recording = await AbandonAsync(library, 100);
        await AbandonAsync(library, 100, kind: SessionKind.ImportedAudio);
        var store = library.Reopen();
        Assert.Equal([recording], store.RecoverInterrupted());
        Assert.Equal(recording, Assert.Single(store.List()).Id);
        Assert.Single(Directory.GetDirectories(store.RootPath));
    }

    [Fact]
    public async Task Recovery_measures_the_files_and_leaves_them_alone()
    {
        using var library = new TempLibrary();
        var id = await AbandonAsync(library, 300);
        Assert.Equal(SessionState.Recording, library.Store.GetManifest(id)!.State);
        var before = File.ReadAllBytes(library.FileOf(id, "features.bin"));
        var changes = 0;
        var store = library.Reopen();
        store.LibraryChanged += () => changes++;
        Assert.Equal([id], store.RecoverInterrupted());
        Assert.Equal(1, changes);
        Assert.Equal(before, File.ReadAllBytes(library.FileOf(id, "features.bin")));

        var manifest = library.Reopen().GetManifest(id)!;
        Assert.Equal(SessionState.Recovered, manifest.State);
        Assert.Equal(30, manifest.DurationSeconds, 9); // the last telemetry sample is the newest time of all streams
        Assert.Equal(15, manifest.EventCount);
        Assert.Equal(-20, manifest.PeakLevelDb);
        Assert.True(manifest.HasAudio);
        Assert.True(manifest.SizeBytes > 100_000);
        Sample.AssertFrames(library.Store.Load(id).Features!, 300);
    }

    [Fact]
    public async Task Any_file_may_end_anywhere()
    {
        using var library = new TempLibrary();
        var id = await AbandonAsync(library, 100);
        var directory = library.Store.GetSessionDirectory(id);
        var originals = Directory.GetFiles(directory).ToDictionary(f => Path.GetFileName(f)!, File.ReadAllBytes);
        var random = new Random(3);
        string[] names = ["features.bin", "spectrogram.bin", "envelope.bin", "telemetry.bin", "audio.wav", "sensors.json", "events.json"];
        for (var round = 0; round < 250; round++)
        {
            // Cut off, or zero-filled from some point on as after a power failure. Positions near the start are the interesting ones.
            foreach (var name in names)
            {
                var bytes = originals[name].ToArray();
                var position = round % 3 == 0 ? random.Next(Math.Min(bytes.Length, 400)) : random.Next(bytes.Length + 1);
                if (round % 2 == 0) bytes = bytes[..position];
                else bytes.AsSpan(position).Clear();
                File.WriteAllBytes(Path.Combine(directory, name), bytes);
            }
            File.WriteAllBytes(Path.Combine(directory, "manifest.json"), originals["manifest.json"]);
            using var store = new SessionStore(library.Root);
            Assert.Equal([id], store.RecoverInterrupted());
            AssertPlausible(store.Load(id));
        }

        static void AssertPlausible(SessionData data)
        {
            Assert.InRange(data.Manifest.DurationSeconds, 0, 101);
            if (data.Features is { } features) Sample.AssertFrames(features, features.Count); // intact records only, in order
            if (data.Spectrogram is { } spectrogram) Sample.AssertColumns(spectrogram, spectrogram.Columns);
            if (data.Envelope is { } envelope)
                for (var i = 0; i < envelope.Count; i++) Assert.Equal(Sample.Broadband(i), envelope.Broadband[i]);
            Assert.Equal(data.Telemetry.Sensors.Count, data.Telemetry.Values.Length);
            Assert.All(data.Telemetry.Values, v => Assert.Equal(data.Telemetry.Count, v.Length));
        }
    }

    [Fact]
    public async Task Changed_bytes_are_noticed_record_by_record()
    {
        using var library = new TempLibrary();
        var id = (await Sample.RecordAsync(library.Store, 100)).Id;
        var path = library.FileOf(id, "features.bin");
        var original = File.ReadAllBytes(path);
        var recordSize = Formats.FeatureFormat.RecordSize(Sample.Config.Bands.Count, Sample.Config.MaxTones);
        var headerSize = original.Length - 100 * recordSize;
        var random = new Random(4);
        for (var round = 0; round < 200; round++)
        {
            var bytes = original.ToArray();
            var record = random.Next(100);
            bytes[headerSize + record * recordSize + random.Next(recordSize)] ^= (byte)(1 << random.Next(8));
            File.WriteAllBytes(path, bytes);
            var features = library.Store.Load(id).Features!;
            Assert.Equal(Enumerable.Range(0, 100).Where(i => i != record).Select(i => Sample.FrameTime(i)), features.Time);
        }
        for (var round = 0; round < 200; round++)
        {
            var bytes = original.ToArray();
            bytes[random.Next(headerSize)] ^= (byte)(1 << random.Next(8));
            File.WriteAllBytes(path, bytes);
            Assert.Null(library.Store.Load(id).Features); // a header that cannot be trusted
        }
    }

    [Fact]
    public async Task Missing_and_unreadable_parts_do_not_hide_the_rest()
    {
        using var library = new TempLibrary();
        var id = (await Sample.RecordAsync(library.Store, 60)).Id;
        library.Store.SaveAnalysis(id, new Core.Analysis.AnalysisReport());
        foreach (var name in new[] { "features.bin", "telemetry.bin", "sensors.json", "events.json", "segments.json", "map.json", "analysis.json" })
            File.WriteAllText(library.FileOf(id, name), name.StartsWith('s') ? "null" : "{ broken");
        var data = library.Reopen().Load(id);
        Assert.Null(data.Features);
        Assert.Null(data.Map);
        Assert.Null(data.Analysis);
        Assert.Empty(data.Events);
        Assert.Empty(data.Segments);
        Assert.Empty(data.Telemetry.Sensors);
        Assert.Equal(60, data.Spectrogram!.Columns);

        File.Delete(library.FileOf(id, "spectrogram.bin"));
        Assert.Null(library.Store.Load(id).Spectrogram);

        File.WriteAllText(library.FileOf(id, "manifest.json"), "");
        Assert.Equal(StorageErrorCode.SessionDamaged, Assert.Throws<SessionStorageException>(() => library.Store.Load(id)).Code);
        Assert.Empty(library.Reopen().List());
        Assert.Equal(StorageErrorCode.SessionNotFound, Assert.Throws<SessionStorageException>(() => library.Store.Load(Guid.NewGuid())).Code);
    }

    [Fact]
    public async Task A_live_recording_is_never_recovered()
    {
        using var library = new TempLibrary();
        await using var recorder = library.Store.BeginSession(Sample.Manifest(), Sample.Config, Sample.Sensors(), new RecordingOptions());
        recorder.AppendFeature(Sample.Frame(0));
        Assert.Empty(library.Store.RecoverInterrupted());
        using (var second = new SessionStore(library.Root)) Assert.Empty(second.RecoverInterrupted());
        Assert.Equal(SessionState.Recording, library.Store.GetManifest(recorder.SessionId)!.State);
        Assert.Equal(SessionState.Complete, (await recorder.CompleteAsync()).State);
    }

    [Fact]
    public void A_live_recording_of_another_process_is_never_recovered()
    {
        using var child = new Child(nameof(CrashChild.Record));
        child.WaitForProgress(1);
        using var store = new SessionStore(child.Library);
        var id = Assert.Single(store.List()).Id;
        Assert.Empty(store.RecoverInterrupted());
        Assert.Equal(SessionState.Recording, store.GetManifest(id)!.State);
        Assert.NotNull(store.Load(id).Features); // readable meanwhile
        child.Kill();
        Assert.Equal([id], store.RecoverInterrupted());
    }
}
