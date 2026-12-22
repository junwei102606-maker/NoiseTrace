using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Storage.Tests;

public sealed class RoundTripTests
{
    [Fact]
    public async Task Every_stream_comes_back_exactly()
    {
        using var library = new TempLibrary();
        const int frames = 120;
        var before = Sample.Manifest();
        var manifest = await Sample.RecordAsync(library.Store, frames, audio: true, before);
        var data = library.Reopen().Load(manifest.Id);

        Sample.AssertFrames(data.Features!, frames);
        Sample.AssertColumns(data.Spectrogram!, frames);
        Assert.Equal(Sample.Config.NyquistHz, data.Spectrogram!.MaxHz);

        var seconds = frames * Sample.Config.HopSize / (double)Sample.Rate;
        Assert.Equal(250, data.Envelope!.Rate);
        Assert.Equal(0, data.Envelope.StartTime);
        Assert.Equal(Enumerable.Range(0, (int)(seconds * 250)).Select(i => Sample.Broadband(i)), data.Envelope.Broadband);
        Assert.Equal(Enumerable.Range(0, (int)(seconds * 250)).Select(i => Sample.HighBand(i)), data.Envelope.HighBand);

        Assert.Equal((int)seconds, data.Telemetry.Count);
        Same.Assert(Sample.Sensors(), data.Telemetry.Sensors);
        for (var i = 0; i < data.Telemetry.Count; i++)
        {
            Assert.Equal(Sample.Telemetry(i).Time, data.Telemetry.Time[i]);
            for (var s = 0; s < 3; s++) Assert.Equal(Sample.Telemetry(i).Values[s], data.Telemetry.Values[s][i]);
        }

        Assert.Equal([0.5, 1, 2], data.Events.Select(e => e.Time)); // sorted by time
        Assert.Equal("用户标记 \"quoted\"", data.Events[2].Label);
        Assert.Equal(["idle#1", "load#1"], data.Segments.Select(s => s.Id));
        Same.Assert(new LocalizedText("engine.idle", 1, "@engine.arg"), data.Segments[0].Label);
        Assert.Equal("front", data.Segments[1].PositionId);
        Assert.Equal("10 cm", data.Map!.DistanceNote);

        using var wav = new WavReader(data.AudioPath!);
        Assert.Equal(frames * Sample.Config.HopSize, wav.Length);
        var pcm = wav.ReadToEnd();
        for (var i = 0; i < pcm.Length; i++)
            if (Math.Abs(pcm[i] - Sample.Pcm(i)) > 1.01f / 32768) Assert.Fail($"Sample {i}: {pcm[i]} instead of {Sample.Pcm(i)}");
    }

    [Fact]
    public async Task Summary_fields_match_independently_computed_values()
    {
        using var library = new TempLibrary();
        const int frames = 100;
        var before = Sample.Manifest();
        var manifest = await Sample.RecordAsync(library.Store, frames, audio: true, before);

        double power = 0;
        for (var i = 0; i < frames; i++) power += Math.Pow(10, (-40 + i % 7) / 10.0);
        Assert.Equal(10 * Math.Log10(power / frames), manifest.AverageLevelDb!.Value, 4);
        Assert.Equal(-20, manifest.PeakLevelDb);
        Assert.Equal(Sample.FrameTime(frames - 1), manifest.DurationSeconds, 9); // the newest time of any stream
        Assert.Equal(3, manifest.EventCount);
        Assert.Equal(3, manifest.SensorCount);
        Assert.Equal(SessionState.Complete, manifest.State);
        Assert.True(manifest.HasAudio);
        var files = Directory.GetFiles(library.Store.GetSessionDirectory(manifest.Id));
        Assert.InRange(manifest.SizeBytes, files.Sum(f => new FileInfo(f).Length) - 4, files.Sum(f => new FileInfo(f).Length) + 4);
        Assert.Equal(["audio.wav", "envelope.bin", "events.json", "features.bin", "manifest.json", "map.json", "segments.json", "sensors.json", "spectrogram.bin", "telemetry.bin"],
            files.Select(Path.GetFileName).Order());

        // Everything else is what the caller passed in.
        Same.Assert(before with
        {
            State = SessionState.Complete, HasAudio = true, SensorCount = 3, EventCount = 3, DurationSeconds = manifest.DurationSeconds,
            AverageLevelDb = manifest.AverageLevelDb, PeakLevelDb = manifest.PeakLevelDb, SizeBytes = manifest.SizeBytes,
        }, library.Reopen().GetManifest(manifest.Id));
    }

