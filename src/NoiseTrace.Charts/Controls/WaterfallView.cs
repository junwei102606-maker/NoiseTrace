using Avalonia;
using Avalonia.Input;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>Base class of charts with time to the right, frequency upwards and level as colour.</summary>
public abstract class FrequencyTimeChart : FrequencyChart
{
    /// <summary>Defines the <see cref="ColorMap"/> property.</summary>
    public static readonly StyledProperty<ColormapKind> ColorMapProperty =
        AvaloniaProperty.Register<FrequencyTimeChart, ColormapKind>(nameof(ColorMap));

    /// <summary>Defines the <see cref="ShowColorScale"/> property.</summary>
    public static readonly StyledProperty<bool> ShowColorScaleProperty =
        AvaloniaProperty.Register<FrequencyTimeChart, bool>(nameof(ShowColorScale), true);

    /// <summary>Defines the <see cref="Markers"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<ChartMarker>?> MarkersProperty =
        AvaloniaProperty.Register<FrequencyTimeChart, IReadOnlyList<ChartMarker>?>(nameof(Markers));

    static FrequencyTimeChart() =>
        AffectsRender<FrequencyTimeChart>(ColorMapProperty, ShowColorScaleProperty, MarkersProperty);

    private protected FrequencyTimeChart()
    {
    }

    /// <summary>Colour map (default magma). Can be changed at any time; the picture is re-coloured from stored levels.</summary>
    public ColormapKind ColorMap
    {
        get => GetValue(ColorMapProperty);
        set => SetValue(ColorMapProperty, value);
    }

    /// <summary>Shows the colour legend right of the plot (default true).</summary>
    public bool ShowColorScale
    {
        get => GetValue(ShowColorScaleProperty);
        set => SetValue(ShowColorScaleProperty, value);
    }

    /// <summary>Event lines, in the time base of the data. Assign a new list to change them.</summary>
    public IReadOnlyList<ChartMarker>? Markers
    {
        get => GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    private protected override bool OnWheel(SKPoint point, double notches, KeyModifiers modifiers)
    {
        var plot = PlotArea;
        ZoomFrequency(Math.Clamp((plot.Bottom - point.Y) / plot.Height, 0, 1), ViewportMath.WheelFactor(notches));
        return true;
    }

    private protected abstract SKRect PlotArea { get; }
}

/// <summary>Drawing code shared by the live and the recorded spectrogram.</summary>
internal abstract class FrequencyTimeScene : ChartScene
{
    protected readonly TickList FrequencyTicks = new();
    protected readonly TickList TimeTicks = new();
    private readonly TickList _levelTicks = new();
    private readonly ColorStrip _strip = new();

    public FrequencyAxis Axis = FrequencyAxis.Audio;
    public DbAxis Levels = new(-120, -10);
    public TimeAxis Time = new(0, 1);
    public SKRect Plot;
    public Colormap Colors = Colormap.Get(ColormapKind.Magma);
    public bool ShowScale = true;
    public bool Paused;
    public bool HoverVisible;
    public SKPoint Hover;

    public MarkerSet Markers { get; } = new();

    public TagText Tag { get; } = new();

    public void Layout() => Plot = PlotRect(rightDip: ShowScale ? 56 : 12);

    public override void ReleaseResources()
    {
        _strip.Dispose();
        base.ReleaseResources();
    }

    /// <summary>Faint frequency lines over the picture; light ink because the colour maps start dark.</summary>
    protected void DrawFrequencyGrid(SKCanvas canvas)
    {
        Axis.GetTicks(FrequencyTicks, Plot.Height / Scale, 26);
        for (var i = 0; i < FrequencyTicks.Count; i++)
        {
            ref var tick = ref FrequencyTicks[i];
            if (tick.IsMajor && tick.Unit is > 0.005 and < 0.995)
                HLine(canvas, Plot.Left, Plot.Right, Plot.Bottom - (float)tick.Unit * Plot.Height,
                    SKColors.White.WithAlpha(22));
        }
    }

    protected void DrawFrequencyLabels(SKCanvas canvas) =>
        DrawLabelsSide(canvas, Plot, FrequencyTicks, Theme.TextMuted, left: true);

    protected void DrawColorScale(SKCanvas canvas)
    {
        if (!ShowScale) return;
        var left = Plot.Right + Dip(10);
        var width = Dip(8);
        _strip.Draw(canvas, left, Plot.Top, (int)width, (int)Plot.Height, Colors);
        Levels.GetTicks(_levelTicks, Plot.Height / Scale, 34);
        DrawLabelsSide(canvas, new SKRect(left, Plot.Top, left + width, Plot.Bottom), _levelTicks, Theme.TextMuted,
            left: false);
        Text.Draw(canvas, "dBFS", left, Text.BaselineForTop(TextStyle.Caption, Plot.Bottom + Dip(3)),
            TextStyle.Caption, Theme.TextMuted);
    }

