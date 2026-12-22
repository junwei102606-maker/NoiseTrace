using System.Globalization;
using NoiseTrace.Core;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.VerifyTool;

/// <summary>Writes the report and its tables into one folder.</summary>
internal static class Reports
{
    public const string PageName = "report.html";

    /// <returns>Path of the page.</returns>
    public static string Write(string folder, Statistics statistics, ILocalizer text, DateTimeOffset now)
    {
        Directory.CreateDirectory(folder);
        foreach (var (name, content) in CsvReport.Tables(statistics, text)) PackageLibrary.WriteWhenDifferent(Path.Combine(folder, name), content);
        var page = Path.Combine(folder, PageName);
        PackageLibrary.WriteWhenDifferent(page, HtmlReport.Render(statistics, text, now));
        return page;
    }
}

/// <summary>The commands. Everything happens in one folder on this PC; nothing is sent, and nothing is opened by itself.</summary>
/// <param name="home">Folder of the program. The data are kept next to it unless --data says otherwise.</param>
internal sealed class Tool(TextWriter output, TextWriter error, string home, CultureInfo windowsLanguage, TimeProvider time)
{
    public const string DataFolderName = "NoiseTrace-packages";

    private CommandLine _line = CommandLine.Parse([], windowsLanguage);
    private PackageLibrary _library = null!;

    public JsonLocalizer Text { get; private set; } = Words.Load(CommandLine.Parse([], windowsLanguage).Language);
    public bool IsQuiet => _line.Quiet;

