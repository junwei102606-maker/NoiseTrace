using Avalonia.Input;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.App.Views;
using NoiseTrace.Audio;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Dsp;
using NoiseTrace.Engine;
using NoiseTrace.Hardware;
using NoiseTrace.Hardware.Windows;
using NoiseTrace.Probe;
using NoiseTrace.Reporting;
using NoiseTrace.Simulation;
using NoiseTrace.Storage;
using NoiseTrace.Verification;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Packages;
using NoiseTrace.Verification.Engine.Noise;
using NoiseTrace.Verification.Engine.SoundChain;

namespace NoiseTrace.App;

/// <summary>Composition root: creates the services, the shell and the pages, and shuts them down again.</summary>
public sealed class AppHost : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly ILogger _log;
    private bool _disposed;

    /// <param name="paths">Where data lives; null resolves the normal location.</param>
    /// <param name="configure">Lets tests and the screenshot mode replace services.</param>
    public AppHost(AppPaths? paths = null, Action<IServiceCollection>? configure = null)
    {
        paths ??= AppPaths.Resolve();
        RegisterTexts(Loc.Current);
        ChartStrings.Use(ChartStrings.Register(Loc.Current));
        paths.EnsureCreated();


        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddLogging();
        services.AddSingleton<ILoggerProvider>(_ => new RollingFileLoggerProvider(paths.LogDirectory)); // created here, so closed with the app
        services.AddSingleton<ISettingsStore, FileSettingsStore>();
        services.AddSingleton<AppearanceService>();
        services.AddSingleton<ShortcutRegistry>();
        services.AddSingleton(sp => new ShellViewModel(id => CreatePage(sp, id), sp.GetRequiredService<ISettingsStore>()));
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<ShellViewModel>());
        services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<ShellViewModel>());
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<FileDialogs>();
        services.AddSingleton<AudioMonitor>();
        services.AddSingleton<MonitorService>();
        services.AddSingleton<ISessionStore>(sp => OpenLibrary(sp.GetRequiredService<ISettingsStore>().Current.SessionDirectory, paths.DefaultSessionDirectory,
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("SessionStore")));
        services.AddSingleton(sp => new SessionRecording(sp.GetRequiredService<ISessionStore>(), sp.GetRequiredService<AudioMonitor>(),
            () => sp.GetRequiredService<MonitorService>().Hardware, log: sp.GetRequiredService<ILogger<SessionRecording>>()));
        services.AddSingleton<RecordingService>();
        services.AddSingleton<StatusBarViewModel>();
        services.AddSingleton<Func<string, ISoundPlayer>>(_ => path => new WindowsSoundPlayer(path));
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<ISessionAnalyzer, SessionAnalyzer>();
        services.AddSingleton<AnalysisService>();
        services.AddSingleton<IMediaFileDecoder, WindowsMediaDecoder>();
        services.AddSingleton<FileImport>();
        services.AddSingleton<FileAnalysisService>();
        services.AddSingleton<FilesViewModel>();
        services.AddSingleton<CompareViewModel>();
        services.AddSingleton(_ => new ReportExporter(Loc.Current));
        services.AddSingleton<ExportViewModel>();
        services.AddSingleton<ChartPictures>();
        services.AddSingleton<MapViewModel>();
        services.AddSingleton<DiagnosticsViewModel>();
        services.AddSingleton<DemoViewModel>();
        services.AddSingleton<OverviewViewModel>();
        services.AddSingleton<LiveViewModel>();
        services.AddSingleton<SpectrumViewModel>();
        services.AddSingleton<IProbeServer>(sp => new ProbeServer(sp.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton<ProbeViewModel>();
        services.AddSingleton<DevicesViewModel>();
        services.AddSingleton<IAudioDeviceService, WasapiDeviceService>();
        services.AddSingleton<IHardwareMonitor>(sp => WindowsHardware.CreateMonitor(loggerFactory: sp.GetRequiredService<ILoggerFactory>(), more: [new PlaybackTelemetryProvider()]));
        AddVerification(services);
        configure?.Invoke(services);
        _services = services.BuildServiceProvider();

        _log = _services.GetRequiredService<ILoggerFactory>().CreateLogger("App");
        _log.LogInformation("NoiseTrace {Version} starting (portable: {Portable})", AppInfo.Version, paths.IsPortable);

        var settings = Settings.Current;
        var appearance = _services.GetRequiredService<AppearanceService>();
        appearance.SetLanguage(settings.Language ?? Loc.SystemDefault());
        appearance.SetTheme(settings.Theme);
        RegisterShortcuts();
    }

    /// <summary>The texts of all modules; those of the app itself are always there.</summary>
    private static JsonLocalizer RegisterTexts(JsonLocalizer texts) => texts
        .RegisterAssembly(typeof(AudioText).Assembly).RegisterAssembly(typeof(HardwareText).Assembly).RegisterAssembly(typeof(WindowsHardware).Assembly)
        .RegisterAssembly(typeof(GuidedTestRunner).Assembly).RegisterAssembly(typeof(ProbeServer).Assembly)
        .RegisterAssembly(typeof(ScenarioCatalog).Assembly).RegisterAssembly(typeof(MapAnalyzer).Assembly)
        .RegisterAssembly(typeof(SessionStore).Assembly).RegisterAssembly(typeof(ReportExporter).Assembly).RegisterAssembly(typeof(FeatureExtractor).Assembly)
        .RegisterAssembly(typeof(VerificationRun).Assembly).RegisterAssembly(typeof(VerificationEngine).Assembly);

    /// <summary>The sound of a recording, or null when only the measurements were kept.</summary>
    private static string? SoundOf(ISessionStore sessions, Guid id) => sessions.GetManifest(id) is { HasAudio: true } ? sessions.Load(id).AudioPath : null;

    /// <summary>
    /// The hardware validation centre. The page works only with the interfaces, so this is the one place that knows who carries out the
    /// checks, keeps the runs and writes the packages.
    /// </summary>
    private static void AddVerification(IServiceCollection services)
    {
        services.AddSingleton<AppVerificationHost>();
        services.AddSingleton<IVerificationHost>(sp => sp.GetRequiredService<AppVerificationHost>());
        services.AddSingleton<VerificationService>();
        services.AddSingleton<VerificationExportViewModel>();
        services.AddSingleton<VerificationViewModel>();

        services.AddSingleton<ISpeakerOutput, WasapiSpeakerOutput>();
        services.AddSingleton<IVerificationStore>(sp =>
        {
            var paths = sp.GetRequiredService<AppPaths>();
            return new VerificationStore(Path.Combine(paths.DataRoot, "Validation"), AppVerificationHost.TemporaryRoot(paths), sp.GetRequiredService<ISessionStore>(), sp.GetRequiredService<ILogger<VerificationStore>>());
        });
        services.AddSingleton<IVerificationRunner>(sp =>
        {
            var (exporter, analyzer) = (sp.GetRequiredService<ReportExporter>(), sp.GetRequiredService<ISessionAnalyzer>());
            // The order of the list is the order in which the checks run: what asks for attention comes last.
            ICheck[] checks =
            [
                .. EngineChecks.Create(exporter, analyzer, Loc.Current, () => sp.GetRequiredService<AppVerificationHost>().IsMinimized),
                .. SoundChainChecks.All,
                .. PhoneChecks.Create(sp.GetRequiredService<IProbeServer>(), () => ProbeViewModel.Options(sp.GetRequiredService<AppPaths>(), sp.GetRequiredService<ISettingsStore>().Current), Loc.Current),
                .. NoiseChecks.Create(analyzer, Loc.Current),
            ];
            return new VerificationRunner(checks, sp.GetRequiredService<IVerificationHost>, sp.GetRequiredService<IVerificationStore>(), log: sp.GetRequiredService<ILogger<VerificationRunner>>());
        });
        services.AddSingleton<IVerificationPackages>(sp => new VerificationPackages(audioPath: id => SoundOf(sp.GetRequiredService<ISessionStore>(), id), english: RegisterTexts(new JsonLocalizer().RegisterAssembly(typeof(Loc).Assembly).RegisterAssembly(typeof(Terms).Assembly))));
    }

    public IServiceProvider Services => _services;
    public ISettingsStore Settings => _services.GetRequiredService<ISettingsStore>();
    public ShellViewModel Shell => _services.GetRequiredService<ShellViewModel>();

    public MainWindow CreateMainWindow()
    {
        Dispatcher.UIThread.UnhandledException += OnUiException;
        TaskScheduler.UnobservedTaskException += OnTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnFatalException;

        var start = Enum.TryParse<PageId>(Settings.Current.LastPage, out var last) ? last : PageId.Overview;
        Shell.Navigate(start);
        var window = new MainWindow(Shell, Settings, _services.GetRequiredService<ShortcutRegistry>(), _services.GetRequiredService<StatusBarViewModel>(), _services.GetRequiredService<DemoViewModel>());
        window.FilesDropped += paths => _ = AnalyseFilesAsync(paths);
        var checks = _services.GetRequiredService<AppVerificationHost>();
        window.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Controls.Window.WindowStateProperty) checks.IsMinimized = window.WindowState == Avalonia.Controls.WindowState.Minimized; };
        _services.GetRequiredService<FileDialogs>().Owner = window;
        _services.GetRequiredService<ChartPictures>().Attach(window);
        _ = _services.GetRequiredService<MonitorService>().StartHardwareAsync();
        _ = RecoverAsync();
        // A recording sent from the phone is analysed like a dropped file.
        var files = _services.GetRequiredService<FilesViewModel>();
        _services.GetRequiredService<IProbeServer>().RecordingReceived += r => Dispatcher.UIThread.Post(() => files.AddReceived(r));
        files.ResumeReceived(ProbeViewModel.ReceivedFolder(_services.GetRequiredService<AppPaths>()));
        return window;
    }

    /// <summary>Analyses sound files that were dropped into the window or named on the command line.</summary>
    public Task AnalyseFilesAsync(IReadOnlyList<string> paths) => _services.GetRequiredService<FilesViewModel>().AddAsync(paths);

    public async Task EnterDemoAsync(string? scenario)
    {
        var demo = _services.GetRequiredService<DemoViewModel>();
        await demo.EnterCommand.ExecuteAsync(null);
        if (demo.Scenarios.FirstOrDefault(s => Equals(s.Value, scenario)) is { } choice) demo.Scenario = choice;
    }

    /// <summary>The validation centre first: it removes its own temporary recordings, which must not come back as recordings of the user.</summary>
    private async Task RecoverAsync()
    {
        await RecoverValidationsAsync();
        await RecoverRecordingsAsync();
    }

    /// <summary>Completes recordings that a crash or a power failure has cut off.</summary>
    private async Task RecoverRecordingsAsync()
    {
        try
        {
            var recovered = await Task.Run(() => _services.GetRequiredService<ISessionStore>().RecoverInterrupted());
            if (recovered.Count == 0) return;
            _log.LogInformation("{Count} interrupted recordings recovered", recovered.Count);
            Shell.Toast(Loc.T("recording.recovered", recovered.Count), StatusKind.Accent);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.LogWarning(e, "Interrupted recordings could not be recovered");
        }
    }

    /// <summary>Marks runs of the validation centre that were cut off. The store also removes the files and recordings they have left behind.</summary>
    private async Task RecoverValidationsAsync()
    {
        try
        {
            var cutOff = await Task.Run(() => _services.GetRequiredService<IVerificationStore>().RecoverInterrupted());
            if (cutOff.Count > 0) _log.LogInformation("{Count} interrupted validations kept", cutOff.Count);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.LogWarning(e, "Interrupted validations could not be recovered");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Dispatcher.UIThread.UnhandledException -= OnUiException;
        TaskScheduler.UnobservedTaskException -= OnTaskException;
        AppDomain.CurrentDomain.UnhandledException -= OnFatalException;
        _log.LogInformation("Shutting down");
        // Some services only support asynchronous disposal; give them a bounded time so closing the window never hangs. A running
        // recording comes first: nothing else, such as a phone that no longer answers, may use up its time.
        var (recording, validation) = (_services.GetRequiredService<SessionRecording>(), _services.GetRequiredService<VerificationService>());
        Task.Run(async () =>
        {
            try { await recording.DisposeAsync(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.LogError(e, "The running recording could not be finished; the next start completes it"); }
            await validation.DisposeAsync(); // while everything it works with is still there
            await _services.DisposeAsync();
        }).Wait(TimeSpan.FromSeconds(5));
    }

    /// <param name="chosen">Folder from the settings, which may be on a drive that is not connected now.</param>
    /// <param name="usual">Used without a choice and when the chosen folder cannot be opened.</param>
    /// <param name="log">For the store.</param>
    private static SessionStore OpenLibrary(string? chosen, string usual, ILogger log)
    {
        var options = new SessionStoreOptions { RedactionContext = RedactionContext.FromEnvironment(Loc.Current) };
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            try { return new SessionStore(chosen, options, log); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                log.LogError(e, "The library folder from the settings cannot be opened; the usual one is used");
            }
        }
        return new SessionStore(usual, options, log);
    }

    private static PageViewModel CreatePage(IServiceProvider services, PageId page) => page switch
    {
        PageId.Settings => services.GetRequiredService<SettingsViewModel>(),
        PageId.Overview => services.GetRequiredService<OverviewViewModel>(),
        PageId.Live => services.GetRequiredService<LiveViewModel>(),
        PageId.Spectrum => services.GetRequiredService<SpectrumViewModel>(),
        PageId.Diagnostics => services.GetRequiredService<DiagnosticsViewModel>(),
        PageId.Compare => services.GetRequiredService<CompareViewModel>(),
        PageId.Map => services.GetRequiredService<MapViewModel>(),
        PageId.History => services.GetRequiredService<HistoryViewModel>(),
        PageId.Devices => services.GetRequiredService<DevicesViewModel>(),
        PageId.Files => services.GetRequiredService<FilesViewModel>(),
        PageId.Verification => services.GetRequiredService<VerificationViewModel>(),
        _ => throw new ArgumentOutOfRangeException(nameof(page), page, null),
    };

    private void RegisterShortcuts()
    {
        var registry = _services.GetRequiredService<ShortcutRegistry>();
        var shell = Shell;
        for (var i = 0; i < 9; i++)
        {
            var page = (PageId)i;
            bool Open() { shell.Navigate(page); return true; }
            registry.Add(Key.D1 + i, KeyModifiers.Control, i == 0 ? "shortcuts.pages" : null, "Ctrl+1 … 9", Open);
            registry.Add(Key.NumPad1 + i, KeyModifiers.Control, null, "", Open);
        }
        foreach (var key in new[] { Key.D0, Key.NumPad0 })
            registry.Add(key, KeyModifiers.Control, key == Key.D0 ? "shortcuts.verification" : null, "Ctrl+0", () => { shell.Navigate(PageId.Verification); return true; });
        registry.Add(Key.OemComma, KeyModifiers.Control, "shortcuts.settings", "Ctrl+,", () => { shell.Navigate(PageId.Settings); return true; });
        registry.Add(Key.O, KeyModifiers.Control, "shortcuts.files", "Ctrl+O", () =>
        {
            shell.Navigate(PageId.Files);
            _services.GetRequiredService<FilesViewModel>().ChooseCommand.Execute(null);
            return true;
        });
        var monitor = _services.GetRequiredService<MonitorService>();
        var recording = _services.GetRequiredService<RecordingService>();
        registry.Add(Key.F5, KeyModifiers.None, "shortcuts.listen", "F5", () => { monitor.ToggleListeningCommand.Execute(null); return true; });
        registry.Add(Key.F6, KeyModifiers.None, "shortcuts.freeze", "F6", () => { if (!monitor.IsListening) return false; monitor.IsPaused = !monitor.IsPaused; return true; });
        registry.Add(Key.F8, KeyModifiers.None, "shortcuts.mark", "F8", () => { if (!recording.IsRecording) return false; recording.Mark(EventKind.NoiseStarted); return true; });
        registry.Add(Key.F9, KeyModifiers.None, "shortcuts.record", "F9", () => { if (!recording.ToggleCommand.CanExecute(null)) return false; recording.ToggleCommand.Execute(null); return true; });
        registry.Add(Key.F1, KeyModifiers.None, "shortcuts.help", "F1", () => { shell.IsShortcutHelpOpen = !shell.IsShortcutHelpOpen; return true; });
    }

    private void OnUiException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log.LogError(e.Exception, "Unhandled exception on the UI thread");
        e.Handled = true;
        _ = Shell.ShowErrorAsync(Loc.T("error.unhandled.title"), Loc.T("error.unhandled.message"), e.Exception.ToString());
    }

    private void OnTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _log.LogError(e.Exception, "Unobserved task exception");
        e.SetObserved();
    }

    private void OnFatalException(object sender, UnhandledExceptionEventArgs e) =>
        _log.LogCritical(e.ExceptionObject as Exception, "Fatal exception");
}
