using NoiseTrace.Charts;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.ChartGallery;

/// <summary>One gallery entry: a configured control and the size it is shown at.</summary>
/// <param name="Name">File name and heading.</param>
/// <param name="Width">Width in DIPs.</param>
/// <param name="Height">Height in DIPs.</param>
/// <param name="Create">Creates the control on the given data.</param>
/// <param name="HoverX">Pointer position for the picture as a fraction of the width; NaN = no pointer.</param>
/// <param name="HoverY">Pointer position as a fraction of the height.</param>
/// <param name="Scale">Device pixels per DIP for the picture.</param>
internal sealed record ChartSample(string Name, double Width, double Height, Func<SyntheticLab, ChartControl> Create,
    double HoverX = double.NaN, double HoverY = 0.5, float Scale = 1f);

internal static class Samples
{
    /// <summary>Filter for "--only": exact sample names separated by commas; null = everything.</summary>
    public static bool Matches(ChartSample sample, string? names) =>
        names is null || names.Split(",").Contains(sample.Name, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ChartSample> All { get; } =
    [
        new("spectrum", 1200, 380, lab => new SpectrumView { Source = lab.Spectra, ShowPeakHold = true }),
        new("spectrum-full", 1200, 380, lab => new SpectrumView
        {
            Source = lab.Spectra, ShowPeakHold = true, ShowAverage = true, BandLowHz = 7000, BandHighHz = 10500,
            Reference = Reference(),
        }, 0.62, 0.35),
        new("spectrum-linear-2x", 700, 260, lab => new SpectrumView
        {
            Source = lab.Spectra, FrequencyScale = FrequencyScale.Linear, IsPaused = false,
        }, Scale: 2f),
        new("waterfall", 1200, 380, lab => new WaterfallView
        {
            Source = lab.Spectra, FloorDb = -115, CeilingDb = -45,
            Markers = [new ChartMarker(106, "Load started"), new ChartMarker(115, "Load stopped", ChartMarkerKind.Automatic), new ChartMarker(126, "Load started")],
        }),
        new("waterfall-hover", 1200, 380, lab => new WaterfallView
        {
            Source = lab.Spectra, ColorMap = ColormapKind.Viridis, FrequencyScale = FrequencyScale.Linear,
            FloorDb = -115, CeilingDb = -45,
        }, 0.55, 0.6),
        new("waveform", 1200, 220, lab => new WaveformView { Source = lab.Samples }, 0.4, 0.3),
        new("waveform-short", 1200, 220, lab => new WaveformView { Source = lab.Samples, WindowSeconds = 0.02 }),
        new("waveform-clipped", 700, 160, _ => new WaveformView { Source = ClippedSine(), WindowSeconds = 0.5, IsPaused = false }),
        new("level-history", 1200, 180, lab => new LevelHistoryView { Rms = lab.Rms, Peak = lab.Peak }, 0.7, 0.4),
        new("level-history-1.5x", 420, 140, lab => new LevelHistoryView { Rms = lab.Rms }, Scale: 1.5f),
        new("spectrogram", 1200, 400, _ => new SpectrogramView
        {
            Spectrogram = SyntheticSession.ThreeMinutes.Spectrogram, FloorDb = -115, CeilingDb = -45,
            ToneTracks = SyntheticSession.ThreeMinutes.Tracks, HighlightedTrackIds = [2], Markers = SessionMarkers(),
            Selection = new TimeRange(126, 135), PlaybackPosition = 180, TimeLabels = TimeLabelMode.Clock,
            ClockOriginSeconds = 14 * 3600,
        }),
        new("spectrogram-zoomed", 1200, 400, _ => new SpectrogramView
        {
            Spectrogram = SyntheticSession.ThreeMinutes.Spectrogram, FloorDb = -115, CeilingDb = -45, ColorMap = ColormapKind.Inferno,
            ViewStart = 214, ViewEnd = 232, ViewMinHz = 80, ViewMaxHz = 12000,
        }, 0.6, 0.3),
        new("timeline-live", 1200, 520, lab => new TimelineView
        {
            Tracks = Tracks(lab, live: true), FollowLive = true, WindowSeconds = 60, TimeLabels = TimeLabelMode.RelativeToEnd,
            Markers = [new ChartMarker(106, "Load started"), new ChartMarker(115, "Load stopped", ChartMarkerKind.Automatic), new ChartMarker(126, "Noise")],
        }),
        new("timeline-session", 1200, 560, _ => new TimelineView
        {
            Tracks = Tracks(SyntheticSession.ThreeMinutes.Lab, live: false), Markers = SessionMarkers(),
            Segments = SessionSegments(), Selection = new TimeRange(206, 215),
        }, 0.36, 0.5),
        new("band-bars", 900, 260, lab => new BandBarsView { Bands = SyntheticLab.Bands, Source = lab.BandLevels }, 0.5, 0.4),
        new("band-bars-compare", 900, 260, _ => new BandBarsView
        {
            Bands = SyntheticLab.Bands, Levels = BandsAt(110), CompareLevels = BandsAt(103), Label = "Load", CompareLabel = "Idle",
        }),
        new("band-bars-difference", 900, 260, _ => new BandBarsView
        {
            Bands = SyntheticLab.Bands, Levels = BandsAt(110), CompareLevels = BandsAt(103), Label = "Load", CompareLabel = "Idle",
            Mode = BandBarsMode.Difference,
        }),
        new("level-meter", 420, 28, lab => new LevelMeterBar { Source = lab.Level }),
        new("level-meter-hot", 420, 28, _ => new LevelMeterBar { Source = HotLevel() }),
        new("level-meter-vertical", 44, 260, _ => new LevelMeterBar { Source = HotLevel(), Orientation = Avalonia.Layout.Orientation.Vertical }),
        new("level-meter-mini", 120, 8, lab => new LevelMeterBar { Source = lab.Level, ShowScale = false }),
        new("sparkline", 180, 36, lab => new Sparkline { Source = lab.GpuFan, MinimumSpan = 100 }),
        new("scatter", 560, 360, _ => Scatter(), 0.72, 0.36),
        new("heat-map", 760, 560, _ => new HeatMapView
        {
            DeviceLayout = Tower, SelectedId = "top", Points =
            [
                new("front", "Front", 0.1, 0.45, -58.2), new("side", "Side panel", 0.5, 0.5, -52.7),
                new("top", "Top vent", 0.45, 0.06, -44.1), new("rear", "Rear fan", 0.93, 0.22, -47.9),
                new("psu", "Power supply", 0.75, 0.88, -55.4), new("bottom", "Bottom", 0.3, 0.93, double.NaN),
            ],
        }),
    ];

    /// <summary>
    /// Load test, measured by "--bench" only: one hour fully visible and following live, five sound features at
    /// 23.4 points per second (84 000 points each) and 40 telemetry series at one per second, in 12 tracks.
    /// </summary>
    public static ChartSample OneHour { get; } = new("timeline-1h-45-series", 1600, 900, lab =>
    {
        var random = new Random(1);
        var features = Enumerable.Range(0, 5).Select(_ => new TimeSeriesBuffer(maxPoints: 90_000)).ToArray();
        var telemetry = Enumerable.Range(0, 40).Select(_ => new TimeSeriesBuffer(maxPoints: 4_000)).ToArray();
        var step = 0L;
        void Add(double time)
        {
            if (step % 2 == 0)
                for (var i = 0; i < features.Length; i++) features[i].Append(time, (float)(-60 + i * 5 + 4 * random.NextDouble()));
            if (step++ % 47 != 0) return;
            for (var i = 0; i < telemetry.Length; i++) telemetry[i].Append(time, (float)(40 + i + 5 * Math.Sin(time / (20 + i)) + random.NextDouble()));
        }

        for (var t = lab.Time - 3600; t < lab.Time; t += SyntheticLab.HopSeconds) Add(t);
        lab.Stepped += Add;
        var tracks = new List<TimelineTrack>
        {
            new("Level", "dBFS", [.. features[..2].Select((s, i) => new TimelineSeries($"F{i}", s))]),
            new("Bands", "dBFS", [.. features[2..].Select((s, i) => new TimelineSeries($"B{i}", s))]),
        };
        for (var i = 0; i < 10; i++)
            tracks.Add(new TimelineTrack($"Group {i}", "", [.. telemetry.Skip(i * 4).Take(4).Select((s, k) => new TimelineSeries($"S{k}", s))]));
        return new TimelineView { Tracks = tracks, FollowLive = true, WindowSeconds = 3600 };
    });

    private static HeatMapLayout Tower { get; } = new(210, 220,
        "M12 4 H198 Q206 4 206 12 V206 Q206 214 198 214 H12 Q4 214 4 206 V12 Q4 4 12 4 Z",
        "M18 18 H192 V168 H18 Z M18 176 H192 V204 H18 Z M172 34 A17 17 0 1 0 172 68 A17 17 0 1 0 172 34 M60 62 H120 V122 H60 Z M34 132 H160 V150 H34 Z");

    private static IReadOnlyList<ChartMarker> SessionMarkers() =>
    [
        new(106, "Load started"), new(115, "Load stopped", ChartMarkerKind.Automatic), new(166, "Charger plugged in"),
        new(221, "Samples lost", ChartMarkerKind.Critical), new(246, "Noise started", ChartMarkerKind.Attention),
    ];

    private static IReadOnlyList<ChartSegment> SessionSegments() =>
    [
        new(100, 146, "Idle, charger unplugged", 0), new(146, 206, "Load, charger unplugged", 1), new(206, 280, "Load, charger plugged in", 2),
    ];

    private static IReadOnlyList<TimelineTrack> Tracks(SyntheticLab lab, bool live) =>
    [
        new("Level", "dBFS", [new("RMS", lab.Rms) { Fill = true }, new("8\u201312.5 kHz", lab.HighBand)]) { Weight = 1.4 },
        new("GPU load", "%", [new("", lab.GpuLoad) { Decimals = 0, Fill = true, ColorIndex = 3 }]) { Minimum = 0, Maximum = 100 },
        new("GPU power", "W", [new("", lab.GpuPower) { Decimals = 0, ColorIndex = 2 }]),
        new("Fans", "rpm", [new("GPU", lab.GpuFan) { Decimals = 0, ColorIndex = 5 }, new("CPU", lab.CpuFan) { Decimals = 0, ColorIndex = 7 }]),
        new(live ? "Temperature" : "GPU temperature", "\u00b0C", [new("", lab.GpuTemperature) { Decimals = 0, ColorIndex = 4 }]),
    ];

    /// <summary>Mean band levels of one second of the synthetic scene.</summary>
    private static float[] BandsAt(double time)
    {
        var lab = new SyntheticLab();
        lab.Advance(time - lab.Time);
        var sum = new double[SyntheticLab.Bands.Count];
        for (var i = 0; i < 47; i++)
        {
            lab.Advance(SyntheticLab.HopSeconds);
            for (var b = 0; b < sum.Length; b++) sum[b] += Math.Pow(10, lab.LatestBands[b] / 10) / 47;
        }

        return [.. sum.Select(p => (float)(10 * Math.Log10(p)))];
    }

    private static LevelStore HotLevel()
    {
        var store = new LevelStore();
        store.Publish(-4.2f, 0f, true, 1);
        return store;
    }

    private static ScatterView Scatter()
    {
        var random = new Random(6);
        var x = new float[260];
        var y = new float[260];
        for (var i = 0; i < x.Length; i++)
        {
            x[i] = (float)(30 + 210 * random.NextDouble());
            y[i] = (float)(-62 + 0.055 * x[i] + 3 * (random.NextDouble() + random.NextDouble() - 1));
        }

        return new ScatterView { X = x, Y = y, XTitle = "GPU power (W)", YTitle = "Tone at 8.4 kHz (dBFS)" };
    }

    /// <summary>A swelling sine that overloads for part of the time.</summary>
    private static SampleRingBuffer ClippedSine()
    {
        var ring = new SampleRingBuffer(48000, 48000);
        var samples = new float[48000];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = Math.Clamp((float)((0.7 + 0.5 * Math.Sin(i * 2 * Math.PI / 16000)) * Math.Sin(i * 0.02)), -1f, 1f);
        ring.Write(samples);
        return ring;
    }

    private static SpectrumTrace Reference()
    {
        var lab = new SyntheticLab();
        lab.Advance(4);
        var view = new SpectrumView { Source = lab.Spectra };
        Renderer.RenderOnce(view, 400, 200);
        lab.Advance(1.5);
        Renderer.RenderOnce(view, 400, 200);
        return view.CaptureAverage("Charger unplugged")!;
    }
}
