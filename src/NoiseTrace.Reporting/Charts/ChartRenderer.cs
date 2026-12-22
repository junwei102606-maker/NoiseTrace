using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>Size and look of a rendered chart image.</summary>
public sealed record ChartRenderOptions
{
    /// <summary>Image width in pixels (64..8192).</summary>
    public int Width { get; init; } = 1700;

    /// <summary>Image height in pixels (64..8192).</summary>
    public int Height { get; init; } = 950;

    public ChartTheme Theme { get; init; } = ChartTheme.Light;

    /// <summary>
    /// Device pixels per layout unit. 0 = automatic: the chart is laid out as if it were about 680 x 380 units and
    /// scaled to the requested pixel size, so text keeps the same proportion at any resolution.
    /// </summary>
    public double Scale { get; init; }
}

/// <summary>
/// Renders chart specifications with SkiaSharp. Stateless and thread-safe: every call creates its own surface,
/// paints and fonts and releases them before returning. CPU raster only, no GPU and no window needed.
/// </summary>
public static class ChartRenderer
{
    /// <summary>Layout size a chart is designed for (see <see cref="ChartRenderOptions.Scale"/>).</summary>
    public const double ReferenceWidth = 680;
    public const double ReferenceHeight = 380;

    public const int MinimumSize = 64;
    public const int MaximumSize = 8192;

    /// <summary>Renders a chart to PNG bytes.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The requested size is outside 64..8192 pixels.</exception>
    /// <exception cref="InvalidOperationException">The image could not be allocated or encoded.</exception>
    public static byte[] RenderPng(ChartSpec spec, ChartRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        options ??= new ChartRenderOptions();
        if (options.Width is < MinimumSize or > MaximumSize)
            throw new ArgumentOutOfRangeException(nameof(options), options.Width, $"Chart width must be {MinimumSize}..{MaximumSize} pixels.");
        if (options.Height is < MinimumSize or > MaximumSize)
            throw new ArgumentOutOfRangeException(nameof(options), options.Height, $"Chart height must be {MinimumSize}..{MaximumSize} pixels.");

        var scale = options.Scale > 0
            ? Math.Clamp(options.Scale, 0.25, 16)
            : Math.Clamp(Math.Sqrt(options.Width * (double)options.Height / (ReferenceWidth * ReferenceHeight)), 0.5, 8);

        var info = new SKImageInfo(options.Width, options.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info)
            ?? throw new InvalidOperationException($"Could not allocate a {options.Width} x {options.Height} pixel chart surface.");
        var canvas = surface.Canvas;
        canvas.Scale((float)scale);
        Draw(canvas, spec, (float)(options.Width / scale), (float)(options.Height / scale), options.Theme, (float)scale);
        canvas.Flush();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("The chart image could not be encoded as PNG.");
        return data.ToArray();
    }

    /// <summary>
    /// Draws a chart onto an existing canvas, into the rectangle (0, 0, width, height) of the canvas' current
    /// coordinate system. <paramref name="deviceScale"/> tells how many device pixels one unit covers, so bitmaps
    /// (spectrogram, map field) are generated at the right resolution.
    /// </summary>
    public static void Draw(SKCanvas canvas, ChartSpec spec, float width, float height, ChartTheme theme = ChartTheme.Light, float deviceScale = 1f)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(spec);
        if (!(width > 0) || !(height > 0)) return;

        using var surface = new ChartSurface(canvas, width, height, Math.Max(0.1f, deviceScale), ChartPalette.For(theme));
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, width, height));
        switch (spec)
        {
            case SpectrogramChartSpec spectrogram:
                SpectrogramChart.Draw(surface, spectrogram);
                break;
            case TimelineChartSpec timeline:
                TimelineChart.Draw(surface, timeline);
                break;
            case SpectrumBarsChartSpec bars:
                SpectrumBarsChart.Draw(surface, bars);
                break;
            case ToneTracksChartSpec tones:
                ToneTracksChart.Draw(surface, tones);
                break;
            case AssociationChartSpec association:
                AssociationChart.Draw(surface, association);
                break;
            case AcousticMapChartSpec map:
                AcousticMapChart.Draw(surface, map);
                break;
            default:
                throw new NotSupportedException($"Unknown chart specification type '{spec.GetType().Name}'.");
        }
        canvas.Restore();
    }
}
