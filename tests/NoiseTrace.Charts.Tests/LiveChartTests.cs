using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;

namespace NoiseTrace.Charts.Tests;

public class LiveChartTests
{
    private const double BinHz = 11.71875;

    [Fact]
    public void Peak_finder_reports_interpolated_tones_and_ignores_noise()
    {
        var random = new Random(2);
        var db = new float[2049];
        for (var i = 0; i < db.Length; i++) db[i] = -100 + (random.NextSingle() - 0.5f) * 6;
        // Sampled parabola with its vertex at bin 700.3, -40 dB: the interpolation must return exactly that.
        for (var i = 698; i <= 703; i++) db[i] = (float)(-40 - 6 * Math.Pow(i - 700.3, 2));
        var found = new SpectralPeak[8];
        var n = SpectralPeakFinder.Find(db, new double[2050], BinHz, 20, 20000, 12, found);
        Assert.Equal(1, n);
        Assert.Equal(700.3 * BinHz, found[0].Hz, 2);
        Assert.Equal(-40, found[0].LevelDb, 2);
        Assert.InRange(found[0].ProminenceDb, 55, 62);
    }

    [Fact]
    public void Peak_hold_holds_then_falls_and_average_converges_on_power()
    {
        var traces = new SpectrumTraces();
        float[] loud = new float[64], quiet = new float[64];
        Array.Fill(loud, -30f);
        Array.Fill(quiet, -50f);
        traces.Accept(loud, BinHz, 0, 2, 1);
        for (var t = 0.1; t < 1.95; t += 0.1) traces.Accept(quiet, BinHz, t, 2, 1);
        Assert.Equal(-30, traces.PeakHold[5], 3);
        for (var t = 2.0; t < 2.55; t += 0.1) traces.Accept(quiet, BinHz, t, 2, 1);
        Assert.InRange(traces.PeakHold[5], -42, -38); // 20 dB per second after the hold time
        for (var t = 3.0; t < 5; t += 0.1) traces.Accept(quiet, BinHz, t, 2, 1);
        Assert.Equal(-50, traces.PeakHold[5], 3);

        // Two alternating levels: the power mean of -30 and -50 dB is 10*log10((1e-3+1e-5)/2) = -32.97 dB.
        traces.Clear();
        for (var i = 0; i < 4000; i++) traces.Accept(i % 2 == 0 ? loud : quiet, BinHz, i * 0.01, 2, 2);
        Assert.Equal(-32.97, traces.Average[7], 0.05);
    }

    [Fact]
    public void Labels_follow_the_strongest_tones()
    {
        var traces = new SpectrumTraces();
        for (var i = 0; i < 40; i++)
        {
            traces.Accept(Draw.Spectrum(2049, -100, (100, -40), (300, -50), (700, -60), (1500, -70)), BinHz, i * 0.05, 2, 1);
            traces.UpdateLabels(3, 20, 20000);
        }

        Assert.Equal(3, traces.LabelCount);
        var hz = Enumerable.Range(0, 3).Select(i => traces.LabelAt(i).Peak.Hz / BinHz).Order().ToArray();
        Assert.Equal(100, hz[0], 0.01);
        Assert.Equal(300, hz[1], 0.01);
        Assert.Equal(700, hz[2], 0.01);
        Assert.Equal("1.172 kHz", traces.LabelAt(0).HertzText.ToString());
        Assert.Equal("\u221240.0 dBFS", traces.LabelAt(0).LevelText.ToString());
    }

    [AvaloniaFact]
    public void Spectrum_takes_every_published_spectrum_into_the_peak_hold()
    {
        var store = new SpectrumStore(64);
        var view = new SpectrumView { Source = store, ShowPeakHold = true };
        store.Publish(Draw.Spectrum(1025, -90), BinHz, 1);
        Draw.ToBitmap(view).Dispose();
        // A one-frame burst that is already over when the chart draws the next time.
        store.Publish(Draw.Spectrum(1025, -90, (400, -35)), BinHz, 1.05);
        store.Publish(Draw.Spectrum(1025, -90), BinHz, 1.1);
        Draw.ToBitmap(view).Dispose();
        Assert.Equal(-35, view.Traces.PeakHold[400]);
        Assert.Equal(-90, view.Traces.Live[400]);
        Assert.Equal(-90, view.CaptureReference("A")!.MagnitudeDb[400]);
    }

