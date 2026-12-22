using System.Globalization;
using NoiseTrace.Reporting.Fonts;
using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>
/// Acoustic map: a neutral outline of the device, the probe positions with their rank and value, and (from three
/// measured points) an inverse-distance interpolated field. The field is an estimate and is captioned as one.
/// </summary>
internal static class AcousticMapChart
{
    private const int FieldResolution = 96;
    private const int MinimumFieldPoints = 3;

    public static void Draw(ChartSurface s, AcousticMapChartSpec spec)
    {
        var top = s.DrawHeader(spec);
        var area = new SKRect(0, top, s.Width, s.Height);
        if (spec.Points.Count == 0)
        {
            s.DrawMessage(spec.NoFieldCaption.Length > 0 ? spec.NoFieldCaption : spec.ScaleTitle, area);
            return;
        }

        var measured = spec.Points.Where(p => double.IsFinite(p.Value)).ToList();
        var maxValue = measured.Count > 0 ? Math.Max(measured.Max(p => p.Value), 0) : 0;
        var minValue = measured.Count > 0 ? Math.Min(measured.Min(p => p.Value), 0) : 0;
        var span = Math.Max(maxValue - minValue, 1e-6);
        var showField = spec.ShowField && measured.Count >= MinimumFieldPoints && maxValue - minValue > 1e-6;

        var listWidth = s.Width >= 520 ? Math.Min(230f, s.Width * 0.36f) : 0f;
        var caption = showField ? spec.FieldCaption : spec.NoFieldCaption;
        var captionWidth = s.Width - 24 - listWidth;
        var captionLines = string.IsNullOrEmpty(caption) ? [] : s.Wrap(caption, captionWidth, ChartSurface.LabelFont);
        var bottomBlock = 12 + 10 + 16 + 18 + captionLines.Count * 15 + 6;

        var available = new SKRect(16, top + 8, s.Width - 16 - listWidth, s.Height - bottomBlock);
        if (available.Width < 80 || available.Height < 60)
        {
            s.DrawMessage(spec.ScaleTitle, area);
            return;
        }

        var aspect = LayoutAspect(spec.LayoutId);
        var width = Math.Min(available.Width, available.Height * aspect);
        var height = width / aspect;
        var map = SKRect.Create(available.MidX - width / 2, available.MidY - height / 2, width, height);
        var radius = Math.Min(width, height) * (IsLaptop(spec.LayoutId) ? 0.05f : 0.035f);

        using var outline = new SKPath();
        outline.AddRoundRect(map, radius, radius);

        s.FillPath(outline, s.Palette.Plot);
        if (showField) DrawField(s, map, outline, measured, minValue, span);
        DrawOutlineDetails(s, spec.LayoutId, map);
        s.StrokePath(outline, s.Palette.Frame, 1.5f);

        // Points: loudest drawn last so it stays on top.
        foreach (var point in spec.Points.OrderByDescending(p => p.Rank <= 0 ? int.MaxValue : p.Rank))
        {
            var x = map.Left + (float)Math.Clamp(point.X, 0, 1) * map.Width;
            var y = map.Top + (float)Math.Clamp(point.Y, 0, 1) * map.Height;
            var isMeasured = double.IsFinite(point.Value);
            var fill = isMeasured ? s.Palette.Field.At((point.Value - minValue) / span) : s.Palette.Plot;
            s.FillCircle(x, y, 10.5f, s.Palette.Background);
            s.FillCircle(x, y, 9f, fill);
            s.StrokeCircle(x, y, 9f, s.Palette.Text, 1.4f);
            if (point.Rank > 0)
            {
                var ink = ColorMap.Lightness(fill) > 0.62f ? new SKColor(0x16, 0x1A, 0x1E) : new SKColor(0xFF, 0xFF, 0xFF);
                s.LabelMiddle(point.Rank.ToString(CultureInfo.InvariantCulture), x, y, 10f, ink, HAlign.Center, true);
            }

            if (string.IsNullOrEmpty(point.ValueText)) continue;
            const float size = 10.5f;
            var textWidth = s.Measure(point.ValueText, size, true);
            var onRight = x + 14 + textWidth + 6 <= map.Right;
            var boxLeft = onRight ? x + 13 : x - 13 - textWidth - 8;
            var box = new SKRect(boxLeft, y - 8, boxLeft + textWidth + 8, y + 8);
            s.FillRoundRect(box, 3, s.Palette.Background.WithAlpha(225));
            s.LabelMiddle(point.ValueText, box.Left + 4, y, size, s.Palette.Text, HAlign.Left, true);
        }

        DrawScale(s, spec, map, available, minValue, maxValue, captionLines, showField || measured.Count > 0);
        if (listWidth > 0) DrawList(s, spec, new SKRect(s.Width - listWidth - 4, top + 8, s.Width - 14, s.Height - 12), minValue, span);
    }

