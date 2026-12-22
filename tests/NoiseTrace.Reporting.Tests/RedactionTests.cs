using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting.Charts;

namespace NoiseTrace.Reporting.Tests;

/// <summary>Searches every finished output for the names it must not contain.</summary>
public sealed partial class RedactionTests
{
    /// <summary>Full names and the telling parts of them.</summary>
    private static readonly string[] Hardware = [Fixtures.Cpu, Fixtures.Gpu, Fixtures.Board, Fixtures.Disk, "Ryzen", "RTX 4070", "TOMAHAWK", "990 PRO", "nvidia-rtx4070"];
    private static readonly string[] Device = [Fixtures.Microphone, "Yeti"];
    private static readonly string[] System = [Fixtures.Manufacturer, Fixtures.Model, Fixtures.Os, Fixtures.MachineName, "26100"];
    private static readonly string[] User = [Fixtures.UserName, Fixtures.OtherUser, "kovacs"];
    private static readonly string[] Notes = ["Recorded by", "whine.wav"];

    public static TheoryData<string, ExportFormat> Outputs()
    {
        var data = new TheoryData<string, ExportFormat>();
        foreach (var language in new[] { "en", "zh-CN" })
            foreach (var format in Enum.GetValues<ExportFormat>()) data.Add(language, format);
        return data;
    }

    /// <summary>Everything readable in a file, without white space, so that a line break inside a name does not hide it.</summary>
    internal static string Readable(ExportFormat format, RedactionOptions redaction, string language = "en", SessionData? session = null)
    {
        using var stream = new MemoryStream();
        Fixtures.Exporter(language).Write(format, session ?? Fixtures.Named, stream, redaction, Fixtures.Options with { IncludeCharts = redaction == RedactionOptions.Everything && language == "en" }, TestContext.Current.CancellationToken);
        var bytes = stream.ToArray();
        // Chart images are random letters to a text search; their labels have a test of their own.
        if (format != ExportFormat.Pdf) return Compact(ImageRegex().Replace(Encoding.UTF8.GetString(bytes), ""));
        var pdf = new PdfText(bytes);
        Assert.DoesNotContain('\uFFFD', pdf.All);
        return Compact(pdf.All + pdf.Information + pdf.Raw);
    }

    [GeneratedRegex("data:image/png;base64,[^\"]*")] private static partial Regex ImageRegex();

