using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Charts;

namespace NoiseTrace.App.Tests;

/// <summary>
/// Uses every control of every page in every situation. A control has to do something that can be noticed; one that cannot do
/// anything at the moment has to be disabled and say why. Nothing may end in an unexpected error.
/// </summary>
public class ControlTests
{
    public static TheoryData<Situation> Situations => [.. Enum.GetValues<Situation>().Except([Situation.Overlays])];

    [AvaloniaTheory]
    [MemberData(nameof(Situations))]
    public void Every_control_answers(Situation situation)
    {
        using var host = new SituationHost(situation);
        host.Get<AppearanceService>().SetLanguage("en");
        // Some controls exist in wide windows only, others only make sense there.
        (host.Test.Window.Width, host.Test.Window.Height) = situation == Situation.Demo ? (1000, 700) : (1600, 1000);
        var problems = new SortedSet<string>();
        var errors = new List<string>();
        void OnError(object? sender, DispatcherUnhandledExceptionEventArgs e) => errors.Add($"{e.Exception.GetType().Name}: {e.Exception.Message}");
        Dispatcher.UIThread.UnhandledException += OnError;
        var used = 0;
        // Where it takes long to get there only the page counts. The bars around it are the same in the other situations.
        Visual area = situation is Situation.GuidedTest or Situation.GuidedResult or Situation.Map or Situation.Library or Situation.Validation or Situation.ValidationResult ? host.Test.Window.FindControl<ContentControl>("PageHost")! : host.Test.Window;
        foreach (var (view, show) in host.Views)
        {
            Show();
            foreach (var key in Controls(area).Select(c => c.Key).ToList())
            {
                // The navigation is the same everywhere, once is enough. The entry of the page itself has nothing to do.
                if (key.StartsWith("Nav", StringComparison.Ordinal) && (situation != Situation.Fresh || view != "Settings" || key.Contains("\"Settings\""))) continue;
                Show();
                var control = Controls(area).FirstOrDefault(c => c.Key == key).Control;
                if (control is null) continue; // belongs to a list that has changed meanwhile
                if (!control.IsEffectivelyEnabled)
                {
                    if (!(ToolTip.GetShowOnDisabled(control) && ToolTip.GetTip(control) is string { Length: > 0 })) problems.Add($"{view}: {key} is disabled without a reason");
                    continue;
                }
                var (first, second) = (Snapshot(host), Later());
                if (!control.IsEffectivelyEnabled || !Use(control)) continue;
                used++;
                Dictionary<string, string> Later() { Settle(60); return Snapshot(host); }
                // What moves by itself, such as the names of the tones, is no answer.
                var moving = first.Keys.Union(second.Keys).Where(k => first.GetValueOrDefault(k) != second.GetValueOrDefault(k)).ToHashSet();
                bool Answered() => Snapshot(host) is var now && now.Keys.Union(second.Keys).Any(k => !moving.Contains(k) && now.GetValueOrDefault(k) != second.GetValueOrDefault(k));
                var end = Environment.TickCount64 + 1000;
                while (!Answered() && Environment.TickCount64 < end) Settle(30);
                if (!Answered()) problems.Add($"{view}: {key} does nothing");
                foreach (var error in errors) problems.Add($"{view}: {key} fails with {error}");
                errors.Clear();
            }

            void Show()
            {
                host.Test.Host.Shell.Dialog?.CancelCommand.Execute(null);
                foreach (var flyout in host.Test.Window.GetVisualDescendants().OfType<Button>().Select(b => b.Flyout).OfType<FlyoutBase>().Where(f => f.IsOpen)) flyout.Hide();
                host.Test.Host.Shell.IsShortcutHelpOpen = false;
                host.Test.Host.Shell.HideToast();
                host.Restore();
                show();
                Settle(20);
            }
        }
        Dispatcher.UIThread.UnhandledException -= OnError;
        Assert.True(used > 0);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static void Settle(int milliseconds)
    {
        var end = Environment.TickCount64 + milliseconds;
        do
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        } while (Environment.TickCount64 < end);
    }