    protected void DrawCrosshair(SKCanvas canvas)
    {
        if (!HoverVisible) return;
        var ink = SKColors.White.WithAlpha(110);
        VLine(canvas, Hover.X, Plot.Top, Plot.Bottom, ink);
        HLine(canvas, Plot.Left, Plot.Right, Hover.Y, ink);
        DrawTag(canvas, Plot, Hover.X, Hover.Y, Tag);
    }
}

/// <summary>
/// Live spectrogram: time runs to the right with the newest spectrum at the right edge, frequency upwards, level as
/// colour. Reads every spectrum of an <see cref="ISpectrumHistorySource"/> (normally the same
/// <see cref="SpectrumStore"/> the <see cref="SpectrumView"/> shows) and keeps its own history, so colour map, level
/// range, frequency range and size can change at any time. Time without data stays empty.
/// </summary>
public sealed class WaterfallView : FrequencyTimeChart
{
    /// <summary>Defines the <see cref="Source"/> property.</summary>
    public static readonly StyledProperty<ISpectrumHistorySource?> SourceProperty =
        AvaloniaProperty.Register<WaterfallView, ISpectrumHistorySource?>(nameof(Source));

    /// <summary>Defines the <see cref="WindowSeconds"/> property.</summary>
    public static readonly StyledProperty<double> WindowSecondsProperty =
        AvaloniaProperty.Register<WaterfallView, double>(nameof(WindowSeconds), 30.0);

    private readonly WaterfallHistory _history = new();
    private readonly WaterfallScene _scene = new();
    private float[] _column = [];
    private long _generation = -1;
    private long _nextColumn;

    static WaterfallView() => AffectsRender<WaterfallView>(WindowSecondsProperty);

