using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using NoiseTrace.Charts.Tests;
using SkiaSharp;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace NoiseTrace.Charts.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .UseHarfBuzz()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class TestApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }
}

/// <summary>Shared helpers: off-screen pictures and windows.</summary>
internal static class Draw
{
    public static SKBitmap ToBitmap(ChartControl chart, int width = 640, int height = 320, ChartTheme? theme = null,
        float scale = 1f)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        chart.RenderTo(canvas, width, height, scale, theme ?? ChartTheme.Dark);
        canvas.Flush();
        Assert.Null(chart.LastRenderError);
        return bitmap;
    }

    /// <summary>Number of different colours, as a cheap "something was drawn" measure.</summary>
    public static int Colors(SKBitmap bitmap)
    {
        var set = new HashSet<uint>();
        var pixels = bitmap.GetPixelSpan();
        var data = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels);
        foreach (var p in data) set.Add(p);
        return set.Count;
    }

    /// <summary>Pixels within a small distance of a colour.</summary>
    public static int Count(SKBitmap bitmap, SKColor color, int tolerance = 6)
    {
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
            if (Near(bitmap.GetPixel(x, y), color, tolerance)) count++;
        return count;
    }

    public static bool Near(SKColor a, SKColor b, int tolerance = 6) =>
        Math.Abs(a.Red - b.Red) <= tolerance && Math.Abs(a.Green - b.Green) <= tolerance &&
        Math.Abs(a.Blue - b.Blue) <= tolerance;

    public static Window Show(Control content, double width = 800, double height = 400)
    {
        var window = new Window { Width = width, Height = height, Content = content };
        window.Show();
        Tick();
        return window;
    }

    /// <summary>Runs pending dispatcher work and one render tick.</summary>
    public static void Tick(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>Lets the dispatcher, its timers and the render timer run in real time.</summary>
    public static async Task Run(double seconds, Action? everyStep = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            everyStep?.Invoke();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(4);
        }
    }

    /// <summary>Runs in real time until a condition holds; false after three seconds.</summary>
    public static async Task<bool> Until(Func<bool> condition)
    {
        for (var i = 0; i < 60 && !condition(); i++) await Run(0.05);
        return condition();
    }

    public static SKBitmap Capture(Window window)
    {
        using WriteableBitmap frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame.");
        using var stream = new MemoryStream();
        frame.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    /// <summary>A spectrum at a flat level with tones (bin index, level).</summary>
    public static float[] Spectrum(int bins, float floorDb, params (int Bin, float Db)[] tones)
    {
        var db = new float[bins];
        Array.Fill(db, floorDb);
        foreach (var (bin, level) in tones)
        {
            db[bin] = level;
            if (bin > 0) db[bin - 1] = Math.Max(db[bin - 1], level - 6);
            if (bin < bins - 1) db[bin + 1] = Math.Max(db[bin + 1], level - 6);
        }

        return db;
    }
}
