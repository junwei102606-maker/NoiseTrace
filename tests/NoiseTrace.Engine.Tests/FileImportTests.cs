using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Storage;

namespace NoiseTrace.Engine.Tests;

/// <summary>Sound files on their way into the library. The "files" are calculated here; real encoded ones are read in the audio and app tests.</summary>
public sealed class FileImportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "noisetrace-import-" + Guid.NewGuid().ToString("N"));
    private readonly SessionStore _store;

    public FileImportTests() => _store = new SessionStore(_dir);

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_dir, true);
    }

    /// <summary>A file of any length whose samples are a function of channel and time.</summary>
    private sealed class FakeFile(MediaFileInfo info, double seconds, Func<int, double, double> sound) : IMediaFileDecoder
    {
        public bool BreaksOff { get; init; }
        public Action<long>? OnRead { get; init; }
        public IMediaFileReader Open(string path) => new Reader(this, info, (long)(seconds * info.SampleRate), sound);

        private sealed class Reader(FakeFile file, MediaFileInfo info, long length, Func<int, double, double> sound) : IMediaFileReader
        {
            private long _position;
            public MediaFileInfo Info => info;
            public bool EndedEarly => file.BreaksOff && _position == length;
            public void Dispose() { }
            public int Read(Span<float> interleaved)
            {
                file.OnRead?.Invoke(_position);
                // Decoders deliver what their codec holds in one frame, not what was asked for.
                var frames = (int)Math.Min(Math.Min(interleaved.Length / info.Channels, 1152), length - _position);
                for (var f = 0; f < frames; f++)
                for (var c = 0; c < info.Channels; c++)
                    interleaved[f * info.Channels + c] = (float)sound(c, (_position + f) / (double)info.SampleRate);
                _position += frames;
                return frames;
            }
        }
    }

    private static MediaFileInfo Info(int rate = 48000, int channels = 1, string codec = "WAV", bool lossy = false, bool video = false) =>
        new() { Codec = codec, SampleRate = rate, Channels = channels, IsLossy = lossy, IsVideo = video };

    private static double Tone(double amplitude, double hz, double t) => amplitude * Math.Sin(2 * Math.PI * hz * t);

    private Task<SessionManifest> Import(IMediaFileDecoder file, bool keepAudio = false) =>
        new FileImport(_store, file).ImportAsync(@"C:\Users\someone\fan noise.wav", keepAudio, cancellationToken: TestContext.Current.CancellationToken);

    private static string[] Keys(SessionManifest m) => [.. m.Remarks.Select(r => r.Key)];

    [Fact]
    public async Task A_file_becomes_a_session_without_hardware()
    {
        var reports = new List<double>();
        var import = new FileImport(_store, new FakeFile(Info(44100), 20, (_, t) => Tone(t < 10 ? 0.01 : 0.1, 2000, t)));
        var manifest = await import.ImportAsync(@"C:\Users\someone\fan noise.wav", keepAudio: true, new Direct(reports.Add), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((SessionKind.ImportedAudio, DataOrigin.Imported, SessionState.Complete, "fan noise.wav", true), (manifest.Kind, manifest.Origin, manifest.State, manifest.Name, manifest.IsSoundOnly));
        Assert.Equal((AudioSourceKind.File, "fan noise.wav", 44100), (manifest.Audio.Kind, manifest.Audio.DeviceName, manifest.Audio.SampleRate));
        Assert.Null(manifest.Machine);
        Assert.Empty(manifest.Remarks); // an uncompressed mono file has no limits worth mentioning
        Assert.Equal(20, manifest.DurationSeconds, 2);
        Assert.True(reports.Count > 20 && reports.Zip(reports.Skip(1)).All(p => p.Second >= p.First - 1e-9) && reports[^1] == 1);

        var data = _store.Load(manifest.Id);
        var f = data.Features!;
        Assert.Empty(data.Telemetry.Sensors);
        Assert.Equal((int)((20 * 44100 - f.Config.FftSize) / f.Config.HopSize) + 1, f.Count); // nothing was lost on the way
        Assert.Equal(f.Count, data.Spectrogram!.Columns);
        Assert.All(Enumerable.Range(0, f.Count).Where(i => f.Time[i] < 9.7), i => Assert.Equal(-40, f.RmsDb[i], 0.2));
        Assert.All(Enumerable.Range(0, f.Count).Where(i => f.Time[i] > 10.3), i => Assert.Equal(-20, f.RmsDb[i], 0.2));
        Assert.Equal(2000, f.Tones[^1][0].FrequencyHz, 1f);
        using var wav = new WavReader(data.AudioPath!);
        Assert.Equal(20, wav.DurationSeconds, 3);
        Assert.True(File.Exists(data.AudioPath) && !File.ReadAllText(Path.Combine(_dir, manifest.Id.ToString("D"), "manifest.json")).Contains("someone"), "The path of the file must not be stored");
    }

    private sealed class Direct(Action<double> report) : IProgress<double> { public void Report(double value) => report(value); }

    [Theory]
    [InlineData(1.0, -0.5, -12.04, "audio.file.leftChannel")]
    [InlineData(0.5, -1.0, -12.04, "audio.file.rightChannel")]
    [InlineData(1.0, 1.0, -12.04, null)]
    public async Task Stereo_is_not_mixed_so_opposite_channels_cannot_cancel(double left, double right, double level, string? remark)
    {
        var manifest = await Import(new FakeFile(Info(channels: 2), 5, (c, t) => (c == 0 ? left : right) * Tone(0.25, 1000, t)));
        Assert.Equal(level, manifest.AverageLevelDb!.Value, 0.1);
        Assert.Equal(remark is null ? [] : [remark], Keys(manifest));
    }

    [Fact]
    public async Task A_constant_offset_does_not_make_a_channel_louder()
    {
        var manifest = await Import(new FakeFile(Info(channels: 6), 5, (c, t) => c == 4 ? Tone(0.1, 1000, t) : 0.3));
        var remark = Assert.Single(manifest.Remarks);
        Assert.Equal(("audio.file.loudestChannel", "5", "6"), (remark.Key, remark.Args[0], remark.Args[1]));
        Assert.Equal(-20, manifest.AverageLevelDb!.Value, 0.1);
    }

    [Fact]
    public async Task Limits_of_the_file_are_noted()
    {
        Assert.Equal(["audio.file.video"], Keys(await Import(new FakeFile(Info(codec: "AAC", lossy: true, video: true), 3, (_, t) => Tone(0.1, 500, t)))));
        Assert.Equal(["audio.file.lossy", "audio.file.lowRate"], Keys(await Import(new FakeFile(Info(8000, codec: "AMR", lossy: true), 3, (_, t) => Tone(0.1, 500, t)))));
        var broken = await Import(new FakeFile(Info(), 75, (_, t) => Tone(0.1, 500, t)) { BreaksOff = true });
        Assert.Equal(new LocalizedText("audio.file.endedEarly", "1:15").ToString(), Assert.Single(broken.Remarks).ToString());
        // Every remark has a text in both languages.
        var text = new JsonLocalizer().RegisterAssembly(typeof(AudioText).Assembly);
        foreach (var key in (string[])["endedEarly", "tooLong", "invalid", "video", "lossy", "lowRate", "thinned", "leftChannel", "rightChannel", "loudestChannel", .. Enum.GetNames<MediaFileProblem>().Select(p => "problem." + p)])
        foreach (var language in new[] { "en", "zh-CN" })
            Assert.True(text.HasKey("audio.file." + key, language), key);
    }

    [Theory]
    [InlineData(8000, 8000)]
    [InlineData(11025, 11025)]
    [InlineData(192000, 192000)]
    [InlineData(384000, 192000)]
    [InlineData(4000, 8000)]
    public async Task Sample_rates_outside_the_supported_range_are_converted(int rate, int analysed)
    {
        var manifest = await Import(new FakeFile(Info(rate), 4, (_, t) => Tone(0.1, 1000, t)), keepAudio: true);
        var data = _store.Load(manifest.Id);
        Assert.Equal((analysed, analysed), (manifest.Audio.SampleRate, data.Features!.Config.SampleRate));
        Assert.Equal(4, manifest.DurationSeconds, 2);
        Assert.All(data.Features.Tones.Skip(1).SkipLast(1), t => Assert.Equal(1000, t[0].FrequencyHz, 1.5f));
        Assert.Equal(-20, manifest.AverageLevelDb!.Value, 0.15);
        Assert.Equal(analysed < rate, Keys(manifest).Contains("audio.file.thinned"));
    }

    [Fact]
    public async Task Invalid_values_are_left_out_and_everything_else_stays_in_place()
    {
        var manifest = await Import(new FakeFile(Info(), 10, (_, t) => t is > 4 and < 4.5 ? double.NaN : t is > 6 and < 6.1 ? 1e30 : Tone(0.1, 1000, t)), keepAudio: true);
        Assert.Equal(("audio.file.invalid", 6.0), (manifest.Remarks[0].Key, Math.Round(double.Parse(manifest.Remarks[0].Args[0], System.Globalization.CultureInfo.InvariantCulture), 1)));
        var f = _store.Load(manifest.Id).Features!;
        Assert.Equal(2, f.Discontinuity.Count(d => d));
        Assert.All(f.RmsDb, v => Assert.Equal(-20, v, 0.2));
        Assert.DoesNotContain(f.Time, t => t is > 3.9 and < 4.6);
        Assert.Equal(9.8, f.Time[^1], 0.2);
        using var wav = new WavReader(_store.Load(manifest.Id).AudioPath!);
        var samples = wav.ReadToEnd();
        Assert.Equal((480000, 0f), (samples.Length, samples[(int)(4.2 * 48000)]));
    }

    [Fact]
    public async Task Files_that_cannot_be_used_leave_nothing_behind()
    {
        async Task Refused(MediaFileProblem problem, IMediaFileDecoder file)
        {
            var e = await Assert.ThrowsAsync<MediaFileException>(() => Import(file));
            Assert.Equal(problem, e.Problem);
            Assert.Empty(_store.List());
            Assert.Empty(Directory.GetDirectories(_dir));
        }
        await Refused(MediaFileProblem.TooShort, new FakeFile(Info(), 0, (_, _) => 0));
        await Refused(MediaFileProblem.TooShort, new FakeFile(Info(), 0.9, (_, t) => Tone(0.1, 500, t)));
        await Refused(MediaFileProblem.Damaged, new FakeFile(Info(), 5, (_, _) => double.NaN));
    }

    [Theory]
    [InlineData(1)] // while the file is examined
    [InlineData(2)] // while it is measured
    public async Task Cancelling_leaves_nothing_behind(int pass)
    {
        using var cancel = new CancellationTokenSource();
        var starts = 0;
        var file = new FakeFile(Info(), 600, (_, t) => Tone(0.1, 500, t))
        {
            OnRead = position =>
            {
                if (position == 0) starts++;
                if (starts == pass && position > 48000 * 20) cancel.Cancel();
            },
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileImport(_store, file).ImportAsync("long.wav", true, cancellationToken: cancel.Token));
        Assert.Equal(pass, starts);
        Assert.Empty(_store.List());
        Assert.Empty(Directory.GetDirectories(_dir));
    }

    [Fact]
    public async Task Two_parts_of_a_recording_can_be_compared()
    {
        var random = new Random(5);
        var manifest = await Import(new FakeFile(Info(), 60, (_, t) => 0.01 * (random.NextDouble() - 0.5) + (t is > 30 and < 50 ? Tone(0.05, 3000, t) : 0)));
        var session = _store.Load(manifest.Id);
        var result = IntervalComparer.Compare(session, (5, 25), (32, 48), new LocalizedText("interval.a", "0:05", "0:25"), new LocalizedText("interval.b", "0:32", "0:48"));
        Assert.True(result.Comparison.BroadbandDeltaDb > 15);
        var tone = Assert.Single(result.Comparison.Tones);
        Assert.True(tone.OnlyInB && Math.Abs(tone.FrequencyHz - 3000) < 5);
        Assert.Equal(((5.0, 25.0), (32.0, 48.0)), IntervalComparer.Ranges(result.Comparison)!.Value);
        Assert.Equal(["interval.single"], result.Comparison.Notes.Select(n => n.Key));
        Assert.Equal(session.Features!.Config.Bands.Count, result.LevelsA.Length);
        // Stretches of the same sound do not differ, and short ones say so.
        var same = IntervalComparer.Compare(session, (2, 7), (10, 28), new LocalizedText("interval.a"), new LocalizedText("interval.b"));
        Assert.InRange(same.Comparison.BroadbandDeltaDb, -0.5, 0.5);
        Assert.Empty(same.Comparison.Tones);
        Assert.Equal(["interval.short", "interval.single"], same.Comparison.Notes.Select(n => n.Key));
        Assert.Throws<InvalidDataException>(() => IntervalComparer.Compare(session, (5, 25), (100, 120), new LocalizedText("interval.a"), new LocalizedText("interval.b")));
        Assert.Null(IntervalComparer.Ranges(result.Comparison with { ConditionA = "idle" }));
    }
}