    private static bool IsLaptop(string layoutId) => string.Equals(layoutId, "laptop", StringComparison.OrdinalIgnoreCase);

    /// <summary>Width / height of the schematic for a layout id.</summary>
    private static float LayoutAspect(string layoutId) => layoutId?.ToLowerInvariant() switch
    {
        "tower" => 0.82f,
        "sff" => 1.3f,
        "laptop" => 1.45f,
        _ => 1f,
    };

    /// <summary>
    /// A few neutral strokes that tell the layouts apart (feet under a case, a hinge on a laptop). Deliberately no
    /// component positions: where things sit is carried by the labelled probe positions, not by the drawing.
    /// </summary>
    private static void DrawOutlineDetails(ChartSurface s, string layoutId, SKRect map)
    {
        var color = s.Palette.Frame;
        switch (layoutId?.ToLowerInvariant())
        {
            case "tower":
            case "sff":
                var foot = map.Width * 0.14f;
                s.FillRect(new SKRect(map.Left + map.Width * 0.1f, map.Bottom, map.Left + map.Width * 0.1f + foot, map.Bottom + 4), color);
                s.FillRect(new SKRect(map.Right - map.Width * 0.1f - foot, map.Bottom, map.Right - map.Width * 0.1f, map.Bottom + 4), color);
                break;
            case "laptop":
                var y = s.Snap(map.Top + map.Height * 0.06f);
                s.Line(map.Left + map.Width * 0.08f, y, map.Right - map.Width * 0.08f, y, color, 1f, [4f, 3f]);
                break;
        }
    }

