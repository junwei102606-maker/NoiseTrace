using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.App.Views;
using NoiseTrace.Audio;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Settings;
using NoiseTrace.Probe;
using NoiseTrace.Verification;

[assembly: AvaloniaTestApplication(typeof(NoiseTrace.App.Tests.TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)] // one UI thread, one shared language setting

namespace NoiseTrace.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();
}

/// <summary>Collects binding warnings, which Avalonia only logs.</summary>
internal sealed class BindingLog : ILogSink
{
    public ConcurrentQueue<string> Messages { get; } = new();
    public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area == LogArea.Binding;
    public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Messages.Enqueue(messageTemplate);
    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
        Messages.Enqueue($"{source}: {messageTemplate} | {string.Join(" | ", propertyValues)}");
}

internal sealed class FakeHardware : IHardwareMonitor
{
    public static readonly SensorDescriptor Power = new()
    {
        Id = "fake/gpu/power", Hardware = HardwareKind.Gpu, HardwareName = "Test GPU", Kind = SensorKind.Power, Role = SensorRole.GpuPower,
        Name = "Power", Unit = "W", Provider = "Test", Origin = DataOrigin.Simulated,
    };

    public DataOrigin Origin => DataOrigin.Simulated;
    public MachineInfo Machine { get; init; } = new() { CpuName = "Test processor 7950X 16-Core", GpuNames = ["Test graphics card 4080 with a long name", "Test graphics"], TotalMemoryMegabytes = 32680, OsDescription = "Windows 11 Pro 26H2 (26300.1000)" };
    public bool IsElevated => false;
    public bool IsRunning { get; private set; }
    public TimeSpan Interval { get; private set; }
    /// <summary>A PC that offers no reading at all.</summary>
    public static FakeHardware Without() => new() { Known = [], Machine = new MachineInfo() };
    /// <summary>The search for sensors; none are known before it has ended.</summary>
    public Task Discovery { get; init; } = Task.CompletedTask;
    private IReadOnlyList<SensorDescriptor> Known { get; init; } = [Power, Power with { Id = "fake/gpu/temp", Kind = SensorKind.Temperature, Role = SensorRole.GpuTemperature, Unit = "°C" }];
    public IReadOnlyList<SensorDescriptor> Sensors => Discovery.IsCompleted ? Known : [];
    public IReadOnlyList<UnavailableSensor> Unavailable { get; } = [new(SensorRole.CpuTemperature, HardwareKind.Cpu, UnavailableReason.NeedsDriver)];
    public IReadOnlyList<ProviderStatus> Providers => [];
    public TelemetrySample? Latest => null;
    public event Action<TelemetrySample>? SampleAvailable;
    public event Action<PowerEvent>? PowerEventOccurred { add { } remove { } }
    public Task InitializeAsync(CancellationToken cancellationToken = default) => Discovery;
    public Task StartAsync(TimeSpan interval, CancellationToken cancellationToken = default) { IsRunning = true; Interval = interval; return Task.CompletedTask; }
    public Task StopAsync() { IsRunning = false; return Task.CompletedTask; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public void Push(double time, params float[] values) => SampleAvailable?.Invoke(new TelemetrySample(time, values));
}

internal sealed class FakeDevices : IAudioDeviceService
{
    public List<AudioDeviceInfo> List { get; } = [Device];
    public void RaiseChanged() => DevicesChanged?.Invoke();
    public static readonly AudioDeviceInfo Device = new() { Id = "mic1", Name = "Test microphone", IsDefault = true, Origin = DataOrigin.Simulated };
    public ManualAudioSource? Last { get; private set; }
    public List<string?> Opened { get; } = [];
    public IReadOnlyList<AudioDeviceInfo> GetDevices() => [.. List];
    public AudioDeviceInfo? GetDefaultDevice() => Device;
    public event Action? DevicesChanged;
    public IAudioSource Open(string? deviceId, AudioCaptureOptions options)
    {
        Opened.Add(deviceId);
        var source = new ManualAudioSource(Device, 48000);
        if (!OpensNothing) return Last = source;
        source.StatusChanged += s => { if (s.State == AudioSourceState.Running) source.SetStatus(x => x with { State = AudioSourceState.Recovering, Issue = AudioIssue.DeviceNotFound }); };
        return source;
    }
    /// <summary>No microphone is connected: listening starts, but only waits for one.</summary>
    public bool OpensNothing { get; set; }
    public int SettingsOpened { get; private set; }
    public Tristate MicrophoneAccessAllowed => Tristate.Yes;
    public bool OpenPrivacySettings() { SettingsOpened++; return true; }
    public bool OpenSoundSettings() { SettingsOpened++; return true; }
    public void Dispose() { }
}

/// <summary>A probe server without network: the test plays the phone.</summary>
internal sealed class FakeProbe : IProbeServer
{
    public ProbeStatus Status { get; private set; } = new();
    public PairingInfo? Pairing { get; private set; }
    public TimeSpan PairingRemaining { get; set; } = TimeSpan.FromSeconds(272);
    public PendingConfirmation? PendingConfirmation { get; private set; }
    public bool? Answer { get; private set; }
    public int Starts { get; private set; }
    public event Action<ProbeStatus>? StatusChanged;
    public event Action<PendingConfirmation>? ConfirmationRequested;
    public event Action<ProbePositionAnnouncement>? PositionAnnounced { add { } remove { } }
    public event Action<PairingInfo?>? PairingChanged;
    public IReadOnlyList<LanInterfaceInfo> GetCandidateInterfaces() => [];
    public Task StartAsync(ProbeServerOptions options, CancellationToken cancellationToken = default)
    {
        Starts++;
        var qr = Net.Codecrete.QrCodeGenerator.QrCode.EncodeText("https://192.168.1.20:51234/#t=0123456789abcdef", Net.Codecrete.QrCodeGenerator.QrCode.Ecc.Medium);
        var modules = new bool[qr.Size, qr.Size];
        for (var y = 0; y < qr.Size; y++) for (var x = 0; x < qr.Size; x++) modules[y, x] = qr.GetModule(x, y);
        PairingChanged?.Invoke(Pairing = new PairingInfo { Url = "https://192.168.1.20:51234/#t=0123456789abcdef", QrModules = modules });
        Set(new ProbeStatus { State = ProbeState.Listening, Origin = "https://192.168.1.20:51234", CertificateSha256 = "AB:CD:EF:01:23:45" });
        return Task.CompletedTask;
    }
    public void Set(ProbeStatus status) => StatusChanged?.Invoke(Status = status);
    public void Ask(string code)
    {
        PendingConfirmation = new PendingConfirmation(code, new ProbeClientInfo { Browser = ProbeBrowserFamily.Chrome, Platform = "Android", RemoteAddress = "192.168.1.31" }, 0, (_, ok) => { Answer = ok; return true; });
        ConfirmationRequested?.Invoke(PendingConfirmation);
        Set(Status with { State = ProbeState.AwaitingConfirmation, ConfirmCode = code });
    }
    public Task StopAsync() { Set(new ProbeStatus()); return Task.CompletedTask; }
    /// <summary>Requests that leave no other trace here.</summary>
    public int Requests { get; private set; }
    public PairingInfo RegeneratePairing() { Requests++; return Pairing!; }
    public void Disconnect() => Requests++;
    public void SetPositions(IReadOnlyList<ProbePosition> positions) { }
    public ProbeMap? Map { get; private set; }
    public void SetMap(ProbeMap map) => Map = map;
    public event Action<ProbeMeasurementRequest>? MeasurementRequested;
    public void AskToMeasure(ProbeMeasurementRequest request) => MeasurementRequested?.Invoke(request);
    public event Action<ProbeRecording>? RecordingReceived;
    public void Receive(ProbeRecording recording) => RecordingReceived?.Invoke(recording);
    public IReadOnlyList<ProbeDevice> PairedDevices { get; private set; } = [];
    public event Action? PairedDevicesChanged;
    public void Pair(ProbeDevice device) { PairedDevices = [.. PairedDevices, device]; PairedDevicesChanged?.Invoke(); }
    public bool ForgetDevice(string id) { PairedDevices = [.. PairedDevices.Where(d => d.Id != id)]; PairedDevicesChanged?.Invoke(); return true; }
    public ManualAudioSource? Last { get; private set; }
    public IAudioSource CreateAudioSource() => Last = new ManualAudioSource(new AudioDeviceInfo { Id = "phone", Name = "Phone", Kind = AudioSourceKind.PhoneProbe }, 48000);
    /// <summary>How long switching off takes, for example because the phone does not answer any more.</summary>
    public TimeSpan Farewell { get; set; }
    public ValueTask DisposeAsync() => new(Task.Delay(Farewell));
}

internal sealed class TestHost : IDisposable
{
    private static readonly System.Reflection.FieldInfo LanguageListeners = typeof(Core.Localization.JsonLocalizer).GetField(nameof(Core.Localization.JsonLocalizer.LanguageChanged),
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    private readonly HashSet<Delegate> _listenersBefore = [.. Listeners()];
    private readonly string _data;

    private static Delegate[] Listeners() => ((Action?)LanguageListeners.GetValue(Loc.Current))?.GetInvocationList() ?? [];

    /// <summary>
    /// The app exists once and listens to the language until it ends. Here one follows the other: without this every window of an
    /// earlier test would stay in memory and be translated again and again. Texts shared by all of them keep listening.
    /// </summary>
    private void ForgetListeners() => LanguageListeners.SetValue(Loc.Current, Delegate.Combine(
        [.. Listeners().Where(d => _listenersBefore.Contains(d) || d.Target is null or LocalizedValue || d.Target.GetType().Name == "<>c")]));

    /// <param name="configure">Replaces further services.</param>
    /// <param name="folder">Data folder to start with; deleted at the end like a new one.</param>
    /// <param name="hardware">The sensors of the PC; two by default.</param>
    public TestHost(Action<IServiceCollection>? configure = null, string? folder = null, FakeHardware? hardware = null)
    {
        Hardware = hardware ?? new FakeHardware();
        _data = folder ?? Path.Combine(Path.GetTempPath(), "noisetrace-test-" + Guid.NewGuid().ToString("N"));
        Host = new AppHost(new AppPaths(_data, false), s =>
        {
            s.AddSingleton<IHardwareMonitor>(Hardware);
            s.AddSingleton<IAudioDeviceService>(Devices);
            s.AddSingleton<IProbeServer>(Probe);
            // The real checks have tests of their own; here they would only make everything slow and depend on the PC.
            s.AddSingleton<ISpeakerOutput>(Speaker).AddSingleton<IVerificationStore>(Runs).AddSingleton<IVerificationPackages>(Packages);
            s.AddSingleton<IVerificationRunner>(sp => Checks = new ScriptedRunner(sp.GetRequiredService<IVerificationHost>(), Runs));
            configure?.Invoke(s);
        });
        Window = Host.CreateMainWindow();
        Window.Show();
        Wait(() => (Monitor.IsHardwareReady || !Hardware.Discovery.IsCompleted) && Monitor.DeviceChoices.Count > 1);
    }

    public string Folder => _data;
    public string SettingsFile => Path.Combine(_data, "settings.json");
    public FakeHardware Hardware { get; }
    public FakeDevices Devices { get; } = new();
    public FakeProbe Probe { get; } = new();
    public FakeSpeaker Speaker { get; } = new();
    public MemoryRuns Runs { get; } = new();
    public ScriptedPackages Packages { get; } = new();
    public ScriptedRunner Checks { get; private set; } = null!;
    public AppHost Host { get; }
    public MainWindow Window { get; }
    public MonitorService Monitor => Host.Services.GetRequiredService<MonitorService>();

    public static void Wait(Func<bool> condition, int milliseconds = 5000)
    {
        var end = Environment.TickCount64 + milliseconds;
        while (!condition() && Environment.TickCount64 < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(5);
        }
        Assert.True(condition(), "Condition not reached in time");
    }

    public void Dispose()
    {
        Window.Close();
        Host.Dispose();
        ForgetListeners();
        try { Directory.Delete(_data, true); } catch (IOException) { }
    }
}

public class AppTests
{
    internal static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NoiseTrace.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found");
    }

