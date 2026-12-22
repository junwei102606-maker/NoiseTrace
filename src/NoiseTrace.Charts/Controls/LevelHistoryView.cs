using Avalonia;
using Avalonia.Input;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// Level over time for the live pages: the RMS level as a filled line and, optionally, the sample peak as a thin line,
/// with the newest data at the right edge. Both series must use the same clock.
/// </summary>
public sealed class LevelHistoryView : InteractiveChart
{
    /// <summary>Defines the <see cref="Rms"/> property.</summary>
    public static readonly StyledProperty<ITimeSeriesSource?> RmsProperty =
        AvaloniaProperty.Register<LevelHistoryView, ITimeSeriesSource?>(nameof(Rms));

    /// <summary>Defines the <see cref="Peak"/> property.</summary>
    public static readonly StyledProperty<ITimeSeriesSource?> PeakProperty =
        AvaloniaProperty.Register<LevelHistoryView, ITimeSeriesSource?>(nameof(Peak));

    /// <summary>Defines the <see cref="WindowSeconds"/> property.</summary>
    public static readonly StyledProperty<double> WindowSecondsProperty =
        AvaloniaProperty.Register<LevelHistoryView, double>(nameof(WindowSeconds), 60.0);

    /// <summary>Defines the <see cref="FloorDb"/> property.</summary>
    public static readonly StyledProperty<double> FloorDbProperty =
        AvaloniaProperty.Register<LevelHistoryView, double>(nameof(FloorDb), double.NaN);

    /// <summary>Defines the <see cref="CeilingDb"/> property.</summary>
    public static readonly StyledProperty<double> CeilingDbProperty =
        AvaloniaProperty.Register<LevelHistoryView, double>(nameof(CeilingDb), double.NaN);

    /// <summary>Defines the <see cref="Markers"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<ChartMarker>?> MarkersProperty =
        AvaloniaProperty.Register<LevelHistoryView, IReadOnlyList<ChartMarker>?>(nameof(Markers));

    private readonly LevelHistoryScene _scene = new();
    private readonly SteadyRange _range = new();
    private double _end = double.NaN;

    static LevelHistoryView() => AffectsRender<LevelHistoryView>(WindowSecondsProperty, FloorDbProperty,
        CeilingDbProperty, MarkersProperty);

    /// <summary>RMS level in dBFS over time.</summary>
    public ITimeSeriesSource? Rms
    {
        get => GetValue(RmsProperty);
        set => SetValue(RmsProperty, value);
    }

