using Avalonia;
using Avalonia.Data;
using Avalonia.Input;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>One line of a timeline track.</summary>
/// <param name="Name">Legend text (already localised); may be empty when the track title says it all.</param>
/// <param name="Source">The samples, in the timeline's time base.</param>
public sealed record TimelineSeries(string Name, ITimeSeriesSource Source)
{
    /// <summary>Index into the series palette; null = position in the track.</summary>
    public int? ColorIndex { get; init; }

    /// <summary>Decimals of the value in the legend (default 1).</summary>
    public int Decimals { get; init; } = 1;

    /// <summary>Fills the area under the line.</summary>
    public bool Fill { get; init; }
}

/// <summary>One horizontal strip of a timeline with its own value axis.</summary>
/// <param name="Title">Heading (already localised).</param>
/// <param name="Unit">Unit shown after values, e.g. "°C"; may be empty.</param>
/// <param name="Series">The lines; they share the track's axis.</param>
public sealed record TimelineTrack(string Title, string Unit, IReadOnlyList<TimelineSeries> Series)
{
    /// <summary>Fixed lower end of the value axis; null = adapt to the visible data.</summary>
    public double? Minimum { get; init; }

    /// <summary>Fixed upper end of the value axis; null = adapt to the visible data.</summary>
    public double? Maximum { get; init; }

    /// <summary>
    /// The least an adapting axis shows, in units of the track. Without it the fluctuations of a constant value would fill the
    /// whole height and look like changes.
    /// </summary>
    public double MinimumSpan { get; init; }

    /// <summary>Height relative to the other tracks (default 1).</summary>
    public double Weight { get; init; } = 1;
}

/// <summary>
/// Vertically stacked tracks of time series on one shared time axis: sound features above hardware telemetry. The
/// crosshair runs through all tracks and the legends show the values under it (or the latest values otherwise).
/// Missing readings and missing time are gaps in the lines.
/// <para>Live: set <see cref="FollowLive"/>, the newest data then stays at the right edge and
/// <see cref="WindowSeconds"/> are visible. Panning or zooming away from the right edge turns following off.
/// Recorded: the view properties select the visible part; bind them, <see cref="Selection"/> and
/// <see cref="CursorTime"/> to the same values as a <see cref="SpectrogramView"/> to keep both in step.</para>
/// </summary>
public sealed class TimelineView : InteractiveChart
{
    /// <summary>Defines the <see cref="Tracks"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<TimelineTrack>?> TracksProperty =
        AvaloniaProperty.Register<TimelineView, IReadOnlyList<TimelineTrack>?>(nameof(Tracks));

    /// <summary>Defines the <see cref="Markers"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<ChartMarker>?> MarkersProperty =
        AvaloniaProperty.Register<TimelineView, IReadOnlyList<ChartMarker>?>(nameof(Markers));

    /// <summary>Defines the <see cref="Segments"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<ChartSegment>?> SegmentsProperty =
        AvaloniaProperty.Register<TimelineView, IReadOnlyList<ChartSegment>?>(nameof(Segments));

