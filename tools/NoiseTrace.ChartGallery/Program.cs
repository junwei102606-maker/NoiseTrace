using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using NoiseTrace.Charts;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.ChartGallery;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var builder = AppBuilder.Configure<GalleryApp>().UsePlatformDetect().WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" });
        var zh = args.Contains("--zh");
        if (zh)
        {
            var localizer = ChartStrings.Register(new JsonLocalizer());
            localizer.SetLanguage("zh-CN");
            ChartStrings.Use(localizer);
        }

        var onlyIndex = Array.IndexOf(args, "--only");
        var only = onlyIndex >= 0 && onlyIndex + 1 < args.Length ? args[onlyIndex + 1] : null;
        var render = Array.IndexOf(args, "--render");
        if (render >= 0)
        {
            if (render + 1 >= args.Length)
            {
                Console.Error.WriteLine("--render needs a directory.");
                return 2;
            }

            builder.SetupWithoutStarting();
            var count = Renderer.RenderAll(Path.GetFullPath(args[render + 1]), only);
            Console.WriteLine($"{count} images written.");
            return count > 0 ? 0 : 1;
        }

        if (args.Contains("--bench"))
        {
            builder.SetupWithoutStarting();
            Renderer.Bench(only);
            return 0;
        }

        var run = Array.IndexOf(args, "--run");
        if (run >= 0 && run + 1 < args.Length && double.TryParse(args[run + 1], System.Globalization.CultureInfo.InvariantCulture, out var seconds))
            GalleryWindow.RunSeconds = seconds;
        GalleryWindow.Only = only;
        return builder.StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class GalleryApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new GalleryWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

/// <summary>All samples on one scrolling page, fed in real time by the synthetic generator.</summary>
internal sealed class GalleryWindow : Window
{
    private readonly SyntheticLab _lab = new();
    private readonly DispatcherTimer _timer;
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<ChartControl> _charts = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private double _produced;
    private long _lastTicks;
    private double _lastStatus;
    private bool _started;
    private long _ticksAtStart;
    private TimeSpan _cpuAtStart;

    /// <summary>Set by "--run": scroll through all samples in this many seconds, print what happened and exit.</summary>
    public static double RunSeconds { get; set; } = double.NaN;

    /// <summary>Set by "--only": comma-separated sample names to show.</summary>
    public static string? Only { get; set; }

    public GalleryWindow()
    {
        Title = "NoiseTrace chart gallery - SYNTHETIC DATA";
        Width = 1280;
        Height = 860;
        _lab.Advance(60);

        var page = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        foreach (var sample in Samples.All.Where(s => Samples.Matches(s, Only)))
        {
            var chart = sample.Create(_lab);
            chart.Height = sample.Height;
            _charts.Add(chart);
            page.Children.Add(new TextBlock { Text = sample.Name, FontSize = 13, FontWeight = FontWeight.SemiBold });
            page.Children.Add(chart);
        }

        var theme = new Button { Content = "Dark / light" };
        theme.Click += (_, _) => Application.Current!.RequestedThemeVariant =
            ActualThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark;
        var pause = new Button { Content = "Pause / resume" };
        pause.Click += (_, _) =>
        {
            foreach (var chart in _charts) chart.IsPaused = !chart.IsPaused;
        };
        var low = new Button { Content = "Low-resource mode" };
        low.Click += (_, _) => ChartClock.Shared.LowResourceMode = !ChartClock.Shared.LowResourceMode;

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(16, 12, 16, 0),
            Children = { theme, pause, low, _status },
        };
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        _scroll = new ScrollViewer { Content = page };
        root.Children.Add(_scroll);
        Content = root;

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(10), DispatcherPriority.Background, (_, _) => Feed());
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private void Feed()
    {
        if (!_started)
        {
            // Creating the samples took a while; measure from the first frame on.
            _started = true;
            _clock.Restart();
            _ticksAtStart = ChartClock.Shared.TickCount;
            _cpuAtStart = Environment.CpuUsage.TotalTime;
        }

        var now = _clock.Elapsed.TotalSeconds;
        // Catch up at most half a second, so a stall (debugger, sleep) does not freeze the window.
        _produced = Math.Max(_produced, now - 0.5);
        if (now > _produced) _lab.Advance(now - _produced);
        _produced = now;
        if (now > RunSeconds) Finish(now);
        else if (!double.IsNaN(RunSeconds))
            _scroll.Offset = new Vector(0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height) * now / RunSeconds);
        if (now - _lastStatus < 1) return;
        var ticks = ChartClock.Shared.TickCount;
        _status.Text = $"Synthetic data. Clock {(ticks - _lastTicks) / (now - _lastStatus):F0} ticks/s" +
                       (_charts.Find(c => c.LastRenderError is not null) is { } failed ? $"  ERROR {failed.LastRenderError}" : "");
        _lastTicks = ticks;
        _lastStatus = now;
    }

    private void Finish(double seconds)
    {
        _timer.Stop();
        var frames = _charts.Sum(c => c.FramesRecorded);
        Console.WriteLine($"{seconds:F1} s in a real window ({Bounds.Width:F0}x{Bounds.Height:F0}, scaling {RenderScaling}): " +
                          $"{(ChartClock.Shared.TickCount - _ticksAtStart) / seconds:F1} clock ticks/s, {ChartClock.Shared.InvalidationCount} repaints for new data, " +
                          $"{frames} frames recorded by {_charts.Count} charts.");
        foreach (var chart in _charts)
            if (chart.LastRenderError is not null || chart.FramesRecorded == 0)
                Console.WriteLine($"  {chart.GetType().Name}: frames {chart.FramesRecorded}, error {chart.LastRenderError ?? "none"}");
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var cpu = (Environment.CpuUsage.TotalTime - _cpuAtStart).TotalSeconds;
        Console.WriteLine($"CPU time {cpu:F1} s ({cpu / seconds:P0} of one core, including the synthetic generator), working set {process.WorkingSet64 / 1048576} MB, " +
                          $"GC collections {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}.");
        Close();
    }
}
