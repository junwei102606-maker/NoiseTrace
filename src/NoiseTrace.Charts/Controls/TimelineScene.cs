using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>Drawing half of <see cref="TimelineView"/>.</summary>
internal sealed class TimelineScene : ChartScene
{
    private const float GapDip = 6;
    private const float SegmentLaneDip = 20;
    private const float MarkerLaneDip = 22;
    private const float HeaderDip = 20;

    private readonly TickList _timeTicks = new();
    private readonly TickList _valueTicks = new();
    private readonly TagText _legendText = new();
    private readonly Dictionary<int, string> _moreTexts = new();
    private int _moreVersion = -1;
    private ChartSegment[] _segments = [];
    private int _segmentCount;

    /// <summary>The area of all tracks, including the gaps between them.</summary>
    public SKRect Plot;

    public SKRect SegmentLane;
    public SKRect MarkerLane;
    public TimeAxis Time = new(0, 1);
    public TimeLabelMode TimeLabels;
    public double ClockOrigin;
    public double Cursor = double.NaN;
    public double Playback = double.NaN;
    public TimeRange? Selection;
    public bool Selecting;
    public bool HasData;
    public bool Paused;

    public MarkerSet Markers { get; } = new();

    public TrackState[] Tracks { get; private set; } = [];

    /// <summary>Height in DIPs of everything except the tracks themselves.</summary>
    public static double FixedHeight(int tracks, bool segments, bool markers) =>
        8 + 22 + Math.Max(0, tracks - 1) * GapDip + (segments ? SegmentLaneDip : 0) + (markers ? MarkerLaneDip : 0);

    public void SetTracks(IReadOnlyList<TimelineTrack>? tracks)
    {
        Tracks = new TrackState[tracks?.Count ?? 0];
        for (var i = 0; i < Tracks.Length; i++) Tracks[i] = new TrackState(tracks![i]);
    }

    public void CopySegments(IReadOnlyList<ChartSegment>? segments)
    {
        var count = segments?.Count ?? 0;
        if (_segments.Length < count) _segments = new ChartSegment[count];
        for (var i = 0; i < count; i++) _segments[i] = segments![i];
        _segmentCount = count;
    }

    public void Layout(bool segments, bool markers)
    {
        var area = PlotRect();
        var top = area.Top;
        SegmentLane = new SKRect(area.Left, top, area.Right, segments ? top + Dip(SegmentLaneDip - 3) : top);
        if (segments) top += Dip(SegmentLaneDip);
        MarkerLane = new SKRect(area.Left, top, area.Right, markers ? top + Dip(MarkerLaneDip) : top);
        if (markers) top += Dip(MarkerLaneDip);
        Plot = new SKRect(area.Left, top, area.Right, MathF.Max(top + 1, area.Bottom));

        var weights = 0.0;
        foreach (var track in Tracks) weights += Math.Max(0.1, track.Definition.Weight);
        var gap = Dip(GapDip);
        var available = Math.Max(0, Plot.Height - gap * Math.Max(0, Tracks.Length - 1));
        var y = (double)Plot.Top;
        foreach (var track in Tracks)
        {
            var height = available * Math.Max(0.1, track.Definition.Weight) / weights;
            track.Bounds = new SKRect(Plot.Left, MathF.Round((float)y), Plot.Right, MathF.Round((float)(y + height)));
            var header = track.Bounds.Height >= Dip(36) ? Dip(HeaderDip) : Dip(3);
            track.Values = new SKRect(Plot.Left, track.Bounds.Top + header, Plot.Right, track.Bounds.Bottom - Dip(3));
            y += height + gap;
        }
    }

    /// <summary>Reads and reduces the visible part of every series (UI thread).</summary>
    public void Update(bool steady)
    {
        foreach (var track in Tracks)
        {
            float min = float.NaN, max = float.NaN;
            foreach (var series in track.Series)
            {
                var version = series.Definition.Source.Version;
                if (version != series.Version || series.Time != Time || series.Left != Plot.Left || series.Right != Plot.Right)
                {
                    series.Version = version;
                    series.Time = Time;
                    series.Left = Plot.Left;
                    series.Right = Plot.Right;
                    series.Trace.Build(series.Definition.Source.Read(), Time, Plot.Left, Plot.Right);
                }

                min = LevelMath.Min(min, series.Trace.Min);
                max = LevelMath.Max(max, series.Trace.Max);
                series.Value = ValueAt(series.Definition.Source.Read());
            }

            track.ResolveAxis(min, max, steady, Time.End);
        }
    }