    /// <summary>Defines the <see cref="ViewStart"/> property.</summary>
    public static readonly StyledProperty<double> ViewStartProperty =
        AvaloniaProperty.Register<TimelineView, double>(nameof(ViewStart), double.NaN, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="ViewEnd"/> property.</summary>
    public static readonly StyledProperty<double> ViewEndProperty =
        AvaloniaProperty.Register<TimelineView, double>(nameof(ViewEnd), double.NaN, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="FullRange"/> property.</summary>
    public static readonly StyledProperty<TimeRange?> FullRangeProperty =
        AvaloniaProperty.Register<TimelineView, TimeRange?>(nameof(FullRange));

    /// <summary>Defines the <see cref="Selection"/> property.</summary>
    public static readonly StyledProperty<TimeRange?> SelectionProperty =
        AvaloniaProperty.Register<TimelineView, TimeRange?>(nameof(Selection), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="CursorTime"/> property.</summary>
    public static readonly StyledProperty<double> CursorTimeProperty =
        AvaloniaProperty.Register<TimelineView, double>(nameof(CursorTime), double.NaN, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="PlaybackPosition"/> property.</summary>
    public static readonly StyledProperty<double> PlaybackPositionProperty =
        AvaloniaProperty.Register<TimelineView, double>(nameof(PlaybackPosition), double.NaN);

    /// <summary>Defines the <see cref="DragMode"/> property.</summary>
    public static readonly StyledProperty<ChartDragMode> DragModeProperty =
        AvaloniaProperty.Register<TimelineView, ChartDragMode>(nameof(DragMode));

    /// <summary>Defines the <see cref="TimeLabels"/> property.</summary>
    public static readonly StyledProperty<TimeLabelMode> TimeLabelsProperty =
        AvaloniaProperty.Register<TimelineView, TimeLabelMode>(nameof(TimeLabels));

    /// <summary>Defines the <see cref="ClockOriginSeconds"/> property.</summary>
    public static readonly StyledProperty<double> ClockOriginSecondsProperty =
        AvaloniaProperty.Register<TimelineView, double>(nameof(ClockOriginSeconds));

    /// <summary>Defines the <see cref="FollowLive"/> property.</summary>
    public static readonly StyledProperty<bool> FollowLiveProperty =
        AvaloniaProperty.Register<TimelineView, bool>(nameof(FollowLive), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="WindowSeconds"/> property.</summary>
    public static readonly StyledProperty<double> WindowSecondsProperty =
        AvaloniaProperty.Register<TimelineView, double>(nameof(WindowSeconds), 120.0, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="TrackHeight"/> property.</summary>
    public static readonly StyledProperty<double> TrackHeightProperty =
        AvaloniaProperty.Register<TimelineView, double>(nameof(TrackHeight), double.NaN);

    private readonly TimelineScene _scene = new();
    private readonly TimeNavigator _navigator;
    private double _liveEnd = double.NaN;

    static TimelineView()
    {
        AffectsRender<TimelineView>(TracksProperty, MarkersProperty, SegmentsProperty, ViewStartProperty,
            ViewEndProperty, FullRangeProperty, SelectionProperty, CursorTimeProperty, PlaybackPositionProperty,
            TimeLabelsProperty, ClockOriginSecondsProperty, FollowLiveProperty, WindowSecondsProperty, TrackHeightProperty);
        AffectsMeasure<TimelineView>(TracksProperty, MarkersProperty, SegmentsProperty, TrackHeightProperty);
    }

    /// <summary>Creates the control.</summary>
    public TimelineView() =>
        _navigator = new TimeNavigator(this, ViewStartProperty, ViewEndProperty, SelectionProperty,
            e => SelectionChanged?.Invoke(this, e));

    /// <summary>Raised while a range is dragged out (<c>IsFinal</c> = false) and when the selection is complete or cleared.</summary>
    public event EventHandler<ChartSelectionChangedEventArgs>? SelectionChanged;

    /// <summary>Raised on a click (without dragging), with the marker if one was hit.</summary>
    public event EventHandler<ChartTimeEventArgs>? TimeClicked;

    /// <summary>The tracks from top to bottom. Assign a new list to change them.</summary>
    public IReadOnlyList<TimelineTrack>? Tracks
    {
        get => GetValue(TracksProperty);
        set => SetValue(TracksProperty, value);
    }

    /// <summary>Event lines across all tracks. Assign a new list to change them.</summary>
    public IReadOnlyList<ChartMarker>? Markers
    {
        get => GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    /// <summary>Labelled stretches of time (guided-test phases), drawn behind all tracks. Assign a new list to change them.</summary>
    public IReadOnlyList<ChartSegment>? Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>Start of the visible range, seconds; NaN (default) = start of the data. Ignored while following.</summary>
    public double ViewStart
    {
        get => GetValue(ViewStartProperty);
        set => SetValue(ViewStartProperty, value);
    }

    /// <summary>End of the visible range, seconds; NaN (default) = end of the data. Ignored while following.</summary>
    public double ViewEnd
    {
        get => GetValue(ViewEndProperty);
        set => SetValue(ViewEndProperty, value);
    }

    /// <summary>The range that can be shown at all; null (default) = the extent of the series. Set it to 0..duration for a session.</summary>
    public TimeRange? FullRange
    {
        get => GetValue(FullRangeProperty);
        set => SetValue(FullRangeProperty, value);
    }

    /// <summary>The selected time range, or null. The user changes it by dragging, drags its edges and clears it with Escape.</summary>
    public TimeRange? Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    /// <summary>Time under the pointer, NaN while the pointer is elsewhere. Bind it across charts for a shared crosshair.</summary>
    public double CursorTime
    {
        get => GetValue(CursorTimeProperty);
        set => SetValue(CursorTimeProperty, value);
    }

    /// <summary>Position of the playback line, seconds; NaN (default) = none.</summary>
    public double PlaybackPosition
    {
        get => GetValue(PlaybackPositionProperty);
        set => SetValue(PlaybackPositionProperty, value);
    }

    /// <summary>What dragging does (default: select). Shift+drag does the other.</summary>
    public ChartDragMode DragMode
    {
        get => GetValue(DragModeProperty);
        set => SetValue(DragModeProperty, value);
    }

    /// <summary>Wording of the time axis (default: elapsed time).</summary>
    public TimeLabelMode TimeLabels
    {
        get => GetValue(TimeLabelsProperty);
        set => SetValue(TimeLabelsProperty, value);
    }

    /// <summary>For <see cref="TimeLabelMode.Clock"/>: local time of day, in seconds since midnight, at axis time 0.</summary>
    public double ClockOriginSeconds
    {
        get => GetValue(ClockOriginSecondsProperty);
        set => SetValue(ClockOriginSecondsProperty, value);
    }

    /// <summary>Keeps the newest data at the right edge (default false). Binds two-way: the chart turns it off when the user moves away.</summary>
    public bool FollowLive
    {
        get => GetValue(FollowLiveProperty);
        set => SetValue(FollowLiveProperty, value);
    }

    /// <summary>Visible time span while following, seconds (default 120). The wheel changes it.</summary>
    public double WindowSeconds
    {
        get => GetValue(WindowSecondsProperty);
        set => SetValue(WindowSecondsProperty, value);
    }

    /// <summary>
    /// Height of a track of weight 1 in DIPs. NaN (default) = the tracks share the height the layout gives the
    /// control. With a value the control asks for the height it needs, so it can sit in a ScrollViewer.
    /// </summary>
    public double TrackHeight
    {
        get => GetValue(TrackHeightProperty);
        set => SetValue(TrackHeightProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource
    {
        get
        {
            if (Tracks is not { } tracks) return false;
            for (var t = 0; t < tracks.Count; t++)
            for (var s = 0; s < tracks[t].Series.Count; s++)
                if (tracks[t].Series[s].Source.IsLive) return true;
            return false;
        }
    }

    private protected override long DataVersion
    {
        get
        {
            var sum = 0L;
            if (Tracks is { } tracks)
                for (var t = 0; t < tracks.Count; t++)
                for (var s = 0; s < tracks[t].Series.Count; s++)
                    sum += tracks[t].Series[s].Source.Version;
            return sum;
        }
    }

    internal TimelineScene Scene => _scene;

    internal TimeNavigator Navigator => _navigator;

    /// <summary>Shows all data (turns following off) or, when following, the default window again.</summary>
    public void ResetZoom() => _navigator.Visible = _navigator.Limits;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var weights = 0.0;
        if (Tracks is { } tracks)
            for (var i = 0; i < tracks.Count; i++) weights += Math.Max(0.1, tracks[i].Weight);
        var rows = Tracks?.Count ?? 0;
        var height = double.IsNaN(TrackHeight)
            ? double.IsInfinity(availableSize.Height) ? weights * 72 : 0
            : weights * TrackHeight;
        if (height > 0) height += TimelineScene.FixedHeight(rows, Segments is { Count: > 0 }, Markers is { Count: > 0 });
        return new Size(0, Math.Min(height, availableSize.Height));
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TracksProperty)
        {
            _liveEnd = double.NaN;
            lock (Gate) _scene.SetTracks(Tracks);
            OnSourceChanged();
        }
    }

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        scene.Layout(Segments is { Count: > 0 }, Markers is { Count: > 0 });
        scene.Paused = IsPaused;
        scene.Markers.CopyFrom(Markers);
        scene.CopySegments(Segments);
        scene.TimeLabels = TimeLabels;
        scene.ClockOrigin = ClockOriginSeconds;
        scene.Selection = Selection;
        scene.Selecting = _navigator.IsSelecting;
        scene.Playback = PlaybackPosition;

        var (dataStart, dataEnd) = Extent();
        if (pullData || double.IsNaN(_liveEnd)) _liveEnd = dataEnd;
        else dataEnd = _liveEnd;
        scene.HasData = !double.IsNaN(dataStart);
        _navigator.Limits = FullRange is { } full ? new TimeAxis(full.Start, full.End)
            : scene.HasData ? new TimeAxis(dataStart, dataEnd) : new TimeAxis(0, 1);
        _navigator.Plot = scene.Plot;
        var window = LiveWindow;
        scene.Time = FollowLive && scene.HasData ? SeriesTrace.ScrollingAxis(dataEnd, window, scene.Plot.Width) : _navigator.Visible;

        // Reading another chart's cursor shows the same instant here; a live chart under the pointer keeps the pixel.
        var cursor = IsHovering && scene.Plot.Contains(PointerPixel) ? scene.Time.FromUnit(_navigator.UnitAt(PointerPixel.X)) : CursorTime;
        scene.Cursor = cursor >= scene.Time.Start && cursor <= scene.Time.End ? cursor : double.NaN;
        scene.Update(steady: FollowLive);
    }

    private double LiveWindow => double.IsFinite(WindowSeconds) ? Math.Clamp(WindowSeconds, 1, 86400) : 120;

    private protected override StandardCursorType CursorFor(SKPoint point) =>
        _navigator.SelectionEdgeAt(point, 5 * _scene.Scale) != 0 ? StandardCursorType.SizeWestEast : StandardCursorType.Cross;

    private protected override void OnHover(SKPoint point, bool inside)
    {
        var over = inside && _scene.Plot.Contains(point);
        SetCurrentValue(CursorTimeProperty, over ? _scene.Time.FromUnit(_navigator.UnitAt(point.X)) : double.NaN);
    }

    private protected override bool OnDragStart(SKPoint origin, KeyModifiers modifiers)
    {
        StopFollowingInPlace();
        return _navigator.BeginDrag(origin, modifiers, DragMode, 5 * _scene.Scale);
    }

    private protected override void OnDrag(SKPoint origin, SKPoint point) => _navigator.Drag(origin, point);

    private protected override void OnDragEnd(SKPoint origin, SKPoint point) => _navigator.EndDrag(point);

    private protected override void OnClick(SKPoint point, KeyModifiers modifiers)
    {
        if (!_scene.Plot.Contains(point) && !_scene.MarkerLane.Contains(point)) return;
        var marker = _scene.Markers.HitTest(point.X, _scene.Plot, _scene.Time, 5 * _scene.Scale);
        TimeClicked?.Invoke(this, new ChartTimeEventArgs(marker?.Time ?? _scene.Time.FromUnit(_navigator.UnitAt(point.X)), marker));
    }

    private protected override bool OnWheel(SKPoint point, double notches, KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Shift)) return OnPanKey(-notches * 0.1, 0);
        return Zoom(_navigator.UnitAt(point.X), ViewportMath.WheelFactor(notches));
    }

    private protected override bool OnZoomKey(double factor) => Zoom(0.5, factor);

    private protected override bool OnPanKey(double x, double y)
    {
        if (x == 0) return false;
        StopFollowingInPlace();
        _navigator.Pan(x);
        return true;
    }

    private protected override bool OnReset()
    {
        if (FollowLive) SetCurrentValue(WindowSecondsProperty, 120.0);
        else ResetZoom();
        return true;
    }

    private protected override bool OnEscape() => _navigator.ClearSelection();

    private bool Zoom(double anchor, double factor)
    {
        // While following, the right edge stays where it is and only the window length changes.
        if (FollowLive) SetCurrentValue(WindowSecondsProperty, Math.Clamp(LiveWindow / factor, 1, 86400));
        else _navigator.Zoom(anchor, factor);
        return true;
    }

    /// <summary>Turns following off but keeps showing the same stretch of time.</summary>
    private void StopFollowingInPlace()
    {
        if (!FollowLive) return;
        var shown = _scene.Time;
        SetCurrentValue(FollowLiveProperty, false);
        SetCurrentValue(ViewStartProperty, Math.Max(shown.Start, _navigator.Limits.Start));
        SetCurrentValue(ViewEndProperty, Math.Min(shown.End, _navigator.Limits.End));
    }

    private (double Start, double End) Extent()
    {
        double start = double.NaN, end = double.NaN;
        if (Tracks is not { } tracks) return (start, end);
        for (var t = 0; t < tracks.Count; t++)
        for (var s = 0; s < tracks[t].Series.Count; s++)
        {
            var times = tracks[t].Series[s].Source.Read().Times;
            if (times.Length == 0) continue;
            if (!(times[0] >= start)) start = times[0];
            if (!(times[^1] <= end)) end = times[^1];
        }

        return (start, end);
    }
}
