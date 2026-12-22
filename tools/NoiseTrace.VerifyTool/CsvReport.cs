using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.VerifyTool;

/// <summary>
/// The numbers of the report as tables for other programs. Names of columns and values are the same in every language; columns called
/// "title" or "text" are for people. UTF-8 with a mark at the beginning, because Excel otherwise reads Chinese wrongly.
/// </summary>
internal static class CsvReport
{
    private static readonly CheckOutcome[] Outcomes = [CheckOutcome.Passed, CheckOutcome.Attention, CheckOutcome.Failed, CheckOutcome.NotSupported, CheckOutcome.PermissionDenied, CheckOutcome.NotConnected, CheckOutcome.NotRun, CheckOutcome.NeedsConfirmation];

    public static IEnumerable<(string Name, byte[] Content)> Tables(Statistics s, ILocalizer text)
    {
        // Every row says it, because a table gets separated from its report.
        var data = s.IncludesSimulated ? "with_simulated" : "measured";
        string[] tally = ["devices", "packages", "ran", "no_result", .. Outcomes.Select(o => Snake(o.ToString())), "passed_percent"];
        static void Put(Table t, Tally y)
        {
            t.Number(y.Devices).Number(y.Packages).Number(y.Ran).Number(y.NoResult);
            foreach (var o in Outcomes) t.Number(y[o]);
            t.Percent(y.Of(CheckOutcome.Passed));
        }

        var table = new Table(["id", "origin", "started_utc", "app_version", "mode", "result", .. Outcomes.Select(o => Snake(o.ToString())), "seconds", "cancelled", "interrupted", "windows", "architecture", "processor", "graphics_cards", "threads",
            "memory_gb", "battery", "virtual_machine", "administrator", "portable", "microphone", "microphone_format", "readings", "device", "copies", "has_sound", "has_feedback", "fingerprint"]);
        foreach (var r in s.Collection.Runs)
        {
            var (run, pc) = (r.Run, r.Run.System);
            table.Text(r.Id).Text(run.Origin.ToString()).Text(Date(run.StartedUtc)).Text(r.Version).Text(run.Mode.ToString()).Text(run.Overall.ToString());
            foreach (var o in Outcomes) table.Number(run.Count(o));
            table.Number(run.Seconds).Flag(run.Cancelled).Flag(run.Interrupted).Text(pc.OsVersion).Text(pc.Architecture).Text(pc.CpuName).Text(string.Join(" + ", pc.GpuNames.Take(8))).Number(pc.LogicalProcessors);
            table.Number(pc.MemoryMegabytes / 1024).Flag(pc.HasBattery).Flag(pc.IsVirtualMachine).Flag(pc.IsElevated).Flag(pc.IsPortable).Text(Devices.MicrophoneKind(run)).Text(Devices.MicrophoneFormat(run)).Text(Devices.ReadingsOf(pc) ?? DeviceClasses.NotStated);
            table.Text(r.Device).Number(r.Files.Count).Flag(r.HasAudio).Flag(run.Noise?.Feedback is not null).Text(r.Fingerprint).End();
        }
        yield return ("packages.csv", table.ToBytes());

        table = new Table(["check", "title", "group", "data", .. tally]);
        foreach (var c in s.Checks)
        {
            table.Text(c.Check).Text(text.CheckTitle(c.Check)).Text(c.Group.ToString()).Text(data);
            Put(table, c.Tally);
            table.End();
        }
        yield return ("checks.csv", table.ToBytes());

        table = new Table(["class", "value", "check", "title", "data", .. tally]);
        foreach (var k in s.Classes)
            foreach (var c in k.Checks)
            {
                table.Text(k.Dimension).Text(k.Value).Text(c.Check).Text(text.CheckTitle(c.Check)).Text(data);
                Put(table, c.Tally);
                table.End();
            }
        yield return ("devices-by-class.csv", table.ToBytes());

        table = new Table(["check", "title", "app_version", "data", .. tally]);
        foreach (var v in s.ByVersion)
        {
            table.Text(v.Check).Text(text.CheckTitle(v.Check)).Text(v.Version).Text(data);
            Put(table, v.Tally);
            table.End();
        }
        yield return ("versions.csv", table.ToBytes());

        table = new Table("check", "title", "from_version", "to_version", "data", "devices_with_both", "better", "same", "worse");
        foreach (var c in s.Changes) table.Text(c.Check).Text(text.CheckTitle(c.Check)).Text(s.Compared!.Value.From).Text(s.Compared.Value.To).Text(data).Number(c.Devices).Number(c.Better).Number(c.Same).Number(c.Worse).End();
        yield return ("version-changes.csv", table.ToBytes());

        table = new Table("kind", "checks", "outcome", "key", "text", "data", "devices", "packages", "app_versions");
        foreach (var (kind, rows) in new[] { ("problem", s.Problems), ("no_result", s.Hindrances) })
            foreach (var p in rows)
                table.Text(kind).Text(Join(p.Checks)).Text(p.Outcome.ToString()).Text(p.Text.IsLiteral ? "" : p.Text.Key).Text(text.Pattern(p.Text)).Text(data).Number(p.Devices).Number(p.Packages).Text(Join(p.Versions)).End();
        yield return ("problems.csv", table.ToBytes());

        table = new Table("error", "checks", "data", "devices", "packages", "app_versions");
        foreach (var e in s.Errors) table.Text(e.Code).Text(Join(e.Checks)).Text(data).Number(e.Devices).Number(e.Packages).Text(Join(e.Versions)).End();
        yield return ("errors.csv", table.ToBytes());

        table = new Table("reading", "title", "data", "available_devices", "devices_that_say", "available_percent", "sources", "reasons");
        foreach (var r in s.Sensors)
            table.Text(r.Role.ToString()).Text(text.Get("hardware.role." + r.Role)).Text(data).Number(r.Available.Part).Number(r.Available.Whole).Percent(r.Available)
                .Text(Join(r.Providers.Select(p => $"{p.Provider}: {p.Devices}"))).Text(Join(r.Reasons.Select(x => $"{x.Reason}: {x.Devices}"))).End();
        yield return ("readings.csv", table.ToBytes());

        table = new Table("app_version", "data", "devices", "packages", "processor_percent_median", "processor_percent_lowest", "processor_percent_highest", "memory_mb_median", "memory_mb_lowest", "memory_mb_highest", "packages_with_lost_sound", "packages_with_interruptions");
        foreach (var p in s.Performance)
            table.Text(p.Version).Text(data).Number(p.Devices).Number(p.Packages).Spread(p.Processor).Spread(p.Memory).Number(p.LostSound.Part).Number(p.Interrupted.Part).End();
        yield return ("performance.csv", table.ToBytes());

        table = new Table("check", "measurement", "title", "unit", "app_version", "data", "devices", "median", "lowest", "highest");
        foreach (var m in s.Measures) table.Text(m.Check).Text(m.Measure).Text(text.Measure(m.Measure)).Text(m.Unit).Text(m.Version).Text(data).Number(m.Values.Count).Spread(m.Values).End();
        yield return ("measurements.csv", table.ToBytes());

        // Without what people wrote: a report may be shown to others.
        table = new Table("id", "origin", "started_utc", "app_version", "kind", "evidence", "actual_source", "verdict", "suspicion", "comparison", "named_1", "support_1", "named_2", "support_2", "named_3", "support_3", "state", "confidence");
        foreach (var a in s.Answers)
        {
            table.Text(a.Run.Id).Text(a.Run.Run.Origin.ToString()).Text(Date(a.Run.Run.StartedUtc)).Text(a.Run.Version).Text(a.IsKnown ? "known" : "opinion").Text(a.Feedback.Evidence.ToString()).Text(a.Feedback.ActualSource?.ToString() ?? "")
                .Text(a.Feedback.Verdict.ToString()).Text(a.Run.Run.Noise!.Suspicion.ToString()).Text(a.IsKnown ? Snake(a.Naming.ToString()) : "");
            Named(table, a.Diagnosis);
            table.Text(a.Diagnosis.State.ToString()).Text(a.Diagnosis.Confidence.ToString()).End();
        }
        yield return ("answers.csv", table.ToBytes());
    }

