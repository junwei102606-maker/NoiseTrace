using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// A curve rasterised to one vertical extent (lowest and highest value) per pixel column. Drawing a curve with one
/// vertical hairline per column gives the same picture as stroking the polyline, but is a single cheap draw call on
/// both the GPU and the CPU, whereas stroking or filling a path with thousands of points is by far the most expensive
/// thing Skia can be asked to do every frame.
/// </summary>
internal sealed class ColumnBars
{
    private float[] _low = [];
    private float[] _high = [];
    private SKPoint[] _points = [];
    private int _firstColumn;

    public int Columns { get; private set; }

    /// <summary>Starts over for the columns between two pixel positions.</summary>
    public void Reset(float left, float right)
    {
        _firstColumn = (int)MathF.Floor(left);
        Columns = Math.Max(0, (int)MathF.Ceiling(right) - _firstColumn);
        if (_low.Length < Columns)
        {
            _low = new float[Columns];
            _high = new float[Columns];
        }

        _low.AsSpan(0, Columns).Fill(float.NaN);
        _high.AsSpan(0, Columns).Fill(float.NaN);
    }

    /// <summary>Extends a column (0 = leftmost) to contain a value; columns outside the plot and NaN are ignored.</summary>
    public void Include(int column, float value)
    {
        if ((uint)column >= (uint)Columns || float.IsNaN(value)) return;
        if (!(value >= _low[column])) _low[column] = value;
        if (!(value <= _high[column])) _high[column] = value;
    }

    /// <summary>The extent of a column; false when the curve does not pass through it.</summary>
    public bool TryGet(int column, out float low, out float high)
    {
        low = _low[column];
        high = _high[column];
        return !float.IsNaN(low);
    }

    /// <summary>Adds the line through points given by pixel position and value; a NaN value breaks it.</summary>
    public void AddPolyline(ReadOnlySpan<float> x, ReadOnlySpan<float> y)
    {
        var connected = false;
        for (var i = 0; i < y.Length; i++)
        {
            if (float.IsNaN(y[i]))
            {
                connected = false;
                continue;
            }

            if (connected) AddSegment(x[i - 1], y[i - 1], x[i], y[i]);
            else Include((int)MathF.Floor(x[i]) - _firstColumn, y[i]);
            connected = true;
        }
    }

    /// <summary>
    /// Draws the curve with the given thickness in pixels, as a round pen of that diameter would: on dense displays,
    /// where the pen is several pixels wide, a column also covers what the pen reaches from its neighbours, so steep
    /// and flat parts look equally thick. <paramref name="hairline"/> must be a zero-width stroke; without antialiasing
    /// the ends are placed on whole pixels.
    /// </summary>
    public void DrawLine(SKCanvas canvas, in VerticalScale scale, float thickness, SKPaint hairline)
    {
        var radius = thickness / 2;
        var reach = (int)radius;
        var least = MathF.Max(1, MathF.Round(thickness));
        var n = 0;
        var points = Points();
        for (var c = 0; c < Columns; c++)
        {
            if (float.IsNaN(_low[c])) continue;
            var top = scale.ToPixel(_high[c]) - radius;
            var bottom = scale.ToPixel(_low[c]) + radius;
            for (var k = 1; k <= reach; k++)
            {
                var half = MathF.Sqrt(radius * radius - k * k);
                Reach(c - k, half, scale, ref top, ref bottom);
                Reach(c + k, half, scale, ref top, ref bottom);
            }

            if (!hairline.IsAntialias)
            {
                top = MathF.Round(top);
                bottom = MathF.Max(top + least, MathF.Round(bottom));
            }

            Add(points, ref n, c, top, bottom);
        }

        Flush(canvas, points, n, hairline);
    }

    private void Reach(int column, float half, in VerticalScale scale, ref float top, ref float bottom)
    {
        if ((uint)column >= (uint)Columns || float.IsNaN(_low[column])) return;
        top = MathF.Min(top, scale.ToPixel(_high[column]) - half);
        bottom = MathF.Max(bottom, scale.ToPixel(_low[column]) + half);
    }

    /// <summary>Fills each column from the curve down to a base line. Neighbouring columns never overlap, so a translucent colour stays even.</summary>
    public void DrawArea(SKCanvas canvas, in VerticalScale scale, float baseline, SKPaint hairline)
    {
        var n = 0;
        var points = Points();
        for (var c = 0; c < Columns; c++)
        {
            if (float.IsNaN(_high[c])) continue;
            var top = MathF.Round(scale.ToPixel(_high[c]));
            if (top < baseline) Add(points, ref n, c, top, baseline);
        }

        Flush(canvas, points, n, hairline);
    }

    /// <summary>The same area as a path, for the CPU rasteriser: it fills rows quickly but tall single columns slowly.</summary>
    public void AddArea(SKPath path, in VerticalScale scale, float baseline)
    {
        var start = -1;
        for (var c = 0; c <= Columns; c++)
        {
            if (c < Columns && !float.IsNaN(_high[c]))
            {
                if (start < 0)
                {
                    start = c;
                    path.MoveTo(_firstColumn + c, baseline);
                    path.LineTo(_firstColumn + c, scale.ToPixel(_high[c]));
                }

                path.LineTo(_firstColumn + c + 0.5f, scale.ToPixel(_high[c]));
            }
            else if (start >= 0)
            {
                path.LineTo(_firstColumn + c, scale.ToPixel(_high[c - 1]));
                path.LineTo(_firstColumn + c, baseline);
                path.Close();
                start = -1;
            }
        }
    }

    private void AddSegment(float x0, float y0, float x1, float y1)
    {
        var from = (int)MathF.Floor(x0) - _firstColumn;
        var to = (int)MathF.Floor(x1) - _firstColumn;
        Include(from, y0);
        if (to > from && float.IsFinite(y0) && float.IsFinite(y1))
        {
            // Where the segment crosses a column boundary, that value belongs to the columns on both sides.
            var slope = (y1 - y0) / (x1 - x0);
            for (var c = Math.Max(from + 1, 0); c <= Math.Min(to, Columns); c++)
            {
                var y = y0 + slope * (_firstColumn + c - x0);
                Include(c - 1, y);
                Include(c, y);
            }
        }

        Include(to, y1);
    }

    /// <summary>DrawPoints takes whole arrays only, so there are always exactly two points per column.</summary>
    private SKPoint[] Points() => _points.Length == 2 * Columns ? _points : _points = new SKPoint[2 * Columns];

    private void Add(SKPoint[] points, ref int n, int column, float top, float bottom)
    {
        var x = _firstColumn + column + 0.5f;
        points[n++] = new SKPoint(x, top);
        points[n++] = new SKPoint(x, bottom);
    }

    private static void Flush(SKCanvas canvas, SKPoint[] points, int used, SKPaint paint)
    {
        if (used == 0) return;
        points.AsSpan(used).Fill(new SKPoint(-100, -100)); // unused pairs: outside every canvas
        canvas.DrawPoints(SKPointMode.Lines, points, paint);
    }
}
