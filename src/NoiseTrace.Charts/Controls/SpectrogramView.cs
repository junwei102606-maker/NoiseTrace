using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Signal;
using SkiaSharp;
using Vector = System.Numerics.Vector;

namespace NoiseTrace.Charts;

/// <summary>
/// Spectrogram of a recorded session with zoom and pan in time and frequency, range selection, event markers, tone-track
/// overlays and a playback line. When several stored columns or rows share a pixel the strongest is shown, so short or
/// narrow sounds stay visible when zoomed out.
/// <para>Wheel = zoom in time, Ctrl+wheel = zoom in frequency, Shift+wheel = move in time. Bind
/// <see cref="ViewStart"/>, <see cref="ViewEnd"/>, <see cref="Selection"/> and <see cref="CursorTime"/> to the same values
/// as a <see cref="TimelineView"/> to keep both in step.</para>
/// </summary>
public sealed class SpectrogramView : FrequencyTimeChart
{
    /// <summary>Defines the <see cref="Spectrogram"/> property.</summary>
    public static readonly StyledProperty<SpectrogramSeries?> SpectrogramProperty =
        AvaloniaProperty.Register<SpectrogramView, SpectrogramSeries?>(nameof(Spectrogram));

    /// <summary>Defines the <see cref="ToneTracks"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<ToneTrack>?> ToneTracksProperty =
        AvaloniaProperty.Register<SpectrogramView, IReadOnlyList<ToneTrack>?>(nameof(ToneTracks));

    /// <summary>Defines the <see cref="HighlightedTrackIds"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<int>?> HighlightedTrackIdsProperty =
        AvaloniaProperty.Register<SpectrogramView, IReadOnlyList<int>?>(nameof(HighlightedTrackIds));

    /// <summary>Defines the <see cref="ViewStart"/> property.</summary>
    public static readonly StyledProperty<double> ViewStartProperty = TimelineView.ViewStartProperty.AddOwner<SpectrogramView>();

    /// <summary>Defines the <see cref="ViewEnd"/> property.</summary>
    public static readonly StyledProperty<double> ViewEndProperty = TimelineView.ViewEndProperty.AddOwner<SpectrogramView>();

    /// <summary>Defines the <see cref="FullRange"/> property.</summary>
    public static readonly StyledProperty<TimeRange?> FullRangeProperty = TimelineView.FullRangeProperty.AddOwner<SpectrogramView>();

    /// <summary>Defines the <see cref="Selection"/> property.</summary>
    public static readonly StyledProperty<TimeRange?> SelectionProperty = TimelineView.SelectionProperty.AddOwner<SpectrogramView>();

    /// <summary>Defines the <see cref="CursorTime"/> property.</summary>
    public static readonly StyledProperty<double> CursorTimeProperty = TimelineView.CursorTimeProperty.AddOwner<SpectrogramView>();

    /// <summary>Defines the <see cref="PlaybackPosition"/> property.</summary>
    public static readonly StyledProperty<double> PlaybackPositionProperty = TimelineView.PlaybackPositionProperty.AddOwner<SpectrogramView>();

    /// <summary>Defines the <see cref="DragMode"/> property.</summary>
    public static readonly StyledProperty<ChartDragMode> DragModeProperty = TimelineView.DragModeProperty.AddOwner<SpectrogramView>();

    /// <summary>Defines the <see cref="TimeLabels"/> property.</summary>
    public static readonly StyledProperty<TimeLabelMode> TimeLabelsProperty = TimelineView.TimeLabelsProperty.AddOwner<SpectrogramView>();

    /// <summary>Defines the <see cref="ClockOriginSeconds"/> property.</summary>
    public static readonly StyledProperty<double> ClockOriginSecondsProperty = TimelineView.ClockOriginSecondsProperty.AddOwner<SpectrogramView>();

    private readonly SpectrogramScene _scene = new();
    private readonly TimeNavigator _navigator;
    private bool _panning;

    static SpectrogramView()
    {
        AffectsRender<SpectrogramView>(SpectrogramProperty, ToneTracksProperty, HighlightedTrackIdsProperty,
            ViewStartProperty, ViewEndProperty, FullRangeProperty, SelectionProperty, CursorTimeProperty,
            PlaybackPositionProperty, TimeLabelsProperty, ClockOriginSecondsProperty);
    }

