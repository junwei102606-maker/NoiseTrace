using System.Diagnostics;
using System.Reflection;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Storage.Recording;

namespace NoiseTrace.Storage.Tests;

/// <summary>The recorder when the disk is slow, full or gone, and when many threads use it at once.</summary>
public sealed class RecorderTests
{
    private static SessionRecorder Begin(TempLibrary library, bool audio = false) =>
        (SessionRecorder)library.Store.BeginSession(Sample.Manifest(), Sample.Config, Sample.Sensors(), new RecordingOptions { SaveAudio = audio });

    // ------------------------------------------------------------------ full queues, slow disk

    [Fact]
    public async Task Overflow_is_counted_exactly_and_never_blocks()
    {
        using var library = new TempLibrary(new SessionStoreOptions { FeatureQueueFrames = 50, TelemetryQueueSamples = 20, EnvelopeQueueValues = 1000, AudioQueueSeconds = 0.5, TimelineQueueItems = 16 });
        var recorder = Begin(library, audio: true);
        var reported = new List<RecorderLoss>();
        recorder.LossChanged += loss => { lock (reported) reported.Add(loss); };
        recorder.SetWriterPaused(true); // the disk does not answer
        Thread.Sleep(150);

        var slowest = TimeSpan.Zero;
        void Timed(Action append)
        {
            var clock = Stopwatch.StartNew();
            append();
            if (clock.Elapsed > slowest) slowest = clock.Elapsed;
        }
        for (var i = 0; i < 200; i++)
        {
            var (frame, column, n) = (Sample.Frame(i), Sample.Column(i), i);
            Timed(() => recorder.AppendFeature(frame));
            Timed(() => recorder.AppendSpectrogramColumn(Sample.FrameTime(n), column));
            Timed(() => recorder.AppendTelemetry(Sample.Telemetry(n)));
            Timed(() => Sample.Envelope(recorder, n * 10L, 10));
            Timed(() => recorder.AppendAudio(Sample.Pcm(n * 480L, 480)));
            Timed(() => recorder.AddEvent(new TimelineEvent { Time = n, Kind = EventKind.Custom }));
        }
        Assert.InRange(slowest.TotalMilliseconds, 0, 50); // generous: a collection or another test may interrupt
        Assert.Equal(1, recorder.QueueFill, 1);
        var loss = recorder.Loss;
        Assert.Equal((150, 150, 180), (loss.FeatureFrames, loss.SpectrogramColumns, loss.TelemetrySamples));
        Assert.Equal(200 * 480 - 24000, loss.AudioSamples);
        Assert.Equal(200 - 16, loss.TimelineEdits);
        Assert.True(loss.EnvelopeValues > 800 && loss.Any);

        recorder.SetWriterPaused(false);
        Assert.True(recorder.WaitForDrain(TimeSpan.FromSeconds(10)));
        recorder.AppendFeature(Sample.Frame(500)); // afterwards it records again
        recorder.AppendAudio(Sample.Pcm(200 * 480L, 4800));
        var manifest = await recorder.CompleteAsync();
        lock (reported) Assert.Equal(loss, reported[^1]);

        var data = library.Store.Load(manifest.Id);
        Assert.Equal([.. Enumerable.Range(0, 50).Select(i => Sample.FrameTime(i)), Sample.FrameTime(500)], data.Features!.Time);
        Assert.Equal(20, data.Telemetry.Count);
        Assert.Equal(2000 - loss.EnvelopeValues, data.Envelope!.Broadband.Count(v => !float.IsNaN(v)));
        // The audio that was refused is silence of the same length, and the place is marked.
        using var wav = new WavReader(data.AudioPath!);
        Assert.Equal(200 * 480 + 4800, wav.Length);
        var pcm = wav.ReadToEnd();
        Assert.Equal(Sample.Pcm(23999), pcm[23999], 4);
        Assert.All(pcm[24000..(200 * 480)], s => Assert.Equal(0, s));
        Assert.Equal(Sample.Pcm(200 * 480), pcm[200 * 480], 4);
        var gap = Assert.Single(data.Events, e => e.Kind == EventKind.DataGap);
        Assert.Equal((0.5, EventOrigin.Automatic), (gap.Time, gap.Origin));
        Assert.Equal(17, manifest.EventCount);
    }

