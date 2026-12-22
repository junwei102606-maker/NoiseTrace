using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting.Fonts;
using NoiseTrace.Reporting.Pdf;
using NoiseTrace.Reporting.Text;
using SkiaSharp;

namespace NoiseTrace.Reporting.Tests;

/// <summary>Content and form of the HTML and PDF reports.</summary>
public sealed partial class ReportTests
{
    private static readonly string[] AllSections = ["summary", "conditions", "quality", "overview", "findings", "associations", "comparisons", "map", "timeline", "methodology"];

    private static byte[] Bytes(ExportFormat format, SessionData session, string language = "en", ReportOptions? options = null, RedactionOptions? redaction = null)
    {
        using var stream = new MemoryStream();
        Fixtures.Exporter(language).Write(format, session, stream, redaction ?? new RedactionOptions(), options ?? Fixtures.Options, TestContext.Current.CancellationToken);
        return stream.ToArray();
    }

    private static (string Text, XDocument Document) ReadHtml(SessionData session, string language = "en", ReportOptions? options = null)
    {
        var text = Encoding.UTF8.GetString(Bytes(ExportFormat.Html, session, language, options));
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        return (text, XDocument.Load(reader));
    }

    private static string Words(XDocument document) => string.Join('\n', document.Descendants("body").DescendantNodes().OfType<XText>().Select(t => t.Value));

    private static IEnumerable<string> Texts(ReportModel model)
    {
        yield return model.Title;
        yield return model.GeneratedText;
        yield return model.RunningHeader;
        yield return model.OriginMark ?? "";
        foreach (var line in model.Footer) yield return line;
        foreach (var section in model.Sections)
        {
            yield return section.Title;
            foreach (var block in section.Blocks)
                foreach (var text in block switch
                {
                    HeadingBlock b => [b.Text, b.Badge ?? ""],
                    ParagraphBlock b => [b.Text, b.Label ?? ""],
                    CalloutBlock b => [b.Title, b.Text],
                    ListBlock b => b.Items.Append(b.Label ?? ""),
                    KeyValueBlock b => b.Rows.SelectMany(r => new[] { r.Label, r.Value }),
                    TableBlock b => b.Columns.Select(c => c.Header).Concat(b.Rows.SelectMany(r => r).SelectMany(c => new[] { c.Text, c.Detail ?? "" })).Append(b.Caption ?? ""),
                    LevelBlock b => [b.Label, b.LevelText],
                    ChartBlock b => (IEnumerable<string>)[b.Caption, b.AltText],
                    _ => throw new InvalidOperationException(block.GetType().Name),
                }) yield return text;
        }
    }

    // ---- HTML ----

    [Theory]
    [InlineData("en")]
    [InlineData("zh-CN")]
    public void Html_is_well_formed_and_complete(string language)
    {
        var (_, document) = ReadHtml(Fixtures.EveryKind(Fixtures.Simulated), language);
        Assert.Equal(language, document.Root!.Attribute("lang")!.Value);
        Assert.Equal(AllSections, document.Descendants("section").Select(s => s.Attribute("id")!.Value));
        Assert.Equal(2 + Enum.GetValues<FindingKind>().Length, document.Descendants("section").Single(s => s.Attribute("id")!.Value == "findings").Elements("article").Count());

        var words = Words(document);
        Assert.Contains("8.2 kHz", words);
        foreach (var kind in Enum.GetValues<FindingKind>()) Assert.Contains(Fixtures.Localizer(language).Resolve(Terms.Text(kind)), words);
        foreach (var image in document.Descendants("img"))
        {
            Assert.StartsWith("data:image/png;base64,", image.Attribute("src")!.Value);
            Assert.NotEmpty(image.Attribute("alt")!.Value);
        }
        Assert.Equal(["chart-spectrogram", "chart-timeline", "chart-spectrum", "chart-tones", "chart-association-1", "chart-association-2", "chart-association-3", "chart-comparison-1", "chart-map"],
            document.Descendants("figure").Select(f => f.Attribute("id")!.Value));
    }

