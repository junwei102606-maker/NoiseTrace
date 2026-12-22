using Avalonia;
using Avalonia.Data;
using Avalonia.Input;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>The drawing of a device under an acoustic map, as SVG path data in its own coordinate system.</summary>
/// <param name="Width">Width of the coordinate system.</param>
/// <param name="Height">Height of the coordinate system.</param>
/// <param name="Outline">SVG path data of the closed outline; the colour field is clipped to it.</param>
/// <param name="Details">SVG path data of inner lines (vents, drive bays ...), or null.</param>
public sealed record HeatMapLayout(double Width, double Height, string Outline, string? Details = null);

/// <summary>A sample point of an acoustic map.</summary>
/// <param name="Id">Identifies the point (for example <c>MapPosition.Id</c>).</param>
/// <param name="Label">Name (already localised).</param>
/// <param name="X">Horizontal position, 0 (left) to 1 (right) of the layout.</param>
/// <param name="Y">Vertical position, 0 (top) to 1 (bottom) of the layout.</param>
/// <param name="Value">Measured value; NaN = not measured yet (drawn hollow and ignored by the field).</param>
public sealed record HeatMapPoint(string Id, string Label, double X, double Y, double Value);

/// <summary>Raised when a sample point of a heat map is clicked.</summary>
public sealed class HeatMapPointEventArgs(HeatMapPoint point) : EventArgs
{
    /// <summary>The point.</summary>
    public HeatMapPoint Point { get; } = point;
}

/// <summary>Raised when the device drawing of a heat map is clicked away from any sample point.</summary>
public sealed class HeatMapPositionEventArgs(double x, double y) : EventArgs
{
    /// <summary>Horizontal position, 0 (left) to 1 (right) of the layout, as in <see cref="HeatMapPoint.X"/>.</summary>
    public double X { get; } = x;

    /// <summary>Vertical position, 0 (top) to 1 (bottom) of the layout, as in <see cref="HeatMapPoint.Y"/>.</summary>
    public double Y { get; } = y;
}

/// <summary>
/// Inverse-distance-weighted interpolation (Shepard, power 2): every sample pulls with a weight of one over the squared
/// distance. The result equals the sample at each sample point and never leaves the range of the samples.
/// </summary>
public static class InverseDistance
{
    /// <summary>Interpolated value at a position; NaN without samples. Positions must be in the same, undistorted unit.</summary>
    public static double Evaluate(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, ReadOnlySpan<double> values, double x, double y)
    {
        double weights = 0, sum = 0;
        for (var i = 0; i < values.Length; i++)
        {
            if (!double.IsFinite(values[i])) continue;
            var dx = xs[i] - x;
            var dy = ys[i] - y;
            var d2 = dx * dx + dy * dy;
            if (d2 < 1e-18) return values[i];
            weights += 1 / d2;
            sum += values[i] / d2;
        }

        return weights > 0 ? sum / weights : double.NaN;
    }
}

/// <summary>
/// Acoustic map: sample points with their values on a drawing of the device, over a colour field interpolated between
/// them. The field is an estimate, so the measured points are always drawn on top with their values and the caption
/// says how many points it is based on. With fewer than two measured points no field is drawn.
/// </summary>
public sealed class HeatMapView : InteractiveChart
{
    /// <summary>Defines the <see cref="DeviceLayout"/> property.</summary>
    public static readonly StyledProperty<HeatMapLayout?> DeviceLayoutProperty =
        AvaloniaProperty.Register<HeatMapView, HeatMapLayout?>(nameof(DeviceLayout));

    /// <summary>Defines the <see cref="Points"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<HeatMapPoint>?> PointsProperty =
        AvaloniaProperty.Register<HeatMapView, IReadOnlyList<HeatMapPoint>?>(nameof(Points));

