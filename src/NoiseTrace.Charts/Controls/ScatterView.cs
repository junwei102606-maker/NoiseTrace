using Avalonia;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>A straight line through a scatter plot: y = <paramref name="Intercept"/> + <paramref name="Slope"/> * x.</summary>
/// <param name="Slope">Change of y per unit of x.</param>
/// <param name="Intercept">Value of y at x = 0.</param>
public readonly record struct TrendLine(double Slope, double Intercept)
{
    /// <summary>Least-squares line through all pairs in which both values are finite; null with fewer than three pairs or no spread in x.</summary>
    public static TrendLine? Fit(ReadOnlySpan<float> x, ReadOnlySpan<float> y)
    {
        double n = 0, meanX = 0, meanY = 0, sxx = 0, sxy = 0;
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            if (!float.IsFinite(x[i]) || !float.IsFinite(y[i])) continue;
            n++;
            var dx = x[i] - meanX;
            meanX += dx / n;
            meanY += (y[i] - meanY) / n;
            sxx += dx * (x[i] - meanX);
            sxy += dx * (y[i] - meanY);
        }

        if (n < 3 || !(sxx > 1e-12 * Math.Max(1, meanX * meanX))) return null;
        var slope = sxy / sxx;
        return new TrendLine(slope, meanY - slope * meanX);
    }
}

/// <summary>
/// Scatter plot of paired values, for example a sound feature against a sensor. The trend line is either supplied
/// (<see cref="Trend"/>, for instance from a robust fit) or a least-squares fit; it is drawn only over the range of the
/// data. A line alone says nothing about significance: turn it off with <see cref="ShowTrend"/> when the analysis found
/// no relationship.
/// </summary>
public sealed class ScatterView : InteractiveChart
{
    /// <summary>Defines the <see cref="X"/> property.</summary>
    public static readonly StyledProperty<float[]?> XProperty = AvaloniaProperty.Register<ScatterView, float[]?>(nameof(X));

    /// <summary>Defines the <see cref="Y"/> property.</summary>
    public static readonly StyledProperty<float[]?> YProperty = AvaloniaProperty.Register<ScatterView, float[]?>(nameof(Y));

    /// <summary>Defines the <see cref="XTitle"/> property.</summary>
    public static readonly StyledProperty<string?> XTitleProperty = AvaloniaProperty.Register<ScatterView, string?>(nameof(XTitle));

    /// <summary>Defines the <see cref="YTitle"/> property.</summary>
    public static readonly StyledProperty<string?> YTitleProperty = AvaloniaProperty.Register<ScatterView, string?>(nameof(YTitle));

    /// <summary>Defines the <see cref="ShowTrend"/> property.</summary>
    public static readonly StyledProperty<bool> ShowTrendProperty = AvaloniaProperty.Register<ScatterView, bool>(nameof(ShowTrend), true);

    /// <summary>Defines the <see cref="Trend"/> property.</summary>
    public static readonly StyledProperty<TrendLine?> TrendProperty = AvaloniaProperty.Register<ScatterView, TrendLine?>(nameof(Trend));

    private readonly ScatterScene _scene = new();

    static ScatterView() => AffectsRender<ScatterView>(XProperty, YProperty, XTitleProperty, YTitleProperty, ShowTrendProperty, TrendProperty);

    /// <summary>Horizontal values. Pairs with a NaN on either side are left out. Assign a new array to change the data.</summary>
    public float[]? X
    {
        get => GetValue(XProperty);
        set => SetValue(XProperty, value);
    }

    /// <summary>Vertical values, one per value of <see cref="X"/>.</summary>
    public float[]? Y
    {
        get => GetValue(YProperty);
        set => SetValue(YProperty, value);
    }

    /// <summary>Caption of the horizontal axis including the unit (already localised), e.g. "GPU power (W)".</summary>
    public string? XTitle
    {
        get => GetValue(XTitleProperty);
        set => SetValue(XTitleProperty, value);
    }

    /// <summary>Caption of the vertical axis including the unit (already localised).</summary>
    public string? YTitle
    {
        get => GetValue(YTitleProperty);
        set => SetValue(YTitleProperty, value);
    }

    /// <summary>Draws the trend line (default true).</summary>
    public bool ShowTrend
    {
        get => GetValue(ShowTrendProperty);
        set => SetValue(ShowTrendProperty, value);
    }

