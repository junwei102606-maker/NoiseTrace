using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>A spectrum reduced to pixel columns, ready to draw.</summary>
internal sealed class ColumnTrace
{
    private float[] _x = [];
    private float[] _min = [];
    private float[] _max = [];

    /// <summary>The line through the strongest bin of each column.</summary>
    public ColumnBars Line { get; } = new();

    /// <summary>From the weakest to the strongest bin, in columns that hold several.</summary>
    public ColumnBars Spread { get; } = new();

    /// <summary>Builds the trace. <paramref name="pixels"/> holds the x position of each value.</summary>
    public void Build(ReadOnlySpan<float> pixels, ReadOnlySpan<float> values, SKRect plot)
    {
        var capacity = MinMaxDecimator.RequiredCapacity((int)plot.Width + 2);
        if (_x.Length < capacity)
        {
            _x = new float[capacity];
            _min = new float[capacity];
            _max = new float[capacity];
        }

        var count = MinMaxDecimator.Envelope(pixels, values, _x, _min, _max);
        Line.Reset(plot.Left, plot.Right);
        Line.AddPolyline(_x.AsSpan(0, count), _max.AsSpan(0, count));
        Spread.Reset(plot.Left, plot.Right);
        for (var i = 0; i < count; i++)
        {
            if (!(_min[i] < _max[i])) continue;
            var column = (int)(_x[i] - plot.Left);
            Spread.Include(column, _min[i]);
            Spread.Include(column, _max[i]);
        }
    }
}

/// <summary>Drawing half of <see cref="SpectrumView"/>.</summary>
internal sealed class SpectrumScene : ChartScene
{
    private const int MaxLabels = 16;
    private readonly SpectrumTraces.Label[] _labels = new SpectrumTraces.Label[MaxLabels];
    private readonly TickList _frequencyTicks = new();
    private readonly TickList _levelTicks = new();

    public FrequencyAxis Axis = FrequencyAxis.Audio;
    public DbAxis Levels = new(-120, -10);
    public SKRect Plot;
    public bool HasData;
    public bool ShowPeakHold;
    public bool ShowAverage;
    public bool ShowReference;
    public string ReferenceLabel = "";
    public double BandLowHz = double.NaN;
    public double BandHighHz = double.NaN;
    public int HotBandEdge;
    public bool Paused;
    public int LabelCount;
    public bool HoverVisible;
    public float HoverX;
    public float HoverY = float.NaN;
    public float PointerY;

    public ColumnTrace Live { get; } = new();

    public ColumnTrace PeakHold { get; } = new();

    public ColumnTrace Average { get; } = new();

    public ColumnTrace Reference { get; } = new();

    public TagText Tag { get; } = new();

    public Span<SpectrumTraces.Label> Labels => _labels;

    public void Layout() => Plot = PlotRect();

    public float XOf(double hz) => Plot.Left + (float)Axis.ToUnit(hz) * Plot.Width;

    public float YOf(double db) =>
        (float)Math.Clamp(Plot.Bottom - Levels.ToUnit(db) * Plot.Height, Plot.Top - 4, Plot.Bottom + 4);

