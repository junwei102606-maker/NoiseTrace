using Avalonia;
using Avalonia.Data;
using Avalonia.Input;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>A stored spectrum shown for comparison.</summary>
/// <param name="MagnitudeDb">Level per bin in dBFS. Not copied; must not change while shown.</param>
/// <param name="BinHz">Frequency spacing of the bins.</param>
/// <param name="Label">Name shown in the legend (already localised); null = "Reference".</param>
public sealed record SpectrumTrace(float[] MagnitudeDb, double BinHz, string? Label = null);

/// <summary>
/// Live magnitude spectrum in dBFS with optional peak hold, average, reference trace, labelled peaks and an
/// adjustable detection band.
/// <para>When several FFT bins share a pixel column the line follows the strongest one and a lighter band shows the
/// spread down to the weakest, so narrow tones never disappear. Peaks to label are chosen on a short (0.4 s) power
/// average, so labels do not flicker; their frequency and level are read from the latest spectrum, interpolated
/// between bins. The hover read-out shows the exact value of one bin of the latest spectrum.</para>
/// <para>If the source also implements <see cref="ISpectrumHistorySource"/> (as <see cref="SpectrumStore"/> does),
/// peak hold and average take every spectrum into account, including those that arrived between two frames.</para>
/// </summary>
public sealed class SpectrumView : FrequencyChart
{
    /// <summary>Defines the <see cref="Source"/> property.</summary>
    public static readonly StyledProperty<ISpectrumSource?> SourceProperty =
        AvaloniaProperty.Register<SpectrumView, ISpectrumSource?>(nameof(Source));

    /// <summary>Defines the <see cref="ShowPeakHold"/> property.</summary>
    public static readonly StyledProperty<bool> ShowPeakHoldProperty =
        AvaloniaProperty.Register<SpectrumView, bool>(nameof(ShowPeakHold));

    /// <summary>Defines the <see cref="PeakHoldSeconds"/> property.</summary>
    public static readonly StyledProperty<double> PeakHoldSecondsProperty =
        AvaloniaProperty.Register<SpectrumView, double>(nameof(PeakHoldSeconds), 5.0);

    /// <summary>Defines the <see cref="ShowAverage"/> property.</summary>
    public static readonly StyledProperty<bool> ShowAverageProperty =
        AvaloniaProperty.Register<SpectrumView, bool>(nameof(ShowAverage));

    /// <summary>Defines the <see cref="AverageSeconds"/> property.</summary>
    public static readonly StyledProperty<double> AverageSecondsProperty =
        AvaloniaProperty.Register<SpectrumView, double>(nameof(AverageSeconds), 4.0);

    /// <summary>Defines the <see cref="PeakLabelCount"/> property.</summary>
    public static readonly StyledProperty<int> PeakLabelCountProperty =
        AvaloniaProperty.Register<SpectrumView, int>(nameof(PeakLabelCount), 5);

    /// <summary>Defines the <see cref="Reference"/> property.</summary>
    public static readonly StyledProperty<SpectrumTrace?> ReferenceProperty =
        AvaloniaProperty.Register<SpectrumView, SpectrumTrace?>(nameof(Reference));

