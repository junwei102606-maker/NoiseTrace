using System.Diagnostics;
using NoiseTrace.Charts;
using SkiaSharp;

namespace NoiseTrace.ChartGallery;

/// <summary>Off-screen rendering for "--render" and "--bench".</summary>
internal static class Renderer
{
    public static void RenderOnce(ChartControl chart, int width, int height)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        chart.RenderTo(surface.Canvas, width, height);
    }

    /// <summary>Writes every sample in both themes; returns the number of files.</summary>
    public static int RenderAll(string directory, string? only)
    {
        Directory.CreateDirectory(directory);
        var count = 0;
        foreach (var sample in Samples.All)
        {
            if (!Samples.Matches(sample, only)) continue;
            foreach (var theme in new[] { ChartTheme.Dark, ChartTheme.Light })
            {
                var lab = new SyntheticLab();
                lab.Advance(20);
                var chart = sample.Create(lab);
                var margin = (int)(12 * sample.Scale);
                var width = (int)(sample.Width * sample.Scale);
                var height = (int)(sample.Height * sample.Scale);

                // Let the chart run for a while as it would on screen, so peak hold, averages and labels settle.
                RenderOnce(chart, width, height);
                for (var i = 0; i < 640; i++)
                {
                    lab.Advance(SyntheticLab.HopSeconds);
                    if (i % 4 == 0) RenderOnce(chart, width, height);
                }

                if (!double.IsNaN(sample.HoverX) && chart is InteractiveChart interactive)
                    interactive.HoverAt((float)(width * sample.HoverX), (float)(height * sample.HoverY));

                using var surface = SKSurface.Create(new SKImageInfo(width + 2 * margin, height + 2 * margin,
                    SKColorType.Bgra8888, SKAlphaType.Premul));
                surface.Canvas.Clear(theme.Surface);
                surface.Canvas.Translate(margin, margin);
                chart.RenderTo(surface.Canvas, width, height, sample.Scale, theme);
                using var image = surface.Snapshot();
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                var path = Path.Combine(directory, $"{sample.Name}-{(theme.IsDark ? "dark" : "light")}.png");
                using var file = File.Create(path);
                data.SaveTo(file);
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Measures each sample at 1600x900: the whole frame (reading the source, reducing, drawing) on Skia's CPU
    /// rasteriser, with new data before every frame. The GPU path of the running app spends less time per frame.
    /// </summary>
    public static void Bench(string? only)
    {
        const int width = 1600, height = 900, warmUp = 240, frames = 600;
        Console.WriteLine($"Frames of {width}x{height}, CPU raster, new data every frame, {frames} frames after {warmUp} warm-up frames.");
        Console.WriteLine($"{"control",-26}{"mean ms",10}{"median ms",11}{"p95 ms",9}{"max ms",9}{"bytes/frame",13}{"no raster ms",14}");
        Console.WriteLine("\"no raster\" is the same frame on a canvas that discards everything: reading, reducing and issuing the drawing calls.");
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var nowhere = new SKNoDrawCanvas(width, height);
        foreach (var sample in Samples.All.Append(Samples.OneHour))
        {
            if (!Samples.Matches(sample, only)) continue;
            var lab = new SyntheticLab();
            lab.Advance(60);
            var chart = sample.Create(lab);
            var times = new double[frames];
            long allocated = 0;
            for (var i = 0; i < warmUp + frames; i++)
            {
                lab.Advance(SyntheticLab.HopSeconds);
                if (chart is InteractiveChart interactive && !double.IsNaN(sample.HoverX))
                    interactive.HoverAt((float)(width * sample.HoverX), (float)(height * sample.HoverY));
                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                chart.RenderTo(surface.Canvas, width, height, 1f, ChartTheme.Dark);
                surface.Canvas.Flush();
                var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (i < warmUp) continue;
                times[i - warmUp] = elapsed;
                allocated += bytes;
            }

            var discarded = 0.0;
            for (var i = 0; i < 200; i++)
            {
                lab.Advance(SyntheticLab.HopSeconds);
                var start = Stopwatch.GetTimestamp();
                chart.RenderTo(nowhere, width, height, 1f, ChartTheme.Dark);
                discarded += Stopwatch.GetElapsedTime(start).TotalMilliseconds / 200;
            }

            var mean = times.Average();
            Array.Sort(times);
            Console.WriteLine($"{sample.Name,-26}{mean,10:F2}{times[frames / 2],11:F2}{times[(int)(frames * 0.95)],9:F2}{times[^1],9:F2}{allocated / (double)frames,13:F1}{discarded,14:F2}");
        }
    }
}