    protected override void OnDraw(SKCanvas canvas)
    {
        DrawPlotBackground(canvas, Plot);
        Axis.GetTicks(_frequencyTicks, Plot.Width / Scale);
        Levels.GetTicks(_levelTicks, Plot.Height / Scale);
        DrawGridVertical(canvas, Plot, _frequencyTicks);
        DrawGridHorizontal(canvas, Plot, _levelTicks);

        var scale = new VerticalScale(Levels.MinDb, Levels.MaxDb, Plot.Top, Plot.Bottom);
        canvas.Save();
        canvas.ClipRect(Plot);
        DrawBandFill(canvas);
        if (HasData)
        {
            DrawCurveArea(canvas, Live.Line, scale, Plot.Bottom, WithOpacity(Theme.Accent, Theme.IsDark ? 0.13f : 0.14f));
            Live.Spread.DrawLine(canvas, scale, 0, StrokePaint(WithOpacity(Theme.Accent, Theme.IsDark ? 0.28f : 0.25f), 0f, antialias: false));
        }

        if (ShowReference) DrawCurve(canvas, Reference.Line, scale, Theme.Violet, 1.25f);
        if (HasData)
        {
            if (ShowPeakHold) DrawCurve(canvas, PeakHold.Line, scale, PeakHoldColor, 1f);
            if (ShowAverage) DrawCurve(canvas, Average.Line, scale, AverageColor, 1.25f);
            DrawCurve(canvas, Live.Line, scale, Theme.Accent, 1.25f);
        }

        DrawBandEdges(canvas);
        canvas.Restore();

        Text.Draw(canvas, "dBFS", Plot.Left + Dip(6), Text.BaselineForTop(TextStyle.Caption, Plot.Top + Dip(4)),
            TextStyle.Caption, Theme.TextMuted);
        if (!HasData && !ShowReference) DrawEmptyState(canvas, Plot, ChartStrings.Get(ChartStringKeys.NoData));
        var inset = Paused
            ? DrawBadge(canvas, Plot, ChartStrings.Get(ChartStringKeys.Paused), Theme.Attention, pauseGlyph: true)
            : 0f;
        DrawLegend(canvas, inset);
        if (HasData) DrawPeakLabels(canvas);
        DrawHover(canvas);
        DrawFocusFrame(canvas, Plot);
        DrawLabelsBottom(canvas, Plot, _frequencyTicks, Theme.TextMuted);
        DrawLabelsSide(canvas, Plot, _levelTicks, Theme.TextMuted, left: true);
    }

    private SKColor PeakHoldColor => Mix(Theme.PlotBackground, Theme.TextSecondary, 0.75f);

    private SKColor AverageColor => Theme.SeriesColor(2);

    private void DrawBandFill(SKCanvas canvas)
    {
        if (double.IsNaN(BandLowHz) || double.IsNaN(BandHighHz)) return;
        var x0 = XOf(BandLowHz);
        var x1 = XOf(BandHighHz);
        FillRect(canvas, Math.Max(x0, Plot.Left), Plot.Top, Math.Min(x1, Plot.Right), Plot.Bottom,
            WithOpacity(Theme.Info, Theme.IsDark ? 0.10f : 0.12f));
    }

    private void DrawBandEdges(SKCanvas canvas)
    {
        if (double.IsNaN(BandLowHz) || double.IsNaN(BandHighHz)) return;
        DrawBandEdge(canvas, XOf(BandLowHz), HotBandEdge == 1);
        DrawBandEdge(canvas, XOf(BandHighHz), HotBandEdge == 2);
        var left = Math.Max(XOf(BandLowHz), Plot.Left);
        var right = Math.Min(XOf(BandHighHz), Plot.Right);
        var label = ChartStrings.Get(ChartStringKeys.Band);
        var width = Text.Measure(label, TextStyle.Caption);
        if (right - left < width + Dip(16)) return;
        var chip = new SKRect(left + Dip(4), Plot.Bottom - Dip(22), left + Dip(12) + width, Plot.Bottom - Dip(5));
        FillRoundRect(canvas, chip, Dip(3), WithOpacity(Theme.PlotBackground, 0.82f));
        Text.Draw(canvas, label, left + Dip(8), Text.BaselineForCenter(TextStyle.Caption, chip.MidY), TextStyle.Caption,
            Theme.Info);
    }

    private void DrawBandEdge(SKCanvas canvas, float x, bool hot)
    {
        if (x < Plot.Left - 1 || x > Plot.Right + 1) return;
        VLine(canvas, x, Plot.Top, Plot.Bottom, hot ? Theme.Info : WithOpacity(Theme.Info, 0.7f));
        var grip = new SKRect(MathF.Round(x) - Dip(2), Plot.MidY - Dip(9), MathF.Round(x) + Dip(2) + Hairline,
            Plot.MidY + Dip(9));
        FillRoundRect(canvas, grip, Dip(2), Theme.Info);
    }