    /// <summary>Defines the <see cref="BandLowHz"/> property.</summary>
    public static readonly StyledProperty<double> BandLowHzProperty =
        AvaloniaProperty.Register<SpectrumView, double>(nameof(BandLowHz), double.NaN,
            defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="BandHighHz"/> property.</summary>
    public static readonly StyledProperty<double> BandHighHzProperty =
        AvaloniaProperty.Register<SpectrumView, double>(nameof(BandHighHz), double.NaN,
            defaultBindingMode: BindingMode.TwoWay);

    private readonly SpectrumScene _scene = new();
    private readonly SpectrumTraces _traces = new();
    private readonly SpectrumSnapshot _snapshot = new();
    private float[] _binX = [];
    private (FrequencyAxis Axis, SKRect Plot, double BinHz, int Count) _binXKey;
    private float[] _referenceX = [];
    private (FrequencyAxis Axis, SKRect Plot, double BinHz, int Count) _referenceXKey;
    private float[] _column = [];
    private long _nextColumn;
    private long _generation = -1;
    private int _draggedEdge;

    static SpectrumView()
    {
        AffectsRender<SpectrumView>(ShowPeakHoldProperty, PeakHoldSecondsProperty, ShowAverageProperty,
            AverageSecondsProperty, PeakLabelCountProperty, ReferenceProperty, BandLowHzProperty, BandHighHzProperty);
    }

    /// <summary>Raised while the user drags an edge of the detection band and once more when the edge is released.</summary>
    public event EventHandler<FrequencyBandChangedEventArgs>? BandChanged;

    /// <summary>The live spectrum.</summary>
    public ISpectrumSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Shows the highest level each frequency reached recently (default false).</summary>
    public bool ShowPeakHold
    {
        get => GetValue(ShowPeakHoldProperty);
        set => SetValue(ShowPeakHoldProperty, value);
    }

    /// <summary>How long a peak is held before it falls by 20 dB per second (default 5; infinity = until <see cref="ResetTraces"/>).</summary>
    public double PeakHoldSeconds
    {
        get => GetValue(PeakHoldSecondsProperty);
        set => SetValue(PeakHoldSecondsProperty, value);
    }

    /// <summary>Shows a slow power average of the spectrum (default false).</summary>
    public bool ShowAverage
    {
        get => GetValue(ShowAverageProperty);
        set => SetValue(ShowAverageProperty, value);
    }

    /// <summary>Time constant of the average in seconds (default 4).</summary>
    public double AverageSeconds
    {
        get => GetValue(AverageSecondsProperty);
        set => SetValue(AverageSecondsProperty, value);
    }

    /// <summary>Number of strongest narrow peaks to label, 0 to 16 (default 5; 0 = none). Labels that would overlap are left out.</summary>
    public int PeakLabelCount
    {
        get => GetValue(PeakLabelCountProperty);
        set => SetValue(PeakLabelCountProperty, value);
    }

    /// <summary>A stored spectrum drawn in violet for comparison, or null.</summary>
    public SpectrumTrace? Reference
    {
        get => GetValue(ReferenceProperty);
        set => SetValue(ReferenceProperty, value);
    }

    /// <summary>Lower edge of the detection band in hertz; NaN (default) = no band. The user can drag it. Binds two-way.</summary>
    public double BandLowHz
    {
        get => GetValue(BandLowHzProperty);
        set => SetValue(BandLowHzProperty, value);
    }

    /// <summary>Upper edge of the detection band in hertz; NaN (default) = no band. The user can drag it. Binds two-way.</summary>
    public double BandHighHz
    {
        get => GetValue(BandHighHzProperty);
        set => SetValue(BandHighHzProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => Source is not null;

    private protected override long DataVersion => Source?.Version ?? 0;

    internal SpectrumScene Scene => _scene;

    internal SpectrumTraces Traces => _traces;

    /// <summary>Restarts peak hold and average.</summary>
    public void ResetTraces()
    {
        lock (Gate) _traces.ResetStatistics();
        InvalidateVisual();
    }

    /// <summary>Copies the latest spectrum shown by the chart, for use as a <see cref="Reference"/>; null when there is none.</summary>
    public SpectrumTrace? CaptureReference(string? label = null) =>
        _traces.HasData ? new SpectrumTrace(_traces.Live.ToArray(), _traces.BinHz, label) : null;

    /// <summary>Like <see cref="CaptureReference"/> but takes the slow average, which is usually the better reference.</summary>
    public SpectrumTrace? CaptureAverage(string? label = null) =>
        _traces.HasData ? new SpectrumTrace(_traces.Average.ToArray(), _traces.BinHz, label) : null;

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        lock (Gate)
        {
            _traces.Clear();
            _generation = -1;
        }

        OnSourceChanged();
    }

    private protected override void UpdateScene(bool pullData)
    {
        if (pullData) Pull();
        var scene = _scene;
        scene.Layout();
        scene.Axis = VisibleAxis;
        scene.Levels = new DbAxis(FloorDb, CeilingDb);
        scene.Paused = IsPaused;
        scene.HasData = _traces.HasData;
        scene.BandLowHz = Math.Min(BandLowHz, BandHighHz);
        scene.BandHighHz = Math.Max(BandLowHz, BandHighHz);
        scene.ShowPeakHold = ShowPeakHold;
        scene.ShowAverage = ShowAverage;

        if (_traces.HasData)
        {
            UpdatePositions(ref _binX, ref _binXKey, _traces.BinHz, _traces.BinCount);
            var (from, to) = VisibleBins(_traces.BinHz, _traces.BinCount);
            var x = _binX.AsSpan(from, to - from);
            scene.Live.Build(x, _traces.Live[from..to], scene.Plot);
            if (ShowPeakHold) scene.PeakHold.Build(x, _traces.PeakHold[from..to], scene.Plot);
            if (ShowAverage) scene.Average.Build(x, _traces.Average[from..to], scene.Plot);
            _traces.UpdateLabels(PeakLabelCount, scene.Axis.MinHz, scene.Axis.MaxHz);
            scene.LabelCount = _traces.LabelCount;
            for (var i = 0; i < _traces.LabelCount; i++) scene.Labels[i] = _traces.LabelAt(i);
        }
        else
        {
            scene.LabelCount = 0;
        }

        var reference = Reference;
        scene.ShowReference = reference is { MagnitudeDb.Length: > 0, BinHz: > 0 };
        if (scene.ShowReference)
        {
            UpdatePositions(ref _referenceX, ref _referenceXKey, reference!.BinHz, reference.MagnitudeDb.Length);
            var (from, to) = VisibleBins(reference.BinHz, reference.MagnitudeDb.Length);
            scene.Reference.Build(_referenceX.AsSpan(from, to - from), reference.MagnitudeDb.AsSpan(from, to - from), scene.Plot);
            scene.ReferenceLabel = reference.Label ?? ChartStrings.Get(ChartStringKeys.Reference);
        }

        UpdateHover(reference);
    }

    private protected override StandardCursorType CursorFor(SKPoint point) =>
        EdgeAt(point) != 0 ? StandardCursorType.SizeWestEast : StandardCursorType.Cross;

    private protected override void OnHover(SKPoint point, bool inside) =>
        _scene.HotBandEdge = _draggedEdge != 0 ? _draggedEdge : inside ? EdgeAt(point) : 0;

    private protected override bool OnDragStart(SKPoint origin, KeyModifiers modifiers)
    {
        _draggedEdge = EdgeAt(origin);
        if (_draggedEdge == 0) BeginFrequencyPan();
        return true;
    }

    private protected override void OnDrag(SKPoint origin, SKPoint point)
    {
        var plot = _scene.Plot;
        if (_draggedEdge == 0)
        {
            PanFrequencyFromDragStart((origin.X - point.X) / plot.Width);
            return;
        }

        MoveEdge(point, isFinal: false);
    }

    private protected override void OnDragEnd(SKPoint origin, SKPoint point)
    {
        if (_draggedEdge != 0) MoveEdge(point, isFinal: true);
        _draggedEdge = 0;
    }

    private protected override bool OnWheel(SKPoint point, double notches, KeyModifiers modifiers)
    {
        var plot = _scene.Plot;
        ZoomFrequency(Math.Clamp((point.X - plot.Left) / plot.Width, 0, 1), ViewportMath.WheelFactor(notches));
        return true;
    }

    private protected override bool OnPanKey(double x, double y)
    {
        if (x == 0) return false;
        PanFrequency(x);
        return true;
    }

    private void MoveEdge(SKPoint point, bool isFinal)
    {
        var plot = _scene.Plot;
        var axis = VisibleAxis;
        var hz = axis.FromUnit(Math.Clamp((point.X - plot.Left) / plot.Width, 0, 1));
        var low = Math.Min(BandLowHz, BandHighHz);
        var high = Math.Max(BandLowHz, BandHighHz);
        // Keep the band at least 2 % wide so the two edges can always be told apart and grabbed again.
        if (_draggedEdge == 1) low = Math.Min(hz, high / 1.02);
        else high = Math.Max(hz, low * 1.02);
        SetCurrentValue(BandLowHzProperty, low);
        SetCurrentValue(BandHighHzProperty, high);
        BandChanged?.Invoke(this, new FrequencyBandChangedEventArgs(low, high, isFinal));
    }

    /// <summary>1 = lower edge, 2 = upper edge, 0 = none near the pointer.</summary>
    private int EdgeAt(SKPoint point)
    {
        var scene = _scene;
        if (double.IsNaN(scene.BandLowHz) || double.IsNaN(scene.BandHighHz) || !scene.Plot.Contains(point)) return 0;
        var reach = 6 * scene.Scale;
        var low = MathF.Abs(point.X - scene.XOf(scene.BandLowHz));
        var high = MathF.Abs(point.X - scene.XOf(scene.BandHighHz));
        if (MathF.Min(low, high) > reach) return 0;
        return low < high ? 1 : 2;
    }

    private void Pull()
    {
        var source = Source;
        if (source is null) return;
        var hold = PeakHoldSeconds;
        var average = AverageSeconds;
        if (source is ISpectrumHistorySource history)
        {
            var info = history.GetInfo();
            if (info.EndColumn == info.FirstColumn || info.BinCount == 0)
            {
                _traces.Clear();
                _generation = info.Generation;
                return;
            }

            if (_column.Length != info.BinCount) _column = new float[info.BinCount];
            if (info.Generation != _generation)
            {
                // Start with the newest spectrum only: what came before the chart was shown is not "recent peaks".
                _generation = info.Generation;
                _nextColumn = info.EndColumn - 1;
            }

            for (var i = Math.Max(_nextColumn, info.FirstColumn); i < info.EndColumn; i++)
            {
                if (history.TryReadColumn(i, _column, out var time))
                    _traces.Accept(_column, info.BinHz, time, hold, average);
                _nextColumn = i + 1;
            }

            return;
        }

        if (source.TryGetLatest(_snapshot) && _snapshot.BinCount > 0 && _snapshot.BinHz > 0)
        {
            if (source.Version != _nextColumn || !_traces.HasData)
                _traces.Accept(_snapshot.MagnitudeDb, _snapshot.BinHz, _snapshot.Time, hold, average);
            _nextColumn = source.Version;
        }
        else
        {
            _traces.Clear();
        }
    }

    private void UpdatePositions(ref float[] positions,
        ref (FrequencyAxis Axis, SKRect Plot, double BinHz, int Count) key, double binHz, int count)
    {
        var wanted = (_scene.Axis, _scene.Plot, binHz, count);
        if (key == wanted) return;
        key = wanted;
        if (positions.Length < count) positions = new float[count];
        for (var i = 0; i < count; i++)
        {
            // Bin 0 (DC) sits at minus infinity on a logarithmic axis; park it left of the plot.
            positions[i] = (float)Math.Max(_scene.Plot.Left - 1e4, _scene.XOf(i * binHz));
        }
    }

    /// <summary>The bins inside the view plus one on each side, so the line runs to the plot edges.</summary>
    private (int From, int To) VisibleBins(double binHz, int count)
    {
        var from = Math.Clamp((int)Math.Floor(_scene.Axis.MinHz / binHz), 0, count);
        var to = Math.Clamp((int)Math.Ceiling(_scene.Axis.MaxHz / binHz) + 1, from, count);
        return (from, to);
    }

    private void UpdateHover(SpectrumTrace? reference)
    {
        var scene = _scene;
        scene.HoverVisible = IsHovering && _draggedEdge == 0 && scene.Plot.Contains(PointerPixel);
        var tag = scene.Tag;
        tag.Clear();
        if (_draggedEdge != 0)
        {
            // While an edge is dragged the tag shows the band instead of the trace.
            scene.HoverVisible = true;
            scene.HoverX = scene.XOf(_draggedEdge == 1 ? scene.BandLowHz : scene.BandHighHz);
            scene.HoverY = float.NaN;
            scene.PointerY = PointerPixel.Y;
            tag.AddHertz(scene.BandLowHz, 3);
            tag.Add(" \u2013 ");
            tag.AddHertz(scene.BandHighHz, 3);
            return;
        }

        if (!scene.HoverVisible) return;
        scene.HoverX = PointerPixel.X;
        scene.HoverY = float.NaN;
        scene.PointerY = PointerPixel.Y;
        var hz = scene.Axis.FromUnit((PointerPixel.X - scene.Plot.Left) / scene.Plot.Width);
        if (!_traces.HasData)
        {
            tag.AddHertz(hz);
            return;
        }

        var bin = StrongestBinAt(PointerPixel.X, hz);
        if (bin < 0)
        {
            tag.AddHertz(hz);
            return;
        }

        var binHz = bin * _traces.BinHz;
        var level = _traces.Live[bin];
        scene.HoverX = _binX[bin];
        scene.HoverY = scene.YOf(level);
        tag.AddHertz(binHz, strong: true);
        if (!ShowPeakHold && !ShowAverage && !scene.ShowReference)
        {
            tag.Add("  ");
            tag.AddDb(level);
            return;
        }

        AddLine(tag, ChartStringKeys.Live, level);
        if (ShowPeakHold) AddLine(tag, ChartStringKeys.PeakHold, _traces.PeakHold[bin]);
        if (ShowAverage) AddLine(tag, ChartStringKeys.Average, _traces.Average[bin]);
        if (!scene.ShowReference) return;
        var referenceBin = (int)Math.Round(binHz / reference!.BinHz);
        if (referenceBin >= reference.MagnitudeDb.Length) return;
        tag.NewLine();
        tag.Add(scene.ReferenceLabel, TextTone.Secondary);
        tag.Add("  ");
        tag.AddDb(reference.MagnitudeDb[referenceBin]);
        tag.Add("  ");
        tag.AddDb(level - reference.MagnitudeDb[referenceBin], TextTone.Secondary, "dB", forceSign: true);
    }

    private static void AddLine(TagText tag, string key, float level)
    {
        tag.NewLine();
        tag.Add(ChartStrings.Get(key), TextTone.Secondary);
        tag.Add("  ");
        tag.AddDb(level);
    }

    /// <summary>The strongest bin drawn in the pixel column under the pointer, else the nearest bin; -1 when the data ends before.</summary>
    private int StrongestBinAt(float x, double hz)
    {
        var count = _traces.BinCount;
        var nearest = (int)Math.Round(hz / _traces.BinHz);
        if (nearest >= count) return -1;
        nearest = Math.Max(nearest, _scene.Axis.Scale == Core.Signal.FrequencyScale.Logarithmic ? Math.Min(1, count - 1) : 0);
        var live = _traces.Live;
        var best = nearest;
        for (var i = nearest; i < count && _binX[i] <= x + 1; i++)
            if (live[i] > live[best]) best = i;
        for (var i = nearest; i >= 0 && _binX[i] >= x - 1; i--)
            if (live[i] > live[best]) best = i;
        return best;
    }
}
