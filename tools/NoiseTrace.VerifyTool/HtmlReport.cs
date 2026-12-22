using System.Globalization;
using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.VerifyTool;

/// <summary>Text that has already been escaped, or was written here. Only this gets into the page, so that a forgotten escape does not compile.</summary>
internal readonly record struct Html(string Markup)
{
    public static Html Empty => new("");
    public static Html operator +(Html a, Html b) => new(a.Markup + b.Markup);
    public bool IsEmpty => string.IsNullOrEmpty(Markup);

    /// <summary>Escapes for text and double-quoted attributes.</summary>
    public static Html Text(string? text)
    {
        var result = new StringBuilder();
        foreach (var rune in Words.Line(text, 2000).EnumerateRunes())
        {
            result.Append(rune.Value switch
            {
                '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\'' => "&#39;", 0xFFFE or 0xFFFF => "", _ => rune.ToString(),
            });
        }
        return new Html(result.ToString());
    }
}

/// <summary>
/// The report as one HTML file without scripts, links or anything from outside. It names no folder of this PC and repeats nothing users have written, so that it
/// can be shown to others. Well-formed XML as well, which the tests use.
/// </summary>
internal sealed class HtmlReport
{
    private const int MostRows = 40, MostClassRows = 20, MostVersions = 4;

    private readonly Statistics _s;
    private readonly ILocalizer _t;
    private readonly DateTimeOffset _now;
    private readonly StringBuilder _page = new();

    private HtmlReport(Statistics statistics, ILocalizer text, DateTimeOffset now) => (_s, _t, _now) = (statistics, text, now);

    public static byte[] Render(Statistics statistics, ILocalizer text, DateTimeOffset now) => new HtmlReport(statistics, text, now).Page();