    [AvaloniaFact]
    public void Spectrum_reacts_to_wheel_drag_double_click_and_keys()
    {
        var store = new SpectrumStore();
        store.Publish(Draw.Spectrum(2049, -90, (500, -40)), BinHz, 1);
        var view = new SpectrumView { Source = store };
        var window = Draw.Show(view);
        var plot = view.Scene.Plot;
        var at = new Point(plot.MidX, plot.MidY);
        var before = view.Scene.Axis.FromUnit(0.5);

        window.MouseMove(at);
        window.MouseWheel(at, new Vector(0, 3));
        Draw.Tick();
        Assert.True(view.IsZoomed);
        Assert.Equal(before, view.Scene.Axis.FromUnit(0.5), 3);
        var low = view.ViewMinHz;

        window.MouseDown(at, MouseButton.Left);
        window.MouseMove(new Point(plot.MidX + 60, plot.MidY));
        window.MouseMove(new Point(plot.MidX + 120, plot.MidY));
        window.MouseUp(new Point(plot.MidX + 120, plot.MidY), MouseButton.Left);
        Draw.Tick();
        Assert.True(view.ViewMinHz < low);
        // The frequency that was under the pointer has moved with it.
        Assert.Equal(before, view.Scene.Axis.FromUnit((plot.MidX + 120 - plot.Left) / plot.Width), 0.5);

        window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
        Draw.Tick();
        Assert.False(view.IsZoomed);
        window.KeyPress(Key.Add, RawInputModifiers.None, PhysicalKey.NumPadAdd, "+");
        Assert.True(view.IsZoomed);
        window.Close();
    }

    [AvaloniaFact]
    public void Band_edge_can_be_dragged()
    {
        var store = new SpectrumStore();
        store.Publish(Draw.Spectrum(2049, -90), BinHz, 1);
        var view = new SpectrumView { Source = store, BandLowHz = 1000, BandHighHz = 4000 };
        var events = new List<FrequencyBandChangedEventArgs>();
        view.BandChanged += (_, e) => events.Add(e);
        var window = Draw.Show(view);
        var scene = view.Scene;
        var from = new Point(scene.XOf(1000), scene.Plot.MidY);
        var to = new Point(scene.XOf(2000), scene.Plot.MidY);
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point((from.X + to.X) / 2, from.Y));
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
        Assert.Equal(2000, view.BandLowHz, 5.0);
        Assert.Equal(4000, view.BandHighHz, 0.01);
        Assert.False(view.IsZoomed);
        Assert.True(events.Count >= 2);
        Assert.True(events[^1].IsFinal);
        Assert.All(events.Take(events.Count - 1), e => Assert.False(e.IsFinal));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Clock_repaints_only_for_new_data_and_stops_when_nothing_is_live()
    {
        var store = new SpectrumStore();
        store.Publish(Draw.Spectrum(257, -80), 40, 1);
        var view = new SpectrumView { Source = store };
        var border = new Border { Child = view };
        var window = Draw.Show(border);
        await Draw.Run(0.1);
        var frames = view.FramesRecorded;
        var ticks = ChartClock.Shared.TickCount;
        await Draw.Run(0.2);
        Assert.Equal(frames, view.FramesRecorded);
        Assert.True(ChartClock.Shared.IsRunning);
        Assert.True(ChartClock.Shared.TickCount > ticks);

        store.Publish(Draw.Spectrum(257, -80), 40, 2);
        Assert.True(await Draw.Until(() => view.FramesRecorded > frames));
        await Draw.Run(0.1);
        Assert.Equal(frames + 1, view.FramesRecorded);

        // The low-resource cap: data on every frame, but at most 15 repaints per second.
        ChartClock.Shared.LowResourceMode = true;
        frames = view.FramesRecorded;
        await Draw.Run(1.0, () => store.Publish(Draw.Spectrum(257, -80), 40, 3));
        ChartClock.Shared.LowResourceMode = false;
        Assert.InRange(view.FramesRecorded - frames, 3, 17);

        view.IsPaused = true;
        Assert.True(await Draw.Until(() => !ChartClock.Shared.IsRunning));
        view.IsPaused = false;
        Assert.True(ChartClock.Shared.IsRunning);

        border.IsVisible = false;
        Assert.True(await Draw.Until(() => !ChartClock.Shared.IsRunning));
        border.IsVisible = true;
        Assert.True(await Draw.Until(() => ChartClock.Shared.IsRunning));

        // Scrolled out of view counts as hidden, too.
        window.Content = null;
        border.Child = null;
        var scroll = new ScrollViewer { Content = new StackPanel { Children = { new Border { Height = 2000 }, view } } };
        view.Height = 200;
        window.Content = scroll;
        await Draw.Run(0.05);
        Assert.Equal(1, ChartClock.Shared.RegisteredCharts);
        Assert.True(await Draw.Until(() => !ChartClock.Shared.IsRunning));
        scroll.Offset = new Vector(0, 2000);
        Assert.True(await Draw.Until(() => ChartClock.Shared.IsRunning));

        window.Content = null;
        Assert.True(await Draw.Until(() => !ChartClock.Shared.IsRunning));
        Assert.Equal(0, ChartClock.Shared.RegisteredCharts);
        window.Close();
    }