    protected override void OnDraw(SKCanvas canvas)
    {
        Time.GetTicks(_timeTicks, Plot.Width / Scale, TimeLabels, clockOriginSecondsOfDay: ClockOrigin);
        foreach (var track in Tracks) DrawPlotBackground(canvas, track.Bounds);
        if (Tracks.Length == 0) DrawPlotBackground(canvas, Plot);
        DrawSegments(canvas);
        foreach (var track in Tracks) DrawTrack(canvas, track);
        if (!HasData) DrawEmptyState(canvas, Plot, ChartStrings.Get(ChartStringKeys.NoData));
        DrawSelection(canvas);
        DrawMarkers(canvas, new SKRect(Plot.Left, MarkerLane.Top, Plot.Right, Plot.Bottom), Markers, Time, onImage: false,
            labelTop: MarkerLane.Top + Dip(1));
        DrawPositionLine(canvas, Playback, Theme.Accent, Hairline * 2);
        foreach (var track in Tracks) DrawHeader(canvas, track);
        if (Paused) DrawBadge(canvas, Plot, ChartStrings.Get(ChartStringKeys.Paused), Theme.Attention, pauseGlyph: true);
        DrawFocusFrame(canvas, Plot);
        DrawLabelsBottom(canvas, Plot, _timeTicks, Theme.TextMuted);
        DrawCursor(canvas);
    }

    private float XOf(double time) => Plot.Left + (float)Time.ToUnit(time) * Plot.Width;

    private float ValueAt(TimeSeriesData data)
    {
        if (data.Count == 0) return float.NaN;
        // Without a cursor the legend shows the newest visible value.
        var index = SeriesTrace.NearestIndex(data, double.IsNaN(Cursor) ? Math.Min(Time.End, data.Times[^1]) : Cursor);
        return index < 0 ? float.NaN : data.Values[index];
    }

    private void DrawTrack(SKCanvas canvas, TrackState track)
    {
        DrawGridVertical(canvas, track.Bounds, _timeTicks);
        var axis = track.Axis;
        axis.GetTicks(_valueTicks, track.Values.Height / Scale, 22);
        DrawGridHorizontal(canvas, track.Values, _valueTicks);
        DrawLabelsSide(canvas, track.Values, _valueTicks, Theme.TextMuted, left: true);

        canvas.Save();
        canvas.ClipRect(track.Bounds);
        var scale = new VerticalScale(axis.Min, axis.Max, track.Values.Top, track.Values.Bottom);
        for (var i = 0; i < track.Series.Length; i++)
        {
            var series = track.Series[i];
            if (!series.Definition.Fill) continue;
            DrawCurveArea(canvas, series.Trace.Bars, scale, track.Values.Bottom, WithOpacity(ColorOf(series, i), 0.14f));
        }

        for (var i = track.Series.Length - 1; i >= 0; i--) // first series on top
        {
            var series = track.Series[i];
            DrawCurve(canvas, series.Trace.Bars, scale, ColorOf(series, i), 1.25f);
            if (!double.IsNaN(Cursor) && float.IsFinite(series.Value))
            {
                FillCircle(canvas, XOf(Cursor), scale.ToPixel(series.Value), 3.5f * Scale, Theme.PlotBackground);
                FillCircle(canvas, XOf(Cursor), scale.ToPixel(series.Value), 2.5f * Scale, ColorOf(series, i));
            }
        }

        canvas.Restore();
    }

    private SKColor ColorOf(SeriesState series, int index) => Theme.SeriesColor(series.Definition.ColorIndex ?? index);