    /// <summary>The monitor of the app, not one of a test, also reads how loud this PC is playing: game sound must not be blamed on the graphics card.</summary>
    [AvaloniaFact, Trait("Category", "Hardware")]
    public async Task The_app_watches_what_the_pc_itself_is_playing()
    {
        var data = Path.Combine(Path.GetTempPath(), "noisetrace-test-" + Guid.NewGuid().ToString("N"));
        using (var host = new AppHost(new AppPaths(data, false)))
        {
            var hardware = host.Services.GetRequiredService<IHardwareMonitor>();
            await hardware.InitializeAsync(TestContext.Current.CancellationToken);
            Assert.Contains(hardware.Sensors, s => s.Role == SensorRole.PlaybackLevel);
            await hardware.DisposeAsync();
        }
        try { Directory.Delete(data, true); } catch (IOException) { }
    }

    /// <summary>All pages, and the phone behind the second tab of the devices.</summary>
    private static IEnumerable<(PageId Page, int Tab)> PagesAndPhone => Enum.GetValues<PageId>().Select(p => (p, 0)).Append((PageId.Devices, 1));

    [AvaloniaFact]
    public void Every_page_renders_in_both_languages_and_themes_without_binding_errors()
    {
        var log = new BindingLog();
        var previous = Logger.Sink;
        Logger.Sink = log;
        try
        {
            using var test = new TestHost();
            var appearance = test.Host.Services.GetRequiredService<AppearanceService>();
            foreach (var theme in new[] { ThemePreference.Dark, ThemePreference.Light })
            foreach (var language in new[] { "en", "zh-CN" })
            {
                appearance.SetTheme(theme);
                appearance.SetLanguage(language);
                foreach (var (page, tab) in PagesAndPhone)
                {
                    test.Host.Shell.Navigate(page, tab);
                    Dispatcher.UIThread.RunJobs();
                    Assert.NotNull(test.Window.CaptureRenderedFrame());
                    var texts = test.Window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
                    // A key shown instead of its text means a missing translation.
                    Assert.DoesNotContain(texts, t => Regex.IsMatch(t, @"^(app|common|nav|live|status|devices|settings|overview|spectrum|pending|audio|hardware|verify|verifyview)\.[\w.]+$"));
                }
            }
        }
        finally
        {
            Logger.Sink = previous;
        }
        Assert.True(log.Messages.IsEmpty, string.Join("\n", log.Messages.Distinct()));
    }