    /// <summary>The line to draw; null (default) = least-squares fit of the points.</summary>
    public TrendLine? Trend
    {
        get => GetValue(TrendProperty);
        set => SetValue(TrendProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => false;

    private protected override long DataVersion => 0;

    internal ScatterScene Scene => _scene;

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        scene.Layout();
        scene.XTitle = XTitle ?? "";
        scene.YTitle = YTitle ?? "";
        scene.SetPoints(X ?? [], Y ?? []);
        scene.Trend = ShowTrend ? Trend ?? scene.Fitted : null;
        scene.HoverIndex = -1;
        scene.Tag.Clear();
        if (!IsHovering || !scene.Plot.Contains(PointerPixel)) return;
        var nearest = scene.NearestPoint(PointerPixel, 14 * scene.Scale);
        if (nearest < 0) return;
        scene.HoverIndex = nearest;
        AddLine(scene.Tag, scene.XTitle, scene.X[nearest], first: true);
        AddLine(scene.Tag, scene.YTitle, scene.Y[nearest], first: false);
    }

    private static void AddLine(TagText tag, string title, float value, bool first)
    {
        if (!first) tag.NewLine();
        if (title.Length > 0)
        {
            tag.Add(title, TextTone.Secondary);
            tag.Add("  ");
        }

        if (ChartFormat.TryNumber(value, Math.Abs(value) >= 1000 ? 0 : 2, tag.Reserve(), out var n, trimZeros: true))
            tag.Commit(n, TextTone.Primary, tabular: true);
    }
}

/// <summary>Drawing half of <see cref="ScatterView"/>.</summary>
internal sealed class ScatterScene : ChartScene
{
    private readonly TickList _xTicks = new();
    private readonly TickList _yTicks = new();
    private SKPoint[] _pixels = [];
    private SKPaint? _points;
    private float[]? _sourceX;
    private float[]? _sourceY;
    private SKRect _pixelPlot;
    private ValueAxis _xAxis = new(0, 1);
    private ValueAxis _yAxis = new(0, 1);
    private double _minX;
    private double _maxX;
    private string _countText = "";
    private int _countVersion = -1;

    public SKRect Plot;
    public string XTitle = "";
    public string YTitle = "";
    public TrendLine? Trend;
    public int HoverIndex = -1;

    public float[] X { get; private set; } = [];

    public float[] Y { get; private set; } = [];

    public TrendLine? Fitted { get; private set; }

    public TagText Tag { get; } = new();

    public void Layout() => Plot = PlotRect(leftDip: 52, topDip: 24, bottomDip: 40);

    public void SetPoints(float[] x, float[] y)
    {
        if (!ReferenceEquals(x, _sourceX) || !ReferenceEquals(y, _sourceY))
        {
            (_sourceX, _sourceY) = (x, y);
            var n = Math.Min(x.Length, y.Length);
            var count = 0;
            for (var i = 0; i < n; i++)
                if (float.IsFinite(x[i]) && float.IsFinite(y[i])) count++;
            X = new float[count];
            Y = new float[count];
            _pixels = new SKPoint[count];
            for (int i = 0, k = 0; i < n; i++)
                if (float.IsFinite(x[i]) && float.IsFinite(y[i])) (X[k], Y[k++]) = (x[i], y[i]);
            Fitted = TrendLine.Fit(X, Y);
            if (count > 0)
            {
                (_minX, _maxX) = (X.Min(), X.Max());
                _xAxis = AxisFor(_minX, _maxX);
                _yAxis = AxisFor(Y.Min(), Y.Max());
            }

            _pixelPlot = SKRect.Empty;
            _countVersion = -1;
        }

        if (_pixelPlot != Plot)
        {
            _pixelPlot = Plot;
            for (var i = 0; i < X.Length; i++) _pixels[i] = new SKPoint(XOf(X[i]), YOf(Y[i]));
        }

        if (_countVersion == ChartStrings.Version) return;
        _countVersion = ChartStrings.Version;
        _countText = ChartStrings.Format(ChartStringKeys.Points, X.Length);
    }