    /// <summary>Creates the control.</summary>
    public SpectrogramView() =>
        _navigator = new TimeNavigator(this, ViewStartProperty, ViewEndProperty, SelectionProperty,
            e => SelectionChanged?.Invoke(this, e));

    /// <summary>Raised while a range is dragged out (<c>IsFinal</c> = false) and when the selection is complete or cleared.</summary>
    public event EventHandler<ChartSelectionChangedEventArgs>? SelectionChanged;

    /// <summary>Raised on a click (without dragging), with the marker if one was hit.</summary>
    public event EventHandler<ChartTimeEventArgs>? TimeClicked;

    /// <summary>The recorded spectrogram. Not copied; must not change while shown.</summary>
    public SpectrogramSeries? Spectrogram
    {
        get => GetValue(SpectrogramProperty);
        set => SetValue(SpectrogramProperty, value);
    }

    /// <summary>Tone tracks drawn as lines over the picture.</summary>
    public IReadOnlyList<ToneTrack>? ToneTracks
    {
        get => GetValue(ToneTracksProperty);
        set => SetValue(ToneTracksProperty, value);
    }

    /// <summary>Ids of tracks to emphasise (for example <c>Finding.ToneTrackIds</c>); the others are dimmed. Null or empty = all alike.</summary>
    public IReadOnlyList<int>? HighlightedTrackIds
    {
        get => GetValue(HighlightedTrackIdsProperty);
        set => SetValue(HighlightedTrackIdsProperty, value);
    }

    /// <inheritdoc cref="TimelineView.ViewStart"/>
    public double ViewStart
    {
        get => GetValue(ViewStartProperty);
        set => SetValue(ViewStartProperty, value);
    }

    /// <inheritdoc cref="TimelineView.ViewEnd"/>
    public double ViewEnd
    {
        get => GetValue(ViewEndProperty);
        set => SetValue(ViewEndProperty, value);
    }

    /// <inheritdoc cref="TimelineView.FullRange"/>
    public TimeRange? FullRange
    {
        get => GetValue(FullRangeProperty);
        set => SetValue(FullRangeProperty, value);
    }

    /// <inheritdoc cref="TimelineView.Selection"/>
    public TimeRange? Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    /// <inheritdoc cref="TimelineView.CursorTime"/>
    public double CursorTime
    {
        get => GetValue(CursorTimeProperty);
        set => SetValue(CursorTimeProperty, value);
    }

    /// <inheritdoc cref="TimelineView.PlaybackPosition"/>
    public double PlaybackPosition
    {
        get => GetValue(PlaybackPositionProperty);
        set => SetValue(PlaybackPositionProperty, value);
    }

    /// <summary>What dragging does (default: select). Shift+drag does the other. Panning moves time and frequency.</summary>
    public ChartDragMode DragMode
    {
        get => GetValue(DragModeProperty);
        set => SetValue(DragModeProperty, value);
    }

    /// <inheritdoc cref="TimelineView.TimeLabels"/>
    public TimeLabelMode TimeLabels
    {
        get => GetValue(TimeLabelsProperty);
        set => SetValue(TimeLabelsProperty, value);
    }