    [AvaloniaTheory]
    [InlineData(Situation.Demo)]
    [InlineData(Situation.GuidedTest)]
    [InlineData(Situation.Library)]
    [InlineData(Situation.Validation)]
    [InlineData(Situation.ValidationRunning)]
    [InlineData(Situation.ValidationResult)]
    public void Screen_readers_get_a_readable_name_for_every_control(Situation situation)
    {
        using var host = new SituationHost(situation);
        var test = host.Test;
        var unreadable = new SortedSet<string>();
        foreach (var (page, show) in host.Views)
        {
            show();
            Dispatcher.UIThread.RunJobs();
            test.Window.CaptureRenderedFrame();
            // Parts of a template, such as the ends of a scroll bar, belong to a control that has a name itself.
            foreach (var control in test.Window.GetVisualDescendants().OfType<Control>()
                         .Where(c => c is Button or ComboBox or TextBox or Slider or NumericUpDown or TabItem or ListBoxItem or InteractiveChart && c.IsEffectivelyVisible && c.TemplatedParent is null or ContentPresenter))
            {
                var name = ControlAutomationPeer.CreatePeerForElement(control).GetName();
                if (string.IsNullOrWhiteSpace(name) || name.Contains("Avalonia.") || name.Contains("NoiseTrace.App")) unreadable.Add($"{page}: {control.GetType().Name} '{name}' {control.Name}");
            }
        }
        Assert.Equal([], unreadable);
    }