    public async Task<ExitCode> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default)
    {
        _line = CommandLine.Parse(args, windowsLanguage);
        if (Text.Language != _line.Language) Text = Words.Load(_line.Language);
        if (_line.Error is { } mistake)
        {
            Complain(mistake.Key, Words.Line(mistake.Value, 300));
            Complain("tool.error.help");
            return ExitCode.Usage;
        }
        try
        {
            _library = new PackageLibrary(_line.Data ?? Path.Combine(home, DataFolderName));
            return _line.Command switch
            {
                Command.Import => await ImportAsync(cancellationToken).ConfigureAwait(false),
                Command.Report => await ReportAsync(cancellationToken).ConfigureAwait(false),
                Command.List => await ListAsync(cancellationToken).ConfigureAwait(false),
                Command.Show => await ShowAsync(cancellationToken).ConfigureAwait(false),
                Command.Check => await CheckAsync(cancellationToken).ConfigureAwait(false),
                Command.ExportFeedback => await ExportFeedbackAsync(cancellationToken).ConfigureAwait(false),
                Command.Remove => await RemoveAsync(cancellationToken).ConfigureAwait(false),
                Command.MakeSamples => await MakeSamplesAsync(cancellationToken).ConfigureAwait(false),
                _ => Help(),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Complain("tool.error.files", Words.Line(e.Message, 400));
            Complain("tool.error.files.advice");
            return ExitCode.Failed;
        }
    }

    // ------------------------------------------------------------------ commands

    private ExitCode Help()
    {
        output.WriteLine(Text.Format("tool.help", AppInfo.Version, DataFolderName).ReplaceLineEndings());
        return ExitCode.Done;
    }

    private async Task<ExitCode> ImportAsync(CancellationToken cancellationToken)
    {
        var missing = _line.Arguments.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList();
        foreach (var path in missing) Complain("tool.import.notFound", Words.Line(path, 300));
        var files = await _library.ImportAsync(_line.Arguments.Except(missing), cancellationToken).ConfigureAwait(false);
        int Count(ImportOutcome outcome) => files.Count(f => f.Outcome == outcome);
        var (added, copies, repeated) = (Count(ImportOutcome.New), Count(ImportOutcome.AnotherCopy), Count(ImportOutcome.Repeated));

        Say("tool.import.result", added, copies, repeated);
        var simulated = files.Count(f => f is { Outcome: ImportOutcome.New, Content.Run.Origin: not DataOrigin.Real });
        if (simulated > 0) Say("tool.import.simulated", simulated);
        var unusable = files.Where(f => f.Outcome == ImportOutcome.Unusable).ToList();
        if (unusable.Count > 0)
        {
            Complain("tool.import.unusable", unusable.Count);
            foreach (var file in unusable) error.WriteLine($"  {Words.Line(file.Path, 300)}{Environment.NewLine}    {Trouble(file.Content)}");
        }
        else if (files.Count == 0 && missing.Count == 0) Complain("tool.import.nothing");

        // A second import of the same files changes nothing, not even the report, unless the first one could not finish it.
        var page = Path.Combine(_library.ReportFolder, Reports.PageName);
        if (added + copies > 0 || !File.Exists(_library.IndexPath) || _library.HasNewerThan(page))
        {
            var collection = await _library.LoadAsync(cancellationToken).ConfigureAwait(false);
            _library.WriteIndex(collection);
            page = Reports.Write(_library.ReportFolder, Statistics.Of(collection, _line.IncludeSimulated), Text, time.GetLocalNow());
        }
        Say("tool.report.where", page);
        return unusable.Count > 0 || missing.Count > 0 || files.Count == 0 ? ExitCode.BadFiles : ExitCode.Done;
    }

    private async Task<ExitCode> ReportAsync(CancellationToken cancellationToken)
    {
        var collection = await _library.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (collection.Runs.Count == 0) return Empty();
        _library.WriteIndex(collection);
        var statistics = Statistics.Of(collection, _line.IncludeSimulated);
        var page = Reports.Write(_line.Output ?? _library.ReportFolder, statistics, Text, time.GetLocalNow());
        Say("tool.report.counted", statistics.Counted.Count, statistics.Devices.Count);
        if (!_line.IncludeSimulated && statistics.Simulated.Count > 0) Say("tool.report.leftOut", statistics.Simulated.Count);
        foreach (var (file, problem) in collection.Damaged) Complain("tool.stored.damaged", file.Name, Text.Get("verify.package.problem." + problem));
        Say("tool.report.where", Path.GetFullPath(page));
        return collection.Damaged.Count > 0 ? ExitCode.BadFiles : ExitCode.Done;
    }

    private async Task<ExitCode> ListAsync(CancellationToken cancellationToken)
    {
        var index = await _library.IndexAsync(cancellationToken).ConfigureAwait(false);
        if (index.Runs.Count == 0 && index.Damaged.Count == 0) return Empty();
        var rows = new List<string[]> { new[] { "package", "date", "version", "mode", "result", "data", "device" }.Select(k => Text.Get("tool.column." + k)).ToArray() };
        rows.AddRange(index.Runs.Select(r => new[]
        {
            Words.Line(r.Id, 20), Date(r.StartedUtc), r.Version.Length > 0 ? Words.Line(r.Version, 40) : Text.Get("tool.notStated"), Text.Get("verify.mode." + r.Mode), Text.Get("tool.outcome." + r.Result), Text.Term(r.Origin), Words.Line(r.Device),
        }));
        foreach (var line in Words.Columns(rows)) output.WriteLine(line);
        foreach (var file in index.Damaged) Complain("tool.stored.damaged", file.Name, Text.Get("verify.package.problem.Damaged"));
        return index.Damaged.Count > 0 ? ExitCode.BadFiles : ExitCode.Done;
    }

    private async Task<ExitCode> ShowAsync(CancellationToken cancellationToken)
    {
        foreach (var id in _line.Arguments)
        {
            if (await OneAsync(id, cancellationToken).ConfigureAwait(false) is not { } run) return ExitCode.Failed;
            Describe(run.Run, run.Fingerprint, run.HasAudio);
            output.WriteLine(Text.Format("tool.show.files", string.Join(", ", run.Files.Select(f => f.Name))));
            foreach (var detail in run.Files.Select(f => f.Detail).OfType<string>().Distinct()) output.WriteLine("  " + Text.Format("tool.detail", Words.Line(detail)));
        }
        return ExitCode.Done;
    }

    private async Task<ExitCode> CheckAsync(CancellationToken cancellationToken)
    {
        var good = true;
        foreach (var path in _line.Arguments)
        {
            if (!File.Exists(path))
            {
                Complain("tool.import.notFound", Words.Line(path, 300));
                good = false;
                continue;
            }
            var content = await _library.ReadAsync(path, cancellationToken).ConfigureAwait(false);
            if (content.Run is not { } run)
            {
                Complain("tool.check.bad", Words.Line(path, 300), Trouble(content));
                good = false;
                continue;
            }
            Say("tool.check.good", Words.Line(path, 300));
            if (content.Detail is { } detail) Say("tool.detail", Words.Line(detail));
            if (!_line.Quiet) Describe(run, content.Fingerprint, content.HasAudio);
        }
        return good ? ExitCode.Done : ExitCode.BadFiles;
    }

    private async Task<ExitCode> ExportFeedbackAsync(CancellationToken cancellationToken)
    {
        var collection = await _library.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (collection.Runs.Count == 0) return Empty();
        var statistics = Statistics.Of(collection, _line.IncludeSimulated);
        var path = Path.GetFullPath(_line.Output ?? Path.Combine(_library.Folder, "known-answers.csv"));
        if (Path.GetDirectoryName(path) is { } folder) Directory.CreateDirectory(folder);
        PackageLibrary.WriteWhenDifferent(path, CsvReport.KnownAnswers(statistics.Answers));
        var known = statistics.Answers.Count(a => a.IsKnown);
        Say("tool.feedback.exported", known, path);
        if (statistics.Answers.Count > known) Say("tool.feedback.opinions", statistics.Answers.Count - known);
        if (!_line.IncludeSimulated && statistics.Simulated.Count(r => r.Run.Noise?.Feedback is not null) is > 0 and var simulated) Say("tool.feedback.simulated", simulated);
        if (known > 0) Say("tool.feedback.private");
        return ExitCode.Done;
    }

    private async Task<ExitCode> RemoveAsync(CancellationToken cancellationToken)
    {
        // All of them are looked up first: a mistake in the last one must not leave half of the work done.
        var runs = new List<(string Id, IReadOnlyList<StoredFile> Files)>();
        foreach (var id in _line.Arguments)
        {
            // A package that can no longer be read has no fingerprint, but the name of its file.
            var found = await _library.FindAsync(id, cancellationToken).ConfigureAwait(false);
            if (found is { Runs.Count: 0, Damaged: [var only] }) runs.Add((only.File.Name, [only.File]));
            else if (await OneAsync(id, cancellationToken).ConfigureAwait(false) is { } run) runs.Add((run.Id, run.Files));
            else return ExitCode.Failed;
        }
        foreach (var (id, files) in runs)
        {
            _library.Remove(files);
            Say("tool.remove.done", id);
        }
        // Whoever asks for a package to be removed also means the numbers made from it.
        var collection = await _library.LoadAsync(cancellationToken).ConfigureAwait(false);
        _library.WriteIndex(collection);
        Say("tool.report.where", Reports.Write(_library.ReportFolder, Statistics.Of(collection, _line.IncludeSimulated), Text, time.GetLocalNow()));
        return ExitCode.Done;
    }

    private async Task<ExitCode> MakeSamplesAsync(CancellationToken cancellationToken)
    {
        await Samples.WriteAsync(_line.Arguments[0], cancellationToken).ConfigureAwait(false);
        Say("tool.samples.done", Path.GetFullPath(_line.Arguments[0]));
        return ExitCode.Done;
    }

    // ------------------------------------------------------------------ what they share

    private async Task<StoredRun?> OneAsync(string id, CancellationToken cancellationToken)
    {
        var found = await _library.FindAsync(id, cancellationToken).ConfigureAwait(false);
        if (found.Runs.Count == 1) return found.Runs[0];
        if (found.Runs.Count > 1) Complain("tool.id.several", Words.Line(id, 80), string.Join(", ", found.Runs.Take(10).Select(r => StoredRun.Digits(r.Fingerprint)[..16])));
        else Complain("tool.id.unknown", Words.Line(id, 80));
        return null;
    }

    private void Describe(VerificationRun run, string fingerprint, bool audio)
    {
        var s = run.System;
        var unknown = Text.Get("tool.notStated");
        void Fact(string key, string? value) => output.WriteLine("  " + Text.Format("tool.line", Text.Get("tool.show." + key), string.IsNullOrWhiteSpace(value) ? unknown : value.TrimEnd()));
        // Two or three statements on one line; what is empty is left out.
        string Sentences(params ReadOnlySpan<string?> parts)
        {
            var all = "";
            foreach (var part in parts)
                if (!string.IsNullOrWhiteSpace(part)) all += Text.Format("tool.sentence", part.TrimEnd('.', '\u3002'));
            return all;
        }
        string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        output.WriteLine();
        if (run.Origin != DataOrigin.Real) output.WriteLine($"  *** {Text.Get("tool.show.notReal")} ***");
        Fact("id", StoredRun.Digits(fingerprint)[..StoredRun.IdLength]);
        Fact("version", Words.Line(run.AppVersion, 40));
        var parts = new List<string> { Text.Get("verify.mode." + run.Mode), Date(run.StartedUtc), F(run.Seconds) + " s" };
        if (run.Cancelled) parts.Add(Text.Get("tool.show.cancelled"));
        if (run.Interrupted) parts.Add(Text.Get("tool.show.interrupted"));
        Fact("run", string.Join(" \u00B7 ", parts));
        Fact("windows", Words.Line($"{s.OsVersion} {s.Architecture}", 80));
        Fact("processor", s.CpuName is { } cpu ? string.Create(CultureInfo.InvariantCulture, $"{Words.Line(cpu, 80)} \u00B7 {s.LogicalProcessors}") : null);
        Fact("graphics", string.Join(" + ", s.GpuNames.Take(8).Select(g => Words.Line(g, 80))));
        Fact("memory", s.MemoryMegabytes is { } memory ? $"{memory / 1024} GB" : null);
        Fact("microphone", string.Join(" \u00B7 ", new[] { Text.ClassValue(DeviceClasses.Microphone, Devices.MicrophoneKind(run)), Text.ClassValue(DeviceClasses.MicrophoneFormat, Devices.MicrophoneFormat(run)) }.Distinct()));
        Fact("sound", Text.Get(audio ? "tool.show.sound.yes" : "tool.show.sound.no"));
        output.WriteLine();
        foreach (var line in Words.Columns([.. run.Checks.Select(c => new[] { "  " + Text.Get("tool.outcome." + c.Outcome), Text.CheckTitle(c.Id), (c.Origin == DataOrigin.Real || run.Origin != DataOrigin.Real ? "" : $"[{Text.Term(c.Origin)}] ") + Text.Say(c.Summary) + (c.Error is { } e ? $" [{Words.Line(e)}]" : "") })]))
            output.WriteLine(line);
        if (run.Noise is { } noise)
        {
            output.WriteLine();
            Fact("suspicion", Sentences(Text.Get("verify.suspicion." + noise.Suspicion), Words.Line(noise.CustomText, 400)));
            if (noise.Diagnosis is { } d)
            {
                Fact("diagnosis", Text.With(Text.Say(d.Headline), Text.Term(d.State)));
                Fact("sources", d.Sources.Count == 0 ? "–" : Text.List(d.Sources.Take(5).Select(x => Text.With(Text.Term(x.Source), Text.Term(x.Support)))));
            }
            if (noise.Feedback is { } f)
            {
                Fact("answer", Sentences(Text.Get("tool.opinion." + f.Verdict), f.ActualSource is { } actual ? Text.Term(actual) : null, Words.Line(f.ActualText, 400)));
                Fact("evidence", Sentences(Text.Get("tool.evidence." + f.Evidence), Words.Line(f.EvidenceText, 400)));
                output.WriteLine("  " + Text.Get(f.IsReference ? "tool.show.known" : "tool.show.opinion"));
            }
        }
        if (run.Notes.Length > 0) Fact("notes", Words.Line(run.Notes, 2000));
        output.WriteLine();
    }

    private string Trouble(PackageContent content) => Text.Get("verify.package.problem." + content.Problem) + (string.IsNullOrEmpty(content.Detail) ? "" : " " + Text.Format("tool.detail", Words.Line(content.Detail)));

    private ExitCode Empty()
    {
        Complain("tool.nothing", _library.Folder);
        return ExitCode.Failed;
    }

    /// <summary>What went well. Silent with --quiet; what somebody has to know goes through <see cref="Complain"/> and is always said.</summary>
    private void Say(string key, params object?[] args)
    {
        if (!_line.Quiet) output.WriteLine(args.Length == 0 ? Text.Get(key) : Text.Format(key, args));
    }

    private void Complain(string key, params object?[] args) => error.WriteLine(args.Length == 0 ? Text.Get(key) : Text.Format(key, args));

    private static string Date(DateTimeOffset time) => time == default ? "–" : time.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