    /// <summary>
    /// Noises whose source is known, with everything that is needed to compare a diagnosis with it later. What the user wrote is in it: the table is for the
    /// maintainer, not for publication.
    /// </summary>
    public static byte[] KnownAnswers(IEnumerable<Answer> answers)
    {
        var table = new Table("id", "origin", "started_utc", "app_version", "evidence", "actual_source", "actual_text", "evidence_text", "verdict", "suspicion", "suspicion_text", "named_1", "support_1", "named_2", "support_2", "named_3", "support_3",
            "state", "confidence", "traits", "tones", "device", "has_sound", "package_file", "fingerprint");
        foreach (var a in answers.Where(a => a.IsKnown))
        {
            var (noise, d) = (a.Run.Run.Noise!, a.Diagnosis);
            table.Text(a.Run.Id).Text(a.Run.Run.Origin.ToString()).Text(Date(a.Run.Run.StartedUtc)).Text(a.Run.Version).Text(a.Feedback.Evidence.ToString()).Text(a.Feedback.ActualSource?.ToString()).Text(a.Feedback.ActualText, 2000)
                .Text(a.Feedback.EvidenceText, 2000).Text(a.Feedback.Verdict.ToString()).Text(noise.Suspicion.ToString()).Text(noise.CustomText, 2000);
            Named(table, d);
            table.Text(d.State.ToString()).Text(d.Confidence.ToString()).Text(d.Traits == SoundTraits.None ? "" : d.Traits.ToString().Replace(",", ""))
                .Text(string.Join(" / ", d.Tones.Take(12).Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.Hz:0.#} Hz {t.LevelDb:0.#} dBFS {100 * t.ShareOfTime:0} %")))).Text(a.Run.Device).Flag(a.Run.HasAudio).Text(a.Run.Files[0].Name).Text(a.Run.Fingerprint).End();
        }
        return table.ToBytes();
    }

    private static void Named(Table table, DiagnosisFacts diagnosis)
    {
        for (var i = 0; i < 3; i++) table.Text(i < diagnosis.Sources.Count ? diagnosis.Sources[i].Source.ToString() : "").Text(i < diagnosis.Sources.Count ? diagnosis.Sources[i].Support.ToString() : "");
    }

    private static string Join(IEnumerable<string> values) => string.Join(", ", values);
    private static string Date(DateTimeOffset time) => time == default ? "" : time.UtcDateTime.ToString("yyyy-MM-dd'T'HH'Z'", CultureInfo.InvariantCulture);
    private static string Snake(string name) => string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}

/// <summary>A comma separated table. Missing numbers stay empty.</summary>
internal sealed partial class Table
{
    private readonly StringBuilder _text = new("\uFEFF");
    private readonly int _columns;
    private int _column;

    public Table(params string[] columns)
    {
        _columns = columns.Length;
        foreach (var column in columns) Raw(column);
        End();
    }

    /// <summary>
    /// Text of whoever. A spreadsheet runs what begins like a formula, also after blanks, in the wide characters of East Asian keyboards, and after a
    /// semicolon where that separates the cells; an apostrophe makes it text again.
    /// </summary>
    public Table Text(string? value, int longest = 400)
    {
        var text = FormulaStart().Replace(Words.Line(value, longest), "$1'");
        return Raw(text.AsSpan().IndexOfAny("\",;'") >= 0 || text.StartsWith(' ') ? "\"" + text.Replace("\"", "\"\"") + "\"" : text);
    }

    public Table Number(double? value) => Raw(value is { } v && double.IsFinite(v) ? Math.Round(v, 4).ToString(CultureInfo.InvariantCulture) : "");
    public Table Flag(bool value) => Raw(value ? "1" : "0");
    public Table Percent(Share share) => Raw(share.Percent?.ToString(CultureInfo.InvariantCulture) ?? "");
    public Table Spread(Spread s) => Number(s.Median).Number(s.Lowest).Number(s.Highest);

    public void End()
    {
        if (_column != _columns) throw new InvalidOperationException($"{_column} of {_columns} columns");
        _text.Append("\r\n");
        _column = 0;
    }

    public byte[] ToBytes() => Encoding.UTF8.GetBytes(_text.ToString());

    private Table Raw(string value)
    {
        if (_column++ > 0) _text.Append(',');
        _text.Append(value);
        return this;
    }

    [GeneratedRegex(@"(^\s*|;\s*)(?=[=+\-@\uFF1D\uFF0B\uFF0D\uFF20])")]
    private static partial Regex FormulaStart();
}