    /// <inheritdoc cref="TimelineView.ClockOriginSeconds"/>
    public double ClockOriginSeconds
    {
        get => GetValue(ClockOriginSecondsProperty);
        set => SetValue(ClockOriginSecondsProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => false;

    private protected override long DataVersion => 0;

    private protected override SKRect PlotArea => _scene.Plot;

    internal SpectrogramScene Scene => _scene;

    /// <summary>The stored frequency range limits the view further: there is nothing to see outside it.</summary>
    private protected override FrequencyAxis LimitAxis
    {
        get
        {
            var limits = base.LimitAxis;
            return Spectrogram is { } s && s.MinHz < limits.MaxHz && s.MaxHz > limits.MinHz
                ? new FrequencyAxis(limits.Scale, Math.Max(limits.MinHz, s.MinHz), Math.Min(limits.MaxHz, s.MaxHz))
                : limits;
        }
    }

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        var series = Spectrogram is { Columns: > 0, Bins: > 0 } s ? s : null;
        scene.ShowScale = ShowColorScale;
        scene.Layout();
        scene.Axis = VisibleAxis;
        scene.Levels = new DbAxis(FloorDb, CeilingDb);
        scene.Colors = Colormap.Get(ColorMap);
        scene.Markers.CopyFrom(Markers);
        scene.TimeLabels = TimeLabels;
        scene.ClockOrigin = ClockOriginSeconds;
        scene.Selection = Selection;
        scene.Playback = PlaybackPosition;
        scene.HasData = series is not null;
        _navigator.Limits = FullRange is { } full ? new TimeAxis(full.Start, full.End)
            : series is null ? new TimeAxis(0, 1) : new TimeAxis(series.Time[0], series.Time[^1]);
        _navigator.Plot = scene.Plot;
        scene.Time = _navigator.Visible;
        if (series is not null)
            scene.Picture.Update(series, scene.Time, scene.Axis, Math.Max(1, (int)scene.Plot.Width),
                Math.Max(1, (int)scene.Plot.Height), scene.Colors, (float)scene.Levels.MinDb, (float)scene.Levels.MaxDb);
        scene.SetTracks(ToneTracks, HighlightedTrackIds);
        UpdateHover(series);
    }

    private protected override StandardCursorType CursorFor(SKPoint point) =>
        _navigator.SelectionEdgeAt(point, 5 * _scene.Scale) != 0 ? StandardCursorType.SizeWestEast : StandardCursorType.Cross;

    private protected override void OnHover(SKPoint point, bool inside) =>
        SetCurrentValue(CursorTimeProperty, inside && _scene.Plot.Contains(point) ? _navigator.TimeAt(point.X) : double.NaN);

    private protected override bool OnDragStart(SKPoint origin, KeyModifiers modifiers)
    {
        BeginFrequencyPan();
        var started = _navigator.BeginDrag(origin, modifiers, DragMode, 5 * _scene.Scale);
        _panning = started && !_navigator.IsSelecting;
        return started;
    }

    private protected override void OnDrag(SKPoint origin, SKPoint point)
    {
        _navigator.Drag(origin, point);
        if (_panning) PanFrequencyFromDragStart((point.Y - origin.Y) / _scene.Plot.Height);
    }

    private protected override void OnDragEnd(SKPoint origin, SKPoint point) => _navigator.EndDrag(point);

    private protected override void OnClick(SKPoint point, KeyModifiers modifiers)
    {
        if (!_scene.Plot.Contains(point)) return;
        var marker = _scene.Markers.HitTest(point.X, _scene.Plot, _scene.Time, 5 * _scene.Scale);
        TimeClicked?.Invoke(this, new ChartTimeEventArgs(marker?.Time ?? _navigator.TimeAt(point.X), marker));
    }

    private protected override bool OnWheel(SKPoint point, double notches, KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Control)) return base.OnWheel(point, notches, modifiers);
        if (modifiers.HasFlag(KeyModifiers.Shift)) _navigator.Pan(-notches * 0.1);
        else _navigator.Zoom(_navigator.UnitAt(point.X), ViewportMath.WheelFactor(notches));
        return true;
    }

    private protected override bool OnZoomKey(double factor)
    {
        _navigator.Zoom(0.5, factor);
        return true;
    }

    private protected override bool OnPanKey(double x, double y)
    {
        if (x != 0) _navigator.Pan(x);
        if (y != 0) PanFrequency(y);
        return true;
    }

    private protected override bool OnReset()
    {
        _navigator.Visible = _navigator.Limits;
        return base.OnReset();
    }

    private protected override bool OnEscape() => _navigator.ClearSelection();

    private void UpdateHover(SpectrogramSeries? series)
    {
        var scene = _scene;
        scene.Cursor = CursorTime;
        scene.HoverVisible = IsHovering && series is not null && scene.Plot.Contains(PointerPixel);
        scene.Hover = PointerPixel;
        var tag = scene.Tag;
        tag.Clear();
        if (!scene.HoverVisible) return;

        var column = (int)(PointerPixel.X - scene.Plot.Left);
        var row = Math.Clamp((int)(PointerPixel.Y - scene.Plot.Top), 0, (int)scene.Plot.Height - 1);
        var hz = scene.Axis.FromUnit((scene.Plot.Bottom - PointerPixel.Y) / scene.Plot.Height);
        var level = scene.Picture.LevelAt(series!, column, row, ref hz);
        tag.AddHertz(hz, 3, strong: true);
        tag.Add("  ");
        if (float.IsNaN(level)) tag.Add(ChartFormat.NoValue, TextTone.Muted);
        else tag.AddDb(level);
        tag.NewLine();
        var time = scene.Time.FromUnit((PointerPixel.X - scene.Plot.Left) / scene.Plot.Width);
        var decimals = scene.Time.Duration < 5 ? 3 : 1;
        var ok = TimeLabels switch
        {
            TimeLabelMode.Clock => ChartFormat.TryClock(ClockOriginSeconds + time, tag.Reserve(), out var n, decimals) ? n : 0,
            TimeLabelMode.RelativeToEnd => ChartFormat.TrySeconds(time - scene.Time.End, tag.Reserve(), out var n, decimals, false) ? n : 0,
            _ => ChartFormat.TryDuration(time, tag.Reserve(), out var n, decimals) ? n : 0,
        };
        tag.Commit(ok, TextTone.Secondary, tabular: true);
    }
}

