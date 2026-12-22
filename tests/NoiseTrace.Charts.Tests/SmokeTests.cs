using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Charts.Tests;

/// <summary>Every control with no data, one point, only NaN and normal data, in both themes, at awkward sizes.</summary>
public class SmokeTests
{
    public enum Data
    {
        None,
        Single,
        NaN,
        Normal,
    }

    public static TheoryData<string, Data> Cases()
    {
        var cases = new TheoryData<string, Data>();
        foreach (var name in Factories.Keys)
        foreach (var data in Enum.GetValues<Data>())
            cases.Add(name, data);
        return cases;
    }

    private static readonly Dictionary<string, Func<Data, ChartControl>> Factories = new()
    {
        ["spectrum"] = d => new SpectrumView
        {
            Source = d == Data.None ? null : Spectra(d), ShowPeakHold = true, ShowAverage = true, BandLowHz = 500, BandHighHz = 2000,
            Reference = d == Data.None ? null : new SpectrumTrace(Values(d, 300, -70), 40),
        },
        ["waterfall"] = d => new WaterfallView { Source = Spectra(d), Markers = [new ChartMarker(1, "M")] },
        ["waveform"] = d => new WaveformView { Source = Samples(d) },
        ["waveform-short"] = d => new WaveformView { Source = Samples(d), WindowSeconds = 0.005 },
        ["level-history"] = d => new LevelHistoryView { Rms = Series(d), Peak = Series(d) },
        ["spectrogram"] = d => new SpectrogramView
        {
            Spectrogram = d == Data.None ? null : Recorded(d),
            ToneTracks = [new ToneTrack { Id = 1, EndTime = 5, Times = [0, 1, 2], Hz = [100, float.NaN, 300] }, new ToneTrack()],
            Markers = [new ChartMarker(0.5, "")], Selection = new TimeRange(0.2, 0.4), PlaybackPosition = 0.3,
        },
        ["timeline"] = d => new TimelineView
        {
            Tracks = d == Data.None ? null : [new TimelineTrack("A", "dB", [new("x", Series(d)) { Fill = true }, new("y", Series(d))]), new TimelineTrack("Empty", "", [])],
            Segments = [new ChartSegment(0, 1, "S")], Markers = [new ChartMarker(1, "M")], Selection = new TimeRange(0.2, 0.9),
        },
        ["timeline-live"] = d => new TimelineView { Tracks = [new TimelineTrack("A", "dB", [new("x", Series(d))])], FollowLive = true },
        ["band-bars"] = d => new BandBarsView
        {
            Bands = d == Data.None ? null : AnalysisConfig.ThirdOctaveBands(25, d == Data.Single ? 26 : 20000), Levels = Values(d, 29, -60), CompareLevels = Values(d, 29, -50),
        },
        ["band-bars-difference"] = d => new BandBarsView
        {
            Bands = AnalysisConfig.ThirdOctaveBands(25, 20000), Levels = Values(d, 29, -60), CompareLevels = Values(d, 29, -50), Mode = BandBarsMode.Difference,
        },
        ["meter"] = d => new LevelMeterBar { Source = Level(d) },
        ["meter-vertical"] = d => new LevelMeterBar { Source = Level(d), Orientation = Orientation.Vertical },
        ["sparkline"] = d => new Sparkline { Source = d == Data.None ? null : Series(d) },
        ["scatter"] = d => new ScatterView { X = Values(d, 50, 10), Y = Values(d, 50, 30), XTitle = "X", YTitle = "Y" },
        ["heat-map"] = d => new HeatMapView
        {
            DeviceLayout = d == Data.None ? null : new HeatMapLayout(10, 20, d == Data.NaN ? "not a path" : "M0 0 H10 V20 H0 Z", "M1 1 H9"),
            Points = d switch
            {
                Data.None => null,
                Data.Single => [new HeatMapPoint("a", "A", 0.5, 0.5, 3)],
                Data.NaN => [new HeatMapPoint("a", "A", 0.5, 0.5, double.NaN), new HeatMapPoint("b", "B", 0.1, 0.5, double.NaN)],
                _ => [new HeatMapPoint("a", "A", 0.5, 0.2, 3), new HeatMapPoint("b", "B", 0.1, 0.8, 5)],
            },
        },
    };

    [AvaloniaTheory]
    [MemberData(nameof(Cases))]
    public void Control_draws_without_errors(string name, Data data)
    {
        var chart = Factories[name](data);
        using (var dark = Draw.ToBitmap(chart, 640, 300))
        using (var light = Draw.ToBitmap(chart, 640, 300, ChartTheme.Light))
        {
            // An empty sparkline is deliberately blank; everything else shows at least its frame.
            if (name == "sparkline" && data != Data.Normal) return;
            Assert.True(Draw.Colors(dark) >= 3, "dark picture is blank");
            Assert.True(Draw.Colors(light) >= 3, "light picture is blank");
            Assert.NotEqual(dark.GetPixelSpan().ToArray(), light.GetPixelSpan().ToArray());
        }

        // Tiny, narrow, flat and scaled, then back again.
        foreach (var (w, h, s) in new[] { (1, 1, 1f), (30, 400, 1f), (900, 12, 1f), (800, 500, 1.75f), (640, 300, 1f) })
            Draw.ToBitmap(chart, w, h, scale: s).Dispose();
        if (chart is InteractiveChart interactive)
        {
            for (var x = 0; x <= 640; x += 80) interactive.HoverAt(x, 150);
            Draw.ToBitmap(chart).Dispose();
            interactive.HoverAt(320, 120);
            Draw.ToBitmap(chart).Dispose();
        }

        chart.IsPaused = true;
        Draw.ToBitmap(chart).Dispose();
    }

