using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Charts;
using NoiseTrace.Engine;
using NoiseTrace.Verification;
using Microsoft.Extensions.DependencyInjection;

namespace NoiseTrace.App;

/// <summary>
/// "--screenshots &lt;dir&gt;": renders all pages off-screen in both themes and languages. Used to check the layout and to
/// produce documentation images. Uses its own temporary data folder, never the user's settings.
/// With "--listen" the default microphone is opened while rendering, to check the pages with real input. Nothing is saved.
/// "--import &lt;files&gt;" analyses sound files instead and photographs each step. "--validation" does the same with the validation centre
/// in Demo Mode.
/// </summary>
internal static class DeveloperMode
{
    /// <summary>
    /// 1280 x 720 is a full-HD laptop at 150 %, 1097 x 585 the same one at 175 % without the taskbar, and 960 x 600 about the
    /// smallest that still occurs (1366 x 768 at 125 % or 1920 x 1200 at 200 %).
    /// </summary>
    private static readonly (int Width, int Height)[] Sizes = [(1280, 720), (1600, 1000), (1097, 585), (960, 600)];

    public static int Screenshots(string directory, bool listen, string? file = null, string? demo = null, bool tour = false, bool frames = false, bool validation = false, params string[] import)
    {
        Directory.CreateDirectory(directory);
        Setup();

        var data = Path.Combine(Path.GetTempPath(), "noisetrace-screens-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var host = new AppHost(new AppPaths(data, isPortable: false));
            var appearance = host.Services.GetRequiredService<AppearanceService>();
            var window = host.CreateMainWindow();
            window.Show();
            var monitor = host.Services.GetRequiredService<MonitorService>();
            Settle(4000, () => monitor.IsHardwareReady);
            if (import.Length > 0) { Import(host, window, directory, import); window.Close(); return 0; }
            if (validation) { Validation(host, window, directory); window.Close(); return 0; }
            if (listen || file is not null || demo is not null)
            {
                var simulated = host.Services.GetRequiredService<DemoViewModel>();
                if (demo is not null)
                {
                    simulated.EnterCommand.Execute(null);
                    Settle(10000, () => simulated.IsOn && monitor.IsRunning);
                    simulated.Scenario = simulated.Scenarios.First(s => Equals(s.Value, demo));
                }
                else
                {
                    _ = file is null ? monitor.StartAsync() : monitor.PlayFileAsync(file);
                }
                Settle(8000);
                Console.WriteLine($"Audio: {monitor.Status.State}, {monitor.Status.Issue}, {monitor.Status.Format}, raw {monitor.Status.RawModeActive}, level {monitor.Level.SlowRmsDb:0.0} dBFS");
                var recording = host.Services.GetRequiredService<RecordingService>();
                recording.Start(new RecordingRequest { SaveAudio = true, Name = "Layout check" });
                Settle(8000);
                recording.Mark(EventKind.LoadStarted);
                Settle(12000);
                recording.Mark(EventKind.LoadStopped);
                Settle(4000);
                var stop = recording.StopAsync();
                Settle(5000, () => stop.IsCompleted);
                if (frames) { Frames(host, window, directory); window.Close(); return 0; }
                if (tour) { Tour(host, window, directory); window.Close(); return 0; }
                Console.WriteLine($"Recorded: {stop.Result?.DurationSeconds:0.0} s, {stop.Result?.SizeBytes / 1024} KB, average {stop.Result?.AverageLevelDb:0.0} dBFS");
            }
            Settle(8000, () => host.Shell.ToastMessage is null);
            foreach (var (width, height) in Sizes)
            foreach (var theme in new[] { ThemePreference.Dark, ThemePreference.Light })
            foreach (var language in new[] { "zh-CN", "en" })
            {
                appearance.SetTheme(theme);
                appearance.SetLanguage(language);
                window.Width = width;
                window.Height = height;
                foreach (var page in Enum.GetValues<PageId>())
                {
                    host.Shell.Navigate(page);
                    Settle(350);
                    var name = $"{page}-{theme}-{language}-{width}.png".ToLowerInvariant();
                    window.CaptureRenderedFrame()?.Save(Path.Combine(directory, name), new PngBitmapEncoderOptions());
                }
            }
            window.Close();
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
        finally
        {
            try { Directory.Delete(data, recursive: true); } catch (IOException) { /* temp folder; the OS cleans up */ }
        }
    }

    /// <summary>Photographs in the language and theme combinations that show most of the possible layout problems.</summary>
    private static void Shoot(AppHost host, Window window, string directory, string name)
    {
        var appearance = host.Services.GetRequiredService<AppearanceService>();
        Settle(8000, () => host.Shell.ToastMessage is null);
        foreach (var (language, theme, width, height) in new[] { ("zh-CN", ThemePreference.Dark, 1280, 720), ("en", ThemePreference.Dark, 1280, 720), ("en", ThemePreference.Light, 1600, 1000) })
        {
            appearance.SetLanguage(language);
            appearance.SetTheme(theme);
            (window.Width, window.Height) = (width, height);
            Settle(400);
            window.CaptureRenderedFrame()?.Save(Path.Combine(directory, $"{name}-{language}-{width}.png".ToLowerInvariant()), new PngBitmapEncoderOptions());
        }
    }

    /// <summary>Analyses files as a user would and photographs the page, the queue and every tab of the last result.</summary>
    private static void Import(AppHost host, Window window, string directory, string[] files)
    {
        var page = host.Services.GetRequiredService<FilesViewModel>();
        var history = host.Services.GetRequiredService<HistoryViewModel>();
        void Snap(string name) => Shoot(host, window, directory, name);
        host.Shell.Navigate(PageId.Files);
        Snap("files-1-empty");
        var hint = window.GetVisualDescendants().OfType<Panel>().First(p => p.Name == "DropHint");
        hint.IsVisible = true;
        Snap("files-1-dragging");
        hint.IsVisible = false;
        _ = page.AddAsync(files);
        Settle(200);
        window.CaptureRenderedFrame()?.Save(Path.Combine(directory, "files-2-reading.png"), new PngBitmapEncoderOptions());
        Settle(600_000, () => page.Jobs.All(j => !j.IsActive));
        Settle(1000);
        host.Shell.Navigate(PageId.Files);
        Snap("files-3-results");
        if (page.Results.Count == 0) return;
        page.OpenCommand.Execute(page.Results[0]);
        Settle(20000, () => history.HasSession && history.HasReport);
        foreach (var tab in Enum.GetValues<HistoryTab>())
        {
            history.Tab = (int)tab;
            Snap($"files-4-{tab}");
        }
        var (parts, length) = (history.Session!.Parts, history.Session.FullRange.End);
        parts.Drag(new TimeRange(0.05 * length, 0.4 * length));
        parts.Drag(new TimeRange(0.55 * length, 0.95 * length));
        Settle(20000, () => parts.HasResult);
        Snap("files-5-compared");
        history.Tab = (int)HistoryTab.Analysis;
        Snap("files-6-report");
    }

    /// <summary>
    /// The validation centre from the start page to the package, with the simulated PC. No real device is opened, and every picture says that
    /// the data are simulated.
    /// </summary>
    private static void Validation(AppHost host, Window window, string directory)
    {
        var (page, service, demo) = (host.Services.GetRequiredService<VerificationViewModel>(), host.Services.GetRequiredService<VerificationService>(), host.Services.GetRequiredService<DemoViewModel>());
        demo.EnterCommand.Execute(null);
        Settle(10000, () => demo.IsOn && !host.Services.GetRequiredService<MonitorService>().IsBusy);
        void Snap(string name) => Shoot(host, window, directory, "validation-" + name);
        host.Shell.Navigate(PageId.Verification, VerificationStage.Home);
        Snap("1-start");
        foreach (var mode in new[] { VerificationMode.Full, VerificationMode.Noise, VerificationMode.SoundChain, VerificationMode.Custom })
        {
            host.Shell.Navigate(PageId.Verification, mode);
            Settle(500);
            Snap($"2-{mode}");
        }
        host.Shell.Navigate(PageId.Verification, VerificationStage.Home);
        if (!page.QuickCommand.CanExecute(null)) return;
        page.QuickCommand.Execute(null);
        Settle(120_000, () => page.Done.Count >= 3 || !service.IsRunning);
        Snap("3-running");
        host.Shell.Navigate(PageId.Overview);
        Snap("4-elsewhere");
        host.Shell.Navigate(PageId.Verification);
        Settle(600_000, () => !service.IsRunning);
        Snap("5-result");
        page.OpenExportCommand.Execute(null);
        Settle(5000, () => !page.Export.IsLoading);
        Snap("6-export");
        Walk(VerificationMode.SoundChain, "7-sound");
        Walk(VerificationMode.Noise, "8-noise");
        Walk(VerificationMode.Full, "9-full");

        // Goes through a mode the way a user does, and photographs every kind of question once.
        void Walk(VerificationMode mode, string name)
        {
            host.Shell.Navigate(PageId.Verification, mode);
            Settle(500);
            page.Suspicions.Value = NoiseSuspicion.GpuWhine;
            if (mode == VerificationMode.Full) (page.Length, page.WithTestSounds) = (page.Lengths[0], true);
            page.StartCommand.Execute(null);
            Settle(5000, () => service.IsRunning);
            var (shown, seen) = ((PendingPrompt?)null, new HashSet<string>());
            var end = Environment.TickCount64 + 600_000;
            while (service.IsRunning && Environment.TickCount64 < end)
            {
                Settle(200);
                if (service.Prompt is not { } asked || asked == shown) continue;
                shown = asked;
                // The simulated PC does what the user is asked to do.
                if (asked.Prompt is { Kind: PromptKind.Instruction, Id: var step })
                    demo.Load = demo.Workloads.First(w => Equals(w.Value, step.EndsWith("active", StringComparison.Ordinal) || step.EndsWith("load", StringComparison.Ordinal) ? NoiseTrace.Simulation.Workload.Game : NoiseTrace.Simulation.Workload.Idle));
                if (seen.Add(asked.Prompt.Id)) Snap($"{name}-{asked.Prompt.Id.Replace('.', '-')}");
                if (service.Prompt != asked) continue;
                switch (asked.Prompt.Kind)
                {
                    // Nothing can be plugged into the simulated PC.
                    case PromptKind.Instruction when asked.Prompt.Id.Contains("plug", StringComparison.OrdinalIgnoreCase) || asked.Prompt.Id.Contains("secondMicrophone", StringComparison.Ordinal): page.SkipCommand.Execute(null); break;
                    case PromptKind.Instruction: page.ContinueCommand.Execute(null); break;
                    case PromptKind.Choice when !asked.Prompt.Id.EndsWith(".mark", StringComparison.Ordinal): page.AnswerCommand.Execute(page.Answers[0]); break;
                    case PromptKind.Feedback when page.Feedback is { } feedback:
                        feedback.Verdicts.Value = FeedbackVerdict.Correct;
                        feedback.Evidence.Value = SourceEvidence.KnownSource;
                        Snap(name + "-answered");
                        feedback.SaveCommand.Execute(null);
                        break;
                }
            }
            Settle(2000, () => page.Result is not null && !service.IsRunning);
            Snap(name + "-result");
            foreach (var check in page.Result?.Run.Checks ?? []) Console.WriteLine($"{check.Id}: {check.Outcome} {NoiseTrace.App.Localization.Loc.Current.Resolve(check.Summary)} {string.Join(", ", check.Measurements.Select(m => $"{m.Id}={m.Value:0.###}"))}");
            if (page.Result?.Run.Noise?.Diagnosis is { } d) Console.WriteLine($"diagnosis: {d.State}, {d.Confidence}, {string.Join(", ", d.Sources.Select(s => $"{s.Source} {s.Support}"))}");
        }
    }

    /// <summary>
    /// "--stats &lt;file&gt;": the normal app, writing one line of resource use every five seconds. Chart frames are counted for the
    /// waterfall, which repaints whenever the display allows it.
    /// </summary>
    public static void WriteStatistics(AppHost host, Window window, string file)
    {
        var monitor = host.Services.GetRequiredService<MonitorService>();
        var audio = host.Services.GetRequiredService<AudioMonitor>();
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var (time, cpu, frames) = (Environment.TickCount64, process.TotalProcessorTime, 0L);
        File.WriteAllText(file, "seconds;cpu_percent_of_one_core;working_set_mb;private_mb;chart_frames_per_second;dropped_blocks;glitches;latency_ms\r\n");
        var start = time;
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) =>
        {
            process.Refresh();
            var (now, used) = (Environment.TickCount64, process.TotalProcessorTime);
            var painted = window.GetVisualDescendants().OfType<WaterfallView>().FirstOrDefault(c => c.IsEffectivelyVisible)?.FramesRecorded ?? 0;
            var seconds = (now - time) / 1000.0;
            File.AppendAllText(file, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{(now - start) / 1000.0:0};{(used - cpu).TotalSeconds / seconds * 100:0.0};{process.WorkingSet64 / 1048576.0:0};{process.PrivateMemorySize64 / 1048576.0:0};{Math.Max(0, painted - frames) / seconds:0.0};{audio.DroppedBlocks};{audio.Status.Glitches};{monitor.Status.LatencyMs:0.0}\r\n"));
            (time, cpu, frames) = (now, used, painted);
        });
        timer.Start();
        window.Closed += (_, _) => timer.Stop();
    }

    /// <summary>A short series of pictures of the live page while the simulated load goes from idle to a game and back.</summary>
    private static void Frames(AppHost host, Window window, string directory)
    {
        var demo = host.Services.GetRequiredService<DemoViewModel>();
        void Load(NoiseTrace.Simulation.Workload workload) => demo.Load = demo.Workloads.First(w => Equals(w.Value, workload));
        host.Services.GetRequiredService<AppearanceService>().SetLanguage("en");
        host.Shell.Navigate(PageId.Live);
        (window.Width, window.Height) = (1280, 800);
        Load(NoiseTrace.Simulation.Workload.Idle);
        Settle(25000);
        for (var i = 0; i < 45; i++)
        {
            if (i == 6) Load(NoiseTrace.Simulation.Workload.Game);
            if (i == 32) Load(NoiseTrace.Simulation.Workload.Idle);
            Settle(400);
            window.CaptureRenderedFrame()?.Save(Path.Combine(directory, $"frame-{i:00}.png"), new PngBitmapEncoderOptions());
        }
    }

    /// <summary>Walks through the features that take several steps and photographs each stage in both languages.</summary>
    private static void Tour(AppHost host, Window window, string directory)
    {
        var appearance = host.Services.GetRequiredService<AppearanceService>();
        var diagnostics = host.Services.GetRequiredService<DiagnosticsViewModel>();
        var map = host.Services.GetRequiredService<MapViewModel>();
        var history = host.Services.GetRequiredService<HistoryViewModel>();
        var compare = host.Services.GetRequiredService<CompareViewModel>();
        var demo = host.Services.GetRequiredService<DemoViewModel>();

        void Shoot(string name)
        {
            Settle(8000, () => host.Shell.ToastMessage is null);
            foreach (var (language, theme, width, height) in new[] { ("zh-CN", ThemePreference.Dark, 1280, 720), ("en", ThemePreference.Light, 1600, 1000) })
            {
                appearance.SetLanguage(language);
                appearance.SetTheme(theme);
                (window.Width, window.Height) = (width, height);
                Settle(400);
                window.CaptureRenderedFrame()?.Save(Path.Combine(directory, $"tour-{name}-{language}.png".ToLowerInvariant()), new PngBitmapEncoderOptions());
            }
        }

        // Guided test: idle against game load, twice.
        host.Shell.Navigate(PageId.Diagnostics);
        diagnostics.ChooseCommand.Execute(diagnostics.Tests.First(t => t.IsCustom));
        (diagnostics.CustomA, diagnostics.CustomB, diagnostics.CustomSeconds, diagnostics.Rounds) = ("Idle", "Game", 15, 2);
        diagnostics.CheckRoomCommand.Execute(null);
        Settle(12000, () => diagnostics.HasRoomResult);
        Shoot("1-prepare");
        diagnostics.StartCommand.Execute(null);
        var photographed = 0;
        var step = -1;
        while (diagnostics.Stage == WizardStage.Running)
        {
            if (diagnostics.NeedsConfirm)
            {
                if (photographed == 0) { Shoot("2-instruction"); photographed = 1; }
                step++;
                demo.Load = demo.Workloads.First(w => Equals(w.Value, step % 2 == 0 ? NoiseTrace.Simulation.Workload.Idle : NoiseTrace.Simulation.Workload.Game));
                Settle(4000);
                diagnostics.ConfirmCommand.Execute(null);
            }
            Settle(250);
            if (photographed == 1 && diagnostics.IsMeasuring && diagnostics.Progress > 30) { Shoot("3-measuring"); photographed = 2; }
        }
        Settle(60000, () => diagnostics.Stage == WizardStage.Result);
        Shoot("4-result");

        // Acoustic map under constant load.
        host.Shell.Navigate(PageId.Map);
        Settle(8000);
        foreach (var id in new[] { "front", "gpu", "rear", "top", "psu", "gpu", "front" })
        {
            map.MeasureCommand.Execute(map.Positions.First(p => p.Position.Id == id));
            Settle(20000, () => !map.IsMeasuring);
        }
        Shoot("5-map");
        map.FinishCommand.Execute(null);
        Settle(60000, () => host.Shell.Current == PageId.History && history.HasReport);
        history.Tab = 1;
        Shoot("6-map-report");

        // The guided recording with a selected stretch, then the panels that open from buttons.
        history.Tab = 0;
        history.Selected = history.Items[1];
        Settle(10000, () => history.Session?.Manifest.Id == history.Selected?.Id);
        history.Session!.Selection = new TimeRange(30, 45);
        Shoot("8-selection");
        Button Find(string name) => window.GetVisualDescendants().OfType<Button>().First(b => b.Name == name);
        Find("ExportButton").Flyout!.ShowAt(Find("ExportButton"));
        Shoot("9-export");
        Find("ExportButton").Flyout!.Hide();
        host.Shell.Navigate(PageId.Live);
        host.Services.GetRequiredService<RecordingService>().Start(new RecordingRequest { Name = "Marks" });
        Settle(1500);
        Find("MarkButton").Flyout!.ShowAt(Find("MarkButton"));
        Shoot("10-marks");
        Find("MarkButton").Flyout!.Hide();
        Settle(500);
        var charts = window.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "Charts");
        host.Services.GetRequiredService<Views.ChartPictures>().Capture(charts).Save(Path.Combine(directory, "tour-11-picture.png"), new PngBitmapEncoderOptions());

        host.Shell.Navigate(PageId.Compare);
        Settle(15000, () => compare.HasResult);
        Shoot("7-compare");
    }

    /// <summary>
    /// "--soak &lt;minutes&gt; &lt;data folder&gt;": Demo Mode with recording and chart rendering for a long time, printing resource use
    /// once per minute. The recording is checked at the end. Nothing is shown on screen and no microphone is opened.
    /// </summary>
    public static int Soak(double minutes, string data)
    {
        Setup();
        using var host = new AppHost(new AppPaths(Path.GetFullPath(data), isPortable: false));
        var window = host.CreateMainWindow();
        window.Show();
        window.Width = 1600;
        window.Height = 1000;
        var monitor = host.Services.GetRequiredService<MonitorService>();
        var demo = host.Services.GetRequiredService<DemoViewModel>();
        var recording = host.Services.GetRequiredService<RecordingService>();
        var audio = host.Services.GetRequiredService<AudioMonitor>();
        Settle(5000, () => monitor.IsHardwareReady);
        demo.EnterCommand.Execute(null);
        Settle(10000, () => demo.IsOn && monitor.IsRunning);
        host.Shell.Navigate(PageId.Live);
        recording.Start(new RecordingRequest { SaveAudio = true, Name = "Soak test" });

        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var start = Environment.TickCount64;
        var cpu = process.TotalProcessorTime;
        Console.WriteLine("minute  cpu%  working set MB  private MB  managed MB  threads  dropped blocks  glitches");
        for (var minute = 1; minute <= Math.Ceiling(minutes); minute++)
        {
            var before = Environment.TickCount64;
            Settle(60_000);
            process.Refresh();
            var now = process.TotalProcessorTime;
            var percent = (now - cpu).TotalMilliseconds / (Environment.TickCount64 - before) * 100;
            cpu = now;
            Console.WriteLine($"{minute,6}  {percent,4:0.0}  {process.WorkingSet64 / 1048576.0,14:0.0}  {process.PrivateMemorySize64 / 1048576.0,10:0.0}  {GC.GetTotalMemory(false) / 1048576.0,10:0.0}  {process.Threads.Count,7}  {audio.DroppedBlocks,14}  {audio.Status.Glitches,8}");
        }
        var stop = recording.StopAsync();
        Settle(30000, () => stop.IsCompleted);
        var manifest = stop.Result;
        Console.WriteLine($"Recorded {manifest?.DurationSeconds:0.0} s of {(Environment.TickCount64 - start) / 1000.0:0.0} s, {manifest?.SizeBytes / 1048576.0:0.0} MB");
        var session = host.Services.GetRequiredService<ISessionStore>().Load(manifest!.Id);
        var features = session.Features!;
        var largestStep = 0.0;
        for (var i = 1; i < features.Count; i++) largestStep = Math.Max(largestStep, features.Time[i] - features.Time[i - 1]);
        Console.WriteLine($"Read back: {features.Count} frames (largest step {largestStep:0.000} s), {session.Telemetry.Count} telemetry samples, {session.Envelope!.Count} envelope values, {session.Events.Count} events");
        window.Close();
        return 0;
    }

    private static void Setup() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
        .SetupWithoutStarting();

    /// <summary>Runs the UI loop for a while so bindings, transitions and timers take effect.</summary>
    private static void Settle(int milliseconds, Func<bool>? until = null)
    {
        var end = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < end && until?.Invoke() != true)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15);
        }
    }
}