    [AvaloniaFact]
    public void Charts_follow_the_theme_variant_and_app_resources()
    {
        var store = new SpectrumStore();
        store.Publish(Draw.Spectrum(1025, -60), 23, 1);
        var view = new SpectrumView { Source = store };
        var window = Draw.Show(view);
        window.RequestedThemeVariant = ThemeVariant.Light;
        Draw.Tick(2);
        using (var light = Draw.Capture(window)) Assert.True(Draw.Count(light, ChartTheme.Light.PlotBackground, 2) > 20_000);
        window.RequestedThemeVariant = ThemeVariant.Dark;
        Draw.Tick(2);
        using (var dark = Draw.Capture(window)) Assert.True(Draw.Count(dark, ChartTheme.Dark.PlotBackground, 2) > 20_000);
        window.Resources["NtSurfaceSunkenBrush"] = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(90, 10, 10));
        Draw.Tick(2);
        using (var custom = Draw.Capture(window)) Assert.True(Draw.Count(custom, new SkiaSharp.SKColor(90, 10, 10), 2) > 20_000);
        window.Close();
    }

    [Fact]
    public void Waveform_columns_match_a_direct_computation()
    {
        const int rate = 8000, columns = 173;
        const double window = 1.7;
        var random = new Random(8);
        var all = new float[40_000];
        for (var i = 0; i < all.Length; i++) all[i] = random.NextSingle() * 2 - 1;
        all[39_000] = 1f;
        var ring = new SampleRingBuffer(rate, 16_000);
        var envelope = new WaveformEnvelope();
        var written = 0;
        while (written < all.Length)
        {
            var n = Math.Min(random.Next(1, 700), all.Length - written);
            ring.Write(all.AsSpan(written, n));
            written += n;
            envelope.Update(ring, columns, window, pullNew: true);
        }

        var per = window * rate / columns;
        var newest = (long)Math.Floor((all.Length - 1) / per);
        var clippedColumns = 0;
        for (var c = 1; c < columns; c++)
        {
            var number = newest - columns + 1 + c;
            var samples = all.Where((_, i) => (long)Math.Floor(i / per) == number).ToArray();
            Assert.True(envelope.TryGetColumn(c, out var min, out var max, out var rms, out var clipped));
            Assert.Equal(samples.Min(), min);
            Assert.Equal(samples.Max(), max);
            Assert.Equal(Math.Sqrt(samples.Average(s => (double)s * s)), rms, 5);
            Assert.Equal(samples.Any(s => Math.Abs(s) >= WaveformEnvelope.ClipLevel), clipped);
            if (clipped) clippedColumns++;
        }

        Assert.True(clippedColumns >= 1);
    }

    [AvaloniaFact]
    public void Waveform_range_adapts_and_short_windows_show_samples()
    {
        var ring = new SampleRingBuffer(48000, 96000);
        var view = new WaveformView { Source = ring, WindowSeconds = 0.5 };
        var samples = new float[4800];
        for (var i = 0; i < samples.Length; i++) samples[i] = 0.015f * MathF.Sin(i * 0.1f);
        ring.Write(samples);
        Draw.ToBitmap(view).Dispose();
        Assert.Equal(0.02f, view.Scene.Range, 5);
        samples[100] = 0.4f;
        ring.Write(samples);
        Draw.ToBitmap(view).Dispose();
        Assert.Equal(0.5f, view.Scene.Range, 5);
        samples[100] = 0;
        for (var i = 0; i < 10; i++) // one second later the click has scrolled out, but the range is still held
        {
            ring.Write(samples);
            Draw.ToBitmap(view).Dispose();
        }

        Assert.Equal(0.5f, view.Scene.Range, 5);
        for (var i = 0; i < 25; i++)
        {
            ring.Write(samples);
            Draw.ToBitmap(view).Dispose();
        }

        Assert.Equal(0.02f, view.Scene.Range, 5);
        view.WindowSeconds = 0.01;
        using var line = Draw.ToBitmap(view);
        Assert.True(view.Envelope.IsLine);
        Assert.True(Draw.Count(line, ChartTheme.Dark.Accent, 40) > 200);
    }

    [AvaloniaFact]
    public void Level_history_breaks_the_line_where_time_is_missing()
    {
        var rms = new TimeSeriesBuffer();
        for (var i = 0; i < 100; i++) rms.Append(i * 0.1, -50);
        for (var i = 0; i < 100; i++) rms.Append(20 + i * 0.1, -50);
        var view = new LevelHistoryView { Rms = rms, WindowSeconds = 30 };
        Draw.ToBitmap(view).Dispose();
        var breaks = 0;
        foreach (var y in view.Scene.Rms.Y)
            if (float.IsNaN(y)) breaks++;
        Assert.Equal(1, breaks);
        var data = rms.Read();
        Assert.Equal(-1, SeriesTrace.NearestIndex(data, 15));
        Assert.Equal(51, SeriesTrace.NearestIndex(data, 5.12));
    }

    [Fact]
    public void Stores_copy_what_was_published_across_the_wrap_around()
    {
        var store = new SpectrumStore(4);
        for (var i = 0; i < 11; i++) store.Publish([i, i + 1f, i + 2f], 10, i);
        var info = store.GetInfo();
        Assert.Equal((7L, 11L), (info.FirstColumn, info.EndColumn));
        var column = new float[3];
        Assert.True(store.TryReadColumn(8, column, out var time));
        Assert.Equal([8f, 9f, 10f], column);
        Assert.Equal(8, time);
        Assert.False(store.TryReadColumn(6, column, out _));

        var ring = new SampleRingBuffer(100, 10);
        for (var i = 0; i < 37; i++) ring.Write([i]);
        var read = new float[20];
        Assert.Equal(10, ring.Read(0, read, out var first));
        Assert.Equal(27, first);
        Assert.Equal(Enumerable.Range(27, 10).Select(v => (float)v), read[..10]);

        var series = new TimeSeriesBuffer(maxPoints: 8, initialCapacity: 2);
        for (var i = 0; i < 100; i++) Assert.True(series.Append(i, i));
        Assert.False(series.Append(5, 1));
        Assert.InRange(series.Count, 8, 16);
        Assert.Equal(99, series.Read().Times[^1]);
    }
}
