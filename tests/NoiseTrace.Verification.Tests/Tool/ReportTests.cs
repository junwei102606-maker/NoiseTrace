using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Simulation;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Engine.Noise;
using NoiseTrace.Verification.Packages;
using NoiseTrace.VerifyTool;
using static NoiseTrace.Verification.Tests.Tool.Community;

namespace NoiseTrace.Verification.Tests.Tool;

/// <summary>The page, the tables, the samples and the words.</summary>
[Collection(ToolCollection.Name)]
public sealed class ReportTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly Bench _bench = new();

    public void Dispose() => _bench.Dispose();

    /// <summary>What somebody could write into a package who wishes the maintainer no good.</summary>
    private static readonly string[] Hostile =
    [
        "<script>alert('own3d')</script>", "\"><img src=x onerror=alert(1)>", "</td></tr></table><h1>own3d</h1>", "=cmd|' /C calc'!A0", "+1+cmd", "-2+3", "@SUM(A1)", "\t=1+1", "\uFF1D1+1", "x;=1+1", "a\",=1+1,\"b", "line\r\nbreak,=1", "\u202Egnp.exe\u202C",
        "\u001b[2J\u001b]0;own3d\u0007", "&lt;b&gt; &#60;", "{0} {1} {99}", "javascript:alert(1)", "' onmouseover='alert(1)", "]]><!--", "@tool.help", "\u200B\u200B", "=HYPERLINK(\"http://evil.example\",\"x\")",
    ];

    private static readonly char[] FormulaStarts = ['=', '+', '-', '@', '\t', '\r', '\uFF1D', '\uFF0B', '\uFF0D', '\uFF20'];

    private static XDocument Parse(string html)
    {
        using var reader = XmlReader.Create(new StringReader(html), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        return XDocument.Load(reader);
    }

    [Fact]
    public async Task Hostile_packages_change_neither_page_nor_tables_nor_console()
    {
        Directory.CreateDirectory(_bench.In("in"));
        var known = new UserFeedback { Verdict = FeedbackVerdict.Correct, ActualSource = NoiseSource.Pump, Evidence = SourceEvidence.Technician, ActualText = "x", EvidenceText = "x" };
        foreach (var (evil, i) in Hostile.Select((h, i) => (h, i)))
        {
            // In every place where a package has a text, and past the filter of the export.
            var text = new TextPart { Key = "=", En = evil };
            WriteForged(_bench.In($@"in\{i:00}.ntverify"), Run(i, i, "0.12.0", Check("audio.capture", CheckOutcome.Failed), Check("phone.device", CheckOutcome.Attention)) with { Mode = VerificationMode.Noise, Noise = Noise([NoiseSource.Pump], known, Start, "x") }, r => r with
            {
                AppVersion = evil, Notes = evil,
                System = r.System! with
                {
                    Os = evil, Architecture = evil, Runtime = evil, Processor = evil, GraphicsCards = [evil, "NVIDIA " + evil], Microphones = [new MicrophonePart { Name = evil, FormFactor = evil, Format = evil, Default = true, Active = true }],
                    Sensors = [new SensorPart { Role = "GpuPower", Hardware = "Gpu", Count = 1, Provider = evil }],
                },
                Checks =
                [
                    r.Checks![0] with { Summary = text, Causes = [text], Advice = [text], Error = evil, Measurements = [new MeasurementPart { Id = "open_time", Value = 1, Unit = evil }], Facts = new() { ["form_factor"] = evil, [evil] = evil } },
                    r.Checks[1] with { Summary = new TextPart { Key = "verify.result.audio.quality.jumps", Args = [evil, "@" + evil] }, Facts = new() { ["phone_model"] = evil, ["phone_android"] = evil } },
                ],
                Noise = r.Noise! with { CustomText = evil, Diagnosis = r.Noise.Diagnosis! with { Headline = text }, Feedback = r.Noise.Feedback! with { ActualText = evil, EvidenceText = evil } },
            });
        }
        foreach (var language in new[] { "en", "zh-CN" })
        {
            Assert.Equal(ExitCode.Done, await _bench.Run("import", _bench.In("in"), "--language", language));
            Assert.Equal(ExitCode.Done, await _bench.Run("report", "--language", language));
            var html = await File.ReadAllTextAsync(_bench.Report, Token);
            var page = Parse(html);
            var allowed = new HashSet<string> { "html", "head", "meta", "title", "style", "body", "div", "header", "svg", "rect", "path", "circle", "h1", "h2", "h3", "p", "span", "b", "main", "table", "thead", "tbody", "tr", "th", "td", "ul", "li", "strong", "small", "code", "i", "footer", "colgroup", "col" };
            Assert.Equal([], page.Descendants().Select(e => e.Name.LocalName).Distinct().Where(n => !allowed.Contains(n)));
            Assert.DoesNotContain(page.Descendants().Attributes(), a => a.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase) || a.Name.LocalName is "href" or "src" or "action");
            Assert.Single(page.Descendants(), e => e.Name.LocalName == "h1");
            Assert.Contains("<script>alert('own3d')</script>", page.Root!.Value); // shown as what it is
            Assert.DoesNotContain(html, c => c is '\u202E' or '\u200B' or '\u001b' or '\u0007');

            foreach (var file in Directory.GetFiles(Path.Combine(_bench.Store, "report"), "*.csv"))
            {
                var content = await File.ReadAllTextAsync(file, Token);
                Assert.DoesNotContain(content, c => c is '\u001b' or '\u202E' or '\t');
                foreach (var row in Bench.ReadCsv(content))
                    foreach (var (column, value) in row)
                    {
                        // A minus is only allowed in front of a number.
                        Assert.False(value.Length > 0 && FormulaStarts.Contains(value.TrimStart()[..1].DefaultIfEmpty(' ').First()) && !Regex.IsMatch(value, @"^-\d+(\.\d+)?$"), $"{Path.GetFileName(file)} {column}: {value}");
                        Assert.DoesNotMatch(@";\s*[=+\-@\uFF1D]", value); // where a semicolon separates the cells
                    }
            }
        }
        Assert.Equal(ExitCode.Done, await _bench.Run("export-feedback"));
        Assert.All(Bench.ReadCsv(await File.ReadAllTextAsync(Path.Combine(_bench.Store, "known-answers.csv"), Token)).SelectMany(r => r.Values).Where(v => v.Length > 0), v => Assert.True(!FormulaStarts.Contains(v[0]) || double.TryParse(v, out _), v));
        await _bench.Run("list");
        Assert.DoesNotContain(_bench.Output, c => char.IsControl(c) && c is not ('\r' or '\n') || c is '\u202E' or '\u200B');
        foreach (var line in _bench.Output.Trim().Split('\n').Skip(1))
        {
            Assert.Equal(ExitCode.Done, await _bench.Run("show", line.Split(' ')[0]));
            Assert.DoesNotContain(_bench.Output, c => char.IsControl(c) && c is not ('\r' or '\n') || c is '\u202E' or '\u200B');
        }
    }

    [Fact]
    public async Task The_page_stands_alone_and_is_complete_in_both_languages()
    {
        await _bench.Run(await WriteManyAsync(_bench.In("in"), 120, Token), "--quiet");
        var sections = new List<int>();
        foreach (var language in new[] { "en", "zh-CN" })
        {
            Assert.Equal(ExitCode.Done, await _bench.Run("report", "--language", language));
            var html = await File.ReadAllTextAsync(_bench.Report, Token);
            var page = Parse(html);
            Assert.Equal(language, page.Root!.Attribute("lang")!.Value);
            Assert.Contains("default-src 'none'", html);
            Assert.DoesNotMatch(@"https?://(?!www\.w3\.org/2000/svg)|url\(|@import|<script", html);
            Assert.DoesNotContain(_bench.Folder, html); // no folder of this PC
            Assert.DoesNotContain(Environment.UserName, html, StringComparison.OrdinalIgnoreCase);
            var visible = string.Join('\n', page.Descendants().Where(e => !e.HasElements && e.Name.LocalName is not ("style" or "code")).Select(e => e.Value));
            Assert.DoesNotMatch(@"\b(tool|verify|term|hardware|audio|analysis)\.[a-zA-Z_]+\.|\{\d\}|NaN", visible.Replace("audio.wav", "")); // a key instead of its words
            if (language == "zh-CN") Assert.DoesNotMatch("电平|探头", visible);
            // Every column has its name in front of the cell as well, for narrow screens.
            Assert.All(page.Descendants().Where(e => e.Name.LocalName == "table" && (string?)e.Attribute("class") == "data"), t =>
            {
                var heads = t.Descendants().Where(e => e.Name.LocalName == "th").Select(h => h.Value).ToList();
                Assert.All(t.Descendants().Where(e => e.Name.LocalName == "tr").Skip(1), r => Assert.Equal(heads, r.Elements().Select(c => (string?)c.Attribute("data-head") ?? "")));
            });
            sections.Add(page.Descendants().Count(e => e.Name.LocalName == "h2"));
            foreach (var id in new[] { "overview", "checks", "classes", "readings", "versions", "problems", "performance", "feedback", "devices", "simulated", "packages" }) Assert.Contains($"id=\"{id}\"", html);
            // Below five devices there is no percentage anywhere.
            foreach (var cell in page.Descendants().Where(e => e.Name.LocalName == "td" && e.Value.Contains('%') && e.Value.Contains('/')))
                Assert.True(int.Parse(Regex.Match(cell.Value, @"/\u00A0(\d+)").Groups[1].Value) >= Share.Fewest, cell.Value);
        }
        Assert.Equal(sections[0], sections[1]);
    }

    [Fact]
    public async Task Simulated_data_are_marked_wherever_they_are_counted()
    {
        await _bench.Export(@"in\1.ntverify", Run(1, 1, "0.12.0", Check("audio.capture", CheckOutcome.Passed)));
        await _bench.Export(@"in\2.ntverify", Run(2, 2, "0.12.0", Check("audio.capture", CheckOutcome.Failed, origin: DataOrigin.Simulated)) with { Origin = DataOrigin.Simulated });
        await _bench.Run(_bench.In("in"));
        var html = await File.ReadAllTextAsync(_bench.Report, Token);
        Assert.DoesNotContain("This report counts simulated packages", html);
        Assert.Contains("They count in none of the numbers above", html);
        Assert.Equal(("1", "measured"), (_bench.Csv("checks.csv").Single()["devices"], _bench.Csv("checks.csv").Single()["data"]));

        await _bench.Run("report", "--include-simulated");
        html = await File.ReadAllTextAsync(_bench.Report, Token);
        Assert.Contains("<title>SIMULATED DATA", html);
        Assert.Contains("This report counts simulated packages", html);
        Assert.Contains("class=\"origin\">SIMULATED DATA", html);
        Assert.Equal(("2", "with_simulated"), (_bench.Csv("checks.csv").Single()["devices"], _bench.Csv("checks.csv").Single()["data"]));

        // Nothing but simulated packages: no numbers at all, instead of a table full of zeros.
        await _bench.Run("import", _bench.In(@"in\2.ntverify"), "--data", _bench.In("other"));
        html = await File.ReadAllTextAsync(_bench.In(@"other\report\report.html"), Token);
        Assert.Contains("Nothing to count yet", html);
        Assert.DoesNotContain("id=\"checks\"", html);
    }

    // ------------------------------------------------------------------ samples

    private static string Repository([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        var root = here;
        while (!File.Exists(Path.Combine(root, "NoiseTrace.slnx"))) root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException();
        return root;
    }

    [Fact]
    public async Task The_samples_in_the_repository_are_simulated_valid_and_up_to_date()
    {
        var folder = Path.Combine(Repository(), "samples", "verification");
        var expected = Samples.All();
        Assert.Equal(expected.Select(e => e.Name + ".ntverify").Order(), Directory.GetFiles(folder, "*.ntverify").Select(f => Path.GetFileName(f)).Order());
        Assert.InRange(expected.Count, 4, 6);
        foreach (var (name, run) in expected)
        {
            Assert.StartsWith("simulated-", name);
            var content = await Writer.ReadAsync(Path.Combine(folder, name + ".ntverify"), Token);
            Assert.Equal((PackageProblem.None, null), (content.Problem, content.Detail));
            var read = content.Run!;
            // The measured part has to be what the program makes today; the sentences may change with the tables.
            Assert.Equal(Stored(run).Fingerprint, content.Fingerprint);
            Assert.Equal(DataOrigin.Simulated, read.Origin);
            Assert.All(read.Checks, c => Assert.Equal(DataOrigin.Simulated, c.Origin));
            Assert.All(read.System.Microphones, m => Assert.Equal(DataOrigin.Simulated, m.Origin));
            Assert.Contains("Simulated", read.Notes);
            Assert.Contains("(simulated)", read.System.CpuName);
            Assert.All(read.System.GpuNames, g => Assert.Contains("(simulated)", g));
        }
        foreach (var language in new[] { "en", "zh-CN" })
        {
            var html = await File.ReadAllTextAsync(Path.Combine(folder, "report-" + language, Reports.PageName), Token);
            Assert.Contains("class=\"origin\"", html);
            Parse(html);
            Assert.All(Bench.ReadCsv(await File.ReadAllTextAsync(Path.Combine(folder, "report-" + language, "checks.csv"), Token)), r => Assert.Equal("with_simulated", r["data"]));
        }
    }

    [Fact]
    public async Task Samples_do_not_depend_on_the_pc_and_use_real_checks_and_sentences()
    {
        await Samples.WriteAsync(_bench.In("one"), Token);
        await Task.Delay(1100, Token); // another second of the clock
        await Samples.WriteAsync(_bench.In("two"), Token);
        var files = Directory.GetFiles(_bench.In("one"), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_bench.In("one"), f)).ToList();
        Assert.All(files, f => Assert.Equal(File.ReadAllBytes(Path.Combine(_bench.In("one"), f)), File.ReadAllBytes(Path.Combine(_bench.In("two"), f))));

        // The tool does not know the engine; its samples must still name what exists there.
        var engine = EngineChecks.Create(new NoiseTrace.Reporting.ReportExporter(Words.Load("en")), null, Words.Load("en")).Concat(NoiseChecks.Create(new NoiseTrace.Analysis.Diagnosis.SessionAnalyzer(), Words.Load("en"))).ToDictionary(c => c.Info.Id, c => c.Info);
        var text = Words.Load("en");
        foreach (var (name, run) in Samples.All())
        {
            Assert.All(run.Checks, c => Assert.Equal(engine[c.Id].Group, c.Group));
            Assert.All(run.Checks.SelectMany(c => c.Advice.Append(c.Summary)), t => Assert.True(text.HasKey(t.Key), $"{name}: {t.Key}"));
            Assert.All(run.Checks.SelectMany(c => c.Measurements), m => Assert.True(text.HasKey("verify.measure." + m.Id), $"{name}: {m.Id}"));
            Assert.All(run.Checks, c => Assert.DoesNotMatch(@"\{\d\}", text.Resolve(c.Summary)));
            Assert.All(run.Checks.SelectMany(c => c.Facts.Keys), k => Assert.Contains(k, PackageWriter.AllowedFacts));
        }
        Assert.All(engine.Values.Where(i => i.Modes.Contains(VerificationMode.Quick)), i => Assert.All(Samples.All().Where(r => r.Run.Mode == VerificationMode.Quick), r => Assert.Contains(r.Run.Checks, c => c.Id == i.Id)));
    }

    // ------------------------------------------------------------------ words

    [Fact]
    public void All_words_exist_in_both_languages()
    {
        var (english, chinese) = (Words.Load("en"), Words.Load("zh-CN"));
        var own = english.Keys("en").Where(k => k.StartsWith("tool.")).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(own, english.Keys("zh-CN").Where(k => k.StartsWith("tool.")).Order(StringComparer.Ordinal));
        static string Places(string text) => string.Concat(Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Distinct().Order());
        Assert.All(own, k => Assert.True(Places(english.Get(k)) == Places(chinese.Get(k)), k));
        Assert.All(own, k => Assert.DoesNotMatch("电平|探头", chinese.Get(k)));
        Assert.Equal([], own.Where(k => k is not ("tool.section.overview" or "tool.show.version" or "tool.show.windows" or "tool.line" or "tool.with" or "tool.report.version") && english.Get(k) == chinese.Get(k)));

        // Everything the source asks for is there, and nothing is there that nobody asks for.
        var source = string.Join('\n', Directory.GetFiles(Path.Combine(Repository(), "tools", "NoiseTrace.VerifyTool"), "*.cs").Select(File.ReadAllText));
        var used = Regex.Matches(source, @"""(tool\.[A-Za-z_.]*[A-Za-z])""").Select(m => m.Groups[1].Value).ToHashSet();
        foreach (var (prefix, names) in new (string, IEnumerable<string>)[]
        {
            ("tool.outcome.", Enum.GetNames<CheckOutcome>()), ("tool.evidence.", Enum.GetNames<SourceEvidence>()), ("tool.opinion.", Enum.GetNames<FeedbackVerdict>()), ("tool.naming.", Enum.GetNames<Naming>()),
            ("tool.class.", DeviceClasses.All.Select(c => c.Id)), ("tool.readings.", ["fans", "temperature", "load", "nothing"]), ("tool.title.", ["noise.feedback"]),
            ("tool.show.", Regex.Matches(source, @"\bFact\(""(\w+)""").Select(m => m.Groups[1].Value)), ("tool.section.", Regex.Matches(source, @"\bSection\(""(\w+)""").Select(m => m.Groups[1].Value)),
            ("tool.fact.", Regex.Matches(source, @"(?m)(?:^ +|Add\()\(""(\w+)"", ").Select(m => m.Groups[1].Value)), ("tool.how.", ["sample", "device", "newest", "percent", "noResult"]), ("tool.column.", ["package", "date", "version", "mode", "result", "data", "device"]),
        }) used.UnionWith(names.Select(n => prefix + n));
        Assert.Equal([], used.Where(k => !own.Contains(k)).Order());
        Assert.Equal([], own.Where(k => !used.Contains(k)));

        // And the words of other modules that appear in lists.
        foreach (var text in new[] { english, chinese })
        {
            Assert.All(Enum.GetValues<SensorRole>(), r => Assert.True(text.HasKey("hardware.role." + r), r.ToString()));
            Assert.All(Enum.GetValues<UnavailableReason>(), r => Assert.True(text.HasKey("hardware.reason." + r), r.ToString()));
            Assert.All(Enum.GetValues<NoiseSource>(), r => Assert.True(text.HasKey("term.NoiseSource." + r), r.ToString()));
            Assert.All(Enum.GetValues<PackageProblem>().Where(p => p != PackageProblem.None), r => Assert.True(text.HasKey("verify.package.problem." + r), r.ToString()));
        }
    }

    [Theory]
    [InlineData("plain", 200, "plain")]
    [InlineData("a\r\nb\tc", 200, "a b c")]
    [InlineData("  x\u202E\u200By  ", 200, "xy")]
    [InlineData("\u001b[31mred", 200, "[31mred")]
    [InlineData("1234567890", 5, "1234…")]
    [InlineData("噪声😀", 200, "噪声😀")]
    [InlineData(null, 200, "")]
    public void Texts_of_strangers_become_one_harmless_line(string? text, int longest, string expected)
    {
        Assert.Equal(expected, Words.Line(text, longest));
        Assert.Equal("a\uFFFDb", Words.Line("a\uD800b")); // half a character; an attribute cannot hold it
    }

    [Fact]
    public void Columns_of_the_console_stay_in_line_with_Chinese()
    {
        var lines = Words.Columns([["结果", "x"], ["OK", "y"], ["未执行", "z"]]).ToList();
        Assert.Equal(["结果    x", "OK      y", "未执行  z"], lines);
    }
}