    /// <summary>A phone that was away for minutes: its padding must not push the returning sound out of the buffer.</summary>
    [Fact]
    public async Task Silence_of_any_length_takes_no_room_from_the_sound_around_it()
    {
        using var library = new TempLibrary();
        var recorder = Begin(library, audio: true);
        recorder.SetWriterPaused(true);
        const int minutes = 5 * 60 * 48000;
        recorder.AppendAudio(Sample.Pcm(0, 4800));
        recorder.AppendSilence(minutes - 1000);
        recorder.AppendSilence(1000);
        recorder.AppendAudio(Sample.Pcm(4800, 4800));
        recorder.AppendSilence(480);
        recorder.AppendAudio(Sample.Pcm(9600, 4800));
        recorder.SetWriterPaused(false);
        var manifest = await recorder.CompleteAsync();
        Assert.False(recorder.Loss.Any);

        var data = library.Store.Load(manifest.Id);
        Assert.DoesNotContain(data.Events, e => e.Kind == EventKind.DataGap); // the caller marks it, once
        using var wav = new WavReader(data.AudioPath!);
        Assert.Equal(3 * 4800 + minutes + 480, wav.Length);
        var pcm = wav.ReadToEnd();
        Assert.Equal(Sample.Pcm(4799), pcm[4799], 4);
        Assert.All(pcm[4800..(4800 + minutes)], s => Assert.Equal(0, s));
        Assert.Equal(Sample.Pcm(4801), pcm[4801 + minutes], 4);
        Assert.Equal(Sample.Pcm(9599), pcm[9599 + minutes], 4);
        Assert.Equal(0, pcm[9600 + minutes]);
        Assert.Equal(Sample.Pcm(9601), pcm[9601 + minutes + 480], 4);
    }

    [Fact]
    public async Task A_disk_that_stalls_for_a_second_again_and_again_loses_nothing()
    {
        using var library = new TempLibrary();
        var recorder = Begin(library, audio: true);
        var clock = Stopwatch.StartNew();
        var ticks = 0;
        while (clock.Elapsed < TimeSpan.FromSeconds(4.5)) // real-time rates, default queues
        {
            recorder.SetWriterPaused(clock.ElapsedMilliseconds % 1500 < 1200);
            for (; ticks < clock.ElapsedMilliseconds / CrashChild.TickMilliseconds; ticks++) CrashChild.Append(recorder, ticks);
            Thread.Sleep(5);
        }
        recorder.SetWriterPaused(false);
        var manifest = await recorder.CompleteAsync();
        Assert.False(recorder.Loss.Any);
        var data = library.Store.Load(manifest.Id);
        Sample.AssertFrames(data.Features!, ticks);
        using var wav = new WavReader(data.AudioPath!);
        Assert.Equal(ticks * 480, wav.Length);
    }

    [Fact]
    public async Task Malformed_input_is_refused_not_invented()
    {
        using var library = new TempLibrary();
        var recorder = Begin(library);
        recorder.AppendFeature(new FeatureFrame { Time = double.NaN });
        recorder.AppendSpectrogramColumn(1, new float[17]);
        recorder.AppendSpectrogramColumn(double.PositiveInfinity, Sample.Column(0));
        recorder.AppendTelemetry(new TelemetrySample(1e12, [1, 2, 3]));
        recorder.AppendEnvelope(0, [1, 2, 3], [1]);
        recorder.AddEvent(new TimelineEvent { Time = double.NaN, Kind = EventKind.Custom });
        recorder.AddSegment(new SessionSegment { Id = "s", Start = 0, End = double.NaN, Condition = "c", Label = new LocalizedText("x") });
        Assert.Equal(new RecorderLoss(1, 2, 2, 1, 0, 2), recorder.Loss);
        // Fewer values than sensors or bands: the missing ones are "no reading".
        recorder.AppendTelemetry(new TelemetrySample(2, [5]));
        recorder.AppendFeature(new FeatureFrame { Time = 2, BandDb = [-10] });
        var data = library.Store.Load((await recorder.CompleteAsync()).Id);
        Assert.Equal([5f, float.NaN, float.NaN], data.Telemetry.Values.Select(v => v[0]));
        Assert.Equal((-10f, float.NaN), (data.Features!.BandDb[0][0], data.Features.BandDb[1][0]));
        Assert.Equal(2, data.Manifest.DurationSeconds);
    }

