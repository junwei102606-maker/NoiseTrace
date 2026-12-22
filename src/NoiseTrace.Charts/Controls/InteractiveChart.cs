using Avalonia;
using Avalonia.Input;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// Base class of charts that react to the pointer and the keyboard. Common gestures: hover shows a read-out, the
/// wheel zooms around the pointer, dragging pans, a double click or <c>Home</c> resets the view, the arrow keys pan
/// and <c>+</c> / <c>-</c> zoom. Set <c>IsHitTestVisible="False"</c> for a purely decorative chart.
/// </summary>
public abstract class InteractiveChart : ChartControl
{
    private static readonly Dictionary<StandardCursorType, Cursor> Cursors = new();

    private SKPoint _pressPoint;
    private KeyModifiers _pressModifiers;
    private IPointer? _captured;
    private bool _dragging;
    private StandardCursorType _cursorType = StandardCursorType.Arrow;

    static InteractiveChart() => FocusableProperty.OverrideDefaultValue<InteractiveChart>(true);

    private protected InteractiveChart()
    {
    }

    /// <summary>Whether the pointer is over the chart (or dragging it).</summary>
    private protected bool IsHovering { get; private set; }

    /// <summary>Last pointer position in scene pixels.</summary>
    private protected SKPoint PointerPixel { get; private set; }

    /// <summary>Whether a drag gesture is in progress.</summary>
    private protected bool IsDragging => _dragging;

    /// <summary>Shows the read-out as if the pointer were at a scene position (gallery pictures and tests).</summary>
    internal void HoverAt(float x, float y)
    {
        PointerPixel = new SKPoint(x, y);
        IsHovering = true;
        OnHover(PointerPixel, inside: true);
        InvalidateVisual();
    }

    /// <summary>Cursor to show while hovering at a position.</summary>
    private protected virtual StandardCursorType CursorFor(SKPoint point) => StandardCursorType.Arrow;

    /// <summary>The pointer moved or left. The chart is repainted afterwards.</summary>
    private protected virtual void OnHover(SKPoint point, bool inside)
    {
    }

    /// <summary>A drag starts at <paramref name="origin"/>; return false to ignore the gesture.</summary>
    private protected virtual bool OnDragStart(SKPoint origin, KeyModifiers modifiers) => false;

    /// <summary>The pointer moved during a drag that started at <paramref name="origin"/>.</summary>
    private protected virtual void OnDrag(SKPoint origin, SKPoint point)
    {
    }

    /// <summary>The drag ended (button released or capture lost).</summary>
    private protected virtual void OnDragEnd(SKPoint origin, SKPoint point)
    {
    }

    /// <summary>The left button was pressed and released without dragging.</summary>
    private protected virtual void OnClick(SKPoint point, KeyModifiers modifiers)
    {
    }

    /// <summary>Mouse wheel; <paramref name="notches"/> is positive when scrolling up. Return false to let the page scroll.</summary>
    private protected virtual bool OnWheel(SKPoint point, double notches, KeyModifiers modifiers) => false;

    /// <summary>Zoom around the centre of the view (keyboard).</summary>
    private protected virtual bool OnZoomKey(double factor) => false;

    /// <summary>Pan by a fraction of the view (keyboard); positive x = right, positive y = up.</summary>
    private protected virtual bool OnPanKey(double x, double y) => false;

    /// <summary>Escape was pressed.</summary>
    private protected virtual bool OnEscape() => false;

    /// <summary>Shows the full range again (double click, Home). Return false when there is nothing to reset.</summary>
    private protected virtual bool OnReset() => false;

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = ToScene(e.GetPosition(this));
        PointerPixel = point;
        IsHovering = true;
        if (_captured is not null)
        {
            if (!_dragging)
            {
                var threshold = 4 * DeviceScale;
                if (MathF.Abs(point.X - _pressPoint.X) < threshold && MathF.Abs(point.Y - _pressPoint.Y) < threshold)
                    return;
                if (!OnDragStart(_pressPoint, _pressModifiers))
                {
                    ReleaseCapture();
                    return;
                }

                _dragging = true;
            }

            OnDrag(_pressPoint, point);
            e.Handled = true;
        }
        else
        {
            SetCursor(CursorFor(point));
        }

        OnHover(point, inside: true);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_dragging) return;
        IsHovering = false;
        OnHover(PointerPixel, inside: false);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus(NavigationMethod.Pointer);
        if (e.ClickCount == 2)
        {
            ReleaseCapture();
            e.Handled = OnReset();
            return;
        }

        _pressPoint = ToScene(e.GetPosition(this));
        _pressModifiers = e.KeyModifiers;
        _captured = e.Pointer;
        _dragging = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_captured is null) return;
        var point = ToScene(e.GetPosition(this));
        if (_dragging) EndDrag(point);
        else OnClick(point, _pressModifiers);
        ReleaseCapture();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragging) EndDrag(PointerPixel);
        _captured = null;
    }

    /// <inheritdoc/>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var notches = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (notches == 0 || e.Handled) return;
        PointerPixel = ToScene(e.GetPosition(this));
        e.Handled = OnWheel(PointerPixel, notches, e.KeyModifiers);
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        FocusVisible = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0) return;
        const double step = 0.1;
        e.Handled = e.Key switch
        {
            Key.Left => OnPanKey(-step, 0),
            Key.Right => OnPanKey(step, 0),
            Key.Up => OnPanKey(0, step),
            Key.Down => OnPanKey(0, -step),
            Key.OemPlus or Key.Add => OnZoomKey(1.25),
            Key.OemMinus or Key.Subtract => OnZoomKey(1 / 1.25),
            Key.Home => OnReset(),
            Key.Escape => OnEscape(),
            _ => false,
        };
        if (e.Handled) FocusVisible = true;
    }

    private void EndDrag(SKPoint point)
    {
        _dragging = false;
        OnDragEnd(_pressPoint, point);
        InvalidateVisual();
    }

    private void ReleaseCapture()
    {
        var pointer = _captured;
        _captured = null;
        _dragging = false;
        pointer?.Capture(null);
    }

    private void SetCursor(StandardCursorType type)
    {
        if (type == _cursorType) return;
        _cursorType = type;
        if (!Cursors.TryGetValue(type, out var cursor)) Cursors.Add(type, cursor = new Cursor(type));
        Cursor = cursor;
    }
}