    private byte[] Page()
    {
        var mark = _s.IncludesSimulated ? T("tool.report.simulatedMark") : Html.Empty;
        Raw("<!DOCTYPE html>\n<html lang=\"").Raw(_t.Language == "zh-CN" ? "zh-CN" : "en").Raw("\">\n<head>\n<meta charset=\"utf-8\"/>\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>\n");
        // The page never needs the network; the policy makes the browser enforce it.
        Raw("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\"/>\n<meta name=\"robots\" content=\"noindex\"/>\n<title>");
        Raw(mark.IsEmpty ? "" : mark.Markup + " \u00B7 ").Put(T("tool.report.title")).Raw("</title>\n<style>").Raw(Css).Raw("</style>\n</head>\n<body>\n");
        if (!mark.IsEmpty) Element("div", mark, "origin");
        Raw("<div class=\"page\">\n<header>\n").Raw(Mark).Raw("<div class=\"title\">\n");
        Element("h1", T("tool.report.title"));
        Element("p", T("tool.report.lead", N(_s.Counted.Count), N(_s.Devices.Count)), "session");
        Raw("</div>\n<div class=\"meta\"><span class=\"wordmark\">Noise<b>Trace</b></span>").Element("span", T("tool.report.made", _now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        Element("span", T("tool.report.version", AppInfo.Version));
        Raw("</div>\n</header>\n<main>\n");
        if (_s.IncludesSimulated) Callout("simulated", "tool.report.simulatedTitle", "tool.report.simulatedText");
        Overview();
        if (_s.Counted.Count > 0)
        {
            Checks();
            Classes();
            Readings();
            Versions();
            Problems();
            Performance();
            Feedback();
            DeviceList();
        }
        Simulated();
        PackageList();
        Raw("</main>\n<footer>\n").Element("p", T("tool.report.footer")).Raw("</footer>\n</div>\n</body>\n</html>\n");
        return Encoding.UTF8.GetBytes(_page.ToString());
    }

    // ------------------------------------------------------------------ sections

    private void Overview()
    {
        Section("overview");
        if (_s.Counted.Count == 0) Callout("info", "tool.report.nothingTitle", "tool.report.nothingText");
        var dates = _s.Counted.Select(r => r.Run.StartedUtc).Where(d => d != default).ToList();
        var facts = new List<(string, Html)>
        {
            ("packages", T("tool.fact.packages.value", N(_s.Counted.Count), N(_s.Counted.Sum(r => r.Files.Count)))),
            ("devices", N_(_s.Devices.Count)),
            ("versions", Text(_s.Versions.Count == 0 ? "–" : _t.List(_s.Versions.Reverse().Take(12).Select(Version)))),
            ("period", Text(dates.Count == 0 ? "–" : $"{Date(dates.Min())} – {Date(dates.Max())}")),
            ("modes", Text(_s.Counted.Count == 0 ? "–" : _t.List(_s.Counted.CountBy(r => r.Run.Mode).OrderByDescending(m => m.Value).ThenBy(m => m.Key).Select(m => $"{_t.Get("verify.mode." + m.Key)} {N(m.Value)}")))),
            ("simulated", T(_s.IncludesSimulated ? "tool.fact.simulated.in" : "tool.fact.simulated.out", N(_s.Simulated.Count))),
        };
        if (_s.Collection.Damaged.Count > 0) facts.Add(("damaged", N_(_s.Collection.Damaged.Count)));
        Raw("<table class=\"facts\"><tbody>\n");
        foreach (var (name, value) in facts) Raw("<tr>").Element("th", T("tool.fact." + name), attributes: " scope=\"row\"").Element("td", value).Raw("</tr>\n");
        Raw("</tbody></table>\n");
        Element("h3", T("tool.report.howTitle"));
        Raw("<ul>\n");
        foreach (var line in new[] { "sample", "device", "newest", "percent", "noResult" }) Element("li", T("tool.how." + line, N(Share.Fewest)));
        Raw("</ul>\n");
    }

    private void Checks()
    {
        Section("checks", "tool.section.checks.text");
        var bars = _s.Checks.Any(c => !Bar(c.Tally).IsEmpty);
        if (bars)
        {
            Raw("<p class=\"legend\">");
            foreach (var (css, key) in new[] { ("p", "verify.outcome.Passed"), ("a", "verify.outcome.Attention"), ("f", "verify.outcome.Failed"), ("n", "tool.column.noResult") }) Raw($"<span><i class=\"{css}\"></i>").Put(T(key)).Raw("</span>");
            Raw("</p>\n");
        }
        Table(bars ? "lrlrrrl" : "lrrrrl", ["tool.column.check", "tool.column.devices", .. bars ? [""] : Array.Empty<string>(), "verify.outcome.Passed", "verify.outcome.Attention", "verify.outcome.Failed", "tool.column.noResult"],
            _s.Checks.Select(c => (Html[])[Two(_t.CheckTitle(c.Check), c.Check), Count(c.Tally), .. bars ? [Bar(c.Tally)] : Array.Empty<Html>(), .. Results(c.Tally)]), 100, "checks.csv");
    }

    private void Classes()
    {
        Section("classes", "tool.section.classes.text");
        foreach (var dimension in _s.Classes.GroupBy(c => c.Dimension))
        {
            Element("h3", T("tool.class." + dimension.Key));
            Table("lrrrrll", ["tool.column.value", "tool.column.devices", "verify.outcome.Passed", "verify.outcome.Attention", "verify.outcome.Failed", "tool.column.noResult", "tool.column.often"],
                dimension.Select(c => (Html[])[Text(_t.ClassValue(c.Dimension, c.Value)), Count(c.Tally), .. Results(c.Tally), Often(c.Checks)]), MostClassRows, "devices-by-class.csv", [18, 13, 10, 10, 9, 19, 21]);
        }
    }

    private void Readings()
    {
        if (_s.Sensors.Count == 0) return;
        Section("readings", "tool.section.readings.text");
        Table("lrll", ["tool.column.reading", "tool.column.available", "tool.column.sources", "tool.column.reasons"], _s.Sensors.Select(r => new[]
        {
            Text(_t.Get("hardware.role." + r.Role)), Rate(r.Available), Text(_t.List(r.Providers.Select(p => $"{p.Provider} {N(p.Devices)}"))),
            Text(_t.List(r.Reasons.Select(x => $"{_t.Get("hardware.reason." + x.Reason)} {N(x.Devices)}"))),
        }), 100, "readings.csv");
    }

    private void Versions()
    {
        Section("versions", "tool.section.versions.text");
        if (_s.Versions.Count < 2)
        {
            Element("p", T("tool.versions.onlyOne", Version(_s.Versions[0])));
            return;
        }
        var shown = _s.Versions.TakeLast(MostVersions).ToHashSet();
        var rows = new List<Html[]>();
        foreach (var check in _s.ByVersion.Where(v => shown.Contains(v.Version)).GroupBy(v => v.Check).Where(g => g.Count() > 1))
            foreach (var (v, i) in check.Reverse().Select((v, i) => (v, i))) rows.Add([i == 0 ? Text(_t.CheckTitle(v.Check)) : new Html("<span class=\"again\">") + Text(_t.CheckTitle(v.Check)) + new Html("</span>"), Text(Version(v.Version)), Count(v.Tally), .. Results(v.Tally)]);
        Table("llrrrrl", ["tool.column.check", "tool.column.version", "tool.column.devices", "verify.outcome.Passed", "verify.outcome.Attention", "verify.outcome.Failed", "tool.column.noResult"], rows, 160, "versions.csv");

        var (from, to) = _s.Compared!.Value;
        Element("h3", T("tool.changes.title", Version(from), Version(to)));
        if (_s.Changes.Count == 0) Element("p", T("tool.changes.none"), "muted");
        else
        {
            Element("p", T("tool.changes.text"), "muted");
            Table("lrrrr", ["tool.column.check", "tool.column.both", "tool.column.better", "tool.column.same", "tool.column.worse"], _s.Changes.Select(c => new[] { Text(_t.CheckTitle(c.Check)), N_(c.Devices), N_(c.Better), N_(c.Same), N_(c.Worse) }), 100, "version-changes.csv");
        }
    }

    private void Problems()
    {
        Section("problems", "tool.section.problems.text");
        if (_s.Problems.Count == 0) Element("p", T("tool.problems.none"), "muted");
        else
            Table("lllrl", ["tool.column.problem", "tool.column.check", "tool.column.result", "tool.column.devices", "tool.column.versions"],
                _s.Problems.Select(p => new[] { Sentence(p), Text(_t.CheckTitle(p.Checks[0])), Badge(p.Outcome), Count(p.Devices, p.Packages), Text(VersionList(p.Versions)) }), MostRows, "problems.csv");
        if (_s.Hindrances.Count > 0)
        {
            Element("h3", T("tool.hindrances.title"));
            Element("p", T("tool.hindrances.text"), "muted");
            Table("lllr", ["tool.column.reason", "tool.column.result", "tool.column.checks", "tool.column.devices"],
                _s.Hindrances.Select(p => new[] { Sentence(p), Badge(p.Outcome), Text(_t.List(p.Checks.Take(4).Select(_t.CheckTitle)) + (p.Checks.Count > 4 ? "…" : "")), Count(p.Devices, p.Packages) }), 15, "problems.csv");
        }
        Element("h3", T("tool.errors.title"));
        if (_s.Errors.Count == 0) Element("p", T("tool.errors.none"), "muted");
        else
            Table("llrl", ["tool.column.error", "tool.column.checks", "tool.column.devices", "tool.column.versions"],
                _s.Errors.Select(e => new[] { new Html("<code>") + Text(e.Code) + new Html("</code>"), Text(_t.List(e.Checks.Take(4).Select(_t.CheckTitle))), Count(e.Devices, e.Packages), Text(VersionList(e.Versions)) }), MostRows, "errors.csv");
    }

    private void Performance()
    {
        if (_s.Performance.Count == 0 && _s.Measures.Count == 0) return;
        Section("performance", "tool.section.performance.text");
        var shown = _s.Versions.TakeLast(MostVersions).ToHashSet();
        Table("lrrrrr", ["tool.column.version", "tool.column.devices", "tool.column.processor", "tool.column.memory", "tool.column.lostSound", "tool.column.interrupted"],
            _s.Performance.Where(p => shown.Contains(p.Version)).Reverse().Select(p => new[] { Text(Version(p.Version)), Count(p.Devices, p.Packages), Range(p.Processor, "%"), Range(p.Memory, "MB"), Rate(p.LostSound), Rate(p.Interrupted) }), MostRows, "performance.csv");
        Table("lllrr", ["tool.column.measurement", "tool.column.check", "tool.column.version", "tool.column.devices", "tool.column.typical"],
            _s.Measures.Where(m => Statistics.SpeedMeasures.Contains(m.Measure) && shown.Contains(m.Version)).GroupBy(m => (m.Check, m.Measure, m.Unit)).SelectMany(g => g.Reverse()).Select(m => new[] { Text(_t.Measure(m.Measure)), Text(_t.CheckTitle(m.Check)), Text(Version(m.Version)), N_(m.Values.Count), Range(m.Values, m.Unit) }), MostRows, "measurements.csv");
    }

    private void Feedback()
    {
        Section("feedback", "tool.section.feedback.text");
        Element("p", T("tool.feedback.count", N(_s.NoiseTests), N(_s.Answers.Count), N(_s.Answers.Count(a => a.IsKnown))));
        Element("h3", T("tool.known.title"));
        var known = _s.Answers.Where(a => a.IsKnown).ToList();
        if (known.Count == 0) Element("p", T("tool.known.none"), "muted");
        else
        {
            Element("p", T("tool.known.text"), "muted");
            Table("lrrrrr", ["tool.column.actual", "tool.column.tests", "tool.naming.First", "tool.naming.Further", "tool.naming.OtherOnly", "tool.naming.Nothing"],
                _s.Known.Select(k => new[] { Text(_t.Term(k.Actual)), Count(k.Tests, k.Devices, "tool.fromDevices"), Rate(k.Of(Naming.First)), Rate(k.Of(Naming.Further)), Rate(k.Of(Naming.OtherOnly)), Rate(k.Of(Naming.Nothing)) }), MostRows, "answers.csv");
            Table("lllll", ["tool.column.package", "tool.column.actual", "tool.column.evidence", "tool.column.named", "tool.column.state"],
                known.Select(a => new[] { Two(a.Run.Id, Version(a.Run.Version)), Text(_t.Term(a.Feedback.ActualSource!.Value)), T("tool.evidence." + a.Feedback.Evidence), Named(a), Text(_t.Term(a.Diagnosis.State)) }), 25, "answers.csv");
        }
        Element("h3", T("tool.opinions.title"));
        var opinions = _s.Answers.Where(a => !a.IsKnown).ToList();
        if (opinions.Count == 0) Element("p", T("tool.opinions.none"), "muted");
        else
        {
            Element("p", T("tool.opinions.text"), "muted");
            // Numbers only, never a share: opinions do not add up to a measurement, however many there are.
            Table("lr", ["tool.column.opinion", "tool.column.tests"], opinions.GroupBy(a => a.Feedback.Verdict).OrderBy(g => g.Key).Select(g => new[] { T("tool.opinion." + g.Key), Count(g.Count(), g.Select(a => a.Run.Device).Distinct().Count(), "tool.fromDevices") }), MostRows, "answers.csv");
        }
    }

    private void DeviceList()
    {
        Section("devices", "tool.section.devices.text");
        if (_s.WithoutNames > 0) Element("p", T("tool.devices.withoutNames", N(_s.WithoutNames)), "muted");
        Table("llrrrl", ["tool.class.processor", "tool.column.graphics", "tool.column.threads", "tool.column.memorySize", "tool.column.packages", "tool.column.versions"], _s.Devices.Select(d =>
        {
            var pc = d.Runs[0].Run.System;
            var kind = pc.IsVirtualMachine ? "tool.device.virtual" : pc.HasBattery ? "tool.device.laptop" : "tool.device.desktop";
            return new[]
            {
                Two(pc.CpuName is { } cpu ? Devices.Name(cpu) : _t.Get("tool.notStated"), _t.Get(kind)), Text(pc.GpuNames.Count > 0 ? string.Join(" + ", pc.GpuNames.Take(8).Select(Devices.Name)) : _t.Get("tool.notStated")),
                N_(pc.LogicalProcessors), Text(pc.MemoryMegabytes is { } memory ? $"{N(memory / 1024)} GB" : "–"), N_(d.Runs.Count), Text(VersionList(d.Versions)),
            };
        }), MostRows, "packages.csv");
    }

    private void Simulated()
    {
        if (_s.Simulated.Count == 0 && _s.SimulatedResults.Count == 0) return;
        Section("simulated", _s.IncludesSimulated ? "tool.section.simulated.textIn" : "tool.section.simulated.text", badge: true);
        if (_s.Simulated.Count > 0) Runs(_s.Simulated, MostRows);
        if (_s.SimulatedResults.Count > 0)
        {
            Element("h3", T("tool.simulated.singleTitle"));
            Element("p", T("tool.simulated.singleText"), "muted");
            Table("lr", ["tool.column.check", "tool.column.packages"], _s.SimulatedResults.Select(r => new[] { Text(_t.CheckTitle(r.Check)), N_(r.Packages) }), MostRows, "packages.csv");
        }
    }

    private void PackageList()
    {
        var real = _s.Collection.Runs.Where(r => r.IsReal).ToList();
        if (real.Count == 0) return;
        Section("packages", "tool.section.packages.text");
        Runs(real, 100);
    }

    private void Runs(IReadOnlyList<StoredRun> runs, int most) => Table("llllll", ["tool.column.package", "tool.column.date", "tool.column.version", "tool.column.mode", "tool.column.result", "tool.column.device"], runs.Select(r => new[]
    {
        new Html("<code>") + Text(r.Id) + new Html("</code>"), Text(Date(r.Run.StartedUtc)), Text(Version(r.Version)), T("verify.mode." + r.Run.Mode),
        Badge(r.Run.Overall) + (r.IsReal ? Html.Empty : new Html(" <span class=\"badge simulated\">") + Text(_t.Term(r.Run.Origin)) + new Html("</span>")),
        Two(r.Run.System.CpuName is { } cpu ? Devices.Name(cpu) : _t.Get("tool.notStated"), r.Run.System.GpuNames.Count > 0 ? string.Join(" + ", r.Run.System.GpuNames.Take(8).Select(Devices.Name)) : null),
    }), most, "packages.csv");

    // ------------------------------------------------------------------ cells

    private static Html Text(string? text) => Html.Text(text);
    private Html T(string key, params object?[] args) => Html.Text(args.Length == 0 ? _t.Get(key) : _t.Format(key, args));
    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static Html N_(long value) => new(N(value));
    private static Html Small(Html text) => new Html("<small>") + text + new Html("</small>");
    private static Html Two(string main, string? below) => Text(main) + (string.IsNullOrEmpty(below) ? Html.Empty : Small(Text(below)));

    private Html Count(Tally t) => Count(t.Devices, t.Packages);
    private Html Count(int devices, int packages, string key = "tool.fromPackages") => N_(devices) + (packages == devices ? Html.Empty : Small(T(key, N(packages))));

    /// <summary>Always so many of so many. The percentage comes on top when there are enough cases.</summary>
    private static Html Rate(Share s) => s.Whole == 0 ? new Html("–")
        : s.Part == 0 ? new Html($"<span class=\"zero\">0\u00A0/\u00A0{N(s.Whole)}</span>") : new Html($"{N(s.Part)}\u00A0/\u00A0{N(s.Whole)}") + (s.Percent is { } percent ? Small(new Html($"{N(percent)}\u00A0%")) : Html.Empty);

    private Html[] Results(Tally t) =>
    [
        Rate(t.Of(CheckOutcome.Passed)), Rate(t.Of(CheckOutcome.Attention)), Rate(t.Of(CheckOutcome.Failed)),
        t.NoResult == 0 ? new Html("<span class=\"zero\">0</span>") : Rate(t.WithoutResult) + Small(Text(_t.List(new[] { CheckOutcome.NotConnected, CheckOutcome.PermissionDenied, CheckOutcome.NotSupported, CheckOutcome.NotRun, CheckOutcome.NeedsConfirmation }
            .Where(o => t[o] > 0).Select(o => $"{_t.Get("tool.outcome." + o)} {N(t[o])}")))),
    ];

    /// <summary>For the eye; the numbers stand next to it. Without enough cases there is none, for the same reason as there is no percentage.</summary>
    private static Html Bar(Tally t)
    {
        if (t.Devices < Share.Fewest || t.Results == 0) return Html.Empty;
        var bar = new StringBuilder("<span class=\"bar\" aria-hidden=\"true\">");
        foreach (var (css, count) in new[] { ("p", t[CheckOutcome.Passed]), ("a", t[CheckOutcome.Attention]), ("f", t[CheckOutcome.Failed]), ("n", t.NoResult) })
            if (count > 0) bar.Append(CultureInfo.InvariantCulture, $"<i class=\"{css}\" style=\"flex-grow:{count}\"></i>");
        return new Html(bar.Append("</span>").ToString());
    }

    private Html Often(IReadOnlyList<CheckRow> checks)
    {
        var lines = checks.Select(c => (c.Check, Bad: c.Tally[CheckOutcome.Failed] + c.Tally[CheckOutcome.Attention], c.Tally.Ran)).Where(c => c.Bad > 0).OrderByDescending(c => c.Bad).ThenBy(c => c.Ran).ThenBy(c => c.Check, StringComparer.Ordinal).Take(3)
            .Select(c => new Html("<div>") + Text(_t.CheckTitle(c.Check)) + new Html($" {N(c.Bad)}\u00A0/\u00A0{N(c.Ran)}</div>")).ToList();
        return lines.Count == 0 ? new Html("–") : lines.Aggregate((a, b) => a + b);
    }

    private Html Range(Spread s, string unit)
    {
        if (s.Count == 0) return new Html("–");
        static string F(double v) => (Math.Abs(v) >= 100 ? Math.Round(v) : Math.Round(v, Math.Abs(v) >= 10 ? 1 : 2)).ToString(CultureInfo.InvariantCulture);
        return Text($"{F(s.Median)} {unit}") + (F(s.Lowest) != F(s.Highest) ? Small(T("tool.range", F(s.Lowest), F(s.Highest))) : Html.Empty);
    }

    private Html Sentence(ProblemRow p) => _t.HasKey(p.Text.Key, JsonLocalizer.FallbackLanguage) || p.Text.IsLiteral ? Text(_t.Pattern(p.Text)) : p.Text.IsEmpty ? T("tool.notStated") : new Html("<code>") + Text(p.Text.Key) + new Html("</code>");

    private Html Badge(CheckOutcome o) => new Html($"<span class=\"badge {o switch { CheckOutcome.Passed => "good", CheckOutcome.Attention => "attention", CheckOutcome.Failed or CheckOutcome.PermissionDenied => "critical", _ => "neutral" }}\">") + Text(_t.Get("tool.outcome." + o)) + new Html("</span>");

    private Html Named(Answer a) => a.Naming == Naming.Nothing ? T("tool.naming.Nothing") : Text(_t.List(a.Diagnosis.Sources.Take(3).Select(s => _t.With(_t.Term(s.Source), _t.Term(s.Support)))));

    private string Version(string version) => version.Length > 0 ? version : _t.Get("tool.notStated");
    private string VersionList(IReadOnlyList<string> versions) => _t.List(versions.Reverse().Take(4).Select(Version)) + (versions.Count > 4 ? "…" : "");
    private static string Date(DateTimeOffset time) => time == default ? "–" : time.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ building blocks

    private HtmlReport Raw(string markup)
    {
        _page.Append(markup);
        return this;
    }

    private HtmlReport Put(Html text) => Raw(text.Markup);

    private HtmlReport Element(string name, Html text, string? css = null, string attributes = "") =>
        Raw($"<{name}{(css is null ? "" : $" class=\"{css}\"")}{attributes}>").Put(text).Raw($"</{name}>").Raw(name is "span" or "th" or "td" ? "" : "\n");

    private void Section(string id, string? text = null, bool badge = false)
    {
        Raw($"<h2 id=\"{id}\"><span>").Put(T("tool.section." + id)).Raw("</span>");
        if (badge || _s.IncludesSimulated && id is not ("overview" or "packages")) Element("span", T("tool.report.simulatedMark"), "badge simulated");
        Raw("</h2>\n");
        if (text is not null) Element("p", T(text), "muted");
    }

    private void Callout(string css, string title, string text) => Raw($"<div class=\"callout {css}\" role=\"note\">").Element("strong", T(title)).Element("p", T(text)).Raw("</div>\n");

    /// <param name="align">One letter per column, l or r.</param>
    /// <param name="heads">Keys of the headings. They stand again in front of every cell on a phone, where the rows become blocks.</param>
    private void Table(string align, string[] heads, IEnumerable<Html[]> rows, int most, string file, int[]? widths = null)
    {
        var all = rows.ToList();
        if (all.Count == 0) return;
        Raw("<div class=\"scroll\"><table class=\"data\">\n");
        if (widths is not null) Raw("<colgroup>" + string.Concat(widths.Select(w => $"<col style=\"width:{N(w)}%\"/>")) + "</colgroup>\n");
        Raw("<thead><tr>");
        for (var i = 0; i < heads.Length; i++) Raw($"<th scope=\"col\"{(align[i] == 'r' ? " class=\"r\"" : "")}>").Put(heads[i].Length > 0 ? T(heads[i]) : Html.Empty).Raw("</th>");
        Raw("</tr></thead>\n<tbody>\n");
        foreach (var row in all.Take(most))
        {
            Raw("<tr>");
            for (var i = 0; i < heads.Length; i++)
            {
                var cell = i < row.Length ? row[i] : Html.Empty;
                Raw("<td").Raw(align[i] == 'r' ? " class=\"r\"" : cell.IsEmpty ? " class=\"none\"" : "").Raw(heads[i].Length > 0 ? " data-head=\"" + T(heads[i]).Markup + "\"" : "").Raw("><div>").Put(cell).Raw("</div></td>");
            }
            Raw("</tr>\n");
        }
        Raw("</tbody></table></div>\n");
        if (all.Count > most) Element("p", T("tool.more", N(all.Count - most), file), "muted");
    }