    /// <summary>Defines the <see cref="SelectedId"/> property.</summary>
    public static readonly StyledProperty<string?> SelectedIdProperty =
        AvaloniaProperty.Register<HeatMapView, string?>(nameof(SelectedId), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="ColorMap"/> property.</summary>
    public static readonly StyledProperty<ColormapKind> ColorMapProperty =
        AvaloniaProperty.Register<HeatMapView, ColormapKind>(nameof(ColorMap));

    /// <summary>Defines the <see cref="ShowField"/> property.</summary>
    public static readonly StyledProperty<bool> ShowFieldProperty =
        AvaloniaProperty.Register<HeatMapView, bool>(nameof(ShowField), true);

    /// <summary>Defines the <see cref="FieldOpacity"/> property.</summary>
    public static readonly StyledProperty<double> FieldOpacityProperty =
        AvaloniaProperty.Register<HeatMapView, double>(nameof(FieldOpacity), 0.75);

    /// <summary>Defines the <see cref="Minimum"/> property.</summary>
    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<HeatMapView, double>(nameof(Minimum), double.NaN);

    /// <summary>Defines the <see cref="Maximum"/> property.</summary>
    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<HeatMapView, double>(nameof(Maximum), double.NaN);

    /// <summary>Defines the <see cref="Unit"/> property.</summary>
    public static readonly StyledProperty<string> UnitProperty =
        AvaloniaProperty.Register<HeatMapView, string>(nameof(Unit), "dBFS");

    /// <summary>Defines the <see cref="Caption"/> property.</summary>
    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<HeatMapView, string?>(nameof(Caption));

    private readonly HeatMapScene _scene = new();

    static HeatMapView() => AffectsRender<HeatMapView>(DeviceLayoutProperty, PointsProperty, SelectedIdProperty,
        ColorMapProperty, ShowFieldProperty, FieldOpacityProperty, MinimumProperty, MaximumProperty, UnitProperty, CaptionProperty);

    /// <summary>Raised when a sample point is clicked (after <see cref="SelectedId"/> was set).</summary>
    public event EventHandler<HeatMapPointEventArgs>? PointClicked;

    /// <summary>
    /// Raised when the user clicks inside the device drawing where there is no point, for example to place a custom
    /// measuring position. Clicks outside the outline raise nothing.
    /// </summary>
    public event EventHandler<HeatMapPositionEventArgs>? LayoutClicked;

    /// <summary>The drawing of the device; null = plain rectangle.</summary>
    public HeatMapLayout? DeviceLayout
    {
        get => GetValue(DeviceLayoutProperty);
        set => SetValue(DeviceLayoutProperty, value);
    }

    /// <summary>The sample points. Assign a new list to change them.</summary>
    public IReadOnlyList<HeatMapPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    /// <summary>Id of the emphasised point, or null. Set by a click; binds two-way.</summary>
    public string? SelectedId
    {
        get => GetValue(SelectedIdProperty);
        set => SetValue(SelectedIdProperty, value);
    }

    /// <summary>Colour map (default magma).</summary>
    public ColormapKind ColorMap
    {
        get => GetValue(ColorMapProperty);
        set => SetValue(ColorMapProperty, value);
    }

    /// <summary>Draws the interpolated field (default true). The points are drawn either way.</summary>
    public bool ShowField
    {
        get => GetValue(ShowFieldProperty);
        set => SetValue(ShowFieldProperty, value);
    }

    /// <summary>Opacity of the field, 0 to 1 (default 0.75).</summary>
    public double FieldOpacity
    {
        get => GetValue(FieldOpacityProperty);
        set => SetValue(FieldOpacityProperty, value);
    }

    /// <summary>Value at the lower end of the colour scale; NaN (default) = lowest measured value.</summary>
    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    /// <summary>Value at the upper end of the colour scale; NaN (default) = highest measured value.</summary>
    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>Unit shown after values (default "dBFS").</summary>
    public string Unit
    {
        get => GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    /// <summary>
    /// Text under the map. Null (default) = the built-in "estimate interpolated from N sample points" note while a field
    /// is shown. A caption set here replaces it and must carry the same information.
    /// </summary>
    public string? Caption
    {
        get => GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => false;

    private protected override long DataVersion => 0;

    internal HeatMapScene Scene => _scene;

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        scene.SetPoints(Points);
        scene.Unit = Unit ?? "";
        scene.Colors = Colormap.Get(ColorMap);
        scene.SelectedId = SelectedId;
        scene.FieldOpacity = ShowField ? (float)Math.Clamp(FieldOpacity, 0, 1) : 0;
        scene.SetRange(Minimum, Maximum);
        scene.SetCaption(Caption);
        scene.Layout(DeviceLayout);
        scene.HoverIndex = IsHovering ? scene.PointAt(PointerPixel) : -1;
        scene.Tag.Clear();
        scene.Hover = PointerPixel;
        if (!IsHovering || scene.HoverIndex >= 0 || !scene.HasField || !scene.IsInside(PointerPixel)) return;
        if (ChartFormat.TryNumber(scene.FieldAt(PointerPixel), 1, scene.Tag.Reserve(), out var n))
            scene.Tag.Commit(n, tabular: true);
        scene.Tag.Add(" ");
        scene.Tag.Add(scene.Unit, TextTone.Secondary);
        scene.Tag.Add("  ");
        scene.Tag.Add(ChartStrings.Get(ChartStringKeys.HeatMapEstimated), TextTone.Muted);
    }

    private protected override StandardCursorType CursorFor(SKPoint point) =>
        _scene.PointAt(point) >= 0 ? StandardCursorType.Hand
        : LayoutClicked is not null && IsInsideDevice(point) ? StandardCursorType.Cross : StandardCursorType.Arrow;

    private bool IsInsideDevice(SKPoint point)
    {
        lock (Gate) return _scene.IsInside(point); // the render thread uses the same outline
    }

    private protected override void OnClick(SKPoint point, KeyModifiers modifiers)
    {
        var index = _scene.PointAt(point);
        if (index < 0)
        {
            if (!IsInsideDevice(point)) return;
            var (x, y) = _scene.PositionOf(point);
            LayoutClicked?.Invoke(this, new HeatMapPositionEventArgs(x, y));
            return;
        }

        var clicked = _scene.Points[index];
        SetCurrentValue(SelectedIdProperty, clicked.Id);
        PointClicked?.Invoke(this, new HeatMapPointEventArgs(clicked));
    }
}

/// <summary>Drawing half of <see cref="HeatMapView"/>.</summary>
internal sealed class HeatMapScene : ChartScene
{
    private const int MaxLabels = 64;
    private readonly ColorStrip _strip = new();
    private readonly TickList _ticks = new();
    private HeatMapLayout? _layout;
    private SKPath? _outline;
    private SKPath? _details;
    private SKRect _pathRect;
    private bool _pathsValid;
    private PixelLayer? _field;
    private bool _fieldValid;
    private Colormap? _fieldColors;
    private (double Min, double Max) _fieldRange;
    private SKRect _fieldRect;
    private IReadOnlyList<HeatMapPoint>? _source;
    private double[] _xs = [];
    private double[] _ys = [];
    private double[] _values = [];
    private string _caption = "";
    private (string? Custom, int Version, int Measured, bool Field) _captionKey = (null, -1, -1, false);

    public HeatMapPoint[] Points { get; private set; } = [];

    public int Measured { get; private set; }

    public string Unit = "";
    public Colormap Colors = Colormap.Get(ColormapKind.Magma);
    public string? SelectedId;
    public float FieldOpacity;
    public int HoverIndex = -1;
    public SKPoint Hover;
    public double Min;
    public double Max = 1;

    /// <summary>Where the device drawing sits, in scene pixels.</summary>
    public SKRect Device;

    public TagText Tag { get; } = new();

    public bool HasField => Measured >= 2 && FieldOpacity > 0;

    public void SetPoints(IReadOnlyList<HeatMapPoint>? points)
    {
        if (ReferenceEquals(points, _source) && (points?.Count ?? 0) == Points.Length) return;
        _source = points;
        Points = points is null ? [] : [.. points];
        _xs = new double[Points.Length];
        _ys = new double[Points.Length];
        _values = new double[Points.Length];
        Measured = 0;
        for (var i = 0; i < Points.Length; i++)
        {
            _values[i] = Points[i].Value;
            if (double.IsFinite(Points[i].Value)) Measured++;
        }

        _fieldValid = false;
    }

    public void SetRange(double minimum, double maximum)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (var value in _values)
        {
            if (!double.IsFinite(value)) continue;
            lo = Math.Min(lo, value);
            hi = Math.Max(hi, value);
        }

        Min = double.IsFinite(minimum) ? minimum : double.IsFinite(lo) ? lo : 0;
        Max = double.IsFinite(maximum) ? maximum : double.IsFinite(hi) ? hi : 1;
        if (Max - Min >= 0.1) return;
        // All points alike: widen the scale so that they share a middle colour instead of looking like extremes.
        (Min, Max) = (Min - 0.5, Max + 0.5);
    }

    public void SetCaption(string? custom)
    {
        var key = (custom, ChartStrings.Version, Measured, FieldOpacity > 0);
        if (key == _captionKey) return;
        _captionKey = key;
        _caption = custom ?? (FieldOpacity <= 0 ? ""
            : Measured >= 2 ? ChartStrings.Format(ChartStringKeys.HeatMapEstimate, Measured)
            : ChartStrings.Get(ChartStringKeys.HeatMapNoField));
    }

    public void Layout(HeatMapLayout? layout)
    {
        var pad = Dip(12);
        var bottom = _caption.Length == 0 ? pad : pad + CaptionLines(null) * Text.LineHeight(TextStyle.Small) + Dip(4);
        var area = new SKRect(pad, pad, Math.Max(pad + 1, Width - Dip(72)), Math.Max(pad + 1, Height - bottom));
        double w = layout is { Width: > 0, Height: > 0 } ? layout.Width : area.Width;
        double h = layout is { Width: > 0, Height: > 0 } ? layout.Height : area.Height;
        var scale = Math.Min(area.Width / w, area.Height / h);
        var left = MathF.Round((float)(area.MidX - w * scale / 2));
        var top = MathF.Round((float)(area.MidY - h * scale / 2));
        Device = new SKRect(left, top, MathF.Round((float)(left + w * scale)), MathF.Round((float)(top + h * scale)));
        // Distances are measured in pixels: the same in both directions, whatever the aspect ratio of the layout.
        for (var i = 0; i < Points.Length; i++)
        {
            _xs[i] = Device.Left + Points[i].X * Device.Width;
            _ys[i] = Device.Top + Points[i].Y * Device.Height;
        }

        if (!ReferenceEquals(layout, _layout) || _pathRect != Device)
        {
            _layout = layout;
            _pathRect = Device;
            _pathsValid = false;
        }

        if (_fieldRect != Device || _fieldRange != (Min, Max) || !ReferenceEquals(_fieldColors, Colors)) _fieldValid = false;
        EnsurePaths();
        if (HasField && !_fieldValid) BuildField();
    }

    public double FieldAt(SKPoint point) => InverseDistance.Evaluate(_xs, _ys, _values, point.X, point.Y);

    public bool IsInside(SKPoint point) => _outline?.Contains(point.X, point.Y) ?? Device.Contains(point);

    public int PointAt(SKPoint point)
    {
        var best = -1;
        var reach = 12.0 * Scale;
        for (var i = 0; i < Points.Length; i++)
        {
            var d = Math.Sqrt(Math.Pow(_xs[i] - point.X, 2) + Math.Pow(_ys[i] - point.Y, 2));
            if (d > reach) continue;
            reach = d;
            best = i;
        }

        return best;
    }

    /// <summary>Scene pixels to layout coordinates (0..1), the inverse of how points are placed.</summary>
    public (double X, double Y) PositionOf(SKPoint point) => (
        Math.Clamp((point.X - Device.Left) / Device.Width, 0, 1),
        Math.Clamp((point.Y - Device.Top) / Device.Height, 0, 1));

    public SKPoint PixelOf(int index) => new((float)_xs[index], (float)_ys[index]);

    public override void ReleaseResources()
    {
        _strip.Dispose();
        _field?.Dispose();
        _field = null;
        _fieldValid = false;
        _outline?.Dispose();
        _outline = null;
        _details?.Dispose();
        _details = null;
        _pathsValid = false;
        base.ReleaseResources();
    }

    protected override void OnDraw(SKCanvas canvas)
    {
        EnsurePaths();
        FillRect(canvas, 0, 0, Width, Height, Theme.PlotBackground);
        if (_outline is not null) canvas.DrawPath(_outline, FillPaint(Theme.Surface, antialias: true));
        else FillRect(canvas, Device.Left, Device.Top, Device.Right, Device.Bottom, Theme.Surface);
        if (HasField && _fieldValid && _field is not null)
        {
            canvas.Save();
            if (_outline is not null) canvas.ClipPath(_outline, SKClipOperation.Intersect, true);
            canvas.Translate(Device.Left, Device.Top);
            canvas.Scale(Device.Width / _field.Width, Device.Height / _field.Height);
            _field.Draw(canvas, 0, 0, FillPaint(SKColors.White.WithAlpha((byte)(FieldOpacity * 255))));
            canvas.Restore();
        }

        if (_details is not null) canvas.DrawPath(_details, StrokePaint(Theme.BorderStrong, LineWidth(1f)));
        if (_outline is not null) canvas.DrawPath(_outline, StrokePaint(Theme.TextMuted, LineWidth(1.5f)));
        else FrameRect(canvas, Device, Theme.BorderStrong);

        if (Measured > 0) DrawScale(canvas);
        DrawPoints(canvas);
        if (_caption.Length > 0) CaptionLines(canvas);
        if (!Tag.IsEmpty) DrawTag(canvas, new SKRect(0, 0, Width, Height), Hover.X, Hover.Y, Tag);
        DrawFocusFrame(canvas, new SKRect(0, 0, Width, Height));
    }

    private void DrawScale(SKCanvas canvas)
    {
        var width = Dip(8);
        var height = MathF.Min(Height - Dip(60), Dip(220));
        if (height < Dip(40)) return;
        var left = Width - Dip(56);
        var top = Dip(32);
        _strip.Draw(canvas, left, top, (int)width, (int)height, Colors);
        new ValueAxis(Min, Max).GetTicks(_ticks, height / Scale, 30);
        DrawLabelsSide(canvas, new SKRect(left, top, left + width, top + height), _ticks, Theme.TextMuted, left: false);
        Text.Draw(canvas, Unit, left, Text.BaselineForTop(TextStyle.Caption, Dip(10)), TextStyle.Caption, Theme.TextMuted);
    }

    private void DrawPoints(SKCanvas canvas)
    {
        var count = Math.Min(Points.Length, MaxLabels);
        Span<LabelBox> boxes = stackalloc LabelBox[MaxLabels];
        boxes = boxes[..count];
        Span<char> value = stackalloc char[32];
        var line = Text.LineHeight(TextStyle.Small);
        var notMeasured = ChartStrings.Get(ChartStringKeys.NotMeasured);
        for (var i = 0; i < count; i++)
        {
            var valueWidth = ValueText(i, value, out var n) ? Text.Measure(value[..n], TextStyle.SmallStrong, true)
                : Text.Measure(notMeasured, TextStyle.Small);
            boxes[i] = new LabelBox
            {
                AnchorX = (float)_xs[i], AnchorY = (float)_ys[i],
                Width = MathF.Max(valueWidth, Text.Measure(Points[i].Label, TextStyle.Small)) + Dip(12),
                Height = 2 * line + Dip(4),
                Priority = i == HoverIndex ? 2 : Points[i].Id == SelectedId ? 1 : 0,
            };
        }

        LabelLayout.Place(boxes, Dip(2), Dip(2), Width - Dip(60), Height - Dip(2), Dip(11), Dip(3));
        for (var i = 0; i < Points.Length; i++)
        {
            var selected = Points[i].Id == SelectedId;
            var x = (float)_xs[i];
            var y = (float)_ys[i];
            var radius = (i == HoverIndex || selected ? 7.5f : 6f) * Scale;
            if (double.IsFinite(_values[i]))
            {
                FillCircle(canvas, x, y, radius + 2 * Scale, Theme.PlotBackground);
                FillCircle(canvas, x, y, radius, Colors.ColorAt((_values[i] - Min) / (Max - Min)));
                StrokeCircle(canvas, x, y, radius, selected ? Theme.Accent : Theme.TextPrimary, LineWidth(selected ? 2.5f : 1.5f));
            }
            else
            {
                FillCircle(canvas, x, y, radius, WithOpacity(Theme.Surface, 0.85f));
                canvas.DrawCircle(x, y, radius, StrokePaint(selected ? Theme.Accent : Theme.TextSecondary, LineWidth(1.5f), style: LineStyle.Dotted));
            }
        }

        for (var i = 0; i < count; i++)
        {
            ref var box = ref boxes[i];
            if (!box.Visible) continue;
            var rect = new SKRect(MathF.Round(box.X), MathF.Round(box.Y), MathF.Round(box.X + box.Width), MathF.Round(box.Y + box.Height));
            FillRoundRect(canvas, rect, Dip(4), WithOpacity(Theme.SurfaceRaised, 0.94f));
            StrokeRoundRect(canvas, rect, Dip(4), Points[i].Id == SelectedId ? Theme.Accent : Theme.BorderStrong);
            Text.Draw(canvas, Points[i].Label, rect.Left + Dip(6), Text.BaselineForTop(TextStyle.Small, rect.Top + Dip(2)),
                TextStyle.Small, Theme.TextSecondary);
            var baseline = Text.BaselineForTop(TextStyle.Small, rect.Top + Dip(2) + line);
            if (ValueText(i, value, out var n))
                Text.Draw(canvas, value[..n], rect.Left + Dip(6), baseline, TextStyle.SmallStrong, Theme.TextPrimary, tabular: true);
            else
                Text.Draw(canvas, notMeasured, rect.Left + Dip(6), baseline, TextStyle.Small, Theme.TextMuted);
        }
    }

    private bool ValueText(int index, Span<char> text, out int written)
    {
        written = 0;
        return double.IsFinite(_values[index]) && ChartFormat.TryDecibels(_values[index], text, out written, 1, Unit);
    }

    /// <summary>Draws the caption wrapped to the width (or only counts the lines when <paramref name="canvas"/> is null).</summary>
    private int CaptionLines(SKCanvas? canvas)
    {
        var rest = _caption.AsSpan();
        var maxWidth = MathF.Max(Dip(80), Width - Dip(24));
        var lines = 0;
        var total = canvas is null ? 0 : CaptionLines(null);
        while (!rest.IsEmpty && lines < 4)
        {
            var length = rest.Length;
            while (length > 1 && Text.Measure(rest[..length], TextStyle.Small) > maxWidth)
            {
                var space = rest[..(length - 1)].LastIndexOf(' ');
                // Latin text breaks at spaces; Chinese text may break between any two characters.
                length = space > 0 && rest[length - 1] < 0x2E80 ? space : length - 1;
            }

            if (canvas is not null)
            {
                var top = Height - Dip(8) - (total - lines) * Text.LineHeight(TextStyle.Small);
                Text.Draw(canvas, rest[..length], Dip(12), Text.BaselineForTop(TextStyle.Small, top), TextStyle.Small, Theme.TextMuted);
            }

            lines++;
            rest = rest[length..].TrimStart(' ');
        }

        return lines;
    }

    private void EnsurePaths()
    {
        if (_pathsValid) return;
        _pathsValid = true;
        _outline?.Dispose();
        _details?.Dispose();
        _outline = Transformed(_layout?.Outline);
        _details = Transformed(_layout?.Details);
    }

    private SKPath? Transformed(string? svg)
    {
        if (string.IsNullOrWhiteSpace(svg) || _layout is not { Width: > 0, Height: > 0 }) return null;
        var path = SKPath.ParseSvgPathData(svg);
        if (path is null) return null; // not valid path data: fall back to the plain rectangle
        path.Transform(SKMatrix.CreateScaleTranslation(Device.Width / (float)_layout.Width, Device.Height / (float)_layout.Height,
            Device.Left, Device.Top));
        return path;
    }

    private void BuildField()
    {
        // Full resolution up to about 300 000 pixels, then one value per 2x2 pixels: the field is smooth anyway.
        var step = Device.Width * Device.Height > 300_000 ? 2 : 1;
        var width = Math.Max(1, (int)MathF.Ceiling(Device.Width / step));
        var height = Math.Max(1, (int)MathF.Ceiling(Device.Height / step));
        if (_field is null || _field.Width != width || _field.Height != height)
        {
            _field?.Dispose();
            _field = new PixelLayer(width, height);
        }

        var pixels = _field.Pixels;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var value = InverseDistance.Evaluate(_xs, _ys, _values, Device.Left + (x + 0.5) * step, Device.Top + (y + 0.5) * step);
            pixels[y * width + x] = Colors[(int)Math.Clamp((value - Min) / (Max - Min) * 255, 0, 255)];
        }

        _field.Upload();
        _fieldValid = true;
        _fieldRect = Device;
        _fieldRange = (Min, Max);
        _fieldColors = Colors;
    }
}