    // ------------------------------------------------------------------ the disk fails

    private static void BreakStream(SessionRecorder recorder, string field) =>
        ((IDisposable)typeof(SessionRecorder).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(recorder)!).Dispose();

    [Fact]
    public async Task A_failing_disk_stops_the_writer_and_keeps_what_was_stored()
    {
        using var library = new TempLibrary();
        var recorder = Begin(library, audio: true);
        for (var tick = 0; tick < 100; tick++) CrashChild.Append(recorder, tick);
        await recorder.FlushAsync();
        BreakStream(recorder, "_spectrogramFile"); // the next write fails as on a disk that went away
        for (var tick = 100; tick < 110; tick++) CrashChild.Append(recorder, tick);
        Assert.True(SpinWait.SpinUntil(() => recorder.Fault is not null, 5000));
        for (var tick = 110; tick < 120; tick++) CrashChild.Append(recorder, tick);
        Assert.Equal(10, recorder.Loss.FeatureFrames);
        Assert.Equal(4800, recorder.Loss.AudioSamples);
        Assert.True(recorder.WaitForDrain(TimeSpan.FromSeconds(1))); // returns, there is nothing to wait for
        await Assert.ThrowsAnyAsync<Exception>(recorder.FlushAsync);

        var manifest = await recorder.CompleteAsync();
        Assert.Equal(SessionState.Complete, manifest.State);
        var data = library.Store.Load(manifest.Id);
        Assert.InRange(data.Features!.Count, 100, 110);
        Sample.AssertFrames(data.Features, data.Features.Count);
        Assert.Equal(100, data.Spectrogram!.Columns);
        Assert.InRange(manifest.DurationSeconds, 10, 11); // measured from the files, not from what was lost
        using var wav = new WavReader(data.AudioPath!);
        Assert.InRange(wav.Length, 48000, 48000 + 4800);
    }

