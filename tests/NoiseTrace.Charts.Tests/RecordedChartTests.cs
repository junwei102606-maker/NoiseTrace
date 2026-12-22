using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Signal;
using SkiaSharp;

namespace NoiseTrace.Charts.Tests;

public class RecordedChartTests
{
    private static TimelineTrack Track(params ITimeSeriesSource[] sources) =>
        new("T", "x", [.. sources.Select((s, i) => new TimelineSeries("S" + i, s))]);

    private static ArrayTimeSeries Ramp(double start, double end, double step)
    {
        var n = (int)Math.Round((end - start) / step) + 1;
        var times = new double[n];
        var values = new float[n];
        for (var i = 0; i < n; i++)
        {
            times[i] = start + i * step;
            values[i] = (float)times[i];
        }

        return new ArrayTimeSeries(times, values);
    }

    /// <summary>A level that stays within a tenth of a decibel must look steady, not like a mountain range.</summary>
    [Fact]
    public void Tiny_fluctuations_do_not_fill_the_height_and_large_changes_still_do()
    {
        var state = new TimelineScene.TrackState(new TimelineTrack("Level", "dBFS", []) { MinimumSpan = 10 });
        state.ResolveAxis(-34.05f, -33.95f, steady: false, 0);
        Assert.InRange(state.Axis.Max - state.Axis.Min, 10, 25);
        Assert.InRange(-34, state.Axis.Min + 2, state.Axis.Max - 2);
        var free = new TimelineScene.TrackState(new TimelineTrack("Voltage", "V", []));
        state.ResolveAxis(-80, -30, steady: false, 1);
        free.ResolveAxis(-80, -30, steady: false, 1);
        Assert.Equal(free.Axis, state.Axis);
        free.ResolveAxis(1.01f, 1.03f, steady: false, 0);
        Assert.InRange(free.Axis.Max - free.Axis.Min, 0.02, 0.05);
    }

    [AvaloniaFact]
    public void Timeline_selection_matches_the_dragged_pixels()
    {
        var view = new TimelineView { Tracks = [Track(Ramp(0, 100, 0.5))] };
        var events = new List<ChartSelectionChangedEventArgs>();
        view.SelectionChanged += (_, e) => events.Add(e);
        var window = Draw.Show(view);
        var plot = view.Scene.Plot;
        double XOf(double time) => plot.Left + time / 100 * plot.Width;

        Drag(window, new Point(XOf(20), plot.MidY), new Point(XOf(45), plot.MidY));
        Assert.Equal(20, view.Selection!.Value.Start, 0.2);
        Assert.Equal(45, view.Selection!.Value.End, 0.2);
        Assert.True(events[^1].IsFinal);
        Assert.Contains(events, e => !e.IsFinal);

        // Drag the right edge to the left of the left one: the range turns around.
        Draw.Tick();
        Drag(window, new Point(XOf(45), plot.MidY), new Point(XOf(10), plot.MidY));
        Assert.Equal(10, view.Selection!.Value.Start, 0.2);
        Assert.Equal(20, view.Selection!.Value.End, 0.2);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Null(view.Selection);
        Assert.Null(events[^1].Range);
        window.Close();
    }

    [AvaloniaFact]
    public void Timeline_zoom_pan_and_click()
    {
        var markers = new[] { new ChartMarker(30, "A"), new ChartMarker(60, "B") };
        var view = new TimelineView { Tracks = [Track(Ramp(0, 100, 0.5))], Markers = markers };
        ChartTimeEventArgs? clicked = null;
        view.TimeClicked += (_, e) => clicked = e;
        var window = Draw.Show(view);
        var plot = view.Scene.Plot;
        var at = new Point(plot.Left + plot.Width * 0.25, plot.MidY);
        window.MouseWheel(at, new Vector(0, 4));
        Draw.Tick();
        Assert.Equal(25, view.Scene.Time.FromUnit(0.25), 0.15);
        Assert.Equal(100 / Math.Pow(1.2, 4), view.Scene.Time.Duration, 0.01);

        var start = view.ViewStart;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left, RawInputModifiers.Shift);
        window.MouseMove(at + new Point(-50, 0), RawInputModifiers.Shift);
        window.MouseMove(at + new Point(-100, 0), RawInputModifiers.Shift);
        window.MouseUp(at + new Point(-100, 0), MouseButton.Left, RawInputModifiers.Shift);
        Draw.Tick();
        Assert.Equal(start + 100 / plot.Width * view.Scene.Time.Duration, view.ViewStart, 0.01);
        Assert.Null(view.Selection);

