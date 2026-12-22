using Avalonia;
using Avalonia.Input;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>What dragging with the left button does on a chart of recorded data. Shift+drag does the other thing.</summary>
public enum ChartDragMode
{
    /// <summary>Selects a time range (default).</summary>
    Select,

    /// <summary>Moves the visible range.</summary>
    Pan,
}

/// <summary>
/// Visible range, range selection and hover cursor of a chart with a time axis. The state lives in the owner's
/// Avalonia properties; this class holds the gesture logic that <see cref="TimelineView"/> and
/// <see cref="SpectrogramView"/> share. UI thread only.
/// </summary>
internal sealed class TimeNavigator(InteractiveChart owner, StyledProperty<double> viewStart,
    StyledProperty<double> viewEnd, StyledProperty<TimeRange?> selection, Action<ChartSelectionChangedEventArgs> selectionChanged)
{
    private enum Gesture
    {
        None,
        Pan,
        Select,
    }

    private Gesture _gesture;
    private TimeAxis _axisAtStart;
    private double _anchorTime;
    private TimeRange? _selectionAtStart;

    /// <summary>The whole data range; the view never leaves it.</summary>
    public TimeAxis Limits { get; set; } = new(0, 1);

    /// <summary>Plot rectangle of the last layout.</summary>
    public SKRect Plot { get; set; }

    /// <summary>True while a range is being dragged out.</summary>
    public bool IsSelecting => _gesture == Gesture.Select;

    /// <summary>The visible range: the view properties clamped to the data, or all data while they are NaN.</summary>
    public TimeAxis Visible
    {
        get
        {
            var lo = owner.GetValue(viewStart);
            var hi = owner.GetValue(viewEnd);
            if (!double.IsFinite(lo)) lo = Limits.Start;
            if (!double.IsFinite(hi)) hi = Limits.End;
            if (hi < lo) (lo, hi) = (hi, lo);
            ViewportMath.Clamp(ref lo, ref hi, Limits.Start, Limits.End);
            return new TimeAxis(lo, hi);
        }
        set
        {
            var slack = Limits.Duration * 1e-9;
            var whole = value.Start <= Limits.Start + slack && value.End >= Limits.End - slack;
            owner.SetCurrentValue(viewStart, whole ? double.NaN : value.Start);
            owner.SetCurrentValue(viewEnd, whole ? double.NaN : value.End);
        }
    }

    public double UnitAt(float x) => Math.Clamp((x - Plot.Left) / Math.Max(1, Plot.Width), 0, 1);

    public double TimeAt(float x) => Visible.FromUnit(UnitAt(x));

    public void Zoom(double anchorUnit, double factor) => Visible = Visible.ZoomAt(anchorUnit, factor, Limits);

    /// <summary>Pans by a fraction of the visible range.</summary>
    public void Pan(double fraction) => Visible = Visible.PanBySeconds(fraction * Visible.Duration, Limits);

    /// <summary>1 = start edge, 2 = end edge of the selection under the pointer, 0 = none.</summary>
    public int SelectionEdgeAt(SKPoint point, float reach)
    {
        if (owner.GetValue(selection) is not { } range || !Plot.Contains(point)) return 0;
        var axis = Visible;
        var start = MathF.Abs(Plot.Left + (float)axis.ToUnit(range.Start) * Plot.Width - point.X);
        var end = MathF.Abs(Plot.Left + (float)axis.ToUnit(range.End) * Plot.Width - point.X);
        if (MathF.Min(start, end) > reach) return 0;
        return start < end ? 1 : 2;
    }

    public bool BeginDrag(SKPoint origin, KeyModifiers modifiers, ChartDragMode mode, float reach)
    {
        if (!Plot.Contains(origin)) return false;
        _axisAtStart = Visible;
        _selectionAtStart = owner.GetValue(selection);
        var edge = SelectionEdgeAt(origin, reach);
        if (edge != 0)
        {
            // Dragging an edge is the same as dragging out a range from the opposite edge.
            _gesture = Gesture.Select;
            _anchorTime = edge == 1 ? _selectionAtStart!.Value.End : _selectionAtStart!.Value.Start;
            return true;
        }

        if (modifiers.HasFlag(KeyModifiers.Shift)) mode = mode == ChartDragMode.Pan ? ChartDragMode.Select : ChartDragMode.Pan;
        _gesture = mode == ChartDragMode.Pan ? Gesture.Pan : Gesture.Select;
        _anchorTime = TimeAt(origin.X);
        return true;
    }

    public void Drag(SKPoint origin, SKPoint point)
    {
        if (_gesture == Gesture.Pan)
            Visible = _axisAtStart.PanBySeconds((origin.X - point.X) / Plot.Width * _axisAtStart.Duration, Limits);
        else if (_gesture == Gesture.Select)
            Select(point, isFinal: false);
    }

    public void EndDrag(SKPoint point)
    {
        if (_gesture == Gesture.Select) Select(point, isFinal: true);
        _gesture = Gesture.None;
    }

    /// <summary>Removes the selection; returns false when there was none.</summary>
    public bool ClearSelection()
    {
        if (owner.GetValue(selection) is null) return false;
        owner.SetCurrentValue(selection, null);
        selectionChanged(new ChartSelectionChangedEventArgs(null, isFinal: true));
        return true;
    }

    private void Select(SKPoint point, bool isFinal)
    {
        var smallest = Visible.Duration / Math.Max(1, Plot.Width) * 2;
        TimeRange? range = ViewportMath.NormalizeSelection(_anchorTime, TimeAt(point.X), Limits.Start, Limits.End,
            smallest, out var start, out var end)
            ? new TimeRange(start, end)
            : null;
        owner.SetCurrentValue(selection, range);
        selectionChanged(new ChartSelectionChangedEventArgs(range, isFinal));
    }
}
