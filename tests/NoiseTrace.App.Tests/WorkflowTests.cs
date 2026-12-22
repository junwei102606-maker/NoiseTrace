using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.App.Views;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Core.Signal;
using NoiseTrace.Simulation;

namespace NoiseTrace.App.Tests;

/// <summary>What people do with the app from start to end, driven through the view models with the window open. Data is simulated.</summary>
public class WorkflowTests
{
    /// <summary>Answers every file dialog with a path in a folder of the test.</summary>
    private sealed class FakeDialogs(string folder) : FileDialogs
    {
        public string? Next { get; set; }
        public override Task<string?> OpenAsync(string titleKey, string typeKey, params string[] patterns) => Task.FromResult(Next);
        public override Task<string?> SaveAsync(string titleKey, string suggestedName, string typeKey, string extension)
        {
            Assert.Equal(-1, suggestedName.IndexOfAny(Path.GetInvalidFileNameChars()));
            Assert.EndsWith("." + extension, suggestedName, StringComparison.Ordinal);
            Assert.DoesNotContain(Environment.UserName, suggestedName, StringComparison.OrdinalIgnoreCase); // the name of a file travels with it
            return Task.FromResult<string?>(Next = Path.Combine(folder, suggestedName));
        }
    }

    private static string NewFolder() => Directory.CreateTempSubdirectory("noisetrace-flow-").FullName;