    /// <summary>Everything people can use, with a name that finds it again after the page was built anew.</summary>
    private static IEnumerable<(string Key, Control Control)> Controls(Visual area)
    {
        var seen = new Dictionary<string, int>();
        foreach (var control in area.GetVisualDescendants().OfType<Control>())
        {
            if (control is not (Button or ComboBox or NumericUpDown or TabItem) || !control.IsEffectivelyVisible || control.TemplatedParent is not (null or ContentPresenter)) continue;
            var name = $"{(control.Classes.Contains("Nav") ? "Nav " : "")}{control.GetType().Name} \"{ControlAutomationPeer.CreatePeerForElement(control).GetName()}\" {control.Name}".TrimEnd();
            var number = seen[name] = seen.GetValueOrDefault(name) + 1;
            yield return (number == 1 ? name : $"{name} #{number}", control);
        }
    }

    /// <returns>False when there is nothing to choose.</returns>
    private static bool Use(Control control)
    {
        switch (control)
        {
            case ComboBox box:
                if (box.ItemCount < 2) return false;
                box.SelectedIndex = box.SelectedIndex == 0 ? 1 : 0;
                return true;
            case NumericUpDown number:
                number.Value = number.Value >= number.Maximum ? number.Value - number.Increment : (number.Value ?? number.Minimum) + number.Increment;
                return true;
            case TabItem tab:
                if (tab.IsSelected) return false;
                tab.IsSelected = true;
                return true;
            case RadioButton choice:
                if (choice.IsChecked == true) return false;
                choice.IsChecked = true;
                return true;
        }
        var peer = ControlAutomationPeer.CreatePeerForElement(control);
        if (peer.GetProvider<IToggleProvider>() is { } toggle) toggle.Toggle();
        else peer.GetProvider<IInvokeProvider>()!.Invoke();
        return true;
    }

    /// <summary>What people, files and other programs can notice of the state of the app.</summary>
    private static Dictionary<string, string> Snapshot(SituationHost host)
    {
        var (window, shell, monitor, probe) = (host.Test.Window, host.Test.Host.Shell, host.Test.Monitor, host.Test.Probe);
        var state = new Dictionary<string, string>
        {
            ["page"] = $"{shell.Current}", ["dialog"] = $"{shell.Dialog?.Title}", ["toast"] = $"{shell.ToastMessage}", ["settings"] = JsonSerializer.Serialize(host.Test.Host.Settings.Current),
            ["outside"] = $"{host.Dialogs.Opened} {host.Test.Devices.SettingsOpened} {host.Test.Devices.Opened.Count} {probe.Requests} {probe.Status.State} {probe.PairedDevices.Count} {probe.Answer}",
            ["source"] = $"{monitor.IsListening} {monitor.IsPaused} {monitor.SourceKind} {RuntimeHelpers.GetHashCode(monitor.Hardware)}", ["recording"] = $"{host.Get<RecordingService>().IsRecording}",
        };
        var numbers = new Dictionary<string, int>();
        foreach (var visual in window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
        {
            var value = visual switch
            {
                TextBlock text when !text.Classes.Contains("Numeric") => text.Text,
                ToggleButton button => $"{button.IsChecked}",
                ComboBox box => $"{box.SelectedIndex} {box.SelectedItem}",
                NumericUpDown field => $"{field.Value}",
                TextBox box => box.Text ?? "",
                TabItem tab => $"{tab.IsSelected}",
                Button { Flyout: { } flyout } => $"{flyout.IsOpen}",
                SpectrumView chart => $"{chart.ViewMinHz} {chart.ViewMaxHz}",
                TimelineView chart => $"{chart.ViewStart} {chart.ViewEnd}",
                BandBarsView chart => $"{chart.Mode}",
                _ => null,
            };
            if (value is null) continue;
            var number = numbers[visual.GetType().Name] = numbers.GetValueOrDefault(visual.GetType().Name) + 1;
            state[$"{visual.GetType().Name} {number}"] = value;
        }
        return state;
    }
}
