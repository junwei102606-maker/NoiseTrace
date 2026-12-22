using System.Globalization;
using System.Text;
using System.Text.Json;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Reporting.Charts;
using SkiaSharp;

namespace NoiseTrace.Reporting.Tests;

/// <summary>CSV, JSON, chart images and the writing of files.</summary>
public sealed class DataTests
{
    private static byte[] Bytes(ExportFormat format, SessionData session, RedactionOptions? redaction = null, string language = "en")
    {
        using var stream = new MemoryStream();
        Fixtures.Exporter(language).Write(format, session, stream, redaction ?? RedactionOptions.None, Fixtures.Options, TestContext.Current.CancellationToken);
        return stream.ToArray();
    }

    /// <summary>An independent RFC 4180 reader.</summary>
    private static List<List<string>> ReadCsv(byte[] bytes)
    {
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.EndsWith("\r\n", text);
        var rows = new List<List<string>> { new() };
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') cell.Append(text[i++]);
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c is ',' or '\r')
            {
                rows[^1].Add(cell.ToString());
                cell.Clear();
                if (c == ',') continue;
                i++;
                rows.Add([]);
            }
            else cell.Append(c);
        }
        rows.RemoveAt(rows.Count - 1);
        Assert.All(rows, r => Assert.Equal(rows[0].Count, r.Count));
        return rows;
    }

    private static float Value(string cell) => cell.Length == 0 ? float.NaN : float.Parse(cell, NumberStyles.Float, CultureInfo.InvariantCulture);

    [Fact]
    public void Telemetry_survives_the_round_trip()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE"); // a decimal comma must not get into the file
        try
        {
            var telemetry = Fixtures.Named.Telemetry;
            var rows = ReadCsv(Bytes(ExportFormat.TelemetryCsv, Fixtures.Named));
            Assert.Equal(["time_s", "data_origin"], rows[0].Take(2));
            Assert.Equal(telemetry.Sensors.Count + 2, rows[0].Distinct().Count());
            Assert.Contains(Fixtures.Gpu + " - Power [W]", rows[0]);
            Assert.Equal(telemetry.Count + 1, rows.Count);
            var missing = 0;
            for (var i = 0; i < telemetry.Count; i++)
            {
                Assert.Equal(telemetry.Time[i], double.Parse(rows[i + 1][0], CultureInfo.InvariantCulture), 1e-6);
                Assert.Equal("MEASURED", rows[i + 1][1]);
                for (var s = 0; s < telemetry.Sensors.Count; s++)
                {
                    Assert.Equal(telemetry.Values[s][i], Value(rows[i + 1][s + 2]));
                    if (float.IsNaN(telemetry.Values[s][i])) missing++;
                }
            }
            Assert.True(missing > telemetry.Count, "The fixture has gaps.");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Features_survive_the_round_trip()
    {
        var f = Fixtures.Simulated.Features!;
        var rows = ReadCsv(Bytes(ExportFormat.FeaturesCsv, Fixtures.Simulated));
        int Column(string name) => rows[0].IndexOf(name) is >= 0 and var index ? index : throw new InvalidOperationException(name);
        var (rms, flatness, band) = (Column("rms_dbfs"), Column("flatness"), Column("band_8000hz_dbfs"));
        var b = f.Config.Bands.ToList().FindIndex(x => x.Contains(8000));
        for (var i = 0; i < f.Count; i++)
        {
            Assert.Equal(f.RmsDb[i], Value(rows[i + 1][rms]));
            Assert.Equal(f.Flatness[i], Value(rows[i + 1][flatness]));
            Assert.Equal(f.BandDb[b][i], Value(rows[i + 1][band]));
        }
        Assert.Contains("band_31.5hz_dbfs", rows[0]);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a \"b\", c\r\nd", "a \"b\", c\r\nd")]
    [InlineData("=HYPERLINK(\"x\")", "'=HYPERLINK(\"x\")")]
    [InlineData("@x", "'@x")]
    [InlineData(" 中文 ", " 中文 ")]
    public void Labels_are_quoted_and_cannot_start_a_formula(string label, string expected)
    {
        var rows = ReadCsv(Bytes(ExportFormat.EventsCsv, Fixtures.With(Fixtures.Minimal, events:
            [new TimelineEvent { Time = 2, Kind = EventKind.Custom, Label = label }, new TimelineEvent { Time = 1.25, Kind = EventKind.GameStarted }])));
        Assert.Equal(["1", "1.25", "MEASURED", "GameStarted", "Game started", "", "User"], rows[1]);
        Assert.Equal(expected, rows[2][5]);
    }

    [Fact]
    public void Json_has_the_documented_shape()
    {
        using var json = JsonDocument.Parse(Bytes(ExportFormat.Json, Fixtures.EveryKind(Fixtures.Simulated), language: "zh-CN"));
        var root = json.RootElement;
        Assert.Equal("noisetrace.report", root.GetProperty("schema").GetString());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("Simulated", root.GetProperty("dataOrigin").GetString());
        Assert.StartsWith("模拟数据", root.GetProperty("notice").GetString());
        Assert.Equal(Fixtures.Generated, root.GetProperty("generatedAt").GetDateTimeOffset());
        Assert.Equal(["schema", "schemaVersion", "dataOrigin", "notice", "generator", "generatedAt", "language", "redaction", "session", "sensors", "events", "segments", "analysis"],
            root.EnumerateObject().Select(p => p.Name));

        var analysis = root.GetProperty("analysis");
        var finding = analysis.GetProperty("findings")[0];
        Assert.Equal("SteadyTone", finding.GetProperty("kind").GetString());
        Assert.Equal("sample.whine.title", finding.GetProperty("title").GetProperty("key").GetString());
        Assert.Contains("8.2 kHz", finding.GetProperty("title").GetProperty("text").GetString());
        Assert.Equal("8.2 kHz", finding.GetProperty("title").GetProperty("args")[0].GetString());
        Assert.Equal(JsonValueKind.Null, finding.GetProperty("metrics").GetProperty("not_measured").ValueKind);
        // A text inside a text appears as an object of the same form.
        var nested = analysis.GetProperty("findings")[2].GetProperty("title").GetProperty("args")[0];
        Assert.Equal(("term.FindingKind.SteadyTone", "稳定的单音"), (nested.GetProperty("key").GetString(), nested.GetProperty("text").GetString()));

        var track = analysis.GetProperty("toneTracks")[0];
        Assert.Equal(Fixtures.Simulated.Analysis!.ToneTracks[0].Times.Length, track.GetProperty("hz").GetArrayLength());
        Assert.Equal("NotAssessable", analysis.GetProperty("associations")[5].GetProperty("strength").GetString());
        Assert.Equal(JsonValueKind.Null, analysis.GetProperty("associations")[5].GetProperty("spearman").ValueKind);
        Assert.Equal(6, analysis.GetProperty("map").GetProperty("points").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, analysis.GetProperty("comparisons")[0].GetProperty("tones")[0].GetProperty("levelADb").ValueKind);
    }

    [Fact]
    public void Json_of_an_empty_session_is_complete()
    {
        using var json = JsonDocument.Parse(Bytes(ExportFormat.Json, Fixtures.Minimal));
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("analysis").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("notice").ValueKind);
        Assert.Equal(0, json.RootElement.GetProperty("sensors").GetArrayLength());
    }

    // ---- charts ----

    public static TheoryData<SessionChartKind, ChartTheme> Charts()
    {
        var data = new TheoryData<SessionChartKind, ChartTheme>();
        foreach (var kind in Enum.GetValues<SessionChartKind>())
            foreach (var theme in Enum.GetValues<ChartTheme>()) data.Add(kind, theme);
        return data;
    }

    [Theory]
    [MemberData(nameof(Charts))]
    public void Chart_images_have_the_requested_size_and_content(SessionChartKind kind, ChartTheme theme)
    {
        var exporter = Fixtures.Exporter("zh-CN");
        foreach (var (width, height) in new[] { (900, 500), (320, 240), (64, 64) })
        {
            var result = exporter.RenderChart(kind, Fixtures.Simulated, new RedactionOptions(), new ChartRenderOptions { Width = width, Height = height, Theme = theme });
            using var bitmap = SKBitmap.Decode(result.Png);
            Assert.Equal((width, height), (bitmap.Width, bitmap.Height));
            if (width < 900) continue;
            var brightness = bitmap.Pixels.Select(p => (p.Red + p.Green + p.Blue) / 3.0).ToArray();
            var mean = brightness.Average();
            Assert.True(brightness.Average(v => (v - mean) * (v - mean)) > 60, "The image is nearly blank.");
            Assert.True(bitmap.Pixels.Distinct().Count() > 40);
        }
    }

    [Fact]
    public void A_chart_without_data_gives_a_reason()
    {
        var exporter = Fixtures.Exporter();
        foreach (var kind in Enum.GetValues<SessionChartKind>())
        {
            var result = exporter.RenderChart(kind, Fixtures.Minimal, new RedactionOptions(), new ChartRenderOptions());
            Assert.False(result.IsAvailable);
            Assert.False(string.IsNullOrWhiteSpace(result.Reason) || result.Reason.StartsWith("report."), kind.ToString());
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => exporter.RenderChart(SessionChartKind.Spectrogram, Fixtures.Simulated, new RedactionOptions(), new ChartRenderOptions { Width = 10 }));
    }

    /// <summary>Levels are averaged as power: -10 and -20 dB give 10 log10((0.1 + 0.01) / 2) = -12.596 dB.</summary>
    [Fact]
    public void The_average_spectrum_averages_power()
    {
        var series = new FeatureSeries
        {
            Config = AnalysisConfig.ForSampleRate(48000) with { Bands = [new FrequencyBand(90, 110, 100), new FrequencyBand(900, 1100, 1000)] },
            Time = [0, 1, 2], BandDb = [[-10, -20, float.NaN], [float.NaN, float.NaN, float.NaN]],
        };
        var levels = SessionCharts.AverageBandLevels(series);
        Assert.Equal(-12.596f, levels[0], 0.001f);
        Assert.True(float.IsNaN(levels[1]));
    }

    /// <summary>Sound follows the sensor three seconds later: with the lag applied the points lie on the line again.</summary>
    [Fact]
    public void The_association_chart_shifts_the_sound_by_the_lag()
    {
        static float Sensor(double t) => t < 0 ? 0 : (float)(50 + 40 * Math.Sin(t * 0.21));
        var time = Enumerable.Range(0, 120).Select(i => (double)i).ToArray();
        var sensor = new SensorDescriptor { Id = "s", Hardware = HardwareKind.Gpu, HardwareName = "G", Kind = SensorKind.Power, Name = "Power", Unit = "W", Provider = "t" };
        var session = new SessionData
        {
            Manifest = Fixtures.Minimal.Manifest,
            Telemetry = new TelemetrySeries { Sensors = [sensor], Time = time, Values = [[.. time.Select(Sensor)]] },
            Features = new FeatureSeries { Config = AnalysisConfig.ForSampleRate(48000), Time = time, RmsDb = [.. time.Select(t => -60 + 0.1f * Sensor(t - 3))] },
        };
        var association = new AssociationResult { FeatureId = "level", FeatureLabel = LocalizedText.Literal("Level"), SensorId = "s", SensorName = "Power", Strength = AssociationStrength.Strong, LagSeconds = 3 };
        var spec = SessionCharts.Association(session, association, new Text.ReportText(Fixtures.Localizer()))!;
        Assert.Equal(117, spec.X.Length);
        for (var i = 0; i < spec.X.Length; i++) Assert.Equal(-60 + 0.1 * spec.X[i], spec.Y[i], 1e-3);
        Assert.Equal(0.1, spec.TrendSlope, 1e-4);
        Assert.Equal(-60, spec.TrendIntercept, 1e-3);
        Assert.Equal("Trend: +1.0 dB per 10 W", spec.TrendLabel);
    }

    [Theory]
    [InlineData(0, 1500, 0, 2000)]
    [InlineData(12, 270, 0, 300)]
    [InlineData(-3, 5, -4, 6)]
    public void Axes_of_positive_readings_do_not_start_below_zero(double min, double max, double low, double high) =>
        Assert.Equal((low, high), Ticks.DataRange(min, max, 0.06, 5) is var (a, b) ? (Math.Round(a, 6), Math.Round(b, 6)) : default);

    // ---- files ----

    [Fact]
    public async Task Files_appear_only_when_they_are_complete()
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-report-");
        try
        {
            var exporter = Fixtures.Exporter();
            var path = Path.Combine(folder.FullName, "new", "events.csv");
            var cancel = TestContext.Current.CancellationToken;
            Assert.True((await exporter.ExportAsync(ExportFormat.EventsCsv, Fixtures.Simulated, path, new RedactionOptions(), cancellationToken: cancel)).IsWritten);
            await File.WriteAllTextAsync(path, "old", cancel);

            var missing = await exporter.ExportAsync(ExportFormat.EventsCsv, Fixtures.Minimal, path, new RedactionOptions(), cancellationToken: cancel);
            Assert.Equal((false, "Nothing was marked during this recording."), (missing.IsWritten, missing.Reason));
            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exporter.ExportAsync(ExportFormat.Html, Fixtures.Simulated, path, new RedactionOptions(), cancellationToken: cancelled.Token));
            Assert.Equal("old", await File.ReadAllTextAsync(path, cancel));

            // A folder stands where the file should go: the export fails and leaves nothing behind.
            var blocked = Path.Combine(folder.FullName, "blocked");
            Directory.CreateDirectory(blocked);
            await Assert.ThrowsAnyAsync<Exception>(() => exporter.ExportAsync(ExportFormat.EventsCsv, Fixtures.Simulated, blocked, new RedactionOptions(), cancellationToken: cancel));
            Assert.Empty(Directory.GetFiles(folder.FullName, "*.tmp", SearchOption.AllDirectories));

            var chart = Path.Combine(folder.FullName, "chart.png");
            Assert.True((await exporter.ExportChartAsync(SessionChartKind.AverageSpectrum, Fixtures.Simulated, chart, new RedactionOptions(), new ChartRenderOptions { Width = 400, Height = 300 }, cancellationToken: cancel)).IsWritten);
            using var bitmap = SKBitmap.Decode(chart);
            Assert.Equal((400, 300), (bitmap.Width, bitmap.Height));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("a/b:c*?.", "NoiseTrace a b c.pdf")]
    [InlineData("", "NoiseTrace 2026-12-")]
    [InlineData("风扇", "NoiseTrace 风扇.pdf")]
    public void Suggested_names_are_valid_file_names(string name, string expected)
    {
        var suggestion = Fixtures.Exporter().SuggestFileName(ExportFormat.Pdf, Fixtures.With(Fixtures.Minimal, m => m with { Name = name }), new RedactionOptions());
        Assert.StartsWith(expected, suggestion);
        Assert.Equal(-1, suggestion.IndexOfAny(Path.GetInvalidFileNameChars()));
    }
}