    /// <summary>The geometry of assets/brand/logo-mark.svg.</summary>
    private const string Mark =
        "<svg class=\"mark\" xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 256 256\" width=\"44\" height=\"44\" aria-hidden=\"true\"><rect width=\"256\" height=\"256\" rx=\"56\" fill=\"#101418\"/>" +
        "<path d=\"M76 184 V84 L180 184 V98\" fill=\"none\" stroke=\"#3FD9C1\" stroke-width=\"20\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/><circle cx=\"180\" cy=\"72\" r=\"16\" fill=\"none\" stroke=\"#3FD9C1\" stroke-width=\"10\"/></svg>\n";

    /// <summary>The look of the reports of NoiseTrace, with the dark tokens of docs/DESIGN.md. Paper is always light.</summary>
    private const string Css = """

        :root{color-scheme:light;--page:#f4f5f7;--surface:#fff;--text:#161a1e;--secondary:#4a545e;--border:#dce0e4;--strong:#bec6cd;--accent:#09796b;--accent-bg:#d8f3ee;--idle:#bec6cd;
        --violet:#4a37b8;--violet-bg:#e7e3fb;--orange:#8f500b;--orange-bg:#faebd9;--red:#b02436;--red-bg:#fadde0;--blue:#1a68ae;--blue-bg:#ddecf9;--gray-bg:#e7eaed;--bar-a:#d07a1c;--bar-f:#b92c3c}
        @media screen and (prefers-color-scheme:dark){:root{color-scheme:dark;--page:#0e1114;--surface:#14181c;--text:#e7ebee;--secondary:#a5afb8;--border:#262e35;--strong:#38424b;--accent:#3fd9c1;--accent-bg:#143b37;--idle:#48525a;
        --violet:#b3a6ff;--violet-bg:#272447;--orange:#f2a65a;--orange-bg:#3a2a19;--red:#f58490;--red-bg:#3d1c21;--blue:#5ab0f2;--blue-bg:#162c3f;--gray-bg:#222930;--bar-a:#f2a65a;--bar-f:#f0616d}}
        *{box-sizing:border-box}
        html{-webkit-text-size-adjust:100%}
        body{margin:0;background:var(--page);color:var(--text);font:14px/1.5 Inter,"Segoe UI Variable Text","Segoe UI","Microsoft YaHei UI","Microsoft YaHei","PingFang SC","Noto Sans CJK SC",sans-serif;font-variant-numeric:tabular-nums}
        .page{max-width:1120px;margin:24px auto;padding:36px 44px;background:var(--surface);border:1px solid var(--border);border-radius:6px}
        .origin{position:sticky;top:0;z-index:1;padding:7px 16px;text-align:center;font-weight:600;letter-spacing:.04em;background:#5e4ad4;color:#fff}
        header{display:flex;align-items:center;gap:16px;padding-bottom:20px;border-bottom:1px solid var(--border)}
        .mark{flex:none}
        .title{flex:1;min-width:0}
        h1{margin:0;font-size:22px;font-weight:600;line-height:1.3}
        .session{margin:2px 0 0;color:var(--secondary);font-size:15px}
        .meta{flex:none;display:flex;flex-direction:column;text-align:right;font-size:12px;color:var(--secondary)}
        .wordmark{font-size:14px;font-weight:600;color:var(--text)}
        .wordmark b{font-weight:600;color:var(--accent)}
        h2{display:flex;align-items:center;gap:10px;margin:36px 0 10px;padding-bottom:6px;border-bottom:1px solid var(--border);font-size:18px;font-weight:600;line-height:1.35}
        h3{margin:22px 0 4px;font-size:15px;font-weight:600;line-height:1.4}
        p{margin:0 0 8px;overflow-wrap:anywhere}
        .muted,small{color:var(--secondary);font-size:12.5px}
        ul{margin:4px 0 10px;padding-left:20px}
        li{margin:3px 0}
        code{font:12px/1.5 "Cascadia Mono",Consolas,monospace;overflow-wrap:anywhere}
        .badge{display:inline-block;padding:1px 7px;border-radius:4px;font-size:12px;font-weight:600;line-height:1.6;white-space:nowrap}
        .good{background:var(--accent-bg);color:var(--accent)}
        .neutral{background:var(--gray-bg);color:var(--secondary)}
        .info{background:var(--blue-bg);color:var(--blue)}
        .attention{background:var(--orange-bg);color:var(--orange)}
        .critical{background:var(--red-bg);color:var(--red)}
        .simulated{background:var(--violet-bg);color:var(--violet)}
        .callout{margin:20px 0 12px;padding:10px 14px;border:1px solid currentColor;border-radius:6px}
        .callout p{margin:2px 0 0;color:var(--text)}
        .scroll{overflow-x:auto;margin:8px 0 14px}
        table{width:100%;border-collapse:collapse;font-size:13px;line-height:1.45}
        th,td{padding:6px 14px 6px 0;text-align:left;vertical-align:top;border-bottom:1px solid var(--border);overflow-wrap:break-word}
        th:last-child,td:last-child{padding-right:0}
        thead th{vertical-align:bottom;border-bottom-color:var(--strong);font-size:12px;font-weight:600;color:var(--secondary)}
        .r{text-align:right}
        .r+td:not(.r),.r+th:not(.r){padding-left:14px}
        .data td{min-width:64px}
        .data td:first-child{min-width:150px}
        .facts th{width:30%;font-weight:400;color:var(--secondary)}
        .again,.zero{color:var(--secondary)}
        small{display:block}
        .bar{display:flex;gap:2px;width:110px;height:8px;margin-top:6px}
        .bar i,.legend i{display:block;min-width:3px;border-radius:2px;background:var(--idle)}
        .bar i{flex:0 1 0}
        .bar .p,.legend .p{background:var(--accent)}
        .bar .a,.legend .a{background:var(--bar-a)}
        .bar .f,.legend .f{background:var(--bar-f)}
        .legend{display:flex;flex-wrap:wrap;gap:4px 16px;font-size:12.5px;color:var(--secondary)}
        .legend span{display:inline-flex;align-items:center;gap:6px}
        .legend i{width:10px;height:10px}
        footer{margin-top:36px;padding-top:12px;border-top:1px solid var(--border);font-size:12px;color:var(--secondary)}
        footer p{margin:0 0 2px}
        @media screen and (max-width:720px){
        .page{margin:0;padding:20px 16px;border:0;border-radius:0}
        header{flex-wrap:wrap}
        .meta{width:100%;text-align:left}
        .data,.data tbody,.data tr,.data td{display:block;width:auto}
        .data thead{display:none}
        .data tr{padding:8px 0;border-bottom:1px solid var(--strong)}
        .data td,.data .r+td:not(.r){display:flex;justify-content:space-between;gap:16px;min-width:0;padding:2px 0;border:0;text-align:right}
        .data td::before{content:attr(data-head);flex:none;max-width:45%;color:var(--secondary);text-align:left}
        .data td:first-child{display:block;font-weight:600;text-align:left}
        .data td:first-child::before{content:none}
        .data td:first-child small{font-weight:400}
        .data td.none{display:none}
        .data td>div{min-width:0;overflow-wrap:anywhere}
        .bar{width:160px}
        .facts th{width:40%}
        }
        @page{size:A4 landscape;margin:14mm}
        @media print{
        body{background:#fff;font-size:10pt;-webkit-print-color-adjust:exact;print-color-adjust:exact}
        .page{max-width:none;margin:0;padding:0;border:0}
        .origin{position:static;margin-bottom:14px}
        table{font-size:9pt}
        small,.muted{font-size:8.5pt}
        .scroll{overflow:visible}
        h2,h3{break-after:avoid}
        tr,.callout{break-inside:avoid}
        thead{display:table-header-group}
        }

        """;
}