/// <summary>The visible part of a recorded spectrogram as pixels; recomputed only when the view, the colours or the data change.</summary>
internal sealed class SpectrogramPicture : IDisposable
{
    private readonly RowMap _rowMap = new();
    private readonly uint[] _colors = new uint[256];
    private PixelLayer? _layer;
    private float[] _rows = [];
    private byte[] _strongest = [];
    private (SpectrogramSeries? Series, TimeAxis Time, FrequencyAxis Axis, Colormap? Map, float Floor, float Ceiling) _key;
    private double _gap;

    /// <summary>Number of times the picture was computed (tests).</summary>
    public int Builds { get; private set; }

    public void Update(SpectrogramSeries series, TimeAxis time, FrequencyAxis axis, int width, int height, Colormap map,
        float floorDb, float ceilingDb)
    {
        var key = (series, time, axis, map, floorDb, ceilingDb);
        if (_layer is not null && _layer.Width == width && _layer.Height == height && key == _key) return;
        if (_layer is null || _layer.Width != width || _layer.Height != height)
        {
            _layer?.Dispose();
            _layer = new PixelLayer(width, height);
            _rows = new float[height];
        }

        _key = key;
        _gap = SeriesTrace.GapThreshold(series.Time);
        if (_strongest.Length != series.Bins) _strongest = new byte[series.Bins];
        _rowMap.Configure(axis, height, series);
        for (var i = 0; i < 256; i++)
        {
            var unit = (series.ByteToDb((byte)i) - floorDb) / Math.Max(ceilingDb - floorDb, 0.001f);
            _colors[i] = map[(int)Math.Clamp(unit * 255f, 0f, 255f)];
        }

        Build(series, time, width, height);
        _layer.Upload();
        Builds++;
    }

    public void Draw(SKCanvas canvas, float x, float y) => _layer?.Draw(canvas, x, y);

    /// <summary>The level shown at a pixel and the frequency of the row it comes from; NaN where nothing was recorded.</summary>
    public float LevelAt(SpectrogramSeries series, int column, int row, ref double hz)
    {
        if (_layer is null || !TryGetColumns(series, _key.Time, column, _layer.Width, out var first, out var last) ||
            (uint)row >= (uint)_rowMap.Rows || !_rowMap.TryGetBins(row, out var low, out var high)) return float.NaN;
        var best = -1;
        for (var c = first; c <= last; c++)
        for (var bin = low; bin <= Math.Min(high, series.Bins - 1); bin++)
        {
            var value = series.Data[c * series.Bins + bin];
            if (value <= best) continue;
            best = value;
            hz = series.RowToHz(bin);
        }

        return best < 0 ? float.NaN : series.ByteToDb((byte)best);
    }

    public uint ReadPixel(int x, int y) => _layer?.ReadPixel(x, y) ?? 0;

    public void Dispose()
    {
        _layer?.Dispose();
        _layer = null;
    }

