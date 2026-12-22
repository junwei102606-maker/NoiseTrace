using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>Colour roles of the pieces of a read-out tag or legend.</summary>
internal enum TextTone : byte
{
    Primary,
    Secondary,
    Muted,
}

/// <summary>
/// Text of a hover read-out tag: a few lines made of segments, stored in one reusable character buffer so the UI
/// thread can format numbers into it every frame without allocating.
/// </summary>
internal sealed class TagText
{
    private const int MaxSegments = 32;
    private readonly Segment[] _segments = new Segment[MaxSegments];
    private char[] _chars = new char[256];
    private int _length;
    private int _line;

    public int SegmentCount { get; private set; }

    public int LineCount => SegmentCount == 0 ? 0 : _line + 1;

    public bool IsEmpty => SegmentCount == 0;

    public void Clear()
    {
        _length = 0;
        _line = 0;
        SegmentCount = 0;
    }

    /// <summary>Returns writable space; call <see cref="Commit"/> with the number of characters written.</summary>
    public Span<char> Reserve(int capacity = 48)
    {
        if (_length + capacity > _chars.Length) Array.Resize(ref _chars, Math.Max(_chars.Length * 2, _length + capacity));
        return _chars.AsSpan(_length, capacity);
    }

    public void Commit(int written, TextTone tone = TextTone.Primary, bool tabular = false, bool strong = false)
    {
        if (written <= 0 || SegmentCount >= MaxSegments) return;
        _segments[SegmentCount++] = new Segment
        {
            Start = _length, Length = written, Line = _line, Tone = tone, Tabular = tabular, Strong = strong,
        };
        _length += written;
    }

    public void Add(ReadOnlySpan<char> text, TextTone tone = TextTone.Primary, bool strong = false)
    {
        if (text.IsEmpty) return;
        var span = Reserve(text.Length);
        text.CopyTo(span);
        Commit(text.Length, tone, strong: strong);
    }

    /// <summary>Adds a frequency such as "8.421 kHz".</summary>
    public void AddHertz(double hz, int significantDigits = 4, TextTone tone = TextTone.Primary, bool strong = false)
    {
        if (ChartFormat.TryHertz(hz, Reserve(), out var n, significantDigits, trimZeros: false))
            Commit(n, tone, tabular: true, strong: strong);
    }

    /// <summary>Adds a level such as "-41.3 dBFS" (or "dB" for differences).</summary>
    public void AddDb(double db, TextTone tone = TextTone.Primary, string unit = "dBFS", bool forceSign = false,
        bool strong = false)
    {
        if (ChartFormat.TryDecibels(db, Reserve(), out var n, 1, unit, forceSign))
            Commit(n, tone, tabular: true, strong: strong);
    }

    public void NewLine()
    {
        if (SegmentCount > 0) _line++;
    }

    public ReadOnlySpan<char> TextOf(int segment) => _chars.AsSpan(_segments[segment].Start, _segments[segment].Length);

    public ref readonly Segment this[int segment] => ref _segments[segment];

    internal struct Segment
    {
        public int Start;
        public int Length;
        public int Line;
        public TextTone Tone;
        public bool Tabular;
        public bool Strong;
    }
}

/// <summary>
/// Base class of the drawing half of a chart. A scene holds everything needed to draw one frame as plain fields
/// (no Avalonia objects), plus reusable Skia objects.
/// <para>Threading: the owning control fills the scene on the UI thread and draws it on the render thread, always
/// holding the control's gate, so a scene is never used by two threads at once. Scene fields are written by the UI
/// thread only; drawing may change nothing but its own scratch objects (paints, paths, tick lists).</para>
/// </summary>
internal abstract class ChartScene : IDisposable
{
    private SKPaint? _fill;
    private SKPaint? _stroke;
    private SKPathEffect? _dash;
    private SKPathEffect? _dot;
    private SKPath? _areaPath;
    private float _dashScale = -1f;

    /// <summary>Theme colours for this frame.</summary>
    public ChartTheme Theme = ChartTheme.Dark;

    /// <summary>Size in device pixels.</summary>
    public int Width;

    /// <summary>Size in device pixels.</summary>
    public int Height;

    /// <summary>Device pixels per DIP.</summary>
    public float Scale = 1f;

    /// <summary>Whether the canvas being drawn on is a GPU canvas; set before each draw.</summary>
    public bool OnGpu;