    /// <summary>Names of the traces, right-aligned in the top right corner; omitted while only the live trace is shown.</summary>
    private void DrawLegend(SKCanvas canvas, float inset)
    {
        var right = Plot.Right - Dip(10) - inset;
        var y = Plot.Top + Dip(8) + Dip(10);
        if (ShowReference) right = LegendItem(canvas, right, y, ReferenceLabel, Theme.Violet);
        if (!HasData) return;
        if (ShowAverage) right = LegendItem(canvas, right, y, ChartStrings.Get(ChartStringKeys.Average), AverageColor);
        if (ShowPeakHold) right = LegendItem(canvas, right, y, ChartStrings.Get(ChartStringKeys.PeakHold), PeakHoldColor);
        if (ShowReference || ShowAverage || ShowPeakHold)
            LegendItem(canvas, right, y, ChartStrings.Get(ChartStringKeys.Live), Theme.Accent);
    }

    private float LegendItem(SKCanvas canvas, float right, float y, string label, SKColor color)
    {
        var width = MathF.Min(Text.Measure(label, TextStyle.Small), Dip(160));
        var left = right - width - Dip(18);
        if (left < Plot.Left + Dip(50)) return right;
        FillRect(canvas, left, y - MathF.Max(1, Dip(1)), left + Dip(12), y + MathF.Max(1, Dip(1)), color);
        Text.DrawEllipsized(canvas, label, left + Dip(18), Text.BaselineForCenter(TextStyle.Small, y), TextStyle.Small,
            Theme.TextSecondary, width + 1);
        return left - Dip(14);
    }

    private void DrawPeakLabels(SKCanvas canvas)
    {
        var count = Math.Min(LabelCount, MaxLabels);
        if (count == 0) return;
        Span<LabelBox> boxes = stackalloc LabelBox[MaxLabels];
        boxes = boxes[..count];
        var height = Text.LineHeight(TextStyle.Small);
        var gap = Dip(6);
        for (var i = 0; i < count; i++)
        {
            ref readonly var label = ref _labels[i];
            boxes[i] = new LabelBox
            {
                AnchorX = XOf(label.Peak.Hz),
                AnchorY = YOf(label.Peak.LevelDb),
                Width = Text.Measure(label.HertzText, TextStyle.SmallStrong, true) + gap +
                        Text.Measure(label.LevelText, TextStyle.Small, true),
                Height = height,
                Priority = label.Score,
            };
        }

        LabelLayout.Place(boxes, Plot.Left + Dip(4), Plot.Top + Dip(22), Plot.Right - Dip(4), Plot.Bottom - Dip(4),
            Dip(9), Dip(3), allowBelow: false);
        for (var i = 0; i < count; i++)
        {
            ref var box = ref boxes[i];
            if (!box.Visible) continue;
            ref readonly var label = ref _labels[i];
            FillCircle(canvas, box.AnchorX, box.AnchorY, 2.5f * Scale, Theme.PlotBackground);
            StrokeCircle(canvas, box.AnchorX, box.AnchorY, 3f * Scale, Theme.TextPrimary, LineWidth(1.25f));
            var rect = new SKRect(box.X - Dip(3), box.Y - Dip(1), box.X + box.Width + Dip(3), box.Y + box.Height + Dip(1));
            FillRoundRect(canvas, rect, Dip(3), WithOpacity(Theme.PlotBackground, 0.78f));
            var baseline = Text.BaselineForTop(TextStyle.Small, box.Y);
            var pen = box.X + Text.Draw(canvas, label.HertzText, box.X, baseline, TextStyle.SmallStrong,
                Theme.TextPrimary, tabular: true) + gap;
            Text.Draw(canvas, label.LevelText, pen, baseline, TextStyle.Small, Theme.TextSecondary, tabular: true);
        }
    }

    private void DrawHover(SKCanvas canvas)
    {
        if (!HoverVisible) return;
        VLine(canvas, HoverX, Plot.Top, Plot.Bottom, WithOpacity(Theme.TextSecondary, 0.6f));
        if (!float.IsNaN(HoverY))
        {
            HLine(canvas, Plot.Left, Plot.Right, HoverY, WithOpacity(Theme.TextSecondary, 0.28f));
            if (HoverY >= Plot.Top && HoverY <= Plot.Bottom)
            {
                FillCircle(canvas, HoverX + Hairline / 2, HoverY + Hairline / 2, 3.5f * Scale, Theme.PlotBackground);
                FillCircle(canvas, HoverX + Hairline / 2, HoverY + Hairline / 2, 2.5f * Scale, Theme.Accent);
            }
        }

        DrawTag(canvas, Plot, HoverX, PointerY, Tag);
    }
}
