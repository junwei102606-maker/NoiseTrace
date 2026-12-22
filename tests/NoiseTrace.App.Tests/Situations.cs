using Microsoft.Extensions.DependencyInjection;
using NAudio.Wave;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Audio;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Engine;
using NoiseTrace.Probe;
using NoiseTrace.App.Localization;
using Avalonia.VisualTree;

namespace NoiseTrace.App.Tests;

/// <summary>The states the window can be in. Together they show every page, tab and panel with and without content.</summary>
public enum Situation
{
    Fresh, NoMicrophone, NoSensors, Listening, Recording, PlayingFile, Demo, DemoLaptop, PhonePairing, PhoneConfirming, PhoneStreaming, GuidedTest, GuidedResult, Map, Library, Overlays, Validation, ValidationRunning, ValidationResult, ValidationDemo,
}

/// <summary>Brings the app into a <see cref="Situation"/> and names the views that are worth looking at there.</summary>
internal sealed class SituationHost : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("noisetrace-situation-").FullName;
    private readonly Thread? _microphone;
    private volatile bool _closing;
    private string? _file;
    private ValidationScenes? _validation;

    public SituationHost(Situation situation)
    {
        Situation = situation;
        Dialogs = new QuietDialogs(_folder);
        Test = new TestHost(s => s.AddSingleton<FileDialogs>(Dialogs).AddSingleton<Func<string, ISoundPlayer>>(_ => _ => Player.Problem is { } problem ? throw problem : Player), hardware: situation is Situation.NoSensors or Situation.NoMicrophone ? FakeHardware.Without() : null);
        if (situation == Situation.NoMicrophone)
        {
            Test.Devices.List.Clear();
            Test.Devices.OpensNothing = true;
            Test.Devices.RaiseChanged();
        }
        else
        {
            // Plays a quiet whine in noise into whatever source is open, at the speed of real sound.
            _microphone = new Thread(Feed) { IsBackground = true };
            _microphone.Start();
        }
        Views = [.. Prepare()];
    }

    public Situation Situation { get; }
    public TestHost Test { get; }
    public QuietDialogs Dialogs { get; }
    public SilentPlayer Player { get; } = new();
    public IReadOnlyList<(string Name, Action Show)> Views { get; }
    public T Get<T>() where T : notnull => Test.Host.Services.GetRequiredService<T>();

    private IEnumerable<(string, Action)> Prepare()
    {
        switch (Situation)
        {
            case Situation.Fresh or Situation.NoSensors:
                break;
            case Situation.NoMicrophone:
                Listen(() => Test.Monitor.HasIssue);
                break;
            case Situation.Listening:
                Listen();
                break;
            case Situation.Recording:
                Listen();
                Get<RecordingService>().ToggleCommand.Execute(null);
                TestHost.Wait(() => Get<RecordingService>().IsRecording);
                break;
            case Situation.PlayingFile:
                _ = Test.Monitor.PlayFileAsync(_file = Wav("A rather long file name of a recording from the living room (copy 2).wav", 600));
                TestHost.Wait(() => Test.Monitor.HasSignal);
                break;
            case Situation.Demo:
                Demo("gpu-coil-whine");
                break;
            case Situation.DemoLaptop:
                Demo("laptop-charger-buzz");
                break;
            case Situation.PhonePairing or Situation.PhoneConfirming or Situation.PhoneStreaming:
                return Phone();
            case Situation.GuidedTest:
                return Guided();
            case Situation.GuidedResult:
                return GuidedResult();
            case Situation.Map:
                return Map();
            case Situation.Library:
                return Library();
            case Situation.Overlays:
                return Overlays();
            case Situation.Validation or Situation.ValidationRunning or Situation.ValidationResult or Situation.ValidationDemo:
                if (Situation == Situation.ValidationDemo) Demo("gpu-coil-whine");
                return (_validation = new ValidationScenes(this)).Views();
        }
        return Pages();
    }

    /// <summary>Goes back to the situation after something was used that has changed it.</summary>
    public void Restore()
    {
        _validation?.Stop(); // it keeps the microphone while it runs
        var (demo, recording, phone, monitor) = (Get<DemoViewModel>(), Get<RecordingService>(), Get<ProbeViewModel>(), Test.Monitor);
        Get<AppearanceService>().SetLanguage("en");
        monitor.IsPaused = false;
        var scenario = Situation switch
        {
            Situation.Demo or Situation.GuidedTest or Situation.GuidedResult or Situation.Map or Situation.ValidationDemo => "gpu-coil-whine",
            Situation.DemoLaptop => "laptop-charger-buzz",
            _ => null,
        };
        // Whatever was started last has to arrive first.
        var settled = Environment.TickCount64 + 50;
        TestHost.Wait(() => !monitor.IsBusy && phone.Status.State == Test.Probe.Status.State && !phone.SwitchOffCommand.IsRunning && !phone.SwitchOnCommand.IsRunning && Environment.TickCount64 > settled);
        if (demo.IsOn && scenario is null)
        {
            demo.ExitCommand.Execute(null);
            TestHost.Wait(() => !demo.IsOn && !monitor.IsBusy);
        }
        if (Situation is not (Situation.Recording or Situation.GuidedTest or Situation.Map) && recording.IsRecording)
        {
            var stop = recording.StopAsync();
            TestHost.Wait(() => stop.IsCompleted && !recording.IsRecording);
        }
        switch (Situation)
        {
            case Situation.Fresh or Situation.NoSensors or Situation.Library or Situation.PhonePairing or Situation.PhoneConfirming or Situation.Validation or Situation.ValidationRunning or Situation.ValidationResult:
                if (monitor.IsListening) monitor.ToggleListeningCommand.Execute(null);
                TestHost.Wait(() => !monitor.IsListening && !monitor.IsBusy);
                if (Situation == Situation.PhonePairing)
                {
                    if (phone.IsOff) phone.SwitchOnCommand.Execute(null);
                    if (!phone.HasPhones) Test.Probe.Pair(new ProbeDevice { Id = "a", Name = "Phone", LastSeen = DateTimeOffset.UtcNow });
                    TestHost.Wait(() => phone.IsPairing && phone.HasPhones);
                }
                if (Situation == Situation.PhoneConfirming && !phone.IsConfirming)
                {
                    if (phone.IsOff) phone.SwitchOnCommand.Execute(null);
                    TestHost.Wait(() => phone.IsOn);
                    Test.Probe.Ask("4821");
                    TestHost.Wait(() => phone.IsConfirming);
                }
                break;
            case Situation.Overlays:
                break;
            case Situation.NoMicrophone:
                if (!monitor.IsListening) Listen(() => monitor.HasIssue);
                break;
            case Situation.Listening or Situation.Recording:
                if (!monitor.IsRunning) Listen();
                if (Situation == Situation.Recording && !recording.IsRecording)
                {
                    recording.ToggleCommand.Execute(null);
                    TestHost.Wait(() => recording.IsRecording);
                }
                break;
            case Situation.PlayingFile:
                if (monitor.SourceKind == AudioSourceKind.File) break;
                _ = monitor.PlayFileAsync(_file!);
                TestHost.Wait(() => monitor.IsRunning);
                break;
            case Situation.PhoneStreaming:
                if (phone.IsPhoneConnected && monitor.IsPhone) break;
                if (phone.IsOff) phone.SwitchOnCommand.Execute(null);
                TestHost.Wait(() => phone.IsOn);
                Test.Probe.Set(Test.Probe.Status with { State = ProbeState.Streaming, SampleRate = 48000 });
                TestHost.Wait(() => phone.IsPhoneConnected && !monitor.IsBusy);
                if (!monitor.IsPhone) _ = monitor.StartPhoneAsync();
                TestHost.Wait(() => monitor.IsPhone && monitor.IsRunning);
                break;
            default:
                if (demo.IsOn && monitor.IsRunning) break;
                if (demo.IsOn) Listen(); else Demo(scenario!);
                break;
        }
    }

    /// <summary>All pages where the situation concerns all of them, otherwise those that look different in it.</summary>
    private IEnumerable<(string, Action)> Pages()
    {
        PageId[] pages = Situation switch
        {
            Situation.NoSensors or Situation.DemoLaptop => [PageId.Overview, PageId.Live, PageId.Diagnostics, PageId.Devices],
            Situation.PlayingFile or Situation.Listening => [PageId.Overview, PageId.Live, PageId.Spectrum, PageId.Diagnostics],
            Situation.Recording => [PageId.Live, PageId.Diagnostics, PageId.Map, PageId.History, PageId.Devices],
            _ => Enum.GetValues<PageId>(),
        };
        foreach (var page in pages) yield return ($"{page}", () => Test.Host.Shell.Navigate(page, page == PageId.Devices ? 0 : null));
        if (pages.Contains(PageId.Files)) yield return ("Devices-phone", () => Test.Host.Shell.Navigate(PageId.Devices, 1));
    }

    private void Listen(Func<bool>? until = null)
    {
        Test.Monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(until ?? (() => Test.Monitor.HasSignal && Test.Monitor.IsRunning));
    }

    private void Demo(string scenario)
    {
        var demo = Get<DemoViewModel>();
        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && Test.Monitor.IsRunning && Test.Monitor.Telemetry is not null, 10000);
        demo.Scenario = demo.Scenarios.First(s => Equals(s.Value, scenario));
        TestHost.Wait(() => Test.Monitor.HasSignal && Test.Monitor.Hardware.Sensors.Any(s => s.Role == SensorRole.BatteryLevel) == scenario.StartsWith("laptop", StringComparison.Ordinal));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private IEnumerable<(string, Action)> Phone()
    {
        var phone = Get<ProbeViewModel>();
        void Show() => Test.Host.Shell.Navigate(PageId.Devices, 1);
        Show();
        phone.SwitchOnCommand.Execute(null);
        TestHost.Wait(() => phone.ShowQr);
        Test.Probe.Pair(new ProbeDevice { Id = "a", Name = "The phone with the long name that somebody typed in", LastSeen = DateTimeOffset.UtcNow });
        TestHost.Wait(() => phone.HasPhones);
        if (Situation == Situation.PhonePairing) return [("Pairing", Show), ("Expired", () => { Show(); Test.Probe.PairingRemaining = TimeSpan.Zero; TestHost.Wait(() => phone.IsExpired); })];
        Test.Probe.Ask("4821");
        TestHost.Wait(() => phone.IsConfirming);
        if (Situation == Situation.PhoneConfirming) return [("Confirming", Show)];
        phone.ConfirmPairingCommand.Execute(null);
        Test.Probe.Set(Test.Probe.Status with
        {
            State = ProbeState.Streaming, SampleRate = 48000, LatencyMs = 1063, RoundTripMs = 208, DriftPpm = -112.4, Gaps = 12345, PageHidden = true,
            Client = new ProbeClientInfo { Browser = ProbeBrowserFamily.SamsungInternet, Platform = "Android", AutoGainControl = Tristate.Yes, CaptureSource = ProbeCaptureSource.TestSignal },
        });
        TestHost.Wait(() => Test.Monitor is { IsListening: true, IsPhone: true, IsBusy: false });
        return [("Streaming", Show), ("Live", () => Test.Host.Shell.Navigate(PageId.Live)), ("Overview", () => Test.Host.Shell.Navigate(PageId.Overview)),
            ("Diagnostics", () => Prepared("fan"))];
    }

    private DiagnosticsViewModel Prepared(string test)
    {
        var wizard = Get<DiagnosticsViewModel>();
        Test.Host.Shell.Navigate(PageId.Diagnostics);
        if (!wizard.IsPrepare || wizard.Selected!.Definition.Id != test) wizard.ChooseCommand.Execute(wizard.Tests.First(t => t.Definition.Id == test));
        return wizard;
    }

    private IEnumerable<(string, Action)> Guided()
    {
        Demo("gpu-coil-whine");
        var wizard = Get<DiagnosticsViewModel>();
        void Run()
        {
            Prepared("electrical").StartCommand.Execute(null);
            TestHost.Wait(() => wizard.NeedsConfirm);
        }
        return
        [
            ("Prepare", () => { Prepared("custom"); if (Test.Monitor.IsRunning && !wizard.HasRoomResult) { wizard.CheckRoomCommand.Execute(null); TestHost.Wait(() => wizard.HasRoomResult, 12000); } }),
            ("Instruction", () => { Test.Host.Shell.Navigate(PageId.Diagnostics); if (!wizard.IsRunningStage) Run(); else if (!wizard.IsInstruction) wizard.RedoCommand.Execute(null); }),
            ("Measuring", () =>
            {
                Test.Host.Shell.Navigate(PageId.Diagnostics);
                if (!wizard.IsRunningStage) Run();
                if (wizard.IsMeasuring) return;
                TestHost.Wait(() => Get<RecordingService>().Engine.Elapsed > 0.2);
                wizard.ConfirmCommand.Execute(null);
            }),
        ];
    }

    private IEnumerable<(string, Action)> GuidedResult()
    {
        Demo("gpu-coil-whine");
        var wizard = Get<DiagnosticsViewModel>();
        void Measure()
        {
            wizard = Prepared("custom");
            (wizard.CustomA, wizard.CustomB, wizard.CustomSeconds, wizard.Rounds) = ("Desktop with all programs closed and nothing else running at all", "Game", 10, 1);
            wizard.StartCommand.Execute(null);
            for (var i = 0; i < 2; i++)
            {
                TestHost.Wait(() => wizard.NeedsConfirm, 20000);
                wizard.ConfirmCommand.Execute(null);
            }
            TestHost.Wait(() => wizard.IsResult, 60000);
        }
        Measure();
        return [("Result", () => { Test.Host.Shell.Navigate(PageId.Diagnostics); if (!wizard.IsResult) Measure(); })];
    }

    private IEnumerable<(string, Action)> Map()
    {
        Demo("gpu-coil-whine");
        var map = Get<MapViewModel>();
        void Measure(params string[] ids)
        {
            foreach (var id in ids)
            {
                map.MeasureCommand.Execute(map.Positions.First(p => p.Position.Id == id));
                TestHost.Wait(() => !map.IsMeasuring, 20000);
            }
        }
        // The buttons of a running map appear with the first measurement; it does not have to be finished for that.
        void Begin()
        {
            map.MeasureCommand.Execute(map.Positions[0]);
            map.CancelMeasureCommand.Execute(null);
        }
        Test.Host.Shell.Navigate(PageId.Map);
        Measure("front", "gpu", "front");
        return
        [
            ("Measured", () => { Test.Host.Shell.Navigate(PageId.Map); map.CancelMeasureCommand.Execute(null); if (!map.IsSession) Begin(); }),
            ("Measuring", () => { Test.Host.Shell.Navigate(PageId.Map); if (!map.IsMeasuring) map.MeasureCommand.Execute(map.Positions[1]); }),
        ];
    }

    /// <summary>What opens above the page: questions, messages, lists of a button.</summary>
    private IEnumerable<(string, Action)> Overlays()
    {
        var (shell, recording) = (Test.Host.Shell, Get<RecordingService>());
        void Open(PageId page, string button)
        {
            shell.Navigate(page);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var opener = Test.Window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Name == button && b.IsEffectivelyVisible);
            if (!opener.Flyout!.IsOpen) opener.Flyout.ShowAt(opener);
        }
        // One view after the other: each closes what the one before has opened.
        void Close()
        {
            shell.Dialog?.CancelCommand.Execute(null);
            shell.IsShortcutHelpOpen = false;
            foreach (var button in Test.Window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Where(b => b.Flyout is { IsOpen: true }).ToList()) button.Flyout!.Hide();
        }
        Listen();
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording && recording.Engine.Elapsed > 2);
        var stop = recording.StopAsync();
        TestHost.Wait(() => stop.IsCompleted && !recording.IsRecording);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
        shell.Navigate(PageId.History);
        TestHost.Wait(() => Get<HistoryViewModel>().HasSession);
        return
        [
            ("Export", () => { Close(); Open(PageId.History, "ExportButton"); }),
            ("Marks", () => { Close(); Open(PageId.Live, "MarkButton"); }),
            ("Help", () => { Close(); Open(PageId.Live, "HelpButton"); }),
            ("Shortcuts", () => { Close(); shell.IsShortcutHelpOpen = true; }),
            ("Question", () => { Close(); _ = shell.ConfirmAsync(Loc.T("history.delete.title", new string('W', 118)), Loc.T("history.delete.message"), Loc.T("history.delete"), danger: true); }),
            ("Error", () => { Close(); _ = shell.ShowErrorAsync(Loc.T("error.unhandled.title"), Loc.T("error.unhandled.message"), string.Join('\n', Enumerable.Repeat("   at NoiseTrace.App.Tests.SituationHost.Overlays() in a/very/long/path/to/a/file/with/a/long/name.cs:line 123", 30))); }),
            ("Message", () => { Close(); shell.Toast(Loc.T("files.finished", "VID_20261220_210500_noise behind the desk near the window (final version 3) edited.wav"), Controls.StatusKind.Accent, Loc.T("recording.showResult"), () => { }); }),
        ];
    }

    /// <summary>Many recordings of every kind and age with names of every length.</summary>
    private IEnumerable<(string, Action)> Library()
    {
        var store = Get<ISessionStore>();
        Demo("gpu-coil-whine");
        var recording = Get<RecordingService>();
        Test.Host.Settings.Current.SaveAudioByDefault = true;
        recording.Start(new RecordingRequest { SaveAudio = true, Name = "Graphics card whines while the game shows its menu, side panel open, microphone on the desk" });
        TestHost.Wait(() => recording.IsRecording && recording.Engine.Elapsed > 2);
        recording.Mark(EventKind.LoadStarted);
        recording.CustomMark = "A note of my own that is as long as the field allows, which is eighty characters";
        recording.MarkCustomCommand.Execute(null);
        TestHost.Wait(() => recording.Engine.Elapsed > 14, 20000);
        var stop = recording.StopAsync();
        TestHost.Wait(() => stop.IsCompleted, 10000);
        var simulated = stop.Result!.Id;
        Get<DemoViewModel>().ExitCommand.Execute(null);
        TestHost.Wait(() => !Get<DemoViewModel>().IsOn && !Test.Monitor.IsBusy);

        Test.Host.Settings.Current.KeepImportedAudio = true;
        _ = Test.Host.AnalyseFilesAsync([Wav("VID_20261220_210500_noise behind the desk near the window (final version 3) edited.wav", 20)]);
        TestHost.Wait(() => store.List().Any(m => m is { Kind: SessionKind.ImportedAudio, Headline: not null }), 30000);
        var imported = store.List().Single(m => m.Kind == SessionKind.ImportedAudio).Id;
        // One that cannot be read stays in the queue until it is dismissed.
        var letter = Path.Combine(_folder, "Not a sound at all, but with a name that is much longer than the name of a file should be.mp3");
        File.WriteAllText(letter, "Dear reader, this is not a sound file.");
        void Fail()
        {
            var files = Get<FilesViewModel>();
            if (!files.HasJobs) _ = Test.Host.AnalyseFilesAsync([letter]);
            TestHost.Wait(() => files.Jobs.Any(j => j.IsFailed), 30000);
        }
        for (var i = 0; i < 30; i++)
        {
            var manifest = new SessionManifest { Id = Guid.NewGuid(), Name = i % 7 == 0 ? "" : $"Recording number {i}", CreatedUtc = DateTimeOffset.UtcNow.AddDays(-1 - i), State = SessionState.Recording };
            store.BeginSession(manifest, AnalysisConfig.ForSampleRate(48000), [], new RecordingOptions()).CompleteAsync().Wait();
        }
        var history = Get<HistoryViewModel>();
        void Open(Guid id, HistoryTab tab)
        {
            Test.Host.Shell.Navigate(PageId.History, new OpenRecording(id, tab));
            TestHost.Wait(() => history.Session?.Manifest.Id == id && history.Tab == (int)tab && (tab != HistoryTab.Analysis || history.HasReport), 60000);
        }
        void Compared()
        {
            Open(imported, HistoryTab.Parts);
            if (history.Session!.Parts.HasResult) return;
            history.Session.Parts.Drag(new TimeRange(1, 9));
            history.Session.Parts.Drag(new TimeRange(11, 19));
            TestHost.Wait(() => history.Session.Parts.HasResult, 10000);
        }
        return
        [
            .. Enum.GetValues<HistoryTab>().Select(t => ($"Simulated-{t}", (Action)(() => Open(simulated, t)))),
            .. new[] { HistoryTab.Charts, HistoryTab.Analysis, HistoryTab.Frequencies }.Select(t => ($"File-{t}", (Action)(() => Open(imported, t)))),
            ("File-Parts", Compared),
            ("Compare", () =>
            {
                var compare = Get<CompareViewModel>();
                Test.Host.Shell.Navigate(PageId.Compare);
                TestHost.Wait(() => compare.HasEnough && compare.SelectedA is not null);
                compare.SelectedA = compare.Sessions.First(s => Equals(s.Value, simulated));
                compare.SelectedB = compare.Sessions.First(s => Equals(s.Value, imported));
                TestHost.Wait(() => compare is { HasResult: true, IsBusy: false }, 10000);
            }),
            ("Files", () => { Test.Host.Shell.Navigate(PageId.Files); Fail(); TestHost.Wait(() => Get<FilesViewModel>().HasResults); }),
        ];
    }

    /// <summary>A quiet high tone in noise that starts after a third of the time.</summary>
    public string Wav(string name, double seconds)
    {
        var path = Path.Combine(_folder, name);
        using var writer = new WaveFileWriter(path, new WaveFormat(48000, 16, 1));
        var random = new Random(3);
        for (var n = 0; n < seconds * 48000; n++)
            writer.WriteSample((float)(0.004 * (random.NextDouble() - 0.5) + (n > seconds * 16000 ? 0.02 : 0.002) * Math.Sin(2 * Math.PI * 8200 * n / 48000.0)));
        return path;
    }

    private void Feed()
    {
        var random = new Random(4);
        var block = new float[480];
        long n = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!_closing)
        {
            for (; n < clock.Elapsed.TotalSeconds * 48000; n += block.Length)
            {
                for (var i = 0; i < block.Length; i++) block[i] = (float)(0.004 * (random.NextDouble() - 0.5) + 0.02 * Math.Sin(2 * Math.PI * 8200 * (n + i) / 48000.0));
                Test?.Devices.Last?.Write(block);
                Test?.Probe.Last?.Write(block);
            }
            Thread.Sleep(8);
        }
    }

    public void Dispose()
    {
        _closing = true;
        _microphone?.Join();
        Test.Dispose();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }
}