        var marker = new Point(plot.Left + view.Scene.Time.ToUnit(30) * plot.Width + 2, plot.MidY);
        window.MouseDown(marker, MouseButton.Left);
        window.MouseUp(marker, MouseButton.Left);
        Assert.Same(markers[0], clicked!.Marker);
        Assert.Equal(30, clicked.Time);
        window.Close();
    }

    [AvaloniaFact]
    public void Timeline_follows_live_data_until_the_user_moves_away()
    {
        var series = new TimeSeriesBuffer();
        for (var i = 0; i <= 300; i++) series.Append(i, i);
        var view = new TimelineView { Tracks = [Track(series)], FollowLive = true, WindowSeconds = 50 };
        var window = Draw.Show(view);
        Assert.Equal(300, view.Scene.Time.End, 0.1);
        Assert.Equal(50, view.Scene.Time.Duration, 6);
        series.Append(310, 310);
        view.InvalidateVisual();
        Draw.Tick();
        Assert.Equal(310, view.Scene.Time.End, 0.1);

        window.MouseMove(new Point(view.Scene.Plot.MidX, view.Scene.Plot.MidY));
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null); // no focus yet: ignored
        Assert.True(view.FollowLive);
        view.Focus();
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Assert.False(view.FollowLive);
        series.Append(350, 350);
        view.InvalidateVisual();
        Draw.Tick();
        Assert.Equal(305, view.Scene.Time.End, 0.2); // moved back by a tenth of the window and then stays
        window.Close();
    }

    [AvaloniaFact]
    public void Timeline_legend_reads_the_value_at_the_cursor_and_gaps_have_none()
    {
        var times = Enumerable.Range(0, 101).Select(i => (double)i).ToArray();
        var values = times.Select(t => t is > 39 and < 61 ? float.NaN : (float)(2 * t)).ToArray();
        var view = new TimelineView { Tracks = [Track(new ArrayTimeSeries(times, values))], CursorTime = 25.2 };
        Draw.ToBitmap(view).Dispose();
        Assert.Equal(50, view.Scene.Tracks[0].Series[0].Value);
        view.CursorTime = 50;
        Draw.ToBitmap(view).Dispose();
        Assert.True(float.IsNaN(view.Scene.Tracks[0].Series[0].Value));
        view.CursorTime = double.NaN;
        Draw.ToBitmap(view).Dispose();
        Assert.Equal(200, view.Scene.Tracks[0].Series[0].Value);
    }

    [AvaloniaFact]
    public void Recorded_charts_let_the_clock_stop()
    {
        var view = new TimelineView { Tracks = [Track(Ramp(0, 10, 1))] };
        var window = Draw.Show(view);
        Assert.False(ChartClock.Shared.IsRunning);
        window.Close();
    }

    [Fact]
    public void Drawn_columns_reach_the_extremes_of_their_samples()
    {
        var random = new Random(13);
        var n = 20_000;
        var times = new double[n];
        var values = new float[n];
        for (var i = 0; i < n; i++)
        {
            times[i] = i * 0.01;
            values[i] = random.NextSingle() * 10;
        }

        var trace = new SeriesTrace();
        trace.Build(new TimeSeriesData(times, values), new TimeAxis(0, 200), 10, 410);
        Assert.Equal(values.Min(), trace.Min);
        Assert.Equal(values.Max(), trace.Max);

        using var bitmap = new SKBitmap(new SKImageInfo(420, 200, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0, Color = SKColors.White, IsAntialias = true };
        trace.Bars.DrawLine(canvas, new VerticalScale(0, 10, 0, 200), 1, paint);
        canvas.Flush();
        for (var c = 0; c < 400; c += 37)
        {
            float min = float.MaxValue, max = float.MinValue;
            for (var i = 0; i < n; i++)
                if ((int)(times[i] * 2) == c) (min, max) = (Math.Min(min, values[i]), Math.Max(max, values[i]));
            var top = 0;
            while (bitmap.GetPixel(10 + c, top).Red < 128) top++;
            var bottom = 199;
            while (bitmap.GetPixel(10 + c, bottom).Red < 128) bottom--;
            Assert.True(top <= 200 - max * 20 + 1 && bottom >= 200 - min * 20 - 2, $"column {c}");
        }
    }

    [Theory]
    [InlineData(0.02f)] // almost flat
    [InlineData(1f)]
    [InlineData(6f)]    // steep
    public void Wide_lines_are_equally_thick_at_every_slope(float slope)
    {
        const float thickness = 3.4f;
        var bars = new ColumnBars();
        bars.Reset(0, 400);
        bars.AddPolyline([20f, 20f + 300 / MathF.Max(1, slope)], [50f, 50f + 300 / MathF.Max(1, slope) * slope]);
        using var bitmap = new SKBitmap(new SKImageInfo(400, 400, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0, Color = SKColors.White };
        bars.DrawLine(canvas, new VerticalScale(0, 400, 0, 400), thickness, paint);
        canvas.Flush();
        var area = Draw.Count(bitmap, SKColors.White);
        var run = 300 / MathF.Max(1, slope);
        Assert.Equal(thickness, area / MathF.Sqrt(run * run * (1 + slope * slope)), 0.75f);
    }

    [Theory]
    [InlineData(0, 100, 20, 12000)]   // everything: several columns and rows per pixel
    [InlineData(40, 46, 300, 900)]    // zoomed in: several pixels per column and row
    public void Recorded_spectrogram_matches_a_direct_computation(double t0, double t1, double f0, double f1)
    {
        const int bins = 64, width = 83, height = 47;
        var random = new Random(21);
        var times = new List<double>();
        for (var t = 0.0; t <= 100; t += 0.25)
            if (t is < 42 or > 44) times.Add(t);
        var data = new byte[times.Count * bins];
        random.NextBytes(data);
        var series = new SpectrogramSeries
        {
            Bins = bins, MinHz = 20, MaxHz = 12000, FloorDb = -130, CeilingDb = -10, Time = [.. times], Data = data,
        };
        using var picture = new SpectrogramPicture();
        var time = new TimeAxis(t0, t1);
        var axis = new FrequencyAxis(FrequencyScale.Logarithmic, f0, f1);
        var map = Colormap.Get(ColormapKind.Grayscale);
        picture.Update(series, time, axis, width, height, map, -130, -10);
        Assert.Equal(1, picture.Builds);
        picture.Update(series, time, axis, width, height, map, -130, -10);
        Assert.Equal(1, picture.Builds);

        for (var x = 0; x < width; x++)
        for (var y = 0; y < height; y++)
        {
            var from = t0 + (t1 - t0) * x / width;
            var to = t0 + (t1 - t0) * (x + 1) / width;
            var columns = Enumerable.Range(0, times.Count).Where(c => times[c] >= from && times[c] < to).ToList();
            if (columns.Count == 0)
            {
                var nearest = Enumerable.Range(0, times.Count).MinBy(c => Math.Abs(times[c] - (from + to) / 2));
                if (Math.Abs(times[nearest] - (from + to) / 2) <= 0.5) columns.Add(nearest);
            }

            uint expected = 0;
            if (columns.Count > 0)
            {
                var high = Math.Log(f0 * Math.Pow(f1 / f0, 1 - y / (double)height) / 20) / Math.Log(600.0) * bins - 0.5;
                var low = Math.Log(f0 * Math.Pow(f1 / f0, 1 - (y + 1) / (double)height) / 20) / Math.Log(600.0) * bins - 0.5;
                double Column(int bin) => columns.Max(c => data[c * bins + Math.Clamp(bin, 0, bins - 1)]);
                var rows = Enumerable.Range(0, bins).Where(b => b >= low && b < high).ToList();
                double value;
                if (rows.Count > 0)
                {
                    value = rows.Max(Column);
                }
                else
                {
                    var centre = Math.Max(0, (low + high) / 2);
                    var k = (int)centre;
                    value = k + 1 < bins ? Column(k) + (Column(k + 1) - Column(k)) * (centre - k) : Column(k);
                }

                expected = map[(int)(value + 0.5)];
            }

            Assert.True(expected == picture.ReadPixel(x, y) || Close(expected, picture.ReadPixel(x, y)), $"{x},{y}");
        }

        // Grey levels one step apart can differ by rounding when a level sits exactly between two entries.
        static bool Close(uint a, uint b) => a != 0 && b != 0 && Math.Abs((int)(a & 255) - (int)(b & 255)) <= 2;
    }

    [AvaloniaFact]
    public void Spectrogram_and_timeline_share_view_and_cursor_through_bindings()
    {
        var series = new SpectrogramSeries
        {
            Bins = 8, MinHz = 20, MaxHz = 20000, FloorDb = -130, CeilingDb = -10,
            Time = [.. Enumerable.Range(0, 100).Select(i => (double)i)], Data = new byte[800],
        };
        var timeline = new TimelineView { Tracks = [Track(Ramp(0, 99, 1))], Height = 150 };
        var spectrogram = new SpectrogramView { Spectrogram = series, Height = 200 };
        spectrogram[!SpectrogramView.ViewStartProperty] = timeline[!!TimelineView.ViewStartProperty];
        spectrogram[!SpectrogramView.ViewEndProperty] = timeline[!!TimelineView.ViewEndProperty];
        spectrogram[!SpectrogramView.CursorTimeProperty] = timeline[!!TimelineView.CursorTimeProperty];
        var window = Draw.Show(new Avalonia.Controls.StackPanel { Children = { spectrogram, timeline } });
        var plot = spectrogram.Scene.Plot;
        var at = new Point(plot.MidX, plot.MidY);
        window.MouseMove(at);
        window.MouseWheel(at, new Vector(0, 5));
        Draw.Tick();
        Assert.False(double.IsNaN(timeline.ViewStart));
        Assert.Equal(spectrogram.Scene.Time.Start, timeline.Scene.Time.Start, 6);
        Assert.Equal(spectrogram.CursorTime, timeline.CursorTime);
        Assert.Equal(49.5, timeline.CursorTime, 0.5);
        window.Close();
    }

    [Fact]
    public void Interpolated_field_equals_every_sample_and_stays_in_range()
    {
        double[] xs = [10, 200, 120, 330], ys = [20, 40, 190, 260], values = [-60, -42, double.NaN, -55];
        for (var i = 0; i < 4; i++)
        {
            var v = InverseDistance.Evaluate(xs, ys, values, xs[i], ys[i]);
            if (i != 2) Assert.Equal(values[i], v);
            else Assert.InRange(v, -60, -42); // the unmeasured point does not take part
        }

        var random = new Random(1);
        for (var i = 0; i < 500; i++)
            Assert.InRange(InverseDistance.Evaluate(xs, ys, values, random.Next(400), random.Next(300)), -60, -42);

        // Independent check of one value: weights 1/25, 1/100 for distances 5 and 10.
        Assert.Equal((3 / 25.0 + 8 / 100.0) / (1 / 25.0 + 1 / 100.0), InverseDistance.Evaluate([0, 15], [0, 0], [3, 8], 5, 0), 12);
        Assert.True(double.IsNaN(InverseDistance.Evaluate([1], [1], [double.NaN], 0, 0)));
    }

    [AvaloniaFact]
    public void Heat_map_points_can_be_clicked()
    {
        var view = new HeatMapView
        {
            DeviceLayout = new HeatMapLayout(100, 100, "M0 0 H100 V100 H0 Z"),
            Points = [new("a", "A", 0.2, 0.3, -50), new("b", "B", 0.8, 0.7, -40)],
        };
        HeatMapPoint? clicked = null;
        view.PointClicked += (_, e) => clicked = e.Point;
        var window = Draw.Show(view);
        var p = view.Scene.PixelOf(1);
        window.MouseMove(new Point(p.X + 3, p.Y - 2));
        window.MouseDown(new Point(p.X + 3, p.Y - 2), MouseButton.Left);
        window.MouseUp(new Point(p.X + 3, p.Y - 2), MouseButton.Left);
        Assert.Equal("b", clicked?.Id);
        Assert.Equal("b", view.SelectedId);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public void Heat_map_reports_clicks_on_the_device_in_layout_coordinates(double scaling)
    {
        // A wide layout whose outline leaves out the right fifth; the drawing is letter-boxed inside the control.
        var view = new HeatMapView
        {
            DeviceLayout = new HeatMapLayout(200, 100, "M0 0 H160 V100 H0 Z"),
            Points = [new("a", "A", 0.2, 0.3, -50), new("b", "B", 0.7, 0.7, -40)],
        };
        var positions = new List<HeatMapPositionEventArgs>();
        var points = new List<string>();
        view.LayoutClicked += (_, e) => positions.Add(e);
        view.PointClicked += (_, e) => points.Add(e.Point.Id);
        var window = Draw.Show(view, 640, 500);
        window.SetRenderScaling(scaling);
        Draw.Tick(2);

        // Expected pixels from two known points, so the check does not use the mapping under test.
        SKPoint a = view.Scene.PixelOf(0), b = view.Scene.PixelOf(1);
        Point At(double x, double y) => new(
            (a.X + (b.X - a.X) * (x - 0.2) / 0.5) / scaling, (a.Y + (b.Y - a.Y) * (y - 0.3) / 0.4) / scaling);
        void Click(Point p)
        {
            window.MouseMove(p);
            window.MouseDown(p, MouseButton.Left);
            window.MouseUp(p, MouseButton.Left);
            Draw.Tick();
            Thread.Sleep(2);
        }

        Click(At(0.5, 0.25));
        Assert.Equal(0.5, Assert.Single(positions).X, 0.002);
        Assert.Equal(0.25, positions[0].Y, 0.002);
        Click(At(0.05, 0.9));
        Assert.Equal(0.05, positions[1].X, 0.002);
        Assert.Equal(0.9, positions[1].Y, 0.002);
        Assert.Null(view.SelectedId);

        Click(At(0.7, 0.7));  // a point: no position event
        Click(At(0.9, 0.5));  // inside the layout box but outside the outline
        Click(new Point(2, 2));
        Assert.Equal(2, positions.Count);
        Assert.Equal(["b"], points);
        window.Close();
    }

    [Fact]
    public void Trend_line_is_the_least_squares_fit()
    {
        // Hand-computed: x = 1..4, y = 2, 4, 5, 4 gives slope 0.7 and intercept 2.0.
        var fit = TrendLine.Fit([1, 2, float.NaN, 3, 4], [2, 4, 100, 5, 4])!.Value;
        Assert.Equal(0.7, fit.Slope, 9);
        Assert.Equal(2.0, fit.Intercept, 9);
        Assert.Null(TrendLine.Fit([1, 1, 1], [1, 2, 3]));
        Assert.Null(TrendLine.Fit([1, 2], [1, 2]));
    }

    [AvaloniaFact]
    public void Meter_holds_peaks_and_lights_the_clip_lamp()
    {
        var store = new LevelStore();
        var view = new LevelMeterBar { Source = store, PeakHoldSeconds = 1, ClipHoldSeconds = 2 };
        store.Publish(-30, -10, true, 1);
        store.Publish(-30, -25, false, 1.02); // arrives before the meter repaints: the peak must not get lost
        Draw.ToBitmap(view, 300, 28).Dispose();
        Assert.Equal(-10, view.Scene.HoldDb);
        Assert.True(view.Scene.ClipLamp);
        store.Publish(-30, -25, false, 1.9);
        Draw.ToBitmap(view, 300, 28).Dispose();
        Assert.Equal(-10, view.Scene.HoldDb);
        store.Publish(-30, -25, false, 2.4);
        Draw.ToBitmap(view, 300, 28).Dispose();
        Assert.Equal(-20, view.Scene.HoldDb, 0.01f); // falls 20 dB/s over the 0.5 s since the last reading
        store.Publish(-30, -25, false, 3.2);
        using var bitmap = Draw.ToBitmap(view, 300, 28);
        Assert.False(view.Scene.ClipLamp);
        Assert.Equal(0, Draw.Count(bitmap, ChartTheme.Dark.Critical, 3));
    }

    [AvaloniaFact]
    public void Band_bars_scale_with_the_level_and_the_difference_mode_subtracts()
    {
        var bands = AnalysisConfig.ThirdOctaveBands(25, 24000);
        var a = bands.Select((_, i) => -80f + i).ToArray();
        var b = bands.Select(_ => -75f).ToArray();
        a[3] = float.NaN;
        var view = new BandBarsView { Bands = bands, Levels = a, CompareLevels = b, Mode = BandBarsMode.Difference, Label = "A", CompareLabel = "B" };
        using (var bitmap = Draw.ToBitmap(view, 900, 300))
        {
            var plot = view.Scene.Plot;
            var zero = (int)plot.MidY;
            var slot = plot.Width / bands.Count;
            SKColor At(int band, int dy) => bitmap.GetPixel((int)(plot.Left + (band + 0.5) * slot), zero + dy);
            Assert.True(Draw.Near(At(0, 12), At(1, 12), 8)); // both below the line
            Assert.True(Draw.Near(At(3, 12), ChartTheme.Dark.PlotBackground)); // not measured: nothing
            Assert.True(Draw.Near(At(bands.Count - 1, 12), ChartTheme.Dark.PlotBackground)); // louder: above the line only
            Assert.False(Draw.Near(At(bands.Count - 1, -12), ChartTheme.Dark.PlotBackground));
        }

        Assert.Equal(1250, BandBarsScene.Nominal(1258.925), 6);
        Assert.Equal(31.5, BandBarsScene.Nominal(31.62278), 6);
        Assert.Equal(8000, BandBarsScene.Nominal(7943.28), 6);
        Assert.All(bands, band => Assert.InRange(BandBarsScene.Nominal(band.CenterHz) / band.CenterHz, 0.98, 1.02));
    }

    [AvaloniaFact]
    public void Waterfall_tiles_freeze_once_they_stop_changing()
    {
        using var layer = new PixelLayer(300, 20, tileWidth: 64);
        layer.Pixels.Fill(0xFF102030);
        layer.Upload();
        using var bitmap = new SKBitmap(300, 20);
        using var canvas = new SKCanvas(bitmap);
        for (var i = 0; i < 4; i++) layer.Draw(canvas, 0, 0);
        Assert.Equal(5, layer.FrozenTiles);
        layer.Pixels[70] = 0xFFFFFFFF;
        layer.UploadColumns(70, 1);
        Assert.Equal(4, layer.FrozenTiles);
        layer.Draw(canvas, 0, 0);
        canvas.Flush();
        Assert.Equal(SKColors.White, bitmap.GetPixel(70, 0));
        Assert.Equal(new SKColor(0x10, 0x20, 0x30), bitmap.GetPixel(71, 0));
        Assert.Equal(0xFFFFFFFF, layer.ReadPixel(70, 0));
    }

    private static void Drag(Avalonia.Controls.Window window, Point from, Point to)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + (to - from) / 2);
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
    }
}