    [Fact]
    public void Html_loads_nothing_from_outside_and_runs_nothing()
    {
        var (text, document) = ReadHtml(Fixtures.Simulated);
        var markup = text.Replace("http://www.w3.org/2000/svg", "");
        Assert.DoesNotContain("http:", markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https:", markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("url(", markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@import", markup, StringComparison.OrdinalIgnoreCase);
        foreach (var name in new[] { "script", "link", "a", "iframe", "object", "form", "base" }) Assert.Empty(document.Descendants(name));
        Assert.DoesNotContain(document.Descendants().Attributes(), a => a.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Text_from_the_session_cannot_become_markup()
    {
        const string hostile = "<script>alert(1)</script> \" ' & \u0001 <img src=x onerror=y>";
        var session = Fixtures.With(Fixtures.Simulated, m => m with { Name = hostile, Notes = hostile }, events: [new TimelineEvent { Time = 1, Kind = EventKind.Custom, Label = hostile }]);
        var (_, document) = ReadHtml(session);
        Assert.Empty(document.Descendants("script"));
        Assert.Contains("<script>alert(1)</script>", Words(document));
    }

    // ---- origin ----

    [Theory]
    [InlineData("en", "SIMULATED DATA")]
    [InlineData("zh-CN", "模拟数据")]
    public void Simulated_sessions_are_marked_everywhere(string language, string mark)
    {
        var (_, document) = ReadHtml(Fixtures.Simulated, language);
        Assert.StartsWith(mark, document.Descendants("title").Single().Value);
        Assert.Contains(document.Descendants("div"), d => d.Attribute("class")?.Value == "banner simulated" && d.Value.Contains(mark));
        foreach (var heading in document.Descendants("h2")) Assert.Contains(mark, heading.Value);

        var pdf = new PdfText(Bytes(ExportFormat.Pdf, Fixtures.Simulated, language));
        Assert.True(pdf.Pages.Count >= 2);
        foreach (var page in pdf.Pages) Assert.Contains(mark, page.Replace("\n", ""));
        Assert.Contains(mark, pdf.Information);

        foreach (var format in new[] { ExportFormat.TelemetryCsv, ExportFormat.FeaturesCsv, ExportFormat.EventsCsv })
        {
            var rows = Encoding.UTF8.GetString(Bytes(format, Fixtures.Simulated, language)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            foreach (var row in rows.Skip(1)) Assert.Contains("SIMULATED DATA", row);
        }
        Assert.Contains(mark, Encoding.UTF8.GetString(Bytes(ExportFormat.Json, Fixtures.Simulated, language)));
        foreach (var format in Enum.GetValues<ExportFormat>())
            Assert.Contains("SIMULATED", Fixtures.Exporter(language).SuggestFileName(format, Fixtures.Simulated, new RedactionOptions()));
    }

    [Fact]
    public void A_measurement_carries_no_simulation_mark()
    {
        var model = Fixtures.Exporter().BuildModel(Fixtures.Named, new RedactionOptions(), Fixtures.Options, TestContext.Current.CancellationToken);
        Assert.Null(model.OriginBanner);
        Assert.Null(model.OriginMark);
        Assert.DoesNotContain(Texts(model), t => t.Contains("simulat", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void One_simulated_sensor_marks_the_whole_report()
    {
        var telemetry = new Core.Hardware.TelemetrySeries
        {
            Sensors = [.. Fixtures.Named.Telemetry.Sensors.Select((s, i) => i == 3 ? s with { Origin = DataOrigin.Simulated } : s)],
            Time = Fixtures.Named.Telemetry.Time, Values = Fixtures.Named.Telemetry.Values,
        };
        var model = Fixtures.Exporter().BuildModel(Fixtures.With(Fixtures.Named, telemetry: telemetry), new RedactionOptions(), Fixtures.Options with { IncludeCharts = false }, TestContext.Current.CancellationToken);
        Assert.Equal(DataOrigin.Simulated, model.Origin);
        Assert.StartsWith("Part of this recording", model.OriginBanner!.Text);
    }

    /// <summary>Nothing can say which part of a PC made a sound that comes from a file. Every format has to make that clear.</summary>
    [Theory]
    [InlineData("en", "only describes the sound", "FROM A FILE", "breaks off")]
    [InlineData("zh-CN", "只描述声音本身", "来自文件", "breaks off")]
    public void Sound_from_a_file_says_what_cannot_be_concluded(string language, string notice, string mark, string remark)
    {
        var session = Fixtures.With(Fixtures.Named, m => m with
        {
            Origin = DataOrigin.Imported, Kind = SessionKind.ImportedAudio, SensorCount = 0, Machine = null, Remarks = [LocalizedText.Literal("The file breaks off, says C:\\Users\\someone\\x.mp3")],
        }, telemetry: new Core.Hardware.TelemetrySeries());
        var (_, document) = ReadHtml(session, language);
        Assert.Contains(document.Descendants("div"), d => (d.Attribute("class")?.Value ?? "").StartsWith("banner") && d.Value.Contains(notice));
        Assert.Contains(remark, Words(document));
        Assert.DoesNotContain("someone", Words(document)); // remarks are redacted like any other text
        var pdf = new PdfText(Bytes(ExportFormat.Pdf, session, language));
        Assert.Contains(notice.Replace(" ", ""), string.Concat(pdf.Pages).Replace("\n", "").Replace(" ", ""));
        Assert.All(pdf.Pages, p => Assert.Contains(mark, p.Replace("\n", "")));
        var json = Encoding.UTF8.GetString(Bytes(ExportFormat.Json, session, language));
        Assert.Contains(notice, json);
        Assert.Contains(remark, json);
        var rows = Encoding.UTF8.GetString(Bytes(ExportFormat.FeaturesCsv, session, language)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.All(rows.Skip(1), r => Assert.Contains("IMPORTED (SOUND ONLY)", r));
    }

    // ---- language ----

    [GeneratedRegex("\\b(report|term|hardware|sample|simulation|analysis)\\.[A-Za-z]|\\{[0-9]")] private static partial Regex KeyRegex();

    [Theory]
    [InlineData("en")]
    [InlineData("zh-CN")]
    public void Every_key_is_translated(string language)
    {
        foreach (var session in new[] { Fixtures.EveryKind(Fixtures.Simulated), Fixtures.Named, Fixtures.Minimal })
        {
            var model = Fixtures.Exporter(language).BuildModel(session, RedactionOptions.Everything, Fixtures.Options with { IncludeCharts = false }, TestContext.Current.CancellationToken);
            Assert.DoesNotContain(Texts(model), t => KeyRegex().IsMatch(t));
        }
    }

    /// <summary>The report language may differ from the language of the application, which must not flicker.</summary>
    [Fact]
    public void The_report_can_use_another_language_than_the_application()
    {
        var localizer = Fixtures.Localizer("en");
        var changes = 0;
        localizer.LanguageChanged += () => changes++;
        var model = new ReportExporter(localizer, Fixtures.Environment).BuildModel(Fixtures.Simulated, new RedactionOptions(),
            Fixtures.Options with { Language = "zh-CN", IncludeCharts = false }, TestContext.Current.CancellationToken);
        Assert.Equal("NoiseTrace 报告", model.Title);
        Assert.Contains(Texts(model), t => t.Contains("显卡高负载时"));
        Assert.Contains(Texts(model), t => t == "显卡功耗");
        Assert.Equal(("en", 0), (localizer.Language, changes));
    }

    [Fact]
    public void Unknown_keys_are_shown_instead_of_failing()
    {
        var session = Fixtures.With(Fixtures.Simulated, analysis: a => a! with { Headline = new LocalizedText("no.such.key", "x", 3) });
        var model = Fixtures.Exporter().BuildModel(session, new RedactionOptions(), Fixtures.Options with { Sections = ReportSections.Summary }, TestContext.Current.CancellationToken);
        Assert.Equal("no.such.key (x, 3)", ((ParagraphBlock)model.Sections[0].Blocks[0]).Text);
    }

    // ---- missing parts ----

    [Theory]
    [InlineData("en")]
    [InlineData("zh-CN")]
    public void An_empty_session_still_gives_a_report_that_says_what_is_missing(string language)
    {
        var model = Fixtures.Exporter(language).BuildModel(Fixtures.Minimal, new RedactionOptions(), Fixtures.Options, TestContext.Current.CancellationToken);
        var texts = string.Join('\n', Texts(model));
        foreach (var key in new[] { "report.missing.analysis", "report.missing.features", "report.missing.spectrogram", "report.missing.telemetry", "report.missing.machine", "report.missing.charts", "report.timeline.empty" })
            Assert.Contains(Fixtures.Localizer(language).Get(key), texts);
        Assert.NotEmpty(ReadHtml(Fixtures.Minimal, language).Document.Descendants("section"));
        Assert.NotEmpty(new PdfText(Bytes(ExportFormat.Pdf, Fixtures.Minimal, language)).Pages);
    }

    [Fact]
    public void Each_part_can_be_missing_on_its_own()
    {
        var exporter = Fixtures.Exporter();
        SessionData[] sessions =
        [
            Fixtures.With(Fixtures.Simulated, analysis: _ => null),
            Fixtures.With(Fixtures.Simulated, spectrogram: false),
            Fixtures.With(Fixtures.Simulated, features: false),
            Fixtures.With(Fixtures.Simulated, telemetry: new()),
            Fixtures.With(Fixtures.Simulated, events: []),
            Fixtures.With(Fixtures.Simulated, analysis: a => a! with { Findings = [], Associations = [], Comparisons = [], ToneTracks = [], Map = null }),
        ];
        foreach (var session in sessions)
        {
            var model = exporter.BuildModel(session, new RedactionOptions(), Fixtures.Options, TestContext.Current.CancellationToken);
            using var html = new StringWriter();
            Html.HtmlReportRenderer.Render(model, html);
            Assert.Contains("</html>", html.ToString());
            using var pdf = new MemoryStream();
            PdfReportRenderer.Render(model, pdf);
            Assert.True(new PdfText(pdf.ToArray()).Pages.Count >= 2);
        }
    }

    /// <summary>Whatever the analysis engine says, the report can show it in both languages. Its wording is not checked here.</summary>
    [Fact]
    public void Reports_of_the_real_analysis_are_complete()
    {
        foreach (var session in new[] { Fixtures.AnalysedRecording(120), Fixtures.AnalysedChargerTest(), Fixtures.AnalysedMap() })
        {
            Assert.NotEmpty(session.Analysis!.Findings);
            foreach (var language in new[] { "en", "zh-CN" })
            {
                var model = Fixtures.Exporter(language).BuildModel(session, RedactionOptions.Everything, Fixtures.Options with { IncludeCharts = language == "en" }, TestContext.Current.CancellationToken);
                Assert.DoesNotContain(Texts(model), t => KeyRegex().IsMatch(t) || t.Any(c => c < ' ' && c != '\n'));
                using var pdf = new MemoryStream();
                PdfReportRenderer.Render(model, pdf);
                Assert.DoesNotContain('\uFFFD', new PdfText(pdf.ToArray()).All);
            }
        }
    }

    [Fact]
    public void Sections_and_charts_can_be_switched_off()
    {
        var (text, document) = ReadHtml(Fixtures.Simulated, options: Fixtures.Options with { Sections = ReportSections.Summary | ReportSections.Findings, IncludeCharts = false });
        Assert.Equal(["summary", "findings"], document.Descendants("section").Select(s => s.Attribute("id")!.Value));
        Assert.DoesNotContain("data:image", text);
    }

    // ---- wording of results ----

    [Fact]
    public void Associations_are_explained_in_words()
    {
        var model = Fixtures.Exporter().BuildModel(Fixtures.Simulated, new RedactionOptions(), Fixtures.Options with { IncludeCharts = false }, TestContext.Current.CancellationToken);
        var tables = model.Section("associations")!.Blocks.OfType<TableBlock>().ToList();
        var strong = tables[0].Rows[0];
        Assert.Equal(("GPU power", "Strong relationship", 3), (strong[1].Text, strong[2].Text, strong[2].Meter));
        Assert.Equal("4 of 4 changes matched \u00B7 +11.8 dB (likely +9.6 to +13.9)", strong[2].Detail);
        Assert.Equal("+0.71 to +0.95", strong[3].Detail);
        Assert.Contains("moves together with Case fan speed, CPU fan speed, cannot be told apart", tables[0].Rows[1][2].Detail);
        Assert.Equal("only a slow drift", tables[0].Rows[2][2].Detail);
        Assert.Contains(tables[0].Rows, r => r[2].Text == "Inconclusive" && r[2].Meter == 0);
        Assert.Equal("Could not be tested", tables[1].Caption);
        Assert.Equal("Too many readings are missing.", tables[1].Rows[1][2].Text);
        Assert.Contains(Texts(model), t => t.Contains("not the probability of a fault"));
    }

    /// <summary>The recording of a charger test shows when the charger was plugged in.</summary>
    [Fact]
    public void The_timeline_shows_a_changing_charger_state()
    {
        var session = Fixtures.AnalysedChargerTest();
        var chart = (Charts.TimelineChartSpec)Charts.SessionCharts.Build(Charts.SessionChartKind.LevelTimeline, session, Fixtures.Localizer(), new RedactionOptions(), out _)!;
        Assert.Contains("AC power", chart.Panels.SelectMany(p => p.Series).Select(s => s.Label));
    }

    [Fact]
    public void What_could_not_be_tested_is_listed_once_per_cause()
    {
        AssociationResult Untested(string sound, string sensor, NotAssessableReason reason) =>
            new() { FeatureId = sound, FeatureLabel = LocalizedText.Literal(sound), SensorId = sensor, SensorName = sensor, Reason = reason };
        var session = Fixtures.With(Fixtures.Minimal, analysis: _ => new AnalysisReport
        {
            Associations =
            [
                Untested("A", "s1", NotAssessableReason.TooFewSamples), Untested("A", "s2", NotAssessableReason.TooFewSamples),
                Untested("B", "s1", NotAssessableReason.TooFewSamples), Untested("B", "s2", NotAssessableReason.TooFewSamples),
                Untested("C", "s1", NotAssessableReason.SensorDidNotVary), Untested("C", "s2", NotAssessableReason.None) with { Strength = AssociationStrength.None },
                Untested("D", "s1", NotAssessableReason.SensorDidNotVary), Untested("D", "s2", NotAssessableReason.None) with { Strength = AssociationStrength.None },
            ],
        });
        var model = Fixtures.Exporter().BuildModel(session, new RedactionOptions(), Fixtures.Options, TestContext.Current.CancellationToken);
        var rows = model.Section("associations")!.Blocks.OfType<TableBlock>().Last().Rows.Select(r => string.Join(" | ", r.Select(c => c.Text)));
        Assert.Equal(["A, B | all readings | The recording is too short.", "C, D | s1 | The reading hardly changed during the recording."], rows);
    }

    [Fact]
    public void Support_is_never_a_percentage()
    {
        var model = Fixtures.Exporter().BuildModel(Fixtures.EveryKind(Fixtures.Simulated), new RedactionOptions(), Fixtures.Options with { IncludeCharts = false }, TestContext.Current.CancellationToken);
        var metered = model.Sections.SelectMany(s => s.Blocks).OfType<TableBlock>().SelectMany(t => t.Rows).SelectMany(r => r).Where(c => c.Meter is not null).ToList();
        Assert.NotEmpty(metered);
        Assert.All(metered, c => Assert.True(c.Text.Length > 0 && !c.Text.Any(char.IsAsciiDigit) && !c.Text.Contains('%'), c.Text));
    }

    // ---- PDF ----

    [Theory]
    [InlineData("en", PaperSize.A4)]
    [InlineData("zh-CN", PaperSize.Letter)]
    public void Pdf_contains_what_the_html_contains(string language, PaperSize paper)
    {
        var options = Fixtures.Options with { Paper = paper, IncludeCharts = false };
        var bytes = Bytes(ExportFormat.Pdf, Fixtures.EveryKind(Fixtures.Simulated), language, options);
        Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(bytes, 0, 5));
        var pdf = new PdfText(bytes);
        Assert.True(pdf.Pages.Count >= 4, $"{pdf.Pages.Count} pages");
        Assert.Contains(paper == PaperSize.A4 ? "/MediaBox [0 0 595" : "/MediaBox [0 0 612", pdf.Raw);

        static string Compact(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        var found = Compact(pdf.All);
        var model = Fixtures.Exporter(language).BuildModel(Fixtures.EveryKind(Fixtures.Simulated), new RedactionOptions(), options, TestContext.Current.CancellationToken);
        foreach (var section in model.Sections)
        {
            Assert.Contains(Compact(section.Title), found);
            foreach (var finding in section.Blocks.OfType<HeadingBlock>()) Assert.Contains(Compact(finding.Text), found);
        }
        Assert.Contains("NoiseTrace 0.9.0", pdf.Information);
    }

    [Fact]
    public void Nothing_leaves_the_page_and_texts_do_not_overlap()
    {
        foreach (var language in new[] { "en", "zh-CN" })
        {
            var model = Fixtures.Exporter(language).BuildModel(Fixtures.EveryKind(Fixtures.Simulated), new RedactionOptions(), Fixtures.Options with { IncludeCharts = false }, TestContext.Current.CancellationToken);
            var (pages, size) = PdfReportRenderer.Layout(model);
            foreach (var page in pages)
            {
                foreach (var item in page.Items)
                    Assert.True(item.Bounds.Left >= 45 && item.Bounds.Right <= size.Width - 42 && item.Bounds.Top >= 20 && item.Bounds.Bottom <= size.Height - 15, $"{item.Bounds} {item.Text}");
                // The boxes of short texts are wider than the text, so only the vertical position of equal columns is compared.
                foreach (var column in page.Items.Where(i => i.Text is not null).GroupBy(i => i.Bounds.Left))
                {
                    var previous = float.NegativeInfinity;
                    foreach (var item in column.OrderBy(i => i.Bounds.Top))
                    {
                        Assert.True(item.Bounds.Top >= previous - 0.2f, item.Text);
                        previous = item.Bounds.Bottom;
                    }
                }
            }
        }
    }

    [Fact]
    public void Long_tables_continue_with_their_header()
    {
        var events = Enumerable.Range(0, 150).Select(i => new TimelineEvent { Time = i, Kind = EventKind.Custom, Label = "Mark " + i }).ToList();
        var model = Fixtures.Exporter().BuildModel(Fixtures.With(Fixtures.Minimal, events: events), new RedactionOptions(), Fixtures.Options with { Sections = ReportSections.Timeline }, TestContext.Current.CancellationToken);
        var (pages, _) = PdfReportRenderer.Layout(model);
        Assert.True(pages.Count >= 4);
        foreach (var page in pages.Where(p => p.Items.Any(i => i.Text?.StartsWith("Mark ") == true)))
            Assert.Contains(page.Items, i => i.Text == "Set by");
        Assert.Equal(150, pages.SelectMany(p => p.Items).Count(i => i.Text?.StartsWith("Mark ") == true));
    }

    [Fact]
    public void A_table_row_taller_than_a_page_is_split()
    {
        var label = string.Join(' ', Enumerable.Range(0, 1500).Select(i => "word" + i));
        var model = Fixtures.Exporter().BuildModel(Fixtures.With(Fixtures.Minimal, events: [new TimelineEvent { Time = 1, Kind = EventKind.Custom, Label = label }]),
            new RedactionOptions(), Fixtures.Options with { Sections = ReportSections.Timeline }, TestContext.Current.CancellationToken);
        var (pages, size) = PdfReportRenderer.Layout(model);
        var text = string.Join(' ', pages.SelectMany(p => p.Items).Select(i => i.Text)).Replace('\n', ' ').Replace("  ", " ");
        foreach (var i in new[] { 0, 700, 1499 }) Assert.Contains("word" + i + " ", text + " ");
        Assert.All(pages.SelectMany(p => p.Items), i => Assert.True(i.Bounds.Bottom <= size.Height - 15));
    }

    [Fact]
    public void Long_tables_are_summarised_beyond_the_limit()
    {
        var events = Enumerable.Range(0, 30).Select(i => new TimelineEvent { Time = i, Kind = EventKind.Custom }).ToList();
        var model = Fixtures.Exporter().BuildModel(Fixtures.With(Fixtures.Minimal, events: events), new RedactionOptions(), Fixtures.Options with { MaxTimelineRows = 10 }, TestContext.Current.CancellationToken);
        var blocks = model.Section("timeline")!.Blocks;
        Assert.Equal(10, ((TableBlock)blocks[0]).Rows.Count);
        Assert.Equal("20 more entries are not listed here.", ((ParagraphBlock)blocks[1]).Text);
    }

    // ---- fonts ----

    [Fact]
    public void Chinese_text_is_drawn_with_a_font_that_has_the_characters()
    {
        if (FontResolver.Shared.CjkFamilyName is null) Assert.Skip("No Chinese font on this machine.");
        var strings = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(ReportExporter).Assembly).RegisterAssembly(typeof(Terms).Assembly);
        foreach (var rune in strings.Keys("zh-CN").SelectMany(k => strings.Get(k).EnumerateRunes()).Distinct())
            foreach (var bold in new[] { false, true }) Assert.True(FontResolver.Shared.Covers(rune.Value, bold), rune.ToString());
    }

    /// <summary>Whole system fonts would make a Chinese report 25 MB large.</summary>
    [Theory]
    [InlineData("en", 120_000)]
    [InlineData("zh-CN", 600_000)]
    public void Only_used_characters_are_embedded(string language, int limit)
    {
        var bytes = Bytes(ExportFormat.Pdf, Fixtures.Simulated, language, Fixtures.Options with { IncludeCharts = false });
        Assert.True(bytes.Length < limit, $"{bytes.Length} bytes");
        Assert.True(new PdfText(bytes).EmbeddedFonts >= 2);
    }

    [Fact]
    public void A_reduced_font_draws_the_same_glyphs()
    {
        const string text = "Äg0 \u2192 ";
        foreach (var bold in new[] { false, true })
        {
            var source = FontResolver.Shared.Primary(bold);
            var sample = text.EnumerateRunes().Select(r => r.Value).Where(c => source.ContainsGlyph(c)).ToHashSet();
            using var subset = FontSubset.Create(source, sample);
            if (subset is null) Assert.Skip($"{source.FamilyName} cannot be reduced.");
            using var before = new SKFont(source, 60);
            using var after = new SKFont(subset, 60);
            foreach (var codePoint in sample)
            {
                var glyph = source.GetGlyph(codePoint);
                Assert.Equal(glyph, subset.GetGlyph(codePoint));
                Assert.Equal(before.GetGlyphWidths([glyph])[0], after.GetGlyphWidths([glyph])[0], 0.01f);
                using var a = before.GetGlyphPath(glyph);
                using var b = after.GetGlyphPath(glyph);
                Assert.Equal(a?.ToSvgPathData(), b?.ToSvgPathData());
            }
            Assert.Equal(0, subset.GetGlyph('Q'));
        }
    }

    // ---- line breaking ----

    [Fact]
    public void Lines_fit_and_follow_chinese_punctuation_rules()
    {
        const string text = "这个声音具有电感啸叫的特征：频率单一（约 8.2 kHz），并在一秒内随电功率变化，远早于风扇提速。A_very_long_identifier_without_any_break_0123456789";
        using var painter = new TextPainter();
        for (var width = 40f; width < 300; width += 7)
        {
            var layout = TextLayout.Create(text, new TextStyle(10, false, SKColors.Black), width, painter);
            Assert.All(layout.Lines, l => Assert.True(l.Width <= width + 0.1f));
            Assert.Equal(text.Replace(" ", ""), string.Concat(Enumerable.Range(0, layout.Lines.Count).Select(layout.LineText)).Replace(" ", ""));
            foreach (var i in Enumerable.Range(0, layout.Lines.Count))
            {
                var line = layout.LineText(i).Trim();
                Assert.False(line[0] is '，' or '。' or '）' or '：', line);
                Assert.False(line[^1] is '（', line);
            }
        }
    }
}