    /// <summary>Title and compact legend: swatch, name and the value at the cursor (or the newest one).</summary>
    private void DrawHeader(SKCanvas canvas, TrackState track)
    {
        if (track.Values.Top - track.Bounds.Top < Dip(HeaderDip) - 1) return;
        var centre = track.Bounds.Top + Dip(HeaderDip) / 2;
        var baseline = Text.BaselineForCenter(TextStyle.Small, centre);
        var right = track.Bounds.Right - Dip(8);
        var x = track.Bounds.Left + Dip(8);
        HeaderBackground(canvas, x, MathF.Min(Text.Measure(track.Definition.Title, TextStyle.SmallStrong), Dip(220)), centre);
        x += Text.DrawEllipsized(canvas, track.Definition.Title, x, baseline, TextStyle.SmallStrong, Theme.TextPrimary,
            MathF.Max(0, MathF.Min(right - x, Dip(220)))) + Dip(12);
        for (var i = 0; i < track.Series.Length; i++)
        {
            var series = track.Series[i];
            _legendText.Clear();
            if (series.Definition.Name.Length > 0)
            {
                _legendText.Add(series.Definition.Name, TextTone.Secondary);
                _legendText.Add("  ");
            }

            if (ChartFormat.TryNumber(series.Value, series.Definition.Decimals, _legendText.Reserve(), out var n))
                _legendText.Commit(n, float.IsFinite(series.Value) ? TextTone.Primary : TextTone.Muted, tabular: true);
            if (float.IsFinite(series.Value) && track.Definition.Unit.Length > 0)
            {
                _legendText.Add(" ");
                _legendText.Add(track.Definition.Unit, TextTone.Secondary);
            }

            var width = Dip(14);
            for (var s = 0; s < _legendText.SegmentCount; s++)
                width += Text.Measure(_legendText.TextOf(s), TextStyle.Small, _legendText[s].Tabular);

            var remaining = track.Series.Length - i;
            var more = remaining > 1 ? Dip(60) : 0;
            if (x + width + more > right && (remaining > 1 || x + width > right))
            {
                var text = MoreText(remaining);
                if (x + Text.Measure(text, TextStyle.Small) <= right)
                    Text.Draw(canvas, text, x, baseline, TextStyle.Small, Theme.TextMuted);
                return;
            }

            HeaderBackground(canvas, x, width, centre);
            FillRect(canvas, x, centre - MathF.Max(1, Dip(1)), x + Dip(9), centre + MathF.Max(1, Dip(1)), ColorOf(series, i));
            var pen = x + Dip(14);
            for (var s = 0; s < _legendText.SegmentCount; s++)
                pen += Text.Draw(canvas, _legendText.TextOf(s), pen, baseline, TextStyle.Small, ToneColor(_legendText[s].Tone),
                    tabular: _legendText[s].Tabular);
            x += width + Dip(14);
        }
    }

    /// <summary>Keeps header text readable where a marker line passes behind it.</summary>
    private void HeaderBackground(SKCanvas canvas, float x, float width, float centre) =>
        FillRoundRect(canvas, new SKRect(x - Dip(3), centre - Dip(8), x + width + Dip(3), centre + Dip(8)), Dip(3),
            WithOpacity(Theme.PlotBackground, 0.8f));

    /// <summary>"+3 more", formatted once per count and language.</summary>
    private string MoreText(int count)
    {
        if (_moreVersion != ChartStrings.Version)
        {
            _moreTexts.Clear();
            _moreVersion = ChartStrings.Version;
        }

        if (!_moreTexts.TryGetValue(count, out var text))
            _moreTexts.Add(count, text = ChartStrings.Format(ChartStringKeys.More, count));
        return text;
    }

    private void DrawSegments(SKCanvas canvas)
    {
        for (var i = 0; i < _segmentCount; i++)
        {
            var segment = _segments[i];
            var x0 = MathF.Round(MathF.Max(Plot.Left, XOf(segment.Start)));
            var x1 = MathF.Round(MathF.Min(Plot.Right, XOf(segment.End)));
            if (x1 <= x0) continue;
            var color = Theme.SeriesColor(segment.Group);
            foreach (var track in Tracks)
                FillRect(canvas, x0, track.Bounds.Top, x1, track.Bounds.Bottom, WithOpacity(color, Theme.IsDark ? 0.07f : 0.09f));
            if (SegmentLane.Height < 2) continue;
            var lane = new SKRect(x0, SegmentLane.Top, MathF.Max(x0 + 1, x1 - Hairline), SegmentLane.Bottom);
            FillRect(canvas, lane.Left, lane.Top, lane.Right, lane.Bottom, WithOpacity(color, 0.2f));
            FillRect(canvas, lane.Left, lane.Top, lane.Left + Dip(2), lane.Bottom, color);
            if (lane.Width > Dip(24))
                Text.DrawEllipsized(canvas, segment.Label, lane.Left + Dip(7), Text.BaselineForCenter(TextStyle.Small, lane.MidY),
                    TextStyle.Small, Theme.TextPrimary, lane.Width - Dip(11));
        }
    }

    private void DrawSelection(SKCanvas canvas)
    {
        if (Selection is not { } range || range.End < Time.Start || range.Start > Time.End) return;
        var x0 = MathF.Round(MathF.Max(Plot.Left, XOf(range.Start)));
        var x1 = MathF.Round(MathF.Min(Plot.Right, XOf(range.End)));
        FillRect(canvas, x0, Plot.Top, x1, Plot.Bottom, WithOpacity(Theme.Accent, 0.12f));
        if (range.Start >= Time.Start) VLine(canvas, x0, Plot.Top, Plot.Bottom, Theme.Accent);
        if (range.End <= Time.End) VLine(canvas, x1 - Hairline, Plot.Top, Plot.Bottom, Theme.Accent);
        Span<char> text = stackalloc char[32];
        if (!ChartFormat.TrySeconds(range.Duration, text, out var n, range.Duration < 10 ? 2 : 1, trimZeros: false)) return;
        DrawChip(canvas, text[..n], (x0 + x1) / 2, Plot.Bottom - Dip(24), x1 - x0);
    }