    [Fact]
    public async Task A_side_file_held_by_another_program_does_not_end_the_recording()
    {
        using var library = new TempLibrary(new SessionStoreOptions { FlushInterval = TimeSpan.FromMilliseconds(50) });
        var recorder = Begin(library);
        recorder.AddEvent(new TimelineEvent { Time = 1, Kind = EventKind.Custom, Label = "first" });
        await recorder.FlushAsync();
        Task<SessionManifest> completion;
        using (new FileStream(library.FileOf(recorder.SessionId, "events.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            recorder.AddEvent(new TimelineEvent { Time = 2, Kind = EventKind.Custom, Label = "second" });
            recorder.AppendFeature(Sample.Frame(0));
            await Task.Delay(1500); // longer than a single write keeps trying
            Assert.Null(recorder.Fault);
            recorder.AppendFeature(Sample.Frame(1));
            completion = recorder.CompleteAsync(); // the file is still held when the recording ends
            await Task.Delay(1000);
        }
        var manifest = await completion;
        Assert.Null(recorder.Fault);
        Assert.False(recorder.Loss.Any);
        var data = library.Store.Load(manifest.Id);
        Assert.Equal(["first", "second"], data.Events.Select(e => e.Label));
        Assert.Equal(2, data.Features!.Count);
    }

    // ------------------------------------------------------------------ life cycle

    [Fact]
    public async Task Completing_discarding_and_disposing_in_any_order()
    {
        using var library = new TempLibrary();
        var recorder = Begin(library);
        recorder.AppendFeature(Sample.Frame(0));
        var first = recorder.CompleteAsync("a");
        Assert.Same(first, recorder.CompleteAsync("b"));
        Assert.Equal("a", (await first).Name);
        await Assert.ThrowsAsync<InvalidOperationException>(recorder.DiscardAsync);
        await recorder.DisposeAsync();
        recorder.AppendFeature(Sample.Frame(1)); // late data is ignored
        recorder.AddEvent(new TimelineEvent { Time = 1, Kind = EventKind.Custom });
        await recorder.FlushAsync();
        Assert.False(library.Store.IsRecording(recorder.SessionId));
        Assert.Equal(1, library.Store.Load(recorder.SessionId).Features!.Count);

        recorder = Begin(library, audio: true);
        recorder.AppendAudio(new float[1000]);
        var directory = library.Store.GetSessionDirectory(recorder.SessionId);
        Assert.True(library.Store.IsRecording(recorder.SessionId));
        await recorder.DiscardAsync();
        await recorder.DiscardAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => recorder.CompleteAsync());
        await recorder.DisposeAsync();
        Assert.False(Directory.Exists(directory));
        Assert.Single(library.Store.List());

        // Leaving the block without completing keeps the data.
        Guid id;
        await using (var forgotten = Begin(library))
        {
            id = forgotten.SessionId;
            forgotten.AppendFeature(Sample.Frame(0));
        }
        Assert.Equal(SessionState.Complete, library.Store.GetManifest(id)!.State);

        // So does closing the store while recording.
        recorder = Begin(library);
        recorder.AppendFeature(Sample.Frame(0));
        library.Reopen();
        Assert.Equal(SessionState.Complete, library.Store.GetManifest(recorder.SessionId)!.State);
        Assert.Equal(1, library.Store.Load(recorder.SessionId).Features!.Count);
    }

    [Fact]
    public void Arguments_that_cannot_be_stored_are_rejected_before_anything_is_created()
    {
        using var library = new TempLibrary();
        var options = new RecordingOptions();
        Assert.Throws<ArgumentException>(() => library.Store.BeginSession(Sample.Manifest() with { Id = Guid.Empty }, Sample.Config, [], options));
        Assert.Throws<ArgumentException>(() => library.Store.BeginSession(Sample.Manifest(), Sample.Config with { SampleRate = 0 }, [], options));
        Assert.Throws<ArgumentException>(() => library.Store.BeginSession(Sample.Manifest(), Sample.Config with { EnvelopeRate = 0 }, [], options));
        Assert.Throws<ArgumentException>(() => library.Store.BeginSession(Sample.Manifest(), Sample.Config with { SpectrogramMinHz = 0 }, [], options));
        Assert.Throws<ArgumentException>(() => library.Store.BeginSession(Sample.Manifest(), Sample.Config with { MaxTones = 256 }, [], options));
        Assert.Throws<ArgumentException>(() => library.Store.BeginSession(Sample.Manifest(), Sample.Config, [], options with { SaveAudio = true, AudioBitsPerSample = 8 }));
        Assert.Empty(Directory.GetDirectories(library.Root));
        var manifest = Sample.Manifest();
        library.Store.BeginSession(manifest, Sample.Config, [], options);
        Assert.Equal(StorageErrorCode.SessionAlreadyExists, Assert.Throws<SessionStorageException>(() => library.Store.BeginSession(manifest, Sample.Config, [], options)).Code);
        foreach (var rate in new[] { 8000, 16000, 44100, 48000, 96000, 192000, 384000 })
            Assert.True(Formats.FeatureFormat.IsUsable(AnalysisConfig.ForSampleRate(rate)), rate.ToString());
    }

    // ------------------------------------------------------------------ threads

    [Fact]
    public async Task Appending_from_many_threads()
    {
        using var library = new TempLibrary();
        var recorder = Begin(library);
        const int perThread = 800;
        var threads = Enumerable.Range(0, 8).Select(t => new Thread(() =>
        {
            for (var i = 0; i < perThread; i++)
            {
                var n = t * perThread + i;
                while (recorder.QueueFill > 0.5) Thread.Sleep(1);
                recorder.AppendFeature(Sample.Frame(n));
                recorder.AppendSpectrogramColumn(Sample.FrameTime(n), Sample.Column(n));
                recorder.AppendTelemetry(Sample.Telemetry(n));
                if (i % 10 != 0) continue;
                var e = new TimelineEvent { Time = n, Kind = EventKind.Custom };
                recorder.AddEvent(e);
                if (i % 20 == 0) recorder.RemoveEvent(e.Id);
                if (i % 100 == 0) recorder.AddSegment(new SessionSegment { Id = "s" + n, Start = n, End = n + 1, Condition = "c", Label = new LocalizedText("x") });
                if (i % 200 == 0) _ = recorder.FlushAsync();
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        var manifest = await recorder.CompleteAsync();
        Assert.False(recorder.Loss.Any);

        var data = library.Store.Load(manifest.Id);
        const int total = 8 * perThread;
        // Records of different threads interleave, but each one is whole.
        Assert.Equal(Enumerable.Range(0, total).Select(n => Sample.FrameTime(n)), data.Features!.Time.Order());
        var bins = data.Spectrogram!.Bins;
        for (var c = 0; c < total; c++)
        {
            var n = (int)Math.Round((data.Features.Time[c] - 0.17) * Sample.Rate / Sample.Config.HopSize);
            Assert.Equal(Sample.Frame(n).BandDb, data.Features.BandDb.Select(b => b[c]));
            n = (int)Math.Round((data.Spectrogram.Time[c] - 0.17) * Sample.Rate / Sample.Config.HopSize);
            Assert.Equal(Sample.Column(n).Select(data.Spectrogram.DbToByte), data.Spectrogram.Data.Skip(c * bins).Take(bins));
        }
        Assert.Equal(total, data.Telemetry.Count);
        Assert.Equal(total / 20, data.Events.Count);
        Assert.Equal(total / 20, manifest.EventCount);
        Assert.Equal(total / 100, data.Segments.Count);
    }

    /// <summary>Recording, reading, editing, exporting, importing and deleting at the same time.</summary>
    [Fact]
    public async Task The_library_is_usable_from_all_sides_while_recording()
    {
        using var library = new TempLibrary();
        var store = library.Store;
        var kept = (await Sample.RecordAsync(store, 60, audio: true)).Id;
        var recorder = Begin(library, audio: true);
        var stop = new CancellationTokenSource();
        var rounds = new int[6];
        Task Loop(int index, Func<int, Task> body) => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested) await body(rounds[index]++);
        });
        var ticks = 0;
        Task[] work =
        [
            Loop(0, _ => { CrashChild.Append(recorder, ticks++); return Task.Delay(1); }),
            Loop(1, _ => { store.List(); Assert.Equal(60, store.Load(kept).Features!.Count); store.Load(recorder.SessionId); store.GetTotalSizeBytes(); return Task.CompletedTask; }),
            Loop(2, n => { store.UpdateDetails(kept, "name " + n, "notes"); return Task.CompletedTask; }),
            Loop(3, n => { store.SaveAnalysis(kept, new Core.Analysis.AnalysisReport { Headline = new LocalizedText("h" + n) }); return Task.CompletedTask; }),
            Loop(4, async n =>
            {
                var path = Path.Combine(library.Base, n + ".ntsession");
                await store.ExportAsync(kept, path, new SessionExportOptions { Redaction = RedactionOptions.Everything });
                var copy = await store.ImportAsync(path);
                Assert.Equal(60, store.Load(copy).Features!.Count);
                store.Delete(copy);
            }),
            Loop(5, async _ => { var s = await Sample.RecordAsync(store, 12); store.SaveEvents(s.Id, [new TimelineEvent { Time = 3, Kind = EventKind.NoiseStarted }]); store.Delete(s.Id); }),
        ];
        // Until every side has had its turns, however busy the PC is.
        var started = Environment.TickCount64;
        while ((Environment.TickCount64 - started < 4000 || rounds.Any(r => r <= 4)) && Environment.TickCount64 - started < 120_000 && !Array.Exists(work, w => w.IsCompleted)) await Task.Delay(50);
        stop.Cancel();
        await Task.WhenAll(work);
        Assert.All(rounds, r => Assert.True(r > 3, string.Join(", ", rounds)));

        var manifest = await recorder.CompleteAsync();
        Assert.False(recorder.Loss.Any);
        Sample.AssertFrames(store.Load(manifest.Id).Features!, ticks);
        Assert.Equal([kept, manifest.Id], store.List().Select(s => s.Id).OrderBy(id => id == kept ? 0 : 1));
        Assert.Equal(2, Directory.GetDirectories(library.Root).Length);
        Assert.Equal("name " + (rounds[2] - 1), library.Reopen().GetManifest(kept)!.Name);
        Assert.Equal("h" + (rounds[3] - 1), library.Store.GetManifest(kept)!.Headline!.Key);
    }
}