    private static void DrawField(ChartSurface s, SKRect map, SKPath outline, List<MapPointSpec> points, double minValue, double span)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(FieldResolution, FieldResolution, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var pixels = bitmap.GetPixelSpan();
        var stride = bitmap.RowBytes;
        var aspect = map.Width / map.Height;
        for (var row = 0; row < FieldResolution; row++)
        {
            var v = (row + 0.5) / FieldResolution;
            for (var col = 0; col < FieldResolution; col++)
            {
                var u = (col + 0.5) / FieldResolution;
                // Inverse-distance weighting (power 2) in schematic space with the true aspect ratio.
                double weightSum = 0, valueSum = 0;
                foreach (var p in points)
                {
                    var dx = (u - Math.Clamp(p.X, 0, 1)) * aspect;
                    var dy = v - Math.Clamp(p.Y, 0, 1);
                    var w = 1.0 / (dx * dx + dy * dy + 1e-4);
                    weightSum += w;
                    valueSum += w * p.Value;
                }
                var color = s.Palette.Field.At((valueSum / weightSum - minValue) / span);
                var offset = row * stride + col * 4;
                pixels[offset] = color.Red;
                pixels[offset + 1] = color.Green;
                pixels[offset + 2] = color.Blue;
                pixels[offset + 3] = 0xFF;
            }
        }

        s.Canvas.Save();
        s.Canvas.ClipPath(outline, SKClipOperation.Intersect, true);
        using var image = SKImage.FromBitmap(bitmap);
        using var paint = new SKPaint { IsAntialias = true };
        s.Canvas.DrawImage(image, map, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
        s.Canvas.Restore();
    }

    private static void DrawScale(ChartSurface s, AcousticMapChartSpec spec, SKRect map, SKRect available, double minValue,
        double maxValue, List<string> captionLines, bool showScale)
    {
        var y = available.Bottom + 12;
        var barWidth = Math.Clamp(map.Width, 160, available.Width);
        var bar = SKRect.Create(available.MidX - barWidth / 2, y, barWidth, 10);
        if (showScale)
        {
            var steps = Math.Max(8, (int)(bar.Width * s.Scale / 2));
            for (var i = 0; i < steps; i++)
            {
                var x0 = bar.Left + bar.Width * i / steps;
                var x1 = Math.Min(bar.Right, bar.Left + bar.Width * (i + 1) / steps + 0.5f);
                s.FillRect(new SKRect(x0, bar.Top, x1, bar.Bottom), s.Palette.Field.At((i + 0.5) / steps));
            }
            s.StrokeRect(bar, s.Palette.Frame);
            var unitLow = minValue.ToString("0.#", CultureInfo.InvariantCulture);
            var unitHigh = maxValue.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture);
            s.Label(unitLow, bar.Left, bar.Bottom + 14, ChartSurface.TickFont, s.Palette.TextMuted);
            s.Label(unitHigh, bar.Right, bar.Bottom + 14, ChartSurface.TickFont, s.Palette.TextMuted, HAlign.Right);
            s.Label(s.Painter.Ellipsize(spec.ScaleTitle, bar.Width - 70, ChartSurface.LabelFont), bar.MidX, bar.Bottom + 14, ChartSurface.LabelFont,
                s.Palette.TextSecondary, HAlign.Center);
        }

        var captionY = bar.Bottom + 16 + 18;
        foreach (var line in captionLines)
        {
            s.Label(line, available.MidX, captionY, ChartSurface.LabelFont, s.Palette.TextMuted, HAlign.Center);
            captionY += 15;
        }
    }

    private static void DrawList(ChartSurface s, AcousticMapChartSpec spec, SKRect column, double minValue, double span)
    {
        const float rowHeight = 20f;
        var rows = spec.Points.OrderBy(p => p.Rank <= 0 ? int.MaxValue : p.Rank).ToList();
        var capacity = Math.Max(1, (int)(column.Height / rowHeight));
        var y = column.Top + rowHeight / 2;
        for (var i = 0; i < rows.Count; i++)
        {
            if (i == capacity - 1 && rows.Count > capacity)
            {
                s.LabelMiddle("\u2026", column.Left + 9, y, ChartSurface.LabelFont, s.Palette.TextMuted, HAlign.Center);
                break;
            }
            var point = rows[i];
            var fill = double.IsFinite(point.Value) ? s.Palette.Field.At((point.Value - minValue) / span) : s.Palette.Plot;
            s.FillCircle(column.Left + 9, y, 7.5f, fill);
            s.StrokeCircle(column.Left + 9, y, 7.5f, s.Palette.Text, 1f);
            if (point.Rank > 0)
            {
                var ink = ColorMap.Lightness(fill) > 0.62f ? new SKColor(0x16, 0x1A, 0x1E) : new SKColor(0xFF, 0xFF, 0xFF);
                s.LabelMiddle(point.Rank.ToString(CultureInfo.InvariantCulture), column.Left + 9, y, 9f, ink, HAlign.Center, true);
            }
            var valueWidth = s.Measure(point.ValueText, ChartSurface.LabelFont, true);
            s.LabelMiddle(point.ValueText, column.Right, y, ChartSurface.LabelFont, s.Palette.Text, HAlign.Right, true);
            var labelWidth = column.Width - 24 - valueWidth - 8;
            s.LabelMiddle(s.Painter.Ellipsize(point.Label, labelWidth, ChartSurface.LabelFont), column.Left + 24, y, ChartSurface.LabelFont,
                s.Palette.TextSecondary);
            y += rowHeight;
        }
    }
}