    [Fact]
    public async Task Extreme_shapes_are_stored()
    {
        using var library = new TempLibrary();
        // No bands, no tones, no sensors, one spectrogram row.
        var config = Sample.Config with { Bands = [], MaxTones = 0, SpectrogramBins = 1 };
        await using (var recorder = library.Store.BeginSession(Sample.Manifest(), config, [], new RecordingOptions()))
        {
            recorder.AppendFeature(new FeatureFrame { Time = 1, RmsDb = float.NaN, PeakDb = float.NaN, Tones = [new TonalPeak(1, 2, 3)] });
            recorder.AppendSpectrogramColumn(1, [-200f]);
            recorder.AppendSpectrogramColumn(2, [float.PositiveInfinity]);
            recorder.AppendTelemetry(new Core.Hardware.TelemetrySample(1, []));
            var manifest = await recorder.CompleteAsync("Renamed", "New notes");
            Assert.Equal(("Renamed", "New notes"), (manifest.Name, manifest.Notes));
            Assert.Null(manifest.AverageLevelDb); // nothing was measured
            Assert.Null(manifest.PeakLevelDb);
            var data = library.Store.Load(manifest.Id);
            Assert.Equal(1, data.Features!.Count);
            Assert.Empty(data.Features.Tones[0]); // more tones than the configuration allows are not kept
            Assert.Equal([0, 255], data.Spectrogram!.Data);
            Assert.Equal(1, data.Telemetry.Count);
            Assert.Equal(0, data.Envelope!.Count);
        }

        // A session nothing was ever appended to.
        var empty = await library.Store.BeginSession(Sample.Manifest(), Sample.Config, Sample.Sensors(), new RecordingOptions { SaveAudio = true }).CompleteAsync();
        var loaded = library.Store.Load(empty.Id);
        Assert.Equal((0, 0, 0, 0), (loaded.Features!.Count, loaded.Spectrogram!.Columns, loaded.Envelope!.Count, loaded.Telemetry.Count));
        Assert.Equal(0, empty.DurationSeconds);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public async Task Audio_formats(int bits)
    {
        using var library = new TempLibrary();
        await using var recorder = library.Store.BeginSession(Sample.Manifest(), Sample.Config, [], new RecordingOptions { SaveAudio = true, AudioBitsPerSample = bits });
        recorder.AppendAudio(Sample.Pcm(0, 10000));
        var manifest = await recorder.CompleteAsync();
        using var wav = new WavReader(library.Store.Load(manifest.Id).AudioPath!);
        Assert.Equal(bits, wav.Format.BitsPerSample);
        Assert.Equal(10000, wav.Length);
    }

    // ------------------------------------------------------------------ analysis report

    [Fact]
    public async Task Analysis_report_round_trips_with_every_field_set()
    {
        using var library = new TempLibrary();
        var manifest = await Sample.RecordAsync(library.Store, 5);
        var filler = new Filler();
        var report = filler.Create<AnalysisReport>();

        // The filler reached the fields that were added after the first version of the format.
        Assert.Contains("AssociationResult.GroupSensorIds", filler.Touched);
        Assert.Contains("AssociationResult.EventThreshold", filler.Touched);
        Assert.Contains("ToneTrack.HarmonicNumber", filler.Touched);
        Assert.Contains("MapPointResult.BandDb", filler.Touched);

        library.Store.SaveAnalysis(manifest.Id, report);
        var loaded = library.Reopen().Load(manifest.Id);
        Same.Assert(report, loaded.Analysis);
        Assert.Equal(3, loaded.Manifest.FindingCount);
        Same.Assert(report.Headline, loaded.Manifest.Headline);
    }

    [Fact]
    public async Task Analysis_report_round_trips_with_defaults_nulls_and_empty_lists()
    {
        using var library = new TempLibrary();
        var manifest = await Sample.RecordAsync(library.Store, 5);
        foreach (var strength in Enum.GetValues<AssociationStrength>())
        {
            var report = new AnalysisReport
            {
                Associations = [new AssociationResult { FeatureId = "level", FeatureLabel = new LocalizedText("f"), SensorId = "s", SensorName = "n", Strength = strength, GroupSensorIds = [] }],
                Comparisons = [new ConditionComparison { ConditionA = "a", ConditionB = "b", LabelA = new LocalizedText(), LabelB = LocalizedText.Literal(""), Tones = [new ToneDifference { FrequencyHz = 1 }] }],
                Findings = [new Finding { Id = "x", Kind = FindingKind.NothingNotable, Title = new LocalizedText("t"), Summary = new LocalizedText("s") }],
            };
            library.Store.SaveAnalysis(manifest.Id, report);
            var loaded = library.Store.Load(manifest.Id);
            Same.Assert(report, loaded.Analysis);
            Assert.Null(loaded.Manifest.Headline); // an empty headline is no headline
        }
    }

    [Fact]
    public void Manifest_and_side_documents_round_trip_with_every_field_set()
    {
        foreach (var value in new object[]
                 {
                     new Filler().Create<SessionManifest>(), new Filler().Create<SensorsDocument>(), new Filler().Create<EventsDocument>(),
                     new Filler().Create<SegmentsDocument>(), new Filler().Create<AcousticMapInfo>(),
                 })
        {
            var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), SessionJson.Options);
            Same.Assert(value, System.Text.Json.JsonSerializer.Deserialize(json, value.GetType(), SessionJson.Options));
        }
    }

    [Fact]
    public void Unknown_properties_are_ignored_and_missing_ones_defaulted()
    {
        var json = """{"version":1,"future":{"a":[1,2]},"findings":[],"headline":{"key":"h","args":["1"],"later":true}}"""u8;
        var report = SessionJson.Deserialize<AnalysisReport>(json)!;
        Same.Assert(new AnalysisReport { Headline = new LocalizedText("h", "1") }, report);
        Assert.Equal("h", SessionJson.Deserialize<AnalysisReport>("""{"headline":"h"}"""u8)!.Headline.Key);
    }

    [Fact]
    public void Both_languages_have_the_same_keys()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(SessionStore).Assembly);
        Assert.Equal(localizer.Keys("en").Order(), localizer.Keys("zh-CN").Order());
        Assert.All(localizer.Keys("en"), key => Assert.StartsWith("storage.", key));
        foreach (var language in new[] { "en", "zh-CN" })
        {
            localizer.SetLanguage(language);
            foreach (var code in Enum.GetValues<StorageErrorCode>())
            {
                var key = "storage.error." + char.ToLowerInvariant(code.ToString()[0]) + code.ToString()[1..];
                Assert.True(localizer.HasKey(key, language), key);
            }
        }
    }
}
