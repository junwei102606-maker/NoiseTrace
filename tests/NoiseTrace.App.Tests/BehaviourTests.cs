using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.App.Tests;

/// <summary>What happens when people do things in an unusual order: change the source, leave, stop, click twice.</summary>
public class BehaviourTests
{
    private static void Run(int milliseconds)
    {
        var end = Environment.TickCount64 + milliseconds;
        TestHost.Wait(() => Environment.TickCount64 > end, milliseconds + 5000);
    }

    /// <summary>A guided test can be ended in the top bar as well. What was measured must not be lost for that.</summary>
    [AvaloniaTheory]
    [InlineData("finish recording")]
    [InlineData("stop listening")]
    public void Guided_test_that_is_ended_elsewhere_still_shows_its_result(string how)
    {
        using var host = new SituationHost(Situation.Demo);
        var (wizard, recording) = (host.Get<DiagnosticsViewModel>(), host.Get<RecordingService>());
        host.Test.Host.Shell.Navigate(PageId.Diagnostics);
        wizard.ChooseCommand.Execute(wizard.Tests.First(t => t.IsCustom));
        wizard.StartCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording && recording.Engine.Elapsed > 6, 15000);
        if (how == "finish recording") recording.ToggleCommand.Execute(null);
        else host.Test.Monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => wizard.IsResult, 30000);
        Assert.NotNull(wizard.Report);
        Assert.Single(host.Get<ISessionStore>().List());
    }

    [AvaloniaFact]
    public void Leaving_the_demo_leaves_nothing_of_it_on_any_page()
    {
        using var host = new SituationHost(Situation.Demo);
        var (demo, live, map, wizard, monitor) = (host.Get<DemoViewModel>(), host.Get<LiveViewModel>(), host.Get<MapViewModel>(), host.Get<DiagnosticsViewModel>(), host.Test.Monitor);
        host.Test.Host.Shell.Navigate(PageId.Live);
        demo.Load = demo.Workloads.First(w => Equals(w.Value, Simulation.Workload.Game));
        TestHost.Wait(() => live.HasTones, 15000);
        host.Test.Host.Shell.Navigate(PageId.Diagnostics);
        wizard.ChooseCommand.Execute(wizard.Tests.First(t => t.IsCustom));
        wizard.CheckRoomCommand.Execute(null);
        TestHost.Wait(() => wizard.HasRoomResult, 12000);
        host.Test.Host.Shell.Navigate(PageId.Map);
        map.MeasureCommand.Execute(map.Positions[0]);
        TestHost.Wait(() => !map.IsMeasuring, 20000);
        Assert.Contains(map.Positions, p => p.IsMeasured);

        demo.ExitCommand.Execute(null);
        TestHost.Wait(() => !demo.IsOn && !monitor.IsBusy, 10000);
        Assert.DoesNotContain(map.Positions, p => p.IsMeasured);
        Assert.Null(map.Result);
        Assert.False(wizard.HasRoomResult);
        Assert.True(wizard.IsCatalog);
        Assert.Empty(live.Tones);
        Assert.Empty(monitor.ActiveTones);
        Assert.Null(monitor.Health);
        Assert.Equal(0, monitor.Samples.SamplesWritten);
        Assert.False(monitor.IsSimulatedSound);
        foreach (var page in Enum.GetValues<PageId>().Except([PageId.History])) // the recording of the map stays there, with its label
        {
            host.Test.Host.Shell.Navigate(page);
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(Texts(host.Test.Window), t => t.Contains("imulated micro") || t.Contains("SIMULATED") || t.Contains("(simulated)"));
        }
    }

    private static List<string> Texts(Window window) => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];

    /// <summary>Real sound under the "simulated" label would be as wrong as the other way round.</summary>
    [AvaloniaFact]
    public void A_real_source_ends_the_demo_and_the_demo_never_starts_with_the_real_microphone()
    {
        using var host = new SituationHost(Situation.Demo);
        var (demo, monitor) = (host.Get<DemoViewModel>(), host.Test.Monitor);
        _ = monitor.PlayFileAsync(host.Wav("real.wav", 30));
        TestHost.Wait(() => monitor.SourceKind == AudioSourceKind.File && monitor.IsRunning, 10000);
        Assert.False(demo.IsOn);
        Assert.Same(host.Test.Hardware, monitor.Hardware);
        Assert.False(monitor.IsSimulatedSound);

        // The microphone is still being opened when the demo is chosen.
        monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => !monitor.IsListening && !monitor.IsBusy);
        monitor.ToggleListeningCommand.Execute(null);
        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && monitor.IsRunning && !monitor.IsBusy, 10000);
        Assert.Equal(AudioSourceKind.Simulator, monitor.SourceKind);
        Assert.True(monitor.IsSimulatedSound);
    }

    [AvaloniaFact]
    public void Another_source_ends_the_recording_instead_of_being_mixed_into_it()
    {
        using var host = new SituationHost(Situation.Recording);
        var (recording, store) = (host.Get<RecordingService>(), host.Get<ISessionStore>());
        TestHost.Wait(() => recording.Engine.Elapsed > 1);
        _ = host.Test.Monitor.PlayFileAsync(host.Wav("other.wav", 30));
        TestHost.Wait(() => !recording.IsRecording && host.Test.Monitor.SourceKind == AudioSourceKind.File && host.Test.Monitor.IsRunning, 10000);
        var saved = Assert.Single(store.List());
        Assert.Equal((SessionState.Complete, AudioSourceKind.Microphone), (saved.State, saved.Audio.Kind));
        Assert.InRange(saved.DurationSeconds, 0.9, 6);
        // The new source can be recorded right away.
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
    }

    [AvaloniaFact]
    public void Quick_changes_of_the_microphone_end_with_the_last_choice()
    {
        using var test = new TestHost();
        test.Devices.List.Add(new AudioDeviceInfo { Id = "mic2", Name = "Second" });
        test.Devices.List.Add(new AudioDeviceInfo { Id = "mic3", Name = "Third" });
        test.Devices.RaiseChanged();
        TestHost.Wait(() => test.Monitor.DeviceChoices.Count == 4);
        test.Monitor.ToggleListeningCommand.Execute(null);
        foreach (var choice in test.Monitor.DeviceChoices.Skip(1).ToList()) test.Monitor.SelectedDevice = choice;
        TestHost.Wait(() => test.Devices.Opened.Count == 4 && !test.Monitor.IsBusy && test.Monitor.IsRunning);
        Assert.Equal("mic3", test.Devices.Opened[^1]);
    }

    [AvaloniaFact]
    public void Repeated_clicks_and_a_new_language_and_theme_do_not_disturb_a_recording()
    {
        using var host = new SituationHost(Situation.Listening);
        var (recording, store, appearance) = (host.Get<RecordingService>(), host.Get<ISessionStore>(), host.Get<AppearanceService>());
        var window = host.Test.Window;
        void Press(Key key) => window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        for (var i = 0; i < 3; i++) Press(Key.F9);
        TestHost.Wait(() => recording.IsRecording);
        for (var i = 0; i < 6; i++)
        {
            appearance.SetLanguage(i % 2 == 0 ? "zh-CN" : "en");
            appearance.SetTheme(i % 2 == 0 ? ThemePreference.Light : ThemePreference.Dark);
            host.Test.Host.Shell.Navigate((PageId)i);
            Run(150);
        }
        Assert.True(recording.IsRecording);
        for (var i = 0; i < 5; i++) Press(Key.F9);
        // Every press starts or finishes one; none is lost, mixed or left open.
        TestHost.Wait(() => !recording.IsRecording && store.List() is { Count: 4 } all && all.All(m => m.State == SessionState.Complete));
        Assert.InRange(store.List().Max(m => m.DurationSeconds), 0.8, 20);
        Assert.Null(host.Test.Host.Shell.Dialog);
    }

    [AvaloniaFact]
    public void Closing_the_window_completes_the_recording()
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-close-").FullName;
        using var test = new TestHost(folder: folder);
        var demo = test.Host.Services.GetRequiredService<DemoViewModel>();
        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && test.Monitor.IsRunning, 10000);
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording && recording.Engine.Elapsed > 2);
        test.Window.Close();
        test.Host.Dispose();
        using var store = new Storage.SessionStore(Path.Combine(folder, "Sessions"));
        var saved = Assert.Single(store.List());
        Assert.Equal((SessionState.Complete, DataOrigin.Simulated), (saved.State, saved.Origin));
        Assert.True(saved.DurationSeconds > 1.5);
    }

    [AvaloniaFact]
    public void Export_panel_follows_the_settings_and_every_file_name_is_safe_and_labelled()
    {
        using var host = new SituationHost(Situation.Demo);
        var (history, export, recording) = (host.Get<HistoryViewModel>(), host.Get<HistoryViewModel>().Export, host.Get<RecordingService>());
        Assert.False(export.HideDevices);
        var settings = host.Get<SettingsViewModel>();
        (settings.RedactDevices, settings.RedactUsers) = (true, false);
        Assert.Equal((true, false), (export.HideDevices, export.HideUsers));
        export.HideUsers = true;
        settings.FftSize = settings.FftSize == SettingsViewModel.FftSizes[0] ? SettingsViewModel.FftSizes[1] : SettingsViewModel.FftSizes[0];
        Assert.True(export.HideUsers); // a setting that has nothing to do with it leaves the choice alone

        recording.Start(new Engine.RecordingRequest { Name = $"Desk of {Environment.UserName}: test?", SaveAudio = true });
        TestHost.Wait(() => recording.IsRecording && recording.Engine.Elapsed > 1);
        var stop = recording.StopAsync();
        TestHost.Wait(() => stop.IsCompleted);
        host.Test.Host.Shell.Navigate(PageId.History, stop.Result!.Id);
        TestHost.Wait(() => history.HasSession);
        Assert.True(history.IsSimulated);
        foreach (var kind in export.Kinds)
        {
            export.Kind = kind;
            export.ExportCommand.Execute(null);
            Assert.Contains("SIMULATED", host.Dialogs.LastName);
            Assert.DoesNotContain(Environment.UserName, host.Dialogs.LastName, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(-1, host.Dialogs.LastName.IndexOfAny(Path.GetInvalidFileNameChars()));
        }
    }

    [AvaloniaFact]
    public void Comparison_says_why_there_is_none_and_marks_simulated_recordings()
    {
        using var host = new SituationHost(Situation.Library);
        var (compare, history) = (host.Get<CompareViewModel>(), host.Get<HistoryViewModel>());
        host.Views.Single(v => v.Name == "Compare").Show();
        host.Get<AppearanceService>().SetLanguage("en");
        Assert.Contains("Simulated data", compare.SelectedA!.Text);
        Assert.DoesNotContain("Simulated data", compare.SelectedB!.Text);
        Assert.Equal(true, compare.ShowsSimulatedData);
        var (a, b) = (compare.SelectedA, compare.SelectedB);
        compare.SelectedB = a;
        Assert.StartsWith("The same recording", compare.Problem);
        Assert.False(compare.HasResult);
        compare.SelectedB = b;
        TestHost.Wait(() => compare.HasResult, 10000);
        Assert.Null(compare.Problem);

        // A new name reaches the lists although the entries stay the same ones.
        host.Test.Host.Shell.Navigate(PageId.History, (Guid)a.Value!);
        TestHost.Wait(() => history.Session?.Manifest.Id == (Guid)a.Value!);
        history.EditedName = "Renamed";
        host.Test.Host.Shell.Navigate(PageId.Compare);
        TestHost.Wait(() => compare.SelectedA!.Text.StartsWith("Renamed", StringComparison.Ordinal));
        Assert.Same(a, compare.SelectedA);

        // Files that have disappeared are explained too.
        var folder = Directory.GetDirectories(Path.Combine(host.Get<AppPaths>().DefaultSessionDirectory)).Single(d => d.Contains(((Guid)b!.Value!).ToString("N"), StringComparison.OrdinalIgnoreCase) || d.Contains(b.Value.ToString()!, StringComparison.OrdinalIgnoreCase));
        foreach (var file in Directory.GetFiles(folder).Where(f => !f.EndsWith("manifest.json", StringComparison.Ordinal))) File.WriteAllText(file, "x");
        compare.SelectedB = a;
        compare.SelectedB = b;
        TestHost.Wait(() => compare is { IsBusy: false, Problem: not null }, 10000);
        Assert.StartsWith("These recordings cannot", compare.Problem);
    }

    [AvaloniaFact]
    public void Playback_starts_where_the_user_clicked_and_a_missing_speaker_is_explained()
    {
        using var host = new SituationHost(Situation.Library);
        host.Views.Single(v => v.Name == "Simulated-Charts").Show();
        var session = host.Get<HistoryViewModel>().Session!;
        session.SeekTo(5);
        session.TogglePlayCommand.Execute(null);
        TestHost.Wait(() => session.IsPlaying);
        Assert.Equal(5, host.Player.Position);
        session.TogglePlayCommand.Execute(null);
        Assert.False(session.IsPlaying);

        host.Views.Single(v => v.Name == "File-Charts").Show();
        session = host.Get<HistoryViewModel>().Session!;
        host.Player.Problem = new System.Runtime.InteropServices.COMException("no endpoint");
        session.TogglePlayCommand.Execute(null);
        TestHost.Wait(() => host.Test.Host.Shell.Dialog is not null);
        Assert.Equal(Loc.T("session.playFailed"), host.Test.Host.Shell.Dialog!.Title);
        Assert.False(session.IsPlaying);
    }

    [AvaloniaFact]
    public void A_question_takes_the_keyboard_and_gives_it_back()
    {
        using var test = new TestHost();
        test.Host.Shell.Navigate(PageId.Settings);
        Run(50);
        var before = test.Window.GetVisualDescendants().OfType<Button>().First(b => b.Command == test.Host.Services.GetRequiredService<SettingsViewModel>().ResetCommand);
        before.Focus();
        before.Command!.Execute(null);
        TestHost.Wait(() => test.Host.Shell.Dialog is not null);
        Run(50);
        var scrim = test.Window.FindControl<Panel>("DialogScrim")!;
        IInputElement? Focused() => test.Window.FocusManager!.GetFocusedElement();
        bool InDialog() => Focused() is Visual v && scrim.IsVisualAncestorOf(v);
        Assert.True(InDialog());
        Assert.Equal(Loc.T("common.cancel"), (Focused() as Button)?.Content); // Enter must not reset anything
        for (var i = 0; i < 5; i++)
        {
            test.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(InDialog());
        }
        test.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        TestHost.Wait(() => test.Host.Shell.Dialog is null);
        Run(50);
        Assert.Same(before, Focused());
    }

    [AvaloniaFact]
    public void Tab_key_goes_through_the_window_in_the_order_people_see()
    {
        using var test = new TestHost();
        test.Host.Services.GetRequiredService<AppearanceService>().SetLanguage("en");
        test.Window.Width = 1400;
        test.Host.Shell.Navigate(PageId.Overview);
        Run(50);
        test.Window.FocusManager!.Focus(null);
        var names = new List<string>();
        for (var i = 0; i < 15; i++)
        {
            test.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            if (test.Window.FocusManager.GetFocusedElement() is Control c) names.Add(Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(c).GetName());
        }
        Assert.Equal(["Overview", "Live monitor", "Spectrum", "Diagnostics", "Analyse a file", "Compare", "Acoustic map", "History", "Devices", "Validation", "Settings", "Collapse or expand the navigation", "Start listening", "Start listening", "Use a phone"], names);
    }

    [AvaloniaFact]
    public void A_number_that_cannot_be_used_is_replaced_by_the_one_that_is()
    {
        using var test = new TestHost();
        var wizard = test.Host.Services.GetRequiredService<DiagnosticsViewModel>();
        test.Host.Shell.Navigate(PageId.Diagnostics);
        wizard.ChooseCommand.Execute(wizard.Tests.First(t => t.IsCustom));
        Run(50);
        var box = test.Window.GetVisualDescendants().OfType<NumericUpDown>().First(b => b.Name == "SecondsBox");
        foreach (var (typed, used) in new[] { ("45", 45), ("", 45), ("3", 45), ("abc", 45) })
        {
            var field = box.GetVisualDescendants().OfType<TextBox>().First();
            field.Focus();
            field.SelectAll();
            test.Window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
            test.Window.KeyTextInput(typed);
            test.Window.GetVisualDescendants().OfType<ToggleSwitch>().First(b => b.IsEffectivelyVisible).Focus();
            Run(30);
            Assert.Equal((used, (decimal?)used, $"{used}"), (wizard.CustomSeconds, box.Value, field.Text));
        }
    }

    /// <summary>The phone lies in the notes of its recordings; notes are part of every report, so they have to be visible.</summary>
    [AvaloniaFact]
    public void Notes_that_came_with_a_recording_can_be_read_and_changed()
    {
        using var test = new TestHost();
        var (store, history) = (test.Host.Services.GetRequiredService<ISessionStore>(), test.Host.Services.GetRequiredService<HistoryViewModel>());
        Guid Add(string notes)
        {
            var manifest = new SessionManifest { Id = Guid.NewGuid(), Name = "Phone", Notes = notes, CreatedUtc = DateTimeOffset.UtcNow, State = SessionState.Recording };
            store.BeginSession(manifest, Core.Signal.AnalysisConfig.ForSampleRate(48000), [], new RecordingOptions()).CompleteAsync().Wait(TestContext.Current.CancellationToken);
            return manifest.Id;
        }
        var (with, without) = (Add("Position of the phone: Back"), Add(""));
        test.Host.Shell.Navigate(PageId.History, without);
        TestHost.Wait(() => history.Session?.Manifest.Id == without);
        var box = test.Window.GetVisualDescendants().OfType<TextBox>().First(b => b.Name == "NotesBox");
        Assert.False(box.IsEffectivelyVisible);
        test.Host.Shell.Navigate(PageId.History, with);
        TestHost.Wait(() => history.Session?.Manifest.Id == with && box.IsEffectivelyVisible);
        Assert.Equal("Position of the phone: Back", box.Text);
        box.Text = "Behind the desk";
        test.Host.Shell.Navigate(PageId.Overview);
        Assert.Equal("Behind the desk", store.GetManifest(with)!.Notes);

        history.Search = "nothing like this";
        test.Host.Shell.Navigate(PageId.History);
        TestHost.Wait(() => history is { HasNoMatch: true, IsEmpty: false });
        history.Search = "behind";
        TestHost.Wait(() => history.Items.Count == 1);
        Assert.Equal(with, history.Items[0].Id);
    }

    [AvaloniaFact]
    public void Own_choice_of_sensors_survives_the_demo()
    {
        using var test = new TestHost();
        var (devices, demo) = (test.Host.Services.GetRequiredService<DevicesViewModel>(), test.Host.Services.GetRequiredService<DemoViewModel>());
        test.Host.Shell.Navigate(PageId.Devices);
        devices.Groups[0].Sensors[1].IsShownLive = false;
        var own = test.Host.Settings.Current.TimelineSensorIds.ToList();
        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && devices.Groups.Count > 1, 10000);
        devices.Groups[0].Sensors[0].IsShownLive ^= true;
        devices.ChooseAutomaticallyCommand.Execute(null);
        Assert.False(devices.HasOwnChoice);
        demo.ExitCommand.Execute(null);
        TestHost.Wait(() => !demo.IsOn, 10000);
        Assert.Equal(own, test.Host.Settings.Current.TimelineSensorIds);
        Assert.True(devices.HasOwnChoice);
    }

    [AvaloniaFact]
    public void Names_made_by_the_app_follow_the_language()
    {
        using var host = new SituationHost(Situation.DemoLaptop);
        var (appearance, wizard, overview) = (host.Get<AppearanceService>(), host.Get<DiagnosticsViewModel>(), host.Get<OverviewViewModel>());
        appearance.SetLanguage("en");
        host.Test.Host.Shell.Navigate(PageId.Diagnostics);
        wizard.ChooseCommand.Execute(wizard.Tests.First(t => t.IsCustom));
        Assert.Equal(("Before", "After"), (wizard.CustomA, wizard.CustomB));
        wizard.CustomB = "My own words";
        host.Test.Host.Shell.Navigate(PageId.Overview);
        appearance.SetLanguage("zh-CN");
        Assert.Equal(("之前", "My own words"), (wizard.CustomA, wizard.CustomB));
        Assert.All(overview.Components, c => Assert.StartsWith("模拟", c.Model));
        appearance.SetLanguage("en");
        Assert.All(overview.Components, c => Assert.DoesNotContain("模拟", c.Model));
        Assert.Equal("Before", wizard.CustomA);
    }

    [AvaloniaFact]
    public void Sound_formats_are_written_in_words()
    {
        Loc.Current.SetLanguage("zh-CN");
        Assert.Equal("48000 Hz / 32 位浮点 / 单声道", FormatText.Of("48000 Hz / 32-bit float / 1 ch"));
        Assert.Equal("WAV, 16 位, 44100 Hz, 双声道", FormatText.Of("WAV, 16-bit, 44100 Hz, 2 ch"));
        Loc.Current.SetLanguage("en");
        Assert.Equal("48000 Hz / 24-bit / 6 channels", FormatText.Of("48000 Hz / 24-bit / 6 ch"));
        Assert.Equal("", FormatText.Of(""));
    }

    /// <summary>Contrast of 4.5 : 1 is the least for text of normal size (WCAG 2, level AA). Text of disabled controls is exempt.</summary>
    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Texts_have_enough_contrast(string theme)
    {
        var variant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        Color Of(string name) => Application.Current!.TryGetResource($"Nt{name}Color", variant, out var value) && value is Color c ? c : throw new InvalidOperationException(name);
        static double Luminance(Color c)
        {
            static double Part(byte b) => b / 255.0 is var s && s <= 0.03928 ? s / 12.92 : Math.Pow((b / 255.0 + 0.055) / 1.055, 2.4);
            return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        }
        double Contrast(string text, string surface) => (Luminance(Of(text)), Luminance(Of(surface))) is var (a, b) && a > b ? (a + 0.05) / (b + 0.05) : (b + 0.05) / (a + 0.05);
        string[] texts = ["TextPrimary", "TextSecondary", "TextMuted", "Accent", "Violet", "Attention", "Critical", "Info"];
        var pairs = texts.SelectMany(t => new[] { "Window", "Surface", "SurfaceRaised", "SurfaceSunken" }.Select(s => (Text: t, Surface: s)))
            .Concat(new[] { "Accent", "Violet", "Attention", "Critical", "Info" }.SelectMany(k => new[] { (k, k + "Subtle"), ("TextPrimary", k + "Subtle"), ("TextSecondary", k + "Subtle") }))
            .Concat([("OnAccent", "Accent"), ("OnAccent", "AccentHover"), ("OnAccent", "AccentPressed"), ("OnCritical", "Critical"), ("TextPrimary", "Control"), ("TextSecondary", "Control")]);
        Assert.Equal([], pairs.Select(p => (Pair: $"{p.Item1} on {p.Item2}", Value: Contrast(p.Item1, p.Item2))).Where(p => p.Value < 4.5).Select(p => $"{p.Pair}: {p.Value:0.00}"));
    }
}