    private void DrawCursor(SKCanvas canvas)
    {
        if (double.IsNaN(Cursor)) return;
        DrawPositionLine(canvas, Cursor, WithOpacity(Theme.TextSecondary, 0.6f), Hairline);
        Span<char> text = stackalloc char[32];
        var decimals = Time.Duration < 5 ? 3 : Time.Duration < 120 ? 1 : 0;
        var ok = TimeLabels switch
        {
            TimeLabelMode.Clock => ChartFormat.TryClock(ClockOrigin + Cursor, text, out var n, decimals) ? n : 0,
            TimeLabelMode.RelativeToEnd => ChartFormat.TrySeconds(Cursor - Time.End, text, out var n, Math.Max(1, decimals), false) ? n : 0,
            _ => ChartFormat.TryDuration(Cursor, text, out var n, decimals) ? n : 0,
        };
        DrawChip(canvas, text[..ok], XOf(Cursor), Plot.Bottom + Dip(2), float.PositiveInfinity);
    }

    private void DrawPositionLine(SKCanvas canvas, double time, SKColor color, float thickness)
    {
        if (!(time >= Time.Start && time <= Time.End)) return;
        VLine(canvas, MathF.Min(XOf(time), Plot.Right - thickness), Plot.Top, Plot.Bottom, color, thickness);
    }

    /// <summary>A small centred label on a raised chip, kept inside the plot's width; skipped when wider than <paramref name="maxWidth"/>.</summary>
    private void DrawChip(SKCanvas canvas, ReadOnlySpan<char> text, float centre, float top, float maxWidth)
    {
        var width = Text.Measure(text, TextStyle.Small, tabular: true) + Dip(12);
        if (width > maxWidth) return;
        var left = MathF.Round(Math.Clamp(centre - width / 2, Plot.Left, MathF.Max(Plot.Left, Plot.Right - width)));
        var chip = new SKRect(left, top, left + width, top + Dip(18));
        FillRoundRect(canvas, chip, Dip(3), Theme.SurfaceRaised);
        StrokeRoundRect(canvas, chip, Dip(3), Theme.BorderStrong);
        Text.Draw(canvas, text, left + Dip(6), Text.BaselineForCenter(TextStyle.Small, chip.MidY), TextStyle.Small,
            Theme.TextPrimary, tabular: true);
    }

    /// <summary>Per-track state between frames.</summary>
    internal sealed class TrackState
    {
        private readonly SteadyRange _range = new();

        public TrackState(TimelineTrack definition)
        {
            Definition = definition;
            Series = new SeriesState[definition.Series.Count];
            for (var i = 0; i < Series.Length; i++) Series[i] = new SeriesState(definition.Series[i]);
        }

        public TimelineTrack Definition { get; }

        public SeriesState[] Series { get; }

        public SKRect Bounds { get; set; }

        /// <summary>The part of the track the value axis spans (below the header).</summary>
        public SKRect Values { get; set; }

        public ValueAxis Axis { get; private set; } = new(0, 1);

        /// <summary>Fixed ends where given, else a tidy range around the visible values; live data uses a range that does not jump.</summary>
        public void ResolveAxis(float min, float max, bool steady, double time)
        {
            if (!float.IsNaN(min) && !float.IsNaN(max))
            {
                var pad = Math.Max((max - min) * 0.04, (Definition.MinimumSpan - (max - min)) / 2);
                var (lo, hi) = NiceScale.Expand(min - pad, max + pad, 5);
                if (min >= 0 && lo < 0) lo = 0; // padding must not suggest negative values of a non-negative quantity
                if (!steady) _range.Reset();
                _range.Offer(lo, hi, time);
            }

            var low = Definition.Minimum ?? (_range.HasValue ? _range.Min : 0);
            var high = Definition.Maximum ?? (_range.HasValue ? _range.Max : low + 1);
            Axis = new ValueAxis(low, high);
        }
    }

    /// <summary>Per-series state between frames.</summary>
    internal sealed class SeriesState(TimelineSeries definition)
    {
        public TimelineSeries Definition { get; } = definition;

        public SeriesTrace Trace { get; } = new();

        public long Version { get; set; } = long.MinValue;

        public TimeAxis Time { get; set; }

        public float Left { get; set; }

        public float Right { get; set; }

        public float Value { get; set; } = float.NaN;
    }
}