    [AvaloniaFact]
    public void Microphone_is_not_opened_until_the_user_starts_listening()
    {
        using var test = new TestHost();
        foreach (var page in Enum.GetValues<PageId>()) test.Host.Shell.Navigate(page);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(test.Devices.Opened);

        test.Monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => test.Monitor.IsRunning);
        Assert.Single(test.Devices.Opened);
        var block = new float[480];
        for (var b = 0; b < 100; b++)
        {
            for (var i = 0; i < block.Length; i++) block[i] = 0.1f * MathF.Sin(2 * MathF.PI * 1000 * (b * 480 + i) / 48000f);
            test.Devices.Last!.Write(block, b * 0.01);
        }
        TestHost.Wait(() => Math.Abs(test.Monitor.Level.FastRmsDb + 20) < 0.5);
        Assert.True(test.Monitor.HasSignal);

        test.Monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => !test.Monitor.IsListening && !test.Monitor.IsBusy);
        Assert.Equal(AudioSourceState.Stopped, test.Monitor.Status.State);
    }

    [AvaloniaFact]
    public void Phone_probe_is_off_until_switched_on_and_needs_confirmation()
    {
        using var test = new TestHost();
        var shots = Directory.CreateDirectory(Path.Combine(Root, ".artifacts", "probe-ui")).FullName;
        void Shot(string name)
        {
            Dispatcher.UIThread.RunJobs();
            test.Window.CaptureRenderedFrame()!.Save(Path.Combine(shots, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        test.Host.Services.GetRequiredService<AppearanceService>().SetLanguage("zh-CN");
        test.Window.Width = 1280;
        test.Window.Height = 720;
        test.Host.Shell.Navigate(PageId.Devices, 1);
        Shot("1-off");
        Assert.Equal(0, test.Probe.Starts);

        var probe = test.Host.Services.GetRequiredService<ProbeViewModel>();
        probe.SwitchOnCommand.Execute(null);
        TestHost.Wait(() => probe.IsPairing && probe.ShowQr);
        Shot("2-pairing");
        test.Probe.Ask("4821");
        TestHost.Wait(() => probe.IsConfirming);
        Shot("3-confirm");
        Assert.False(test.Monitor.IsListening);
        probe.ConfirmPairingCommand.Execute(null);
        Assert.Equal(true, test.Probe.Answer);

        test.Probe.Set(test.Probe.Status with { State = ProbeState.Streaming, SampleRate = 48000, LatencyMs = 63, RoundTripMs = 8, DriftPpm = 12.4 });
        TestHost.Wait(() => test.Monitor is { IsListening: true, IsPhone: true } && !test.Monitor.IsBusy);
        Shot("4-streaming");
        Assert.Empty(test.Devices.Opened);
        probe.SwitchOffCommand.Execute(null);
        TestHost.Wait(() => probe.IsOff && !test.Monitor.IsListening);
    }

    [AvaloniaFact]
    public void Demo_mode_is_labelled_everywhere_and_never_touches_the_microphone()
    {
        using var test = new TestHost();
        var demo = test.Host.Services.GetRequiredService<DemoViewModel>();
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        test.Host.Services.GetRequiredService<AppearanceService>().SetLanguage("en");
        bool BadgeVisible() => test.Window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "SIMULATED DATA" && t.IsEffectivelyVisible);
        Assert.False(BadgeVisible());

        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && test.Monitor.IsRunning && test.Monitor.Telemetry is not null, 10000);
        Assert.Equal(DataOrigin.Simulated, test.Monitor.Hardware.Origin);
        Assert.False(test.Hardware.IsRunning);
        foreach (var page in Enum.GetValues<PageId>())
        {
            test.Host.Shell.Navigate(page);
            Dispatcher.UIThread.RunJobs();
            Assert.True(BadgeVisible(), $"No label on {page}");
        }

        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording && recording.Engine.Elapsed > 1.5);
        Assert.False(demo.CanChangeScenario);
        var stop = recording.StopAsync();
        TestHost.Wait(() => stop.IsCompleted);
        Assert.Equal(DataOrigin.Simulated, stop.Result!.Origin);

        // Desktop to laptop replaces the sensor list while running.
        demo.Scenario = demo.Scenarios.First(s => Equals(s.Value, "laptop-charger-buzz"));
        TestHost.Wait(() => test.Monitor.Hardware.Sensors.Any(s => s.Role == SensorRole.BatteryLevel) && demo.HasCharger);

        demo.ExitCommand.Execute(null);
        TestHost.Wait(() => !demo.IsOn && !test.Monitor.IsListening);
        Assert.Same(test.Hardware, test.Monitor.Hardware);
        Assert.True(test.Hardware.IsRunning);
        Dispatcher.UIThread.RunJobs();
        Assert.False(BadgeVisible());
        Assert.Empty(test.Devices.Opened);
    }

    [AvaloniaFact]
    public void Chosen_microphone_stays_selected_when_the_list_or_the_language_changes()
    {
        using var test = new TestHost();
        test.Host.Shell.Navigate(PageId.Live);
        Dispatcher.UIThread.RunJobs();
        var box = test.Window.GetVisualDescendants().OfType<ComboBox>().First(b => b.ItemsSource == test.Monitor.DeviceChoices);
        test.Monitor.SelectedDevice = test.Monitor.DeviceChoices[1];
        TestHost.Wait(() => (box.SelectedItem as Choice)?.Value as string == "mic1");

        test.Devices.List.Add(new AudioDeviceInfo { Id = "mic2", Name = "Second microphone" });
        test.Devices.RaiseChanged();
        TestHost.Wait(() => test.Monitor.DeviceChoices.Count == 3);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("mic1", (box.SelectedItem as Choice)?.Value as string);

        test.Host.Services.GetRequiredService<AppearanceService>().SetLanguage("zh-CN");
        for (var i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Assert.Equal("mic1", (box.SelectedItem as Choice)?.Value as string);

        // Unplugged: the system default is shown and used, but the choice comes back with the device.
        test.Devices.List.RemoveAll(d => d.Id == "mic1");
        test.Devices.RaiseChanged();
        TestHost.Wait(() => test.Monitor.DeviceChoices.Count == 2);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(box.SelectedItem);
        test.Devices.List.Add(FakeDevices.Device);
        test.Devices.RaiseChanged();
        TestHost.Wait(() => (box.SelectedItem as Choice)?.Value as string == "mic1");
    }

    [AvaloniaFact]
    public void Missing_readings_are_shown_as_missing_not_as_zero()
    {
        using var test = new TestHost();
        var item = new SensorItem(test.Monitor, FakeHardware.Power);
        Assert.Null(item.Value);
        test.Hardware.Push(1, 123.4f, float.NaN);
        TestHost.Wait(() => test.Monitor.Telemetry is not null);
        item.Update();
        Assert.Equal((123.4f).ToString("0.0"), item.Value);
        var temperature = new SensorItem(test.Monitor, test.Hardware.Sensors[1]);
        Assert.Null(temperature.Value);
    }

    [AvaloniaFact]
    public void Language_switch_updates_visible_text()
    {
        using var test = new TestHost();
        var appearance = test.Host.Services.GetRequiredService<AppearanceService>();
        test.Host.Shell.Navigate(PageId.Settings);
        appearance.SetLanguage("en");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(test.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Appearance");
        appearance.SetLanguage("zh-CN");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(test.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "外观");
        Assert.DoesNotContain(test.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Appearance");
    }

    [Fact]
    public void Settings_survive_a_restart_and_a_damaged_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "noisetrace-settings-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(dir, false);
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger<FileSettingsStore>.Instance;
        try
        {
            using (var store = new FileSettingsStore(paths, log))
            {
                store.Current.FftSize = 8192;
                store.Current.Theme = ThemePreference.Light;
                store.Save();
            }
            using (var store = new FileSettingsStore(paths, log))
            {
                Assert.Equal(8192, store.Current.FftSize);
                Assert.Equal(ThemePreference.Light, store.Current.Theme);
            }
            File.WriteAllText(paths.SettingsFile, "{ broken");
            using (var store = new FileSettingsStore(paths, log)) Assert.Equal(new AppSettings().FftSize, store.Current.FftSize);
            Assert.True(File.Exists(paths.SettingsFile + ".bad"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Both_languages_have_the_same_complete_set_of_texts()
    {
        var en = Loc.Current.Keys("en").ToHashSet();
        var zh = Loc.Current.Keys("zh-CN").ToHashSet();
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(zh));
        Assert.Empty(zh.Except(en));
    }

    [Fact]
    public void Every_text_key_and_icon_used_in_the_app_exists()
    {
        var app = Path.Combine(Root, "src", "NoiseTrace.App");
        var files = Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".axaml") || f.EndsWith(".cs")).ToList();
        var source = string.Join('\n', files.Select(File.ReadAllText));
        var keys = Loc.Current.Keys("en").ToHashSet();

        var used = Regex.Matches(source, @"\{l:T ([\w.]+)\}").Concat(Regex.Matches(source, @"Loc\.T\(""([\w.]+)""")).Select(m => m.Groups[1].Value).Where(k => !k.EndsWith('.')).Distinct(); // "prefix." + name is put together at run time
        Assert.Equal([], used.Except(keys));

        var icons = Regex.Matches(source, @"x:Key=""(Icon\.[\w-]+)""").Select(m => m.Groups[1].Value).ToHashSet();
        var usedIcons = Regex.Matches(source, @"(?:StaticResource |"")(Icon\.[a-z][\w-]*)").Select(m => m.Groups[1].Value).Distinct();
        Assert.Equal([], usedIcons.Except(icons));
        // A relative move after the first path would shift the rest of the picture.
        Assert.DoesNotMatch(@">[^<]* m-?\d", File.ReadAllText(Path.Combine(app, "Theme", "Icons.axaml")));
    }
}