    private void Build(SpectrogramSeries series, TimeAxis time, int width, int height)
    {
        var pixels = _layer!.Pixels;
        int lastFirst = -1, lastLast = -1;
        for (var x = 0; x < width; x++)
        {
            if (!TryGetColumns(series, time, x, width, out var first, out var last))
            {
                for (int r = 0, i = x; r < height; r++, i += width) pixels[i] = 0;
                continue;
            }

            if (first != lastFirst || last != lastLast)
            {
                Strongest(series, first, last);
                _rowMap.Reduce(_strongest, _rows);
                (lastFirst, lastLast) = (first, last);
            }

            for (int r = 0, i = x; r < height; r++, i += width)
            {
                var value = _rows[r];
                pixels[i] = float.IsNaN(value) ? 0u : _colors[(int)(value + 0.5f)];
            }
        }
    }

    /// <summary>
    /// The stored columns a pixel shows: all whose time falls into it, else the nearest one unless it is so far away that
    /// data is missing there.
    /// </summary>
    private bool TryGetColumns(SpectrogramSeries series, TimeAxis time, int x, int width, out int first, out int last)
    {
        var start = time.FromUnit(x / (double)width);
        var end = time.FromUnit((x + 1) / (double)width);
        first = SeriesTrace.LowerBound(series.Time, start);
        last = SeriesTrace.LowerBound(series.Time, end) - 1;
        if (last >= first) return true;
        var centre = (start + end) / 2;
        var after = first;
        if (after == series.Time.Length || (after > 0 && centre - series.Time[after - 1] <= series.Time[after] - centre)) after--;
        first = last = after;
        // Half the gap threshold on either side: beyond that the neighbouring column says nothing about this moment.
        return after >= 0 && Math.Abs(series.Time[after] - centre) <= _gap / 2;
    }

    private void Strongest(SpectrogramSeries series, int first, int last)
    {
        var bins = series.Bins;
        var result = _strongest.AsSpan();
        series.Data.AsSpan(first * bins, bins).CopyTo(result);
        for (var c = first + 1; c <= last; c++)
        {
            var column = series.Data.AsSpan(c * bins, bins);
            var a = MemoryMarshal.Cast<byte, Vector<byte>>(result);
            var b = MemoryMarshal.Cast<byte, Vector<byte>>(column);
            for (var i = 0; i < a.Length; i++) a[i] = Vector.Max(a[i], b[i]);
            for (var i = a.Length * Vector<byte>.Count; i < bins; i++) result[i] = Math.Max(result[i], column[i]);
        }
    }
}

/// <summary>Drawing half of <see cref="SpectrogramView"/>.</summary>
internal sealed class SpectrogramScene : FrequencyTimeScene
{
    private SKPath? _path;
    private ToneTrack[] _tracks = [];
    private int _trackCount;
    private readonly HashSet<int> _highlighted = [];
    private IReadOnlyList<int>? _highlightSource;

    public TimeLabelMode TimeLabels;
    public double ClockOrigin;
    public double Cursor = double.NaN;
    public double Playback = double.NaN;
    public TimeRange? Selection;
    public bool HasData;

    public SpectrogramPicture Picture { get; } = new();

    public void SetTracks(IReadOnlyList<ToneTrack>? tracks, IReadOnlyList<int>? highlighted)
    {
        var count = tracks?.Count ?? 0;
        if (_tracks.Length < count) _tracks = new ToneTrack[count];
        for (var i = 0; i < count; i++) _tracks[i] = tracks![i];
        _trackCount = count;
        if (ReferenceEquals(highlighted, _highlightSource)) return;
        _highlightSource = highlighted;
        _highlighted.Clear();
        if (highlighted is not null) _highlighted.UnionWith(highlighted);
    }

    public override void ReleaseResources()
    {
        Picture.Dispose();
        _path?.Dispose();
        _path = null;
        base.ReleaseResources();
    }