    /// <summary>Optional sample-peak level in dBFS over time.</summary>
    public ITimeSeriesSource? Peak
    {
        get => GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    /// <summary>Time span across the plot in seconds, 1 to 86400 (default 60).</summary>
    public double WindowSeconds
    {
        get => GetValue(WindowSecondsProperty);
        set => SetValue(WindowSecondsProperty, value);
    }

    /// <summary>Bottom of the level axis in dBFS; NaN (default) = adapt to the visible data in 10 dB steps.</summary>
    public double FloorDb
    {
        get => GetValue(FloorDbProperty);
        set => SetValue(FloorDbProperty, value);
    }

    /// <summary>Top of the level axis in dBFS; NaN (default) = adapt to the visible data in 10 dB steps.</summary>
    public double CeilingDb
    {
        get => GetValue(CeilingDbProperty);
        set => SetValue(CeilingDbProperty, value);
    }

    /// <summary>Event lines in the time base of the series. Assign a new list to change them.</summary>
    public IReadOnlyList<ChartMarker>? Markers
    {
        get => GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => Rms is { IsLive: true } || Peak is { IsLive: true };

    private protected override long DataVersion => (Rms?.Version ?? 0) + (Peak?.Version ?? 0);

    internal LevelHistoryScene Scene => _scene;

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != RmsProperty && change.Property != PeakProperty) return;
        _end = double.NaN;
        _range.Reset();
        OnSourceChanged();
    }

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        scene.Layout();
        scene.Paused = IsPaused;
        scene.Markers.CopyFrom(Markers);
        var window = double.IsFinite(WindowSeconds) ? Math.Clamp(WindowSeconds, 1, 86400) : 60;
        // While paused the time range stays put; the series keep the samples inside it.
        if (pullData || double.IsNaN(_end)) _end = Newest(Rms, Newest(Peak, double.NaN));
        scene.HasData = !double.IsNaN(_end);
        scene.Time = scene.HasData ? SeriesTrace.ScrollingAxis(_end, window, scene.Plot.Width) : new TimeAxis(-window, 0);
        Build(scene.Rms, Rms);
        Build(scene.Peak, Peak);
        scene.ShowPeak = Peak is not null;
        scene.Levels = ResolveLevels();
        UpdateHover();
    }

    private protected override StandardCursorType CursorFor(SKPoint point) => StandardCursorType.Cross;

    private static double Newest(ITimeSeriesSource? source, double other)
    {
        if (source is null) return other;
        var data = source.Read();
        return data.Count == 0 ? other : double.IsNaN(other) ? data.Times[^1] : Math.Max(other, data.Times[^1]);
    }

    private void Build(SeriesTrace trace, ITimeSeriesSource? source) =>
        trace.Build(source is null || !_scene.HasData ? default : source.Read(), _scene.Time, _scene.Plot.Left, _scene.Plot.Right);

    private DbAxis ResolveLevels()
    {
        var low = LevelMath.Min(_scene.Rms.Min, _scene.Peak.Min);
        var high = LevelMath.Max(_scene.Rms.Max, _scene.Peak.Max);
        if (!float.IsNaN(low) && !float.IsNaN(high))
        {
            low = Math.Clamp(low, -160, 0);
            var max = high > 0 ? Math.Ceiling(high / 10) * 10 : Math.Min(0, Math.Ceiling((high + 2) / 10) * 10);
            var min = Math.Min(Math.Floor((low - 2) / 10) * 10, max - 30);
            _range.Offer(min, max, _end);
        }

        var floor = double.IsFinite(FloorDb) ? FloorDb : _range.HasValue ? _range.Min : -100;
        var ceiling = double.IsFinite(CeilingDb) ? CeilingDb : _range.HasValue ? _range.Max : 0;
        return new DbAxis(floor, ceiling);
    }

    private void UpdateHover()
    {
        var scene = _scene;
        scene.HoverVisible = IsHovering && scene.HasData && scene.Plot.Contains(PointerPixel);
        scene.Hover = PointerPixel;
        scene.HoverValue = float.NaN;
        var tag = scene.Tag;
        tag.Clear();
        if (!scene.HoverVisible) return;
        var time = scene.Time.FromUnit((PointerPixel.X - scene.Plot.Left) / scene.Plot.Width);
        scene.HoverValue = AddValue(tag, ChartStringKeys.Rms, Rms, time);
        if (Peak is not null)
        {
            tag.NewLine();
            AddValue(tag, ChartStringKeys.Peak, Peak, time);
        }

        tag.NewLine();
        if (ChartFormat.TrySeconds(time - scene.Time.End, tag.Reserve(), out var n, 1, false))
            tag.Commit(n, TextTone.Secondary, tabular: true);
    }

    private static float AddValue(TagText tag, string key, ITimeSeriesSource? source, double time)
    {
        var value = float.NaN;
        if (source is not null)
        {
            var data = source.Read();
            var index = SeriesTrace.NearestIndex(data, time);
            if (index >= 0) value = data.Values[index];
        }

        tag.Add(ChartStrings.Get(key), TextTone.Secondary);
        tag.Add("  ");
        tag.AddDb(value);
        return value;
    }
}

/// <summary>NaN-aware minimum and maximum: NaN means "no value" and loses against any number.</summary>
internal static class LevelMath
{
    public static float Min(float a, float b) => float.IsNaN(a) ? b : float.IsNaN(b) ? a : MathF.Min(a, b);

    public static float Max(float a, float b) => float.IsNaN(a) ? b : float.IsNaN(b) ? a : MathF.Max(a, b);
}

/// <summary>Drawing half of <see cref="LevelHistoryView"/>.</summary>
internal sealed class LevelHistoryScene : ChartScene
{
    private readonly TickList _timeTicks = new();
    private readonly TickList _levelTicks = new();