    public int NearestPoint(SKPoint pointer, float reach)
    {
        var best = -1;
        var bestDistance = reach * reach;
        for (var i = 0; i < _pixels.Length; i++)
        {
            var dx = _pixels[i].X - pointer.X;
            var dy = _pixels[i].Y - pointer.Y;
            var d = dx * dx + dy * dy;
            if (d >= bestDistance) continue;
            bestDistance = d;
            best = i;
        }

        return best;
    }

    public override void ReleaseResources()
    {
        _points?.Dispose();
        _points = null;
        base.ReleaseResources();
    }

    protected override void OnDraw(SKCanvas canvas)
    {
        DrawPlotBackground(canvas, Plot);
        var captionBaseline = Text.BaselineForTop(TextStyle.Caption, Dip(4));
        Text.DrawEllipsized(canvas, YTitle, Plot.Left, captionBaseline, TextStyle.Caption, Theme.TextSecondary, Plot.Width * 0.7f);
        var xTitleWidth = Text.Measure(XTitle, TextStyle.Caption);
        Text.DrawEllipsized(canvas, XTitle, MathF.Max(Plot.Left, Plot.MidX - xTitleWidth / 2),
            Text.BaselineForTop(TextStyle.Caption, Plot.Bottom + Dip(21)), TextStyle.Caption, Theme.TextSecondary, Plot.Width);
        if (X.Length == 0)
        {
            DrawEmptyState(canvas, Plot, ChartStrings.Get(ChartStringKeys.NoData));
            return;
        }

        _xAxis.GetTicks(_xTicks, Plot.Width / Scale, 64);
        _yAxis.GetTicks(_yTicks, Plot.Height / Scale, 34);
        DrawGridVertical(canvas, Plot, _xTicks);
        DrawGridHorizontal(canvas, Plot, _yTicks);
        canvas.Save();
        canvas.ClipRect(Plot);
        var paint = _points ??= new SKPaint { Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, IsAntialias = true };
        paint.StrokeWidth = 5 * Scale;
        // Many points: let density show through.
        paint.Color = WithOpacity(Theme.Accent, X.Length < 200 ? 0.8f : X.Length < 2000 ? 0.5f : 0.3f);
        canvas.DrawPoints(SKPointMode.Points, _pixels, paint);
        if (Trend is { } trend)
            canvas.DrawLine(XOf(_minX), YOf(trend.Intercept + trend.Slope * _minX), XOf(_maxX),
                YOf(trend.Intercept + trend.Slope * _maxX), StrokePaint(Theme.SeriesColor(2), LineWidth(1.75f)));
        canvas.Restore();

        var right = Plot.Right;
        right -= Text.Draw(canvas, _countText, right, captionBaseline, TextStyle.Caption, Theme.TextMuted, TextAlign.Right) + Dip(16);
        if (Trend is not null)
        {
            var label = ChartStrings.Get(ChartStringKeys.Trend);
            var width = Text.Draw(canvas, label, right, captionBaseline, TextStyle.Caption, Theme.TextSecondary, TextAlign.Right);
            FillRect(canvas, right - width - Dip(18), captionBaseline - Dip(5), right - width - Dip(6), captionBaseline - Dip(3), Theme.SeriesColor(2));
        }

        if (HoverIndex >= 0)
        {
            var p = _pixels[HoverIndex];
            StrokeCircle(canvas, p.X, p.Y, 5 * Scale, Theme.TextPrimary, LineWidth(1.5f));
            DrawTag(canvas, Plot, p.X, p.Y, Tag);
        }

        DrawFocusFrame(canvas, Plot);
        DrawLabelsBottom(canvas, Plot, _xTicks, Theme.TextMuted);
        DrawLabelsSide(canvas, Plot, _yTicks, Theme.TextMuted, left: true);
    }

    private static ValueAxis AxisFor(double min, double max)
    {
        var pad = Math.Max((max - min) * 0.04, Math.Abs(max) * 1e-6);
        var (lo, hi) = NiceScale.Expand(min - pad, max + pad, 8);
        return new ValueAxis(min >= 0 && lo < 0 ? 0 : lo, hi);
    }

    private float XOf(double value) => Plot.Left + (float)_xAxis.ToUnit(value) * Plot.Width;

    private float YOf(double value) => Plot.Bottom - (float)_yAxis.ToUnit(value) * Plot.Height;
}