    /// <summary>Whether the control has keyboard focus (draws a quiet focus frame).</summary>
    public bool Focused;

    /// <summary>Plot margins requested by the control in DIPs; NaN = automatic.</summary>
    public float MarginLeftDip = float.NaN;

    /// <summary>Plot margins requested by the control in DIPs; NaN = automatic.</summary>
    public float MarginRightDip = float.NaN;

    public TextPainter Text { get; } = new();

    public void Resize(int width, int height, float scale)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        Scale = scale > 0 && float.IsFinite(scale) ? scale : 1f;
        Text.SetScale(Scale);
    }

    public void Draw(SKCanvas canvas)
    {
        if (Width <= 0 || Height <= 0) return;
        Text.SetScale(Scale);
        OnDraw(canvas);
    }

    /// <summary>Frees native objects. They are created again on the next draw, so this is safe at any time under the gate.</summary>
    public virtual void ReleaseResources()
    {
        _fill?.Dispose();
        _fill = null;
        _stroke?.Dispose();
        _stroke = null;
        _dash?.Dispose();
        _dash = null;
        _dot?.Dispose();
        _dot = null;
        _dashScale = -1f;
        _areaPath?.Dispose();
        _areaPath = null;
        Text.Dispose();
    }

    public void Dispose() => ReleaseResources();

    protected abstract void OnDraw(SKCanvas canvas);

    // ------------------------------------------------------------------------------------------------------
    // Metrics: everything is laid out in device pixels so lines and text sit on the pixel grid at any DPI.
    // ------------------------------------------------------------------------------------------------------

    /// <summary>DIPs to whole device pixels.</summary>
    protected float Dip(float dips) => MathF.Round(dips * Scale);

    /// <summary>Thickness of a one-DIP rule in whole device pixels (never below one pixel).</summary>
    protected float Hairline => MathF.Max(1f, MathF.Round(Scale));

    /// <summary>Stroke width for data lines: <paramref name="dips"/> scaled, at least one device pixel.</summary>
    protected float LineWidth(float dips) => MathF.Max(1f, dips * Scale);

    protected static SKColor WithOpacity(SKColor color, float opacity) =>
        color.WithAlpha((byte)Math.Clamp((int)MathF.Round(color.Alpha * opacity), 0, 255));

    // ------------------------------------------------------------------------------------------------------
    // Primitives
    // ------------------------------------------------------------------------------------------------------

    protected SKPaint FillPaint(SKColor color, bool antialias = false)
    {
        var paint = _fill ??= new SKPaint { Style = SKPaintStyle.Fill };
        paint.Color = color;
        paint.IsAntialias = antialias;
        return paint;
    }

    protected SKPaint StrokePaint(SKColor color, float width, bool antialias = true, LineStyle style = LineStyle.Solid)
    {
        var paint = _stroke ??= new SKPaint
        {
            // Bevel joins: indistinguishable from round ones at these widths, but several times cheaper to rasterise
            // for traces with thousands of points.
            Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Bevel, StrokeCap = SKStrokeCap.Butt,
        };
        paint.Color = color;
        paint.StrokeWidth = width;
        paint.IsAntialias = antialias;
        if (style == LineStyle.Solid)
        {
            paint.PathEffect = null;
        }
        else
        {
            EnsureDashes();
            paint.PathEffect = style == LineStyle.Dashed ? _dash : _dot;
        }

        return paint;
    }

    protected void FillRect(SKCanvas canvas, float left, float top, float right, float bottom, SKColor color)
    {
        if (right <= left || bottom <= top) return;
        canvas.DrawRect(new SKRect(left, top, right, bottom), FillPaint(color));
    }

    /// <summary>Crisp horizontal rule: <paramref name="y"/> is the top edge and is snapped to the pixel grid.</summary>
    protected void HLine(SKCanvas canvas, float x0, float x1, float y, SKColor color, float thickness = 0)
    {
        if (thickness <= 0) thickness = Hairline;
        var top = MathF.Round(y);
        FillRect(canvas, MathF.Round(x0), top, MathF.Round(x1), top + thickness, color);
    }

    /// <summary>Crisp vertical rule: <paramref name="x"/> is the left edge and is snapped to the pixel grid.</summary>
    protected void VLine(SKCanvas canvas, float x, float y0, float y1, SKColor color, float thickness = 0)
    {
        if (thickness <= 0) thickness = Hairline;
        var left = MathF.Round(x);
        FillRect(canvas, left, MathF.Round(y0), left + thickness, MathF.Round(y1), color);
    }

    /// <summary>Vertical rule with a dash pattern (markers); drawn as stacked rectangles so it stays crisp.</summary>
    protected void VLineStyled(SKCanvas canvas, float x, float y0, float y1, SKColor color, LineStyle style)
    {
        if (style == LineStyle.Solid)
        {
            VLine(canvas, x, y0, y1, color);
            return;
        }

        var on = style == LineStyle.Dashed ? Dip(4) : Dip(1.5f);
        var off = style == LineStyle.Dashed ? Dip(3) : Dip(2.5f);
        on = MathF.Max(1, on);
        off = MathF.Max(1, off);
        var left = MathF.Round(x);
        var paint = FillPaint(color);
        for (var y = MathF.Round(y0); y < y1; y += on + off)
            canvas.DrawRect(new SKRect(left, y, left + Hairline, MathF.Min(y + on, y1)), paint);
    }

    protected void FrameRect(SKCanvas canvas, SKRect rect, SKColor color, float thickness = 0)
    {
        if (thickness <= 0) thickness = Hairline;
        FillRect(canvas, rect.Left, rect.Top, rect.Right, rect.Top + thickness, color);
        FillRect(canvas, rect.Left, rect.Bottom - thickness, rect.Right, rect.Bottom, color);
        FillRect(canvas, rect.Left, rect.Top + thickness, rect.Left + thickness, rect.Bottom - thickness, color);
        FillRect(canvas, rect.Right - thickness, rect.Top + thickness, rect.Right, rect.Bottom - thickness, color);
    }

    protected void FillRoundRect(SKCanvas canvas, SKRect rect, float radius, SKColor color) =>
        canvas.DrawRoundRect(rect, radius, radius, FillPaint(color, antialias: true));

    protected void StrokeRoundRect(SKCanvas canvas, SKRect rect, float radius, SKColor color, float thickness = 0)
    {
        if (thickness <= 0) thickness = Hairline;
        var inset = thickness / 2f;
        var r = new SKRect(rect.Left + inset, rect.Top + inset, rect.Right - inset, rect.Bottom - inset);
        canvas.DrawRoundRect(r, MathF.Max(0, radius - inset), MathF.Max(0, radius - inset),
            StrokePaint(color, thickness));
    }

    protected void FillCircle(SKCanvas canvas, float x, float y, float radius, SKColor color) =>
        canvas.DrawCircle(x, y, radius, FillPaint(color, antialias: true));

    protected void StrokeCircle(SKCanvas canvas, float x, float y, float radius, SKColor color, float thickness) =>
        canvas.DrawCircle(x, y, radius, StrokePaint(color, thickness));

    // ------------------------------------------------------------------------------------------------------
    // Chart furniture
    // ------------------------------------------------------------------------------------------------------

    /// <summary>Plot area background, plus a quiet frame when the control has keyboard focus.</summary>
    protected void DrawPlotBackground(SKCanvas canvas, SKRect plot)
    {
        FillRect(canvas, plot.Left, plot.Top, plot.Right, plot.Bottom, Theme.PlotBackground);
    }

    protected void DrawFocusFrame(SKCanvas canvas, SKRect plot)
    {
        if (Focused) FrameRect(canvas, plot, Theme.BorderStrong);
    }

    /// <summary>
    /// The plot rectangle inside the control: axis gutters left and below, small insets elsewhere. Defaults are fixed
    /// rather than measured, so plots neither jitter nor differ between stacked charts.
    /// </summary>
    protected SKRect PlotRect(float leftDip = 44, float topDip = 8, float rightDip = 12, float bottomDip = 22)
    {
        if (!float.IsNaN(MarginLeftDip)) leftDip = MathF.Max(0, MarginLeftDip);
        if (!float.IsNaN(MarginRightDip)) rightDip = MathF.Max(0, MarginRightDip);
        var left = MathF.Min(Dip(leftDip), Width - 1);
        var top = MathF.Min(Dip(topDip), Height - 1);
        return new SKRect(left, top, MathF.Max(left + 1, Width - Dip(rightDip)),
            MathF.Max(top + 1, Height - Dip(bottomDip)));
    }

    protected SKColor GridColor(bool major) =>
        major ? BlendGrid(1f) : BlendGrid(0.55f);

    /// <summary>Vertical grid lines for a horizontal axis (unit 0 at the left).</summary>
    protected void DrawGridVertical(SKCanvas canvas, SKRect plot, TickList ticks)
    {
        var hair = Hairline;
        for (var i = 0; i < ticks.Count; i++)
        {
            ref var tick = ref ticks[i];
            if (tick.Unit < -1e-6 || tick.Unit > 1 + 1e-6) continue;
            var x = MathF.Min(MathF.Round(plot.Left + (float)tick.Unit * plot.Width), plot.Right - hair);
            FillRect(canvas, x, plot.Top, x + hair, plot.Bottom, GridColor(tick.IsMajor));
        }
    }

    /// <summary>Horizontal grid lines for a vertical axis (unit 0 at the bottom).</summary>
    protected void DrawGridHorizontal(SKCanvas canvas, SKRect plot, TickList ticks)
    {
        var hair = Hairline;
        for (var i = 0; i < ticks.Count; i++)
        {
            ref var tick = ref ticks[i];
            if (tick.Unit < -1e-6 || tick.Unit > 1 + 1e-6) continue;
            var y = MathF.Min(MathF.Round(plot.Bottom - (float)tick.Unit * plot.Height), plot.Bottom - hair);
            FillRect(canvas, plot.Left, y, plot.Right, y + hair, GridColor(tick.IsMajor));
        }
    }

    /// <summary>Tick labels under the plot for a horizontal axis, with collision avoidance.</summary>
    protected void DrawLabelsBottom(SKCanvas canvas, SKRect plot, TickList ticks, SKColor color,
        TextStyle style = TextStyle.Caption, float clipLeft = float.NaN, float clipRight = float.NaN)
    {
        var count = Math.Min(ticks.Count, 96);
        if (count == 0) return;
        Span<float> centers = stackalloc float[count];
        Span<float> extents = stackalloc float[count];
        Span<byte> priorities = stackalloc byte[count];
        Span<bool> visible = stackalloc bool[count];
        Span<float> resolved = stackalloc float[count];
        for (var i = 0; i < count; i++)
        {
            ref var tick = ref ticks[i];
            centers[i] = plot.Left + (float)tick.Unit * plot.Width;
            var label = ticks.LabelOf(i);
            extents[i] = label.IsEmpty ? 0 : Text.Measure(label, style);
            priorities[i] = label.IsEmpty || tick.Unit < -1e-6 || tick.Unit > 1 + 1e-6 ? (byte)0 : tick.Priority;
        }

        var min = float.IsNaN(clipLeft) ? plot.Left - Dip(12) : clipLeft;
        var max = float.IsNaN(clipRight) ? plot.Right + Dip(12) : clipRight;
        LabelLayout.ResolveAxis(centers, extents, priorities, MathF.Max(0, min), MathF.Min(Width, max), Dip(8),
            visible, resolved);
        var baseline = Text.BaselineForTop(style, plot.Bottom + Dip(3));
        for (var i = 0; i < count; i++)
        {
            ticks[i].LabelVisible = visible[i];
            ticks[i].LabelCenter = resolved[i];
            if (visible[i]) Text.Draw(canvas, ticks.LabelOf(i), resolved[i], baseline, style, color, TextAlign.Center);
        }
    }

    /// <summary>Tick labels beside the plot for a vertical axis (unit 0 at the bottom), with collision avoidance.</summary>
    protected void DrawLabelsSide(SKCanvas canvas, SKRect plot, TickList ticks, SKColor color, bool left,
        TextStyle style = TextStyle.Caption)
    {
        var count = Math.Min(ticks.Count, 96);
        if (count == 0) return;
        Span<float> centers = stackalloc float[count];
        Span<float> extents = stackalloc float[count];
        Span<byte> priorities = stackalloc byte[count];
        Span<bool> visible = stackalloc bool[count];
        Span<float> resolved = stackalloc float[count];
        var height = Text.CapHeight(style) + Dip(4);
        for (var i = 0; i < count; i++)
        {
            ref var tick = ref ticks[i];
            centers[i] = plot.Bottom - (float)tick.Unit * plot.Height;
            extents[i] = ticks.LabelOf(i).IsEmpty ? 0 : height;
            priorities[i] = tick.Unit < -1e-6 || tick.Unit > 1 + 1e-6 ? (byte)0 : tick.Priority;
        }

        LabelLayout.ResolveAxis(centers, extents, priorities, MathF.Max(0, plot.Top - Dip(6)),
            MathF.Min(Height, plot.Bottom + Dip(6)), Dip(3), visible, resolved);
        var x = left ? plot.Left - Dip(6) : plot.Right + Dip(6);
        for (var i = 0; i < count; i++)
        {
            ticks[i].LabelVisible = visible[i];
            ticks[i].LabelCenter = resolved[i];
            if (!visible[i]) continue;
            Text.Draw(canvas, ticks.LabelOf(i), x, Text.BaselineForCenter(style, resolved[i]), style, color,
                left ? TextAlign.Right : TextAlign.Left);
        }
    }

    /// <summary>
    /// Draws a curve as a line of the given width in DIPs. At high pixel densities antialiasing the column ends is not
    /// visible but costs a lot on the GPU, so it is left out there.
    /// </summary>
    protected void DrawCurve(SKCanvas canvas, ColumnBars curve, in VerticalScale scale, SKColor color, float widthDip) =>
        curve.DrawLine(canvas, scale, LineWidth(widthDip), StrokePaint(color, 0f, antialias: Scale < 1.5f));

    /// <summary>Draws the extent of every column exactly as it is, at least one pixel high.</summary>
    protected void DrawExtents(SKCanvas canvas, ColumnBars extents, in VerticalScale scale, SKColor color) =>
        extents.DrawLine(canvas, scale, 1f, StrokePaint(color, 0f, antialias: Scale < 1.5f));

    /// <summary>Fills the area between a curve and a horizontal base line.</summary>
    protected void DrawCurveArea(SKCanvas canvas, ColumnBars curve, in VerticalScale scale, float baseline, SKColor color)
    {
        if (OnGpu)
        {
            curve.DrawArea(canvas, scale, baseline, StrokePaint(color, 0f, antialias: false));
            return;
        }

        var path = _areaPath ??= new SKPath();
        path.Rewind();
        curve.AddArea(path, scale, baseline);
        canvas.DrawPath(path, FillPaint(color, antialias: true));
    }

    /// <summary>Centred muted message for a chart that has nothing to show.</summary>
    protected void DrawEmptyState(SKCanvas canvas, SKRect plot, string text)
    {
        if (string.IsNullOrEmpty(text) || plot.Width < Dip(40) || plot.Height < Dip(16)) return;
        Text.Draw(canvas, text, plot.MidX, Text.BaselineForCenter(TextStyle.Small, plot.MidY), TextStyle.Small,
            Theme.TextMuted, TextAlign.Center);
    }

    /// <summary>A small state chip in a corner of the plot ("Paused", "Clipping"); returns its width.</summary>
    protected float DrawBadge(SKCanvas canvas, SKRect plot, string text, SKColor dot, float rightInset = 0,
        bool pauseGlyph = false)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var padding = Dip(7);
        var glyph = Dip(8);
        var textWidth = Text.Measure(text, TextStyle.Small);
        var width = padding + glyph + Dip(5) + textWidth + padding;
        var height = Dip(20);
        if (plot.Width < width + Dip(12) || plot.Height < height + Dip(12)) return 0;
        var right = plot.Right - Dip(8) - rightInset;
        var rect = new SKRect(right - width, plot.Top + Dip(8), right, plot.Top + Dip(8) + height);
        FillRoundRect(canvas, rect, Dip(4), Theme.SurfaceRaised);
        StrokeRoundRect(canvas, rect, Dip(4), Theme.BorderStrong);
        var cy = rect.MidY;
        if (pauseGlyph)
        {
            var bar = MathF.Max(2, Dip(2.5f));
            FillRect(canvas, rect.Left + padding, cy - glyph / 2, rect.Left + padding + bar, cy + glyph / 2, dot);
            FillRect(canvas, rect.Left + padding + glyph - bar, cy - glyph / 2, rect.Left + padding + glyph,
                cy + glyph / 2, dot);
        }
        else
        {
            FillCircle(canvas, rect.Left + padding + glyph / 2, cy, Dip(3), dot);
        }

        Text.Draw(canvas, text, rect.Left + padding + glyph + Dip(5), Text.BaselineForCenter(TextStyle.Small, cy),
            TextStyle.Small, Theme.TextSecondary);
        return width + Dip(6);
    }

    /// <summary>Draws a read-out tag next to an anchor point, flipped as needed to stay inside <paramref name="bounds"/>.</summary>
    protected void DrawTag(SKCanvas canvas, SKRect bounds, float anchorX, float anchorY, TagText tag)
    {
        if (tag.IsEmpty) return;
        var lineHeight = Text.LineHeight(TextStyle.Small);
        var padX = Dip(7);
        var padY = Dip(4);
        Span<float> lineWidths = stackalloc float[tag.LineCount];
        lineWidths.Clear();
        for (var i = 0; i < tag.SegmentCount; i++)
        {
            ref readonly var segment = ref tag[i];
            lineWidths[segment.Line] += Text.Measure(tag.TextOf(i),
                segment.Strong ? TextStyle.SmallStrong : TextStyle.Small, segment.Tabular);
        }

        var width = 0f;
        foreach (var w in lineWidths) width = MathF.Max(width, w);
        width = MathF.Ceiling(width) + padX * 2;
        var height = lineHeight * tag.LineCount + padY * 2;
        var offset = Dip(12);
        var x = anchorX + offset;
        if (x + width > bounds.Right - Dip(2)) x = anchorX - offset - width;
        x = Math.Clamp(x, bounds.Left + Dip(2), Math.Max(bounds.Left + Dip(2), bounds.Right - width - Dip(2)));
        var y = anchorY - offset - height;
        if (y < bounds.Top + Dip(2)) y = anchorY + offset;
        y = Math.Clamp(y, bounds.Top + Dip(2), Math.Max(bounds.Top + Dip(2), bounds.Bottom - height - Dip(2)));
        x = MathF.Round(x);
        y = MathF.Round(y);

        var rect = new SKRect(x, y, x + width, y + height);
        FillRoundRect(canvas, rect, Dip(4), WithOpacity(Theme.SurfaceRaised, 0.96f));
        StrokeRoundRect(canvas, rect, Dip(4), Theme.BorderStrong);
        var pen = x + padX;
        var line = 0;
        for (var i = 0; i < tag.SegmentCount; i++)
        {
            ref readonly var segment = ref tag[i];
            if (segment.Line != line)
            {
                line = segment.Line;
                pen = x + padX;
            }

            var baseline = Text.BaselineForTop(TextStyle.Small, y + padY + line * lineHeight);
            pen += Text.Draw(canvas, tag.TextOf(i), pen, baseline,
                segment.Strong ? TextStyle.SmallStrong : TextStyle.Small, ToneColor(segment.Tone),
                tabular: segment.Tabular);
        }
    }

    protected SKColor ToneColor(TextTone tone) => tone switch
    {
        TextTone.Secondary => Theme.TextSecondary,
        TextTone.Muted => Theme.TextMuted,
        _ => Theme.TextPrimary,
    };

    protected static (SKColor Color, LineStyle Style) MarkerStyle(ChartMarkerKind kind, ChartTheme theme) => kind switch
    {
        ChartMarkerKind.Automatic => (theme.Info, LineStyle.Dashed),
        ChartMarkerKind.Phase => (theme.TextSecondary, LineStyle.Dotted),
        ChartMarkerKind.Attention => (theme.Attention, LineStyle.Solid),
        ChartMarkerKind.Critical => (theme.Critical, LineStyle.Solid),
        _ => (theme.TextPrimary, LineStyle.Solid),
    };

    /// <summary>
    /// Marker lines with their labels in chips along the top edge. Labels that would cover an earlier one are left
    /// out, newest first. <paramref name="onImage"/> uses the bright dark-theme inks, because spectrogram images are
    /// dark in both themes.
    /// </summary>
    protected void DrawMarkers(SKCanvas canvas, SKRect plot, MarkerSet markers, TimeAxis axis, bool onImage,
        float labelTop = float.NaN)
    {
        if (markers.Count == 0) return;
        if (float.IsNaN(labelTop)) labelTop = plot.Top + Dip(6);
        Span<float> taken = stackalloc float[64];
        var takenCount = 0;
        var height = Text.LineHeight(TextStyle.Small) + Dip(2);
        for (var i = markers.Count - 1; i >= 0; i--)
        {
            var marker = markers[i];
            var x = plot.Left + (float)axis.ToUnit(marker.Time) * plot.Width;
            if (!(x >= plot.Left - 0.5f) || x > plot.Right + 0.5f) continue;
            x = MathF.Min(MathF.Round(x), plot.Right - Hairline);
            var (color, style) = onImage ? MarkerStyle(marker.Kind, ChartTheme.Dark) : MarkerStyle(marker.Kind, Theme);
            VLineStyled(canvas, x, plot.Top, plot.Bottom, color, style);
            if (string.IsNullOrEmpty(marker.Label) || takenCount + 2 > taken.Length) continue;

            var textWidth = MathF.Min(Text.Measure(marker.Label, TextStyle.Small), Dip(180));
            var width = textWidth + Dip(12);
            var left = x + Dip(4);
            if (left + width > plot.Right - Dip(2)) left = x - Dip(4) - width;
            if (left < plot.Left) continue;
            var free = true;
            for (var t = 0; t < takenCount && free; t += 2)
                free = left > taken[t + 1] + Dip(3) || left + width < taken[t] - Dip(3);
            if (!free) continue;
            taken[takenCount++] = left;
            taken[takenCount++] = left + width;
            var chip = new SKRect(left, labelTop, left + width, labelTop + height);
            FillRoundRect(canvas, chip, Dip(3), WithOpacity(Theme.SurfaceRaised, 0.94f));
            StrokeRoundRect(canvas, chip, Dip(3), Theme.BorderStrong);
            Text.DrawEllipsized(canvas, marker.Label, left + Dip(6),
                Text.BaselineForCenter(TextStyle.Small, chip.MidY), TextStyle.Small, Theme.TextPrimary, textWidth + 1);
        }
    }

    private SKColor BlendGrid(float strength)
    {
        // The grid token is tuned for the dark theme; on a light plot it is lighter than the background and would
        // vanish, so the border token (the next step of the same ramp) is used there.
        var grid = Theme.IsDark ? Theme.GridLine : Theme.Border;
        return strength >= 1f ? grid : Mix(Theme.PlotBackground, grid, strength);
    }

    protected static SKColor Mix(SKColor a, SKColor b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new SKColor(
            (byte)MathF.Round(a.Red + (b.Red - a.Red) * t),
            (byte)MathF.Round(a.Green + (b.Green - a.Green) * t),
            (byte)MathF.Round(a.Blue + (b.Blue - a.Blue) * t),
            (byte)MathF.Round(a.Alpha + (b.Alpha - a.Alpha) * t));
    }

    private void EnsureDashes()
    {
        if (_dash is not null && Math.Abs(_dashScale - Scale) < 1e-4f) return;
        _dash?.Dispose();
        _dot?.Dispose();
        _dash = SKPathEffect.CreateDash([Dip(5), Dip(3)], 0);
        _dot = SKPathEffect.CreateDash([MathF.Max(1, Dip(1.5f)), Dip(3)], 0);
        _dashScale = Scale;
    }
}

/// <summary>A copy of the markers for the render thread, so the caller's list is only read on the UI thread.</summary>
internal sealed class MarkerSet
{
    private ChartMarker[] _items = [];

    public int Count { get; private set; }

    public ChartMarker this[int index] => _items[index];

    public void CopyFrom(IReadOnlyList<ChartMarker>? markers)
    {
        var count = markers?.Count ?? 0;
        if (_items.Length < count) _items = new ChartMarker[Math.Max(count, _items.Length * 2)];
        for (var i = 0; i < count; i++) _items[i] = markers![i];
        if (count < Count) Array.Clear(_items, count, Count - count);
        Count = count;
    }

    /// <summary>The marker closest to a pixel position, or null when none is within <paramref name="reach"/> pixels.</summary>
    public ChartMarker? HitTest(float x, SKRect plot, TimeAxis axis, float reach)
    {
        ChartMarker? best = null;
        for (var i = 0; i < Count; i++)
        {
            var distance = MathF.Abs(plot.Left + (float)axis.ToUnit(_items[i].Time) * plot.Width - x);
            if (distance > reach) continue;
            reach = distance;
            best = _items[i];
        }

        return best;
    }
}

internal enum LineStyle
{
    Solid,
    Dashed,
    Dotted,
}