    private static string Compact(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static void AssertAbsent(string output, IEnumerable<string> names)
    {
        foreach (var name in names) Assert.DoesNotContain(Compact(name), output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(Outputs))]
    public void Nothing_sensitive_remains_when_everything_is_hidden(string language, ExportFormat format)
    {
        var output = Readable(format, RedactionOptions.Everything, language);
        AssertAbsent(output, [.. Hardware, .. Device, .. System, .. User, .. Notes]);
    }

    /// <summary>The counterpart: without redaction the same search does find the names, so it would notice a leak.</summary>
    [Fact]
    public void The_search_finds_the_names_when_nothing_is_hidden()
    {
        foreach (var format in new[] { ExportFormat.Html, ExportFormat.Pdf, ExportFormat.Json })
        {
            var output = Readable(format, RedactionOptions.None);
            foreach (var name in new[] { Fixtures.Cpu, Fixtures.Gpu, Fixtures.Board, Fixtures.Microphone, Fixtures.Model, Fixtures.Os, Fixtures.UserName, Fixtures.MachineName, Fixtures.OtherUser, "whine.wav" })
                Assert.Contains(Compact(name), output, StringComparison.Ordinal);
        }
        Assert.Contains(Compact(Fixtures.Disk), Readable(ExportFormat.TelemetryCsv, RedactionOptions.None), StringComparison.Ordinal);
        Assert.Contains(Fixtures.UserName, Readable(ExportFormat.EventsCsv, RedactionOptions.None), StringComparison.Ordinal);
    }

    [Fact]
    public void The_default_hides_people_and_the_computer_but_keeps_hardware()
    {
        foreach (var format in new[] { ExportFormat.Html, ExportFormat.Pdf, ExportFormat.Json })
        {
            var output = Readable(format, new RedactionOptions());
            AssertAbsent(output, [.. System, .. User]);
            Assert.Contains(Compact(Fixtures.Gpu), output, StringComparison.Ordinal);
            Assert.Contains(Compact(Fixtures.Microphone), output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Chart_labels_and_file_names_are_redacted_too()
    {
        var exporter = Fixtures.Exporter();
        foreach (var kind in Enum.GetValues<SessionChartKind>())
        {
            for (var index = 0; index < 5; index++)
            {
                var options = new SessionChartOptions { Index = index, Environment = Fixtures.Environment };
                var spec = SessionCharts.Build(kind, Fixtures.Named, Fixtures.Localizer(), RedactionOptions.Everything, out _, options);
                if (spec is not null) AssertAbsent(Compact(Labels(spec)), [.. Hardware, .. Device, .. System, .. User]);
            }
            AssertAbsent(Compact(exporter.SuggestFileName(kind, Fixtures.Named, RedactionOptions.Everything)), [.. System, .. User]);
        }
        foreach (var format in Enum.GetValues<ExportFormat>())
            AssertAbsent(Compact(exporter.SuggestFileName(format, Fixtures.Named, RedactionOptions.Everything)), [.. System, .. User]);
    }

    private static string Labels(ChartSpec spec) =>
        JsonSerializer.Serialize<object>(spec, new JsonSerializerOptions { NumberHandling = global::System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals });

    /// <summary>Two characters are a complete name in Chinese, and the folder of an account may have another name than the account.</summary>
    [Fact]
    public void Short_and_second_names_of_the_user_are_found()
    {
        var environment = new RedactionEnvironment { UserName = "\u674E\u96F7", MachineName = "\u4E66\u623F", UserProfilePath = @"C:\Users\lilei" };
        var redactor = new Redactor(new RedactionOptions(), Fixtures.Localizer("zh-CN"), environment: environment);
        AssertAbsent(redactor.RedactText("\u674E\u96F7\u7684\u7535\u8111\u5728\u4E66\u623F\uFF0Clilei\u5F55\u5236"), ["\u674E\u96F7", "\u4E66\u623F", "lilei"]);
        // One character, or two Latin ones, would tear ordinary words apart.
        var plain = new Redactor(new RedactionOptions(), Fixtures.Localizer(), environment: new RedactionEnvironment { UserName = "Al" });
        Assert.Equal("Al said: Aluminium", plain.RedactText("Al said: Aluminium"));
    }

    /// <summary>The forms people write into names and notes, the same as in exported recordings (.ntsession).</summary>
    [Fact]
    public void Usual_short_forms_of_a_name_are_found_too()
    {
        var redactor = new Redactor(RedactionOptions.Everything, Fixtures.Localizer(), environment: Fixtures.Environment);
        AssertAbsent(Compact(redactor.RedactText("My RTX4070 (4070 SUPER) next to a 7800X3D on the B650 TOMAHAWK, heard with the Blue Yeti 4471", Fixtures.Named)),
            ["RTX4070", "4070 SUPER", "7800X3D", "B650", "Yeti"]);
    }

    /// <summary>The offset from UTC tells in which part of the world the PC stands.</summary>
    [Theory]
    [InlineData(ExportFormat.Html, "UTC+")]
    [InlineData(ExportFormat.Pdf, "UTC+")]
    [InlineData(ExportFormat.Json, "+08:00")]
    public void The_time_zone_belongs_to_the_identity_of_the_system(ExportFormat format, string zone)
    {
        Assert.DoesNotContain(zone, Readable(format, RedactionOptions.Everything), StringComparison.Ordinal);
        if (format == ExportFormat.Json) Assert.Contains(zone, Readable(format, RedactionOptions.None), StringComparison.Ordinal);
    }

    [Fact]
    public void The_session_itself_is_not_changed()
    {
        var before = Fixtures.Named.Manifest;
        new Redactor(RedactionOptions.Everything, Fixtures.Localizer(), environment: Fixtures.Environment).Redact(Fixtures.Named);
        Assert.Same(before, Fixtures.Named.Manifest);
        Assert.Equal(Fixtures.Gpu, Fixtures.Named.Manifest.Machine!.GpuNames[0]);
    }

    /// <summary>Names inside a text that is itself an argument of another text.</summary>
    [Fact]
    public void Nested_texts_keep_their_structure()
    {
        var headline = new LocalizedText("sample.generic.title", new LocalizedText("sample.feature.level"));
        var session = Fixtures.With(Fixtures.Named, m => m with { Headline = headline, Name = Fixtures.Gpu });
        var redacted = new Redactor(RedactionOptions.Everything, Fixtures.Localizer(), environment: Fixtures.Environment).Redact(session);
        Assert.Equal(Fixtures.Localizer().Resolve(headline), Fixtures.Localizer().Resolve(redacted.Manifest.Headline!));
        Assert.Equal("GPU 1", redacted.Manifest.Name);
    }

    [Fact]
    public void Sensor_ids_stay_consistent_between_telemetry_and_analysis()
    {
        var redacted = new Redactor(RedactionOptions.Everything, Fixtures.Localizer(), environment: Fixtures.Environment).Redact(Fixtures.Named);
        Assert.Equal(redacted.Telemetry.Sensors.Count, redacted.Telemetry.Sensors.Select(s => s.Id).Distinct().Count());
        foreach (var association in redacted.Analysis!.Associations)
            foreach (var id in association.GroupSensorIds.Append(association.SensorId)) Assert.True(redacted.Telemetry.IndexOf(id) >= 0, id);
    }
}