    public SKRect Plot;
    public TimeAxis Time = new(0, 1);
    public DbAxis Levels = new(-100, 0);
    public bool HasData;
    public bool ShowPeak;
    public bool Paused;
    public bool HoverVisible;
    public SKPoint Hover;
    public float HoverValue;

    public SeriesTrace Rms { get; } = new();

    public SeriesTrace Peak { get; } = new();

    public MarkerSet Markers { get; } = new();

    public TagText Tag { get; } = new();

    public void Layout() => Plot = PlotRect();

    protected override void OnDraw(SKCanvas canvas)
    {
        DrawPlotBackground(canvas, Plot);
        Time.GetTicks(_timeTicks, Plot.Width / Scale, TimeLabelMode.RelativeToEnd);
        Levels.GetTicks(_levelTicks, Plot.Height / Scale, 24);
        DrawGridVertical(canvas, Plot, _timeTicks);
        DrawGridHorizontal(canvas, Plot, _levelTicks);
        var scale = new VerticalScale(Levels.MinDb, Levels.MaxDb, Plot.Top, Plot.Bottom);
        if (HasData)
        {
            canvas.Save();
            canvas.ClipRect(Plot);
            DrawCurveArea(canvas, Rms.Bars, scale, Plot.Bottom, WithOpacity(Theme.Accent, 0.16f));
            if (ShowPeak) DrawCurve(canvas, Peak.Bars, scale, PeakColor, 1f);
            DrawCurve(canvas, Rms.Bars, scale, Theme.Accent, 1.5f);
            canvas.Restore();
            DrawMarkers(canvas, Plot, Markers, Time, onImage: false, labelTop: Plot.Top + Dip(6));
        }
        else
        {
            DrawEmptyState(canvas, Plot, ChartStrings.Get(ChartStringKeys.NoData));
        }

        DrawLegend(canvas);
        if (Paused) DrawBadge(canvas, Plot, ChartStrings.Get(ChartStringKeys.Paused), Theme.Attention, pauseGlyph: true);
        if (HoverVisible)
        {
            VLine(canvas, Hover.X, Plot.Top, Plot.Bottom, WithOpacity(Theme.TextSecondary, 0.6f));
            if (float.IsFinite(HoverValue))
            {
                var y = scale.ToPixel(HoverValue);
                FillCircle(canvas, Hover.X, y, 3.5f * Scale, Theme.PlotBackground);
                FillCircle(canvas, Hover.X, y, 2.5f * Scale, Theme.Accent);
            }

            DrawTag(canvas, Plot, Hover.X, Hover.Y, Tag);
        }

        DrawFocusFrame(canvas, Plot);
        DrawLabelsBottom(canvas, Plot, _timeTicks, Theme.TextMuted);
        DrawLabelsSide(canvas, Plot, _levelTicks, Theme.TextMuted, left: true);
    }

    private SKColor PeakColor => Mix(Theme.PlotBackground, Theme.TextSecondary, 0.75f);

    private void DrawLegend(SKCanvas canvas)
    {
        var y = Plot.Bottom - Dip(12);
        var x = Plot.Left + Dip(8);
        Text.Draw(canvas, "dBFS", x, Text.BaselineForTop(TextStyle.Caption, Plot.Top + Dip(4)), TextStyle.Caption,
            Theme.TextMuted);
        if (!HasData || !ShowPeak || Plot.Height < Dip(60)) return;
        x = LegendItem(canvas, x, y, ChartStrings.Get(ChartStringKeys.Rms), Theme.Accent);
        LegendItem(canvas, x, y, ChartStrings.Get(ChartStringKeys.Peak), PeakColor);
    }

    private float LegendItem(SKCanvas canvas, float x, float y, string label, SKColor color)
    {
        FillRect(canvas, x, y - MathF.Max(1, Dip(1)), x + Dip(12), y + MathF.Max(1, Dip(1)), color);
        return x + Dip(18) + Dip(14) + Text.Draw(canvas, label, x + Dip(18), Text.BaselineForCenter(TextStyle.Small, y),
            TextStyle.Small, Theme.TextSecondary);
    }
}