/// <summary>File dialogs that count how often they were opened and are answered with "Cancel" unless told otherwise.</summary>
internal sealed class QuietDialogs(string folder) : FileDialogs
{
    public int Opened { get; private set; }
    public bool Accepts { get; set; }
    public string LastName { get; private set; } = "";
    public override void ShowFolder(string path) => Opened++;
    public override Task<string?> OpenAsync(string titleKey, string typeKey, params string[] patterns) { Opened++; return Task.FromResult<string?>(null); }
    public override Task<IReadOnlyList<string>> OpenManyAsync(string titleKey, string typeKey, params string[] patterns) { Opened++; return Task.FromResult<IReadOnlyList<string>>([]); }
    public override Task<string?> SaveAsync(string titleKey, string suggestedName, string typeKey, string extension)
    {
        Opened++;
        LastName = suggestedName;
        return Task.FromResult(Accepts ? Path.Combine(folder, suggestedName) : null);
    }
}

/// <summary>Pretends to play; nothing is heard while the tests run.</summary>
internal sealed class SilentPlayer : ISoundPlayer
{
    /// <summary>What goes wrong when the sound is opened.</summary>
    public Exception? Problem { get; set; }
    public event Action? Ended;
    public bool IsPlaying { get; private set; }
    public double Position { get; private set; }
    public void Play(double? from = null, double? to = null) { Position = from ?? Position; IsPlaying = true; }
    public void Pause() => IsPlaying = false;
    public void Seek(double seconds) => Position = seconds;
    public void End() { IsPlaying = false; Ended?.Invoke(); }
    public ValueTask DisposeAsync() { IsPlaying = false; return ValueTask.CompletedTask; }
}