    [AvaloniaFact]
    public void Every_control_works_in_a_window_at_fractional_scaling()
    {
        foreach (var (name, create) in Factories)
        {
            var chart = create(Data.Normal);
            var window = Draw.Show(chart, 500, 260);
            window.SetRenderScaling(1.5);
            Draw.Tick(2);
            window.MouseMove(new Point(250, 120));
            window.MouseWheel(new Point(250, 120), new Vector(0, 1));
            window.MouseDown(new Point(250, 120), Avalonia.Input.MouseButton.Left);
            window.MouseMove(new Point(300, 130));
            window.MouseUp(new Point(300, 130), Avalonia.Input.MouseButton.Left);
            Draw.Tick(2);
            using (var picture = Draw.Capture(window)) Assert.True(Draw.Colors(picture) >= 3, name);
            Assert.True(chart.LastRenderError is null, name + ": " + chart.LastRenderError);
            Assert.True(chart.FramesRecorded > 0, name);
            window.Close();
            Draw.Tick();
        }
    }

    [AvaloniaFact]
    public void Live_charts_allocate_nothing_per_frame_in_steady_state()
    {
        // The waterfall allocates its history while it fills (2048 slots); after that it only reuses it.
        var store = new SpectrumStore(WaterfallHistory.Capacity);
        for (var i = 0; i < WaterfallHistory.Capacity; i++) store.Publish(Draw.Spectrum(2049, -90, (500, -40)), 11.7, 10 + (i - 2048) * 0.0213);
        var samples = new SampleRingBuffer(48000, 480_000);
        var rms = new TimeSeriesBuffer(maxPoints: 4000, initialCapacity: 8000);
        var level = new LevelStore();
        var bands = new BandLevelStore();
        ChartControl[] charts =
        [
            new SpectrumView { Source = store, ShowPeakHold = true, ShowAverage = true },
            new WaterfallView { Source = store },
            new WaveformView { Source = samples },
            new LevelHistoryView { Rms = rms },
            new LevelMeterBar { Source = level },
            new BandBarsView { Source = bands, Bands = AnalysisConfig.ThirdOctaveBands(25, 20000) },
            new TimelineView { Tracks = [new TimelineTrack("A", "dBFS", [new("x", rms)])], FollowLive = true },
        ];
        var spectrum = Draw.Spectrum(2049, -90, (500, -40));
        var block = new float[1024];
        var bandLevels = new float[30];
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(900, 400));
        for (var i = 0; i < block.Length; i++) block[i] = MathF.Sin(i * 0.3f) * 0.1f;
        var bytes = new long[charts.Length];
        const int warm = 400, frames = 300;
        for (var f = 0; f < warm + frames; f++)
        {
            var time = 10 + f * 0.0213;
            store.Publish(spectrum, 11.7, time);
            samples.Write(block);
            rms.Append(time, -40);
            level.Publish(-40, -30, false, time);
            bands.Publish(bandLevels, time);
            for (var c = 0; c < charts.Length; c++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                charts[c].RenderTo(surface.Canvas, 900, 400, 1, ChartTheme.Dark);
                if (f >= warm) bytes[c] += GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }

        // The only allowance: a waterfall tile is frozen into an image object once every 128 columns.
        for (var c = 0; c < charts.Length; c++)
            Assert.True(bytes[c] / (double)frames <= 8, $"{charts[c].GetType().Name}: {bytes[c] / (double)frames} bytes per frame");
    }

    private static float[] Values(Data data, int count, float value) => data switch
    {
        Data.None => [],
        Data.Single => [value],
        Data.NaN => [.. Enumerable.Repeat(float.NaN, count)],
        _ => [.. Enumerable.Range(0, count).Select(i => value + MathF.Sin(i))],
    };

    private static SpectrumStore Spectra(Data data)
    {
        var store = new SpectrumStore();
        if (data == Data.Single) store.Publish([-50], 40, 1);
        if (data is Data.NaN or Data.Normal)
            for (var i = 0; i < 40; i++) store.Publish(Values(data, 513, -70), 40, 1 + i * 0.05);
        return store;
    }

    private static SampleRingBuffer Samples(Data data)
    {
        var ring = new SampleRingBuffer(48000, 48000);
        ring.Write(Values(data, data == Data.Normal ? 30_000 : 900, 0));
        return ring;
    }

    private static TimeSeriesBuffer Series(Data data)
    {
        var series = new TimeSeriesBuffer();
        var values = Values(data, 200, -50);
        for (var i = 0; i < values.Length; i++) series.Append(i * 0.1, values[i]);
        return series;
    }

    private static LevelStore Level(Data data)
    {
        var store = new LevelStore();
        if (data != Data.None) store.Publish(data == Data.NaN ? float.NaN : -20, data == Data.NaN ? float.NaN : -3, true, 1);
        return store;
    }

    private static SpectrogramSeries Recorded(Data data)
    {
        var columns = data == Data.Single ? 1 : 60;
        var bytes = new byte[columns * 32];
        new Random(1).NextBytes(bytes);
        return new SpectrogramSeries
        {
            Bins = 32, MinHz = 20, MaxHz = 20000, FloorDb = -130, CeilingDb = -10,
            Time = [.. Enumerable.Range(0, columns).Select(i => i * 0.1)], Data = bytes,
        };
    }
}