    protected override void OnDraw(SKCanvas canvas)
    {
        DrawPlotBackground(canvas, Plot);
        if (HasData)
        {
            Picture.Draw(canvas, Plot.Left, Plot.Top);
            DrawFrequencyGrid(canvas);
            canvas.Save();
            canvas.ClipRect(Plot);
            DrawToneTracks(canvas);
            canvas.Restore();
            DrawSelection(canvas);
            DrawMarkers(canvas, Plot, Markers, Time, onImage: true);
            DrawPosition(canvas, Playback, ChartTheme.Dark.Accent, Hairline * 2);
        }
        else
        {
            DrawFrequencyGrid(canvas);
            DrawEmptyState(canvas, Plot, ChartStrings.Get(ChartStringKeys.NoData));
        }

        if (HoverVisible) DrawCrosshair(canvas);
        else DrawPosition(canvas, Cursor, SKColors.White.WithAlpha(110), Hairline);
        DrawFocusFrame(canvas, Plot);
        Time.GetTicks(TimeTicks, Plot.Width / Scale, TimeLabels, clockOriginSecondsOfDay: ClockOrigin);
        DrawLabelsBottom(canvas, Plot, TimeTicks, Theme.TextMuted, clipRight: Plot.Right + Dip(ShowScale ? 3 : 12));
        DrawFrequencyLabels(canvas);
        DrawColorScale(canvas);
    }

    private float XOf(double time) => Plot.Left + (float)Time.ToUnit(time) * Plot.Width;

    private void DrawPosition(SKCanvas canvas, double time, SKColor color, float thickness)
    {
        if (!(time >= Time.Start && time <= Time.End)) return;
        VLine(canvas, MathF.Min(XOf(time), Plot.Right - thickness), Plot.Top, Plot.Bottom, color, thickness);
    }

    private void DrawSelection(SKCanvas canvas)
    {
        if (Selection is not { } range || range.End < Time.Start || range.Start > Time.End) return;
        var x0 = MathF.Round(MathF.Max(Plot.Left, XOf(range.Start)));
        var x1 = MathF.Round(MathF.Min(Plot.Right, XOf(range.End)));
        // Dim what is outside instead of tinting the selection, so its colours stay readable.
        var veil = Theme.PlotBackground.WithAlpha(Theme.IsDark ? (byte)120 : (byte)110);
        FillRect(canvas, Plot.Left, Plot.Top, x0, Plot.Bottom, veil);
        FillRect(canvas, x1, Plot.Top, Plot.Right, Plot.Bottom, veil);
        var ink = ChartTheme.Dark.Accent;
        if (range.Start >= Time.Start) VLine(canvas, x0, Plot.Top, Plot.Bottom, ink);
        if (range.End <= Time.End) VLine(canvas, x1 - Hairline, Plot.Top, Plot.Bottom, ink);
    }

    private void DrawToneTracks(SKCanvas canvas)
    {
        var path = _path ??= new SKPath();
        var ink = ChartTheme.Dark.Accent;
        for (var pass = 0; pass < 2; pass++)
        {
            path.Rewind();
            for (var t = 0; t < _trackCount; t++)
            {
                var track = _tracks[t];
                if (track.EndTime < Time.Start || track.StartTime > Time.End) continue;
                var emphasised = _highlighted.Count == 0 || _highlighted.Contains(track.Id);
                if (emphasised != (pass == 1)) continue;
                AddTrack(path, track);
            }

            if (pass == 0)
            {
                canvas.DrawPath(path, StrokePaint(ink.WithAlpha(110), LineWidth(1f)));
            }
            else
            {
                // A dark casing keeps the line readable over bright parts of the picture.
                canvas.DrawPath(path, StrokePaint(new SKColor(0, 0, 0, 150), LineWidth(3.2f)));
                canvas.DrawPath(path, StrokePaint(ink, LineWidth(1.4f)));
            }
        }
    }

    private void AddTrack(SKPath path, ToneTrack track)
    {
        var count = Math.Min(track.Times.Length, track.Hz.Length);
        var gap = SeriesTrace.GapThreshold(track.Times.AsSpan(0, count));
        var started = false;
        for (var i = 0; i < count; i++)
        {
            if (!float.IsFinite(track.Hz[i]) || track.Hz[i] <= 0)
            {
                started = false;
                continue;
            }

            if (i > 0 && track.Times[i] - track.Times[i - 1] > gap) started = false;
            var y = (float)Math.Clamp(Plot.Bottom - Axis.ToUnit(track.Hz[i]) * Plot.Height, Plot.Top - 10, Plot.Bottom + 10);
            if (started) path.LineTo(XOf(track.Times[i]), y);
            else path.MoveTo(XOf(track.Times[i]), y);
            started = true;
        }
    }
}