    private static void EnterDemo(TestHost test, string scenario)
    {
        var demo = test.Host.Services.GetRequiredService<DemoViewModel>();
        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && test.Monitor.IsRunning && test.Monitor.Telemetry is not null, 10000);
        demo.Scenario = demo.Scenarios.First(s => Equals(s.Value, scenario));
    }

    [AvaloniaFact]
    public void Record_mark_analyse_export_import_delete()
    {
        var folder = NewFolder();
        var dialogs = new FakeDialogs(folder);
        using var test = new TestHost(s => s.AddSingleton<FileDialogs>(dialogs));
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        var history = test.Host.Services.GetRequiredService<HistoryViewModel>();
        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        test.Host.Settings.Current.SaveAudioByDefault = true;
        EnterDemo(test, "gpu-coil-whine");

        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording && recording.Engine.Elapsed > 2);
        recording.Mark(EventKind.NoiseStarted);
        recording.CustomMark = "  @home: opened the case  ";
        recording.MarkCustomCommand.Execute(null);
        Assert.Equal("", recording.CustomMark);
        // While it is being written it must not be opened, exported or deleted.
        test.Host.Shell.Navigate(PageId.History);
        TestHost.Wait(() => recording.Engine.Elapsed > 8, 12000);
        Assert.Single(store.List());
        Assert.Empty(history.Items);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => !recording.IsRecording && store.List().Count == 1);

        test.Host.Shell.Navigate(PageId.History);
        TestHost.Wait(() => history.HasSession && !history.IsLoading, 10000);
        var session = history.Session!;
        Assert.Contains(session.Markers, m => m.Label == "@home: opened the case");
        Assert.True(session.ShowsSimulatedData);
        Assert.Empty(session.SelectionFigures);
        session.Selection = new TimeRange(2, 6);
        Assert.InRange(session.SelectionFigures.Count, 4, 6);
        Dispatcher.UIThread.RunJobs();
        session.RefreshTexts();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new TimeRange(2, 6), session.Selection); // the charts must not drop it

        history.AnalyseCommand.Execute(null);
        TestHost.Wait(() => history.HasReport && !history.IsAnalysing, 60000);
        history.Tab = 1;
        Dispatcher.UIThread.RunJobs();
        history.EditedName = $"Case: open / closed? {Environment.UserName}"; // not usable as a file name as it stands
        history.EditedNotes = "Secret note";
        history.CommitEditsCommand.Execute(null);
        TestHost.Wait(() => history.Items[0].Name.StartsWith("Case", StringComparison.Ordinal));
        Assert.Same(session, history.Session); // a refreshed list must not reopen the recording
        Assert.NotNull(session.Selection);

        history.Export.HideNotes = true;
        foreach (var kind in history.Export.Kinds)
        {
            history.Export.Kind = kind;
            var before = Directory.GetFiles(folder).Length;
            history.Export.ExportCommand.Execute(null);
            var export = history.Export.ExportCommand.ExecutionTask!;
            TestHost.Wait(() => export.IsCompleted, 60000);
            Assert.Null(export.Exception);
            Assert.True(Directory.GetFiles(folder).Length > before, $"{kind.Value}: {test.Host.Shell.Dialog?.Message} {test.Host.Shell.Dialog?.Details}");
        }
        Assert.Null(test.Host.Shell.Dialog);
        var files = Directory.GetFiles(folder);
        Assert.All(files, f => Assert.True(new FileInfo(f).Length > 20, f));
        Assert.True(files.Count(f => f.EndsWith(".png", StringComparison.Ordinal)) >= 4);
        foreach (var text in files.Where(f => f.EndsWith(".html", StringComparison.Ordinal) || f.EndsWith(".json", StringComparison.Ordinal)))
        {
            var content = File.ReadAllText(text);
            Assert.DoesNotContain("Secret note", content, StringComparison.Ordinal);
            Assert.Contains("imulated", content, StringComparison.Ordinal);
        }
        Assert.Equal("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(files.Single(f => f.EndsWith(".pdf", StringComparison.Ordinal))), 0, 4));

        // The exported recording comes back with everything in it and keeps its label.
        dialogs.Next = files.Single(f => f.EndsWith(AppInfo.SessionFileExtension, StringComparison.Ordinal));
        history.ImportCommand.Execute(null);
        TestHost.Wait(() => store.List().Count == 2, 20000);
        var copy = store.Load(store.List().Single(m => m.Id != session.Manifest.Id).Id);
        Assert.NotNull(copy.AudioPath);
        Assert.NotNull(copy.Analysis);
        Assert.Equal(DataOrigin.Simulated, copy.Manifest.Origin);
        Assert.Equal("", copy.Manifest.Notes);

        TestHost.Wait(() => history.Items.Count == 2 && history.HasSession, 10000);
        history.DeleteCommand.Execute(null);
        TestHost.Wait(() => test.Host.Shell.Dialog is not null);
        Assert.Equal(2, store.List().Count); // nothing is deleted before the question was answered
        test.Host.Shell.Dialog!.ConfirmCommand.Execute(null);
        TestHost.Wait(() => store.List().Count == 1 && history.Items.Count == 1, 10000);
        Directory.Delete(folder, true);
    }

    [AvaloniaFact]
    public void Guided_test_leads_from_the_question_to_a_report()
    {
        using var test = new TestHost();
        var demo = test.Host.Services.GetRequiredService<DemoViewModel>();
        var wizard = test.Host.Services.GetRequiredService<DiagnosticsViewModel>();
        EnterDemo(test, "gpu-coil-whine");
        test.Host.Shell.Navigate(PageId.Diagnostics);
        wizard.ChooseCommand.Execute(wizard.Tests.First(t => t.IsCustom));
        (wizard.CustomA, wizard.CustomB, wizard.CustomSeconds, wizard.Rounds) = ("Desktop", "Game", 10, 2);
        wizard.StartCommand.Execute(null);

        var confirmations = 0;
        var end = Environment.TickCount64 + 120_000;
        while (wizard.Stage != WizardStage.Result && Environment.TickCount64 < end)
        {
            if (wizard is { Stage: WizardStage.Running, NeedsConfirm: true })
            {
                demo.Load = demo.Workloads.First(w => Equals(w.Value, confirmations % 2 == 0 ? Workload.Idle : Workload.Game));
                confirmations++;
                wizard.ConfirmCommand.Execute(null);
            }
            var until = Environment.TickCount64 + 200;
            TestHost.Wait(() => Environment.TickCount64 > until);
        }
        Assert.Equal(WizardStage.Result, wizard.Stage);
        Assert.Equal(4, confirmations);

        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        var saved = store.Load(store.List().Single().Id);
        Assert.Equal(SessionKind.GuidedTest, saved.Manifest.Kind);
        Assert.Equal(4, saved.Segments.Count);
        var comparison = Assert.Single(saved.Analysis!.Comparisons);
        // The simulated graphics card whines under load and is nearly silent when idle.
        Assert.InRange(comparison.BroadbandDeltaDb, 8, 25);
        Assert.True(comparison.ConsistentAcrossRepeats);
        Assert.Contains(comparison.Tones, t => Math.Abs(t.FrequencyHz - 8200) < 100 && t.DeltaDb > 8);
        var tone = saved.Analysis.Findings.First(f => f.FrequencyHz is > 8100 and < 8300 && f.Kind == FindingKind.SteadyTone);
        Assert.Contains(tone.Evidence, e => e.Label.Key == "analysis.ev.situations");
    }

    /// <summary>The recording of a guided test can also be ended with F9 or by stopping the microphone. What was measured is evaluated then.</summary>
    [AvaloniaTheory]
    [InlineData(false, 2, WizardStage.Result)]
    [InlineData(true, 2, WizardStage.Result)]
    [InlineData(false, 0, WizardStage.Result)]
    public void Guided_test_ends_with_its_recording(bool stopListening, int phases, WizardStage expected)
    {
        using var test = new TestHost();
        var wizard = test.Host.Services.GetRequiredService<DiagnosticsViewModel>();
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        EnterDemo(test, "gpu-coil-whine");
        test.Host.Shell.Navigate(PageId.Diagnostics);
        wizard.ChooseCommand.Execute(wizard.Tests.First(t => t.IsCustom));
        (wizard.CustomA, wizard.CustomB, wizard.CustomSeconds, wizard.Rounds) = ("Desktop", "Game", 10, 2);
        wizard.StartCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
        for (var phase = 0; phase <= phases; phase++)
        {
            TestHost.Wait(() => wizard.NeedsConfirm, 30000);
            wizard.ConfirmCommand.Execute(null);
            TestHost.Wait(() => !wizard.NeedsConfirm);
        }
        if (stopListening) test.Monitor.ToggleListeningCommand.Execute(null);
        else recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => !recording.IsRecording && wizard.Stage is WizardStage.Result or WizardStage.Catalog, 30000);
        var until = Environment.TickCount64 + 500;
        TestHost.Wait(() => Environment.TickCount64 > until);
        Assert.Equal(expected, wizard.Stage);
        Assert.Single(test.Host.Services.GetRequiredService<ISessionStore>().List());
    }

    /// <summary>After a recording nobody should have to search for the result.</summary>
    [AvaloniaFact]
    public void The_message_after_a_recording_leads_to_its_analysis()
    {
        using var test = new TestHost();
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        var history = test.Host.Services.GetRequiredService<HistoryViewModel>();
        EnterDemo(test, "unrelated-tone");
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
        var until = Environment.TickCount64 + 6000;
        TestHost.Wait(() => Environment.TickCount64 > until, 10000);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => test.Host.Shell.ToastActionText is not null, 10000);
        test.Host.Shell.RunToastActionCommand.Execute(null);
        Assert.Null(test.Host.Shell.ToastMessage);
        Assert.Equal(PageId.History, test.Host.Shell.Current);
        TestHost.Wait(() => history.HasReport, 30000); // without a click on "Analyse"
        Assert.Equal((int)HistoryTab.Analysis, history.Tab);
    }

    [AvaloniaFact]
    public void Sensors_chosen_by_the_user_replace_the_automatic_choice_on_the_live_page()
    {
        using var test = new TestHost();
        var devices = test.Host.Services.GetRequiredService<DevicesViewModel>();
        var live = test.Host.Services.GetRequiredService<LiveViewModel>();
        test.Host.Shell.Navigate(PageId.Devices);
        Assert.False(devices.HasOwnChoice);
        var sensors = devices.Groups.SelectMany(g => g.Sensors).ToList();
        Assert.Equal(2, sensors.Count);
        Assert.All(sensors, s => Assert.True(s.IsShownLive));

        sensors[0].IsShownLive = false;
        Assert.True(devices.HasOwnChoice);
        test.Host.Shell.Navigate(PageId.Live);
        Assert.Equal([sensors[1].Descriptor.Id], live.Tiles.Select(t => t.Descriptor.Id));

        // A sensor that is not there right now is not forgotten by a change to another one.
        test.Host.Settings.Current.TimelineSensorIds.Add("usb/other");
        sensors[0].IsShownLive = true;
        Assert.Contains("usb/other", test.Host.Settings.Current.TimelineSensorIds);

        devices.ChooseAutomaticallyCommand.Execute(null);
        Assert.False(devices.HasOwnChoice);
        Assert.All(sensors, s => Assert.True(s.IsShownLive));
    }

    [AvaloniaFact]
    public void Recording_cut_off_by_a_crash_is_completed_at_the_next_start()
    {
        var root = NewFolder();
        var sessions = Path.Combine(root, "Sessions");
        var id = Guid.NewGuid();
        using (var crashed = new Storage.SessionStore(sessions))
        {
            var config = AnalysisConfig.ForSampleRate(48000);
            var recorder = crashed.BeginSession(new SessionManifest { Id = id, Name = "Cut off", CreatedUtc = DateTimeOffset.UtcNow }, config, [], new RecordingOptions());
            recorder.CompleteAsync().Wait(TestContext.Current.CancellationToken);
        }
        // What is left after a power failure: the files of the recording and a manifest that still says "recording".
        var manifest = Directory.GetFiles(sessions, "manifest.json", SearchOption.AllDirectories).Single();
        var text = File.ReadAllText(manifest);
        var cut = Regex.Replace(text, "(\"state\"\\s*:\\s*)\"complete\"", "$1\"recording\"", RegexOptions.IgnoreCase);
        Assert.NotEqual(text, cut);
        File.WriteAllText(manifest, cut);
        foreach (var index in Directory.GetFiles(sessions, "*.db*")) File.Delete(index);

        using (var test = new TestHost(folder: root))
        {
            var store = test.Host.Services.GetRequiredService<ISessionStore>();
            TestHost.Wait(() => store.GetManifest(id)?.State == SessionState.Recovered);
            TestHost.Wait(() => test.Host.Shell.ToastMessage is { Length: > 0 });
        }
    }

    [AvaloniaFact]
    public void Chart_pictures_show_the_chart_and_say_when_the_data_is_simulated()
    {
        using var test = new TestHost();
        EnterDemo(test, "gpu-coil-whine");
        test.Window.Width = 1280;
        test.Window.Height = 800;
        test.Host.Shell.Navigate(PageId.Spectrum);
        var started = Environment.TickCount64;
        TestHost.Wait(() => Environment.TickCount64 - started > 2500);
        var chart = test.Window.GetVisualDescendants().OfType<SpectrumView>().First(c => c.IsEffectivelyVisible);
        var pictures = test.Host.Services.GetRequiredService<ChartPictures>();
        using var simulated = pictures.Capture(chart);
        Assert.Equal((int)Math.Ceiling(chart.Bounds.Width), simulated.PixelSize.Width, 1.0);
        Assert.True(simulated.PixelSize.Height > chart.Bounds.Height + 30);
        Assert.True(CountColours(simulated) > 50, "The picture is empty");
        Assert.True(HasViolet(simulated), "The label for simulated data is missing");
    }

    private static uint[] Pixels(Avalonia.Media.Imaging.Bitmap bitmap)
    {
        var pixels = new uint[bitmap.PixelSize.Width * bitmap.PixelSize.Height];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { bitmap.CopyPixels(new Avalonia.PixelRect(bitmap.PixelSize), handle.AddrOfPinnedObject(), pixels.Length * 4, bitmap.PixelSize.Width * 4); }
        finally { handle.Free(); }
        return pixels;
    }

    private static int CountColours(Avalonia.Media.Imaging.Bitmap bitmap) => Pixels(bitmap).Distinct().Count();

    /// <summary>Text in the colour of the "simulated" label in the strip below the chart, at its right end.</summary>
    private static bool HasViolet(Avalonia.Media.Imaging.Bitmap bitmap)
    {
        var (width, height) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        var pixels = Pixels(bitmap);
        for (var y = height - 30; y < height; y++)
        for (var x = width - 120; x < width; x++)
        {
            var p = pixels[y * width + x];
            var (b, g, r) = ((int)(p & 255), (int)(p >> 8 & 255), (int)(p >> 16 & 255));
            if (Math.Max(b, r) - g > 50) return true;
        }
        return false;
    }
}
