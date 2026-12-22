using Avalonia;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// A tiny line without axes for read-out tiles. Missing readings are gaps; a dot marks the newest value. The vertical
/// range adapts to the data but never shows less than <see cref="MinimumSpan"/>, so sensor noise does not look dramatic.
/// </summary>
public sealed class Sparkline : ChartControl
{
    /// <summary>Defines the <see cref="Source"/> property.</summary>
    public static readonly StyledProperty<ITimeSeriesSource?> SourceProperty =
        AvaloniaProperty.Register<Sparkline, ITimeSeriesSource?>(nameof(Source));

    /// <summary>Defines the <see cref="WindowSeconds"/> property.</summary>
    public static readonly StyledProperty<double> WindowSecondsProperty =
        AvaloniaProperty.Register<Sparkline, double>(nameof(WindowSeconds), 60.0);

    /// <summary>Defines the <see cref="MinimumSpan"/> property.</summary>
    public static readonly StyledProperty<double> MinimumSpanProperty =
        AvaloniaProperty.Register<Sparkline, double>(nameof(MinimumSpan), 1.0);

    /// <summary>Defines the <see cref="ColorIndex"/> property.</summary>
    public static readonly StyledProperty<int> ColorIndexProperty =
        AvaloniaProperty.Register<Sparkline, int>(nameof(ColorIndex));

    private readonly SparklineScene _scene = new();

    static Sparkline() =>
        AffectsRender<Sparkline>(WindowSecondsProperty, MinimumSpanProperty, ColorIndexProperty);

    /// <summary>The series to show.</summary>
    public ITimeSeriesSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Time span, ending at the newest sample (default 60); NaN = everything.</summary>
    public double WindowSeconds
    {
        get => GetValue(WindowSecondsProperty);
        set => SetValue(WindowSecondsProperty, value);
    }

    /// <summary>Smallest value range shown, in the unit of the series (default 1).</summary>
    public double MinimumSpan
    {
        get => GetValue(MinimumSpanProperty);
        set => SetValue(MinimumSpanProperty, value);
    }

    /// <summary>Index into the series palette (default 0, the accent colour).</summary>
    public int ColorIndex
    {
        get => GetValue(ColorIndexProperty);
        set => SetValue(ColorIndexProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => Source is { IsLive: true };

    private protected override long DataVersion => Source?.Version ?? 0;

    internal SparklineScene Scene => _scene;

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) OnSourceChanged();
    }

    private protected override void UpdateScene(bool pullData)
    {
        if (!pullData) return;
        var scene = _scene;
        scene.ColorIndex = ColorIndex;
        var inset = 3 * scene.Scale;
        var data = Source is { } source ? source.Read() : default;
        if (data.Count == 0)
        {
            scene.Trace.Build(default, new TimeAxis(0, 1), 0, 1);
            scene.LastValue = float.NaN;
            return;
        }

        var end = data.Times[^1];
        var start = double.IsFinite(WindowSeconds) ? end - Math.Max(0.1, WindowSeconds) : data.Times[0];
        scene.Trace.Build(data, new TimeAxis(start, end), inset, Math.Max(inset + 1, scene.Width - inset));
        scene.LastValue = data.Values[^1];
        double min = scene.Trace.Min, max = scene.Trace.Max;
        var span = Math.Max(max - min, Math.Max(MinimumSpan, 1e-6));
        var middle = (min + max) / 2;
        scene.Min = middle - span / 2;
        scene.Max = middle + span / 2;
    }
}

/// <summary>Drawing half of <see cref="Sparkline"/>.</summary>
internal sealed class SparklineScene : ChartScene
{
    public SeriesTrace Trace { get; } = new();

    public double Min;
    public double Max = 1;
    public float LastValue = float.NaN;
    public int ColorIndex;

    protected override void OnDraw(SKCanvas canvas)
    {
        if (Trace.Count == 0 || double.IsNaN(Min)) return;
        var inset = 3 * Scale;
        var scale = new VerticalScale(Min, Max, inset, Height - inset);
        var color = Theme.SeriesColor(ColorIndex);
        DrawCurveArea(canvas, Trace.Bars, scale, Height, WithOpacity(color, 0.12f));
        DrawCurve(canvas, Trace.Bars, scale, color, 1.25f);
        if (float.IsFinite(LastValue)) FillCircle(canvas, Width - inset, scale.ToPixel(LastValue), 2f * Scale, color);
    }
}