/// <summary>The string tables.</summary>
public sealed class StringTests
{
    private static readonly JsonLocalizer Own = new JsonLocalizer().RegisterAssembly(typeof(ReportExporter).Assembly);

    [Fact]
    public void Both_languages_have_the_same_keys_and_placeholders()
    {
        Assert.Equal(Own.Keys("en").Order(), Own.Keys("zh-CN").Order());
        var chinese = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(ReportExporter).Assembly);
        static string Placeholders(string text) => string.Join(' ', System.Text.RegularExpressions.Regex.Matches(text, "{[0-9]+[^}]*}").Select(m => m.Value).Order());
        foreach (var key in Own.Keys("en")) Assert.True(Placeholders(Own.Get(key)) == Placeholders(chinese.Get(key)), key);
    }

    /// <summary>Both tables use the prefix "report."; a shared key would let one module change the text of the other.</summary>
    [Fact]
    public void No_key_collides_with_the_application()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "NoiseTrace.slnx"))) folder = folder.Parent;
        if (folder is null) Assert.Skip("Not running inside the repository.");
        var path = Path.Combine(folder.FullName, "src", "NoiseTrace.App", "Strings", "app.en.json");
        var app = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
        // The one shared key means the same in both.
        Assert.Equal(["report.confidence"], Own.Keys("en").Intersect(app.Keys));
        Assert.Equal(app["report.confidence"], Own.Get("report.confidence"));
    }
}
