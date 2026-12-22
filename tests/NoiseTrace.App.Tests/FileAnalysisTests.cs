using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NAudio.Wave;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.App.Views;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.App.Tests;

/// <summary>Sound files from the drop zone to the exported report, with the real decoder, window open.</summary>
public sealed class FileAnalysisTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("noisetrace-files-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class FakeDialogs(string folder) : FileDialogs
    {
        public IReadOnlyList<string> Choice { get; set; } = [];
        public override Task<IReadOnlyList<string>> OpenManyAsync(string titleKey, string typeKey, params string[] patterns)
        {
            Assert.Contains("*.mp3", patterns);
            return Task.FromResult(Choice);
        }
        public override Task<string?> SaveAsync(string titleKey, string suggestedName, string typeKey, string extension) => Task.FromResult<string?>(Path.Combine(folder, "report." + extension));
    }

    /// <summary>Quiet noise with a low tone, joined by a high tone after half the time. Right channel in opposite phase.</summary>
    private sealed class Whine(int rate, double seconds) : IWaveProvider
    {
        private readonly Random _random = new(3);
        private long _n;
        public WaveFormat WaveFormat { get; } = new(rate, 16, 2);
        public int Read(Span<byte> buffer)
        {
            var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(buffer);
            var i = 0;
            for (; i + 2 <= s.Length && _n < (long)(rate * seconds); _n++)
            {
                var t = _n / (double)rate;
                var x = 0.004 * (_random.NextDouble() - 0.5) + 0.004 * Math.Sin(2 * Math.PI * 150 * t) + (t >= seconds / 2 ? 0.02 * Math.Sin(2 * Math.PI * 8200 * t) : 0);
                s[i++] = (short)Math.Round(32767 * x);
                s[i++] = (short)Math.Round(-0.9 * 32767 * x);
            }
            return i * 2;
        }
    }

    private string Wav(string name, double seconds, int rate = 48000)
    {
        var path = Path.Combine(_folder, name);
        WaveFileWriter.CreateWaveFile(path, new Whine(rate, seconds));
        return path;
    }

    private string Encoded(string name, double seconds)
    {
        var path = Path.Combine(_folder, name);
        try
        {
            if (name.EndsWith(".mp3", StringComparison.Ordinal)) MediaFoundationEncoder.EncodeToMp3(new Whine(44100, seconds), path, 192000);
            else MediaFoundationEncoder.EncodeToAac(new Whine(44100, seconds), path, 192000);
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or System.Runtime.InteropServices.COMException) { Assert.Skip($"Windows has no encoder for {name}"); }
        return path;
    }

    private static IEnumerable<string> VisibleTexts(Visual root) => root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    [AvaloniaTheory]
    [InlineData("en", "cannot be determined", "Part B is", "only describes the sound")]
    [InlineData("zh-CN", "无法判断它来自哪个部件", "片段 B 比片段 A 响", "只描述声音本身")]
    public void A_compressed_file_is_chosen_analysed_compared_and_exported(string language, string notice, string headline, string reportNotice)
    {
        var output = Directory.CreateDirectory(Path.Combine(_folder, "out")).FullName;
        var dialogs = new FakeDialogs(output) { Choice = [Encoded("机箱 noise.mp3", 40)] };
        using var test = new TestHost(s => s.AddSingleton<FileDialogs>(dialogs));
        (test.Window.Width, test.Window.Height) = (1280, 720);
        test.Host.Services.GetRequiredService<AppearanceService>().SetLanguage(language);
        var page = test.Host.Services.GetRequiredService<FilesViewModel>();
        var history = test.Host.Services.GetRequiredService<HistoryViewModel>();
        test.Host.Shell.Navigate(PageId.Files);
        page.ChooseCommand.Execute(null);

        // The result opens by itself, already analysed.
        TestHost.Wait(() => test.Host.Shell.Current == PageId.History && history is { HasSession: true, HasReport: true }, 60000);
        var session = history.Session!;
        Assert.Equal(("机箱 noise.mp3", SessionKind.ImportedAudio, DataOrigin.Imported, false), (session.Manifest.Name, session.Manifest.Kind, session.Manifest.Origin, session.HasAudio));
        Assert.StartsWith("MP3, ", session.Manifest.Audio.Format);
        Assert.Equal((int)HistoryTab.Analysis, history.Tab);

        // The limits are on screen on every tab.
        foreach (var tab in Enum.GetValues<HistoryTab>())
        {
            history.Tab = (int)tab;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(VisibleTexts(test.Window), t => t.Contains(notice));
        }
        Assert.Contains(history.Report!.QualityNotes, n => n.Contains("MP3"));
        var appearance = test.Host.Services.GetRequiredService<AppearanceService>();
        appearance.SetLanguage(language == "en" ? "zh-CN" : "en");
        CheckTabs(test.Window);
        appearance.SetLanguage(language);
        CheckTabs(test.Window);

        // The high tone is found where it is, although the channels would cancel each other.
        var rows = session.Frequencies.Rows;
        var high = Assert.Single(rows, r => Math.Abs(r.Hz - 8200) < 5);
        Assert.Equal((3, "8.2 kHz"), (high.Strength, high.Frequency));
        Assert.Matches("(49|50|51) ?%", high.When);
        Assert.Matches("0:(19.9|20)", high.When);
        Assert.Contains(rows, r => Math.Abs(r.Hz - 150) < 1);
        session.Selection = new TimeRange(2, 15);
        TestHost.Wait(() => session.Frequencies.Rows.All(r => r.Hz < 1000));
        session.Selection = null;
        session.Frequencies.ShowCommand.Execute(high);
        Assert.Equal((0, high.TrackIds), (history.Tab, session.HighlightedTrackIds!));

        // Two parts, dragged out with the mouse on the level curve.
        history.Tab = (int)HistoryTab.Parts;
        TestHost.Wait(() => test.Window.GetVisualDescendants().OfType<PartsView>().Any(v => v.IsEffectivelyVisible && v.Bounds.Width > 0));
        var curve = test.Window.GetVisualDescendants().OfType<PartsView>().Single().GetVisualDescendants().OfType<TimelineView>().Single();
        void Drag(double from, double to)
        {
            Point At(double t) => curve.TranslatePoint(new Point(64 + (curve.Bounds.Width - 64 - 16) * t / session.FullRange.End, curve.Bounds.Height * 0.6), test.Window)!.Value;
            test.Window.MouseDown(At(from), MouseButton.Left);
            for (var i = 1; i <= 5; i++) test.Window.MouseMove(At(from + (to - from) * i / 5));
            test.Window.MouseUp(At(to), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Drag(3, 17);
        Assert.True(session.Parts.IsBActive);
        Drag(23, 37);
        TestHost.Wait(() => session.Parts.HasResult && session.Analysis!.Comparisons.Any(AnalysisService.IsParts), 10000);
        Assert.Null(session.Parts.Problem);
        Assert.InRange(TimeText.TryParse(session.Parts.StartB, out var b) ? b : 0, 22.8, 23.2);
        Assert.StartsWith(headline, session.Parts.Result!.Headline);
        Assert.Contains(session.Parts.Result.Tones, t => t.Frequency == "8.2 kHz" && t.Note.Length > 0);

        // Reports contain the comparison and say what they cannot tell.
        foreach (var kind in new[] { ExportKind.Html, ExportKind.Pdf, ExportKind.FeaturesCsv, ExportKind.Json })
        {
            history.Export.Kind = history.Export.Kinds.Single(k => Equals(k.Value, kind));
            history.Export.ExportCommand.Execute(null);
            TestHost.Wait(() => history.Export.ExportCommand.ExecutionTask!.IsCompleted, 60000);
        }
        Assert.Null(test.Host.Shell.Dialog);
        var html = File.ReadAllText(Path.Combine(output, "report.html"));
        Assert.Contains(reportNotice, html);
        Assert.Contains("MP3", html);
        Assert.Contains(Loc.T("interval.b", session.Parts.StartB, session.Parts.EndB), html);
        Assert.Contains(reportNotice, File.ReadAllText(Path.Combine(output, "report.json")));
        Assert.Contains("IMPORTED (SOUND ONLY)", File.ReadAllLines(Path.Combine(output, "report.csv"))[5]);
        Assert.True(new FileInfo(Path.Combine(output, "report.pdf")).Length > 50_000);

        // Everything is still there when the recording is opened again.
        var stored = test.Host.Services.GetRequiredService<ISessionStore>().Load(session.Manifest.Id);
        Assert.Single(stored.Analysis!.Comparisons, AnalysisService.IsParts);
        var again = test.Host.Services.GetRequiredService<AnalysisService>().AnalyseAsync(session.Manifest.Id);
        TestHost.Wait(() => again.IsCompleted, 60000);
        Assert.Single(again.Result.Comparisons, AnalysisService.IsParts);
        session.Parts.ClearCommand.Execute(null);
        TestHost.Wait(() => !session.Analysis!.Comparisons.Any(AnalysisService.IsParts));
    }

    [AvaloniaFact]
    public void Several_files_wait_for_each_other_and_a_bad_one_does_not_stop_the_rest()
    {
        using var test = new TestHost();
        test.Host.Services.GetRequiredService<AppearanceService>().SetLanguage("en");
        var text = Path.Combine(_folder, "letter.mp3");
        File.WriteAllText(text, "Dear reader, this is not a sound file.");
        var page = test.Host.Services.GetRequiredService<FilesViewModel>();
        page.KeepAudio = true;
        _ = page.AddAsync([Wav("first.wav", 5), text, Encoded("second.m4a", 6)]);
        Assert.Equal(PageId.Files, test.Host.Shell.Current);
        Assert.Equal([FileJobState.Reading, FileJobState.Waiting, FileJobState.Waiting], page.Jobs.Select(j => j.State));
        TestHost.Wait(() => page.Jobs.All(j => !j.IsActive) && page.Results is [{ HasHeadline: true }, { HasHeadline: true }], 60000);

        // The page stays, so the reason can be read.
        Assert.Equal(PageId.Files, test.Host.Shell.Current);
        var failed = Assert.Single(page.Jobs);
        Assert.Equal(("letter.mp3", FileJobState.Failed), (failed.Name, failed.State));
        Assert.Contains(VisibleTexts(test.Window), t => t.StartsWith("Neither NoiseTrace nor Windows can read this format"));
        Assert.Equal(["second.m4a", "first.wav"], page.Results.Select(r => r.Name));
        Assert.All(page.Results, r => Assert.True(r.HasAudio));
        page.RemoveCommand.Execute(failed);
        Assert.False(page.HasJobs);

        page.OpenCommand.Execute(page.Results[1]);
        var history = test.Host.Services.GetRequiredService<HistoryViewModel>();
        TestHost.Wait(() => history.Session?.Manifest.Name == "first.wav");
        Assert.True(history.Session!.TogglePlayCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void Cancelling_and_closing_leave_nothing_behind()
    {
        var root = Path.Combine(_folder, "data");
        var sessions = Path.Combine(root, "Sessions");
        using (var test = new TestHost(folder: root))
        {
            var page = test.Host.Services.GetRequiredService<FilesViewModel>();
            _ = page.AddAsync([Wav("long.wav", 400), Wav("later.wav", 3)]);
            TestHost.Wait(() => page.Jobs[0].Progress > 40, 30000); // past the first pass: the session exists
            Assert.Single(Directory.GetDirectories(sessions));
            page.Jobs[0].CancelCommand.Execute(null);
            TestHost.Wait(() => page.Results.Count == 1 && !page.HasJobs, 30000);
            Assert.Equal("later.wav", page.Results[0].Name);
            Assert.Single(Directory.GetDirectories(sessions));

            // Now the window is closed in the middle of a file.
            _ = page.AddAsync([Path.Combine(_folder, "long.wav")]);
            TestHost.Wait(() => page.Jobs[0].Progress > 40, 30000);
            test.Window.Close();
            test.Host.Dispose();
            Assert.Single(Directory.GetDirectories(sessions));
        }
    }

    [AvaloniaFact]
    public void Files_can_be_dropped_anywhere_on_the_window()
    {
        using var test = new TestHost();
        test.Host.Shell.Navigate(PageId.Live);
        var path = Wav("dropped.wav", 3);
        var file = test.Window.StorageProvider.TryGetFileFromPathAsync(path).Result!;
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(file));
        var hint = test.Window.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "DropHint");
        var point = new Point(700, 400);
        test.Window.DragDrop(point, Avalonia.Input.Raw.RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        test.Window.DragDrop(point, Avalonia.Input.Raw.RawDragEventType.DragOver, data, DragDropEffects.Copy);
        Assert.True(hint.IsVisible);
        test.Window.DragDrop(point, Avalonia.Input.Raw.RawDragEventType.DragLeave, data, DragDropEffects.Copy);
        Assert.False(hint.IsVisible);
        test.Window.DragDrop(point, Avalonia.Input.Raw.RawDragEventType.DragOver, data, DragDropEffects.Copy);
        test.Window.DragDrop(point, Avalonia.Input.Raw.RawDragEventType.Drop, data, DragDropEffects.Copy);
        Assert.False(hint.IsVisible);
        var history = test.Host.Services.GetRequiredService<HistoryViewModel>();
        TestHost.Wait(() => history.Session?.Manifest.Name == "dropped.wav", 30000);
    }

    [Fact]
    public void Tones_beside_each_other_count_once_and_traces_of_the_codec_not_at_all()
    {
        static Core.Analysis.ToneTrack Track(int id, double hz, double start, double end, float level, float prominence) =>
            new() { Id = id, MedianHz = hz, StartTime = start, EndTime = end, MedianLevelDb = level, MedianProminenceDb = prominence, Coverage = 1 };
        var rows = FrequenciesViewModel.Standouts([Track(1, 8200, 0, 20, -40, 15), Track(2, 8290, 5, 20, -60, 9), Track(3, 8210, 30, 40, -42, 14), Track(4, 4100, 0, 40, -121, 30), Track(5, 500, 0, 0.3, -50, 12)], new TimeRange(0, 40), 40);
        var row = Assert.Single(rows);
        Assert.Equal((8200.0, 3), (row.Hz, row.Strength));
        Assert.Matches("75 ?%", row.When);
        Assert.Equal([1, 2, 3], row.TrackIds.Order());
        Assert.Empty(FrequenciesViewModel.Standouts([], new TimeRange(0, 40), 40));
    }

    [Fact]
    public void Files_on_the_command_line_are_told_from_options()
    {
        var (a, b) = (Wav("a.wav", 1), Wav("b c.wav", 1));
        Assert.Equal([a, b], Program.Files([a, "--demo", "gpu-coil-whine", b, Path.Combine(_folder, "missing.wav")]));
        Assert.Equal([], Program.Files(["--stats", a]));
        Assert.Equal([], Program.Files([]));
    }

    [Fact]
    public void Times_can_be_typed_the_way_people_write_them()
    {
        foreach (var (text, seconds) in new[] { ("75", 75.0), ("1:15", 75), ("1:15.5", 75.5), ("1:15,5", 75.5), ("0:01:15", 75), (" 0:07 ", 7), ("1：05", 65), ("0.5", 0.5) })
        {
            Assert.True(TimeText.TryParse(text, out var value), text);
            Assert.Equal(seconds, value, 9);
        }
        foreach (var text in new[] { "", "abc", "1:2:3:4", "-5", "1:-5", "1e3" }) Assert.False(TimeText.TryParse(text, out _), text);
        Assert.Equal(["0:00", "1:15", "1:15.5", "1:00:00", "1:01:01.1"], new[] { 0, 75, 75.5, 3599.98, 3661.1 }.Select(t => TimeText.Format(t, tenths: true)));
        Assert.Equal("1:16", TimeText.Format(75.6));
    }

    [AvaloniaFact]
    public void Typed_times_are_checked()
    {
        using var test = new TestHost();
        test.Host.Services.GetRequiredService<AppearanceService>().SetLanguage("en");
        var history = test.Host.Services.GetRequiredService<HistoryViewModel>();
        _ = test.Host.AnalyseFilesAsync([Wav("typed.wav", 30)]);
        TestHost.Wait(() => history.Session is not null, 30000);
        var parts = history.Session!.Parts;
        void Type(string a1, string a2, string b1, string b2)
        {
            (parts.StartA, parts.EndA, parts.StartB, parts.EndB) = (a1, a2, b1, b2);
            parts.ApplyCommand.Execute(null);
        }
        Type("x", "", "", "");
        Assert.StartsWith("Enter times", parts.Problem);
        Type("", "", "", "");
        Assert.Null(parts.Problem);
        Type("0:01", "0:12", "abc", "0:29");
        Assert.StartsWith("Enter times", parts.Problem);
        Type("0:01", "0:12", "0:16", "0:50");
        Assert.StartsWith("The recording ends at 0:30", parts.Problem);
        Type("0:01", "0:18", "0:16", "0:29");
        Assert.StartsWith("The two parts overlap", parts.Problem);
        Type("0:12", "0:01", "0:16", "0:29");
        Assert.StartsWith("Each part must be", parts.Problem);
        Assert.False(parts.HasResult);
        Type("0:01", "0:14", "0:16", "0:29");
        TestHost.Wait(() => parts.HasResult);
        Assert.Null(parts.Problem);
        Assert.Equal(2, parts.Segments.Count);
        var delta = parts.Result!.Delta;
        parts.SwapCommand.Execute(null);
        TestHost.Wait(() => parts.Result is { } r && r.Delta != delta);
        Assert.Equal(("0:16", "0:01"), (parts.StartA, parts.StartB));
        // Stretches of a few seconds can be compared, but without a claim to accuracy.
        Type("0:01", "0:05", "0:20", "0:24");
        TestHost.Wait(() => parts.Result is { Interval: null, ConfidenceLevelValue: 0 });
        Assert.StartsWith("Part B is", parts.Result!.Headline);

        // Changed and cleared in quick succession: nothing of it may stay in the report.
        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        bool Stored() => store.Load(history.Session!.Manifest.Id).Analysis!.Comparisons.Any(AnalysisService.IsParts);
        TestHost.Wait(Stored);
        Type("0:02", "0:05", "0:20", "0:24");
        parts.ClearCommand.Execute(null);
        TestHost.Wait(() => !Stored());
        var until = Environment.TickCount64 + 500;
        TestHost.Wait(() => Environment.TickCount64 > until);
        Assert.False(Stored());
        Assert.False(parts.HasResult);
    }

    /// <summary>The labels of tabs grow and shrink with the language, also on pages that are not shown at that moment.</summary>
    [AvaloniaFact]
    public void Tab_labels_fit_after_the_language_has_changed()
    {
        using var test = new TestHost();
        var appearance = test.Host.Services.GetRequiredService<AppearanceService>();
        appearance.SetLanguage("zh-CN");
        test.Host.Shell.Navigate(PageId.Devices);
        Dispatcher.UIThread.RunJobs();
        CheckTabs(test.Window);
        appearance.SetLanguage("en");
        CheckTabs(test.Window);
        test.Host.Shell.Navigate(PageId.Overview);
        appearance.SetLanguage("zh-CN");
        appearance.SetLanguage("en");
        test.Host.Shell.Navigate(PageId.Devices);
        CheckTabs(test.Window);
    }

    private static void CheckTabs(Window window)
    {
        for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        var labels = window.GetVisualDescendants().OfType<TabItem>().SelectMany(t => t.GetVisualDescendants().OfType<TextBlock>()).Where(t => t.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(labels);
        Assert.All(labels, l =>
        {
            var room = l.FindAncestorOfType<TabItem>()!.Bounds.Width - 24;
            Assert.True(room >= l.TextLayout.WidthIncludingTrailingWhitespace - 1, $"{l.Text}: {l.TextLayout.WidthIncludingTrailingWhitespace:0} px in {room:0}");
        });
    }
}