    /// <summary>The spectra to show.</summary>
    public ISpectrumHistorySource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Time span across the plot in seconds, 1 to 3600 (default 30).</summary>
    public double WindowSeconds
    {
        get => GetValue(WindowSecondsProperty);
        set => SetValue(WindowSecondsProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => Source is not null;

    private protected override long DataVersion => Source?.Version ?? 0;

    private protected override SKRect PlotArea => _scene.Plot;

    internal WaterfallScene Scene => _scene;

    internal WaterfallHistory History => _history;

    /// <summary>Empties the picture; it fills again from the next spectrum on.</summary>
    public void ClearHistory()
    {
        lock (Gate)
        {
            _history.Clear();
            _scene.Image.Invalidate();
        }

        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        lock (Gate)
        {
            _history.Clear();
            _scene.Image.Invalidate();
            _generation = -1;
        }

        OnSourceChanged();
    }

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        var window = double.IsFinite(WindowSeconds) ? Math.Clamp(WindowSeconds, 1, 3600) : 30;
        _history.SlotSeconds = window / WaterfallHistory.Capacity;
        var firstChanged = _history.End;
        if (pullData) firstChanged = Pull();

        scene.ShowScale = ShowColorScale;
        scene.Layout();
        scene.Axis = VisibleAxis;
        scene.Levels = new DbAxis(FloorDb, CeilingDb);
        scene.Colors = Colormap.Get(ColorMap);
        scene.Paused = IsPaused;
        scene.Markers.CopyFrom(Markers);
        scene.HasData = !_history.IsEmpty;
        var width = Math.Max(1, (int)scene.Plot.Width);
        var height = Math.Max(1, (int)scene.Plot.Height);
        var secondsPerPixel = window / width;
        if (scene.HasData)
        {
            scene.Image.Configure(width, height, scene.Axis, _history.BinHz, _history.BinCount, secondsPerPixel,
                scene.Colors, (float)scene.Levels.MinDb, (float)scene.Levels.MaxDb);
            scene.Image.Update(_history, firstChanged);
            var end = (scene.Image.Newest + 1) * secondsPerPixel;
            scene.Time = new TimeAxis(end - window, end);
        }
        else
        {
            scene.Time = new TimeAxis(0, window);
        }

        UpdateHover();
    }

    private protected override StandardCursorType CursorFor(SKPoint point) => StandardCursorType.Cross;

    private protected override bool OnDragStart(SKPoint origin, KeyModifiers modifiers)
    {
        BeginFrequencyPan();
        return true;
    }

    private protected override void OnDrag(SKPoint origin, SKPoint point) =>
        PanFrequencyFromDragStart((point.Y - origin.Y) / _scene.Plot.Height);

    private protected override bool OnPanKey(double x, double y)
    {
        if (y == 0) return false;
        PanFrequency(y);
        return true;
    }

    /// <summary>Reads the new spectra; returns the first history slot that changed.</summary>
    private long Pull()
    {
        var firstChanged = _history.End;
        var source = Source;
        if (source is null) return firstChanged;
        var info = source.GetInfo();
        if (info.Generation != _generation)
        {
            _generation = info.Generation;
            _nextColumn = info.FirstColumn;
            if (info.BinCount == 0)
            {
                _history.Clear();
                _scene.Image.Invalidate();
            }
        }

        if (info.BinCount == 0) return firstChanged;
        if (_column.Length != info.BinCount) _column = new float[info.BinCount];
        for (var i = Math.Max(_nextColumn, info.FirstColumn); i < info.EndColumn; i++)
        {
            if (!source.TryReadColumn(i, _column, out var time)) break;
            var restarted = _history.BinCount != info.BinCount || _history.BinHz != info.BinHz || time < _history.LastTime;
            var slot = _history.Add(_column, info.BinHz, time);
            if (restarted)
            {
                _scene.Image.Invalidate();
                firstChanged = slot;
            }

            firstChanged = Math.Min(firstChanged, slot);
            _nextColumn = i + 1;
        }

        return firstChanged;
    }

    private void UpdateHover()
    {
        var scene = _scene;
        scene.HoverVisible = IsHovering && scene.HasData && scene.Plot.Contains(PointerPixel);
        scene.Hover = PointerPixel;
        var tag = scene.Tag;
        tag.Clear();
        if (!scene.HoverVisible) return;

        var image = scene.Image;
        var pixel = image.Newest - image.Width + 1 + (long)(PointerPixel.X - scene.Plot.Left);
        var row = Math.Clamp((int)(PointerPixel.Y - scene.Plot.Top), 0, Math.Max(0, image.Height - 1));
        var hz = scene.Axis.FromUnit((scene.Plot.Bottom - PointerPixel.Y) / scene.Plot.Height);
        var level = float.NaN;

        // Same rule as the picture: the strongest bin of all spectra that fall into the pixel under the pointer.
        if (_history.TryGetSlots(pixel, image.SecondsPerPixel, out var slot, out var lastSlot) &&
            image.RowMap.TryGetBins(row, out var first, out var last))
        {
            for (; slot <= lastSlot; slot++)
            {
                var data = _history.Column(slot);
                for (var bin = first; bin <= Math.Min(last, data.Length - 1); bin++)
                {
                    var db = LevelCode.ToDb(data[bin]);
                    if (!(db > level) && !float.IsNaN(level)) continue;
                    level = db;
                    hz = bin * _history.BinHz;
                }
            }
        }

        tag.AddHertz(hz, strong: true);
        tag.Add("  ");
        if (float.IsNaN(level)) tag.Add(ChartFormat.NoValue, TextTone.Muted);
        else tag.AddDb(level);
        tag.NewLine();
        var seconds = (pixel - image.Newest) * image.SecondsPerPixel;
        if (ChartFormat.TrySeconds(seconds, tag.Reserve(), out var n, image.SecondsPerPixel < 0.05 ? 2 : 1, false))
            tag.Commit(n, TextTone.Secondary, tabular: true);
    }
}

/// <summary>Drawing half of <see cref="WaterfallView"/>.</summary>
internal sealed class WaterfallScene : FrequencyTimeScene
{
    public bool HasData;

    public WaterfallImage Image { get; } = new();

    public override void ReleaseResources()
    {
        Image.Dispose();
        base.ReleaseResources();
    }

    protected override void OnDraw(SKCanvas canvas)
    {
        DrawPlotBackground(canvas, Plot);
        Image.Draw(canvas, Plot.Left, Plot.Top);
        DrawFrequencyGrid(canvas);
        if (HasData) DrawMarkers(canvas, Plot, Markers, Time, onImage: true);
        else DrawEmptyState(canvas, Plot, ChartStrings.Get(ChartStringKeys.NoData));
        if (Paused) DrawBadge(canvas, Plot, ChartStrings.Get(ChartStringKeys.Paused), Theme.Attention, pauseGlyph: true);
        DrawCrosshair(canvas);
        DrawFocusFrame(canvas, Plot);
        Time.GetTicks(TimeTicks, Plot.Width / Scale, TimeLabelMode.RelativeToEnd);
        DrawLabelsBottom(canvas, Plot, TimeTicks, Theme.TextMuted, clipRight: Plot.Right + Dip(ShowScale ? 3 : 12));
        DrawFrequencyLabels(canvas);
        DrawColorScale(canvas);
    }
}
