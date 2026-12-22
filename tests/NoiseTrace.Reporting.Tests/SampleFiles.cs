using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting.Charts;

namespace NoiseTrace.Reporting.Tests;

/// <summary>
/// Writes sample files of every format for a person to look at. Not part of a normal run; start the test program
/// with <c>-explicit only</c>. Target: the folder in NOISETRACE_SAMPLES, or the temp folder.
/// </summary>
public sealed class SampleFiles
{
    [Fact(Explicit = true)]
    public async Task Write()
    {
        var folder = Environment.GetEnvironmentVariable("NOISETRACE_SAMPLES") ?? Path.Combine(Path.GetTempPath(), "NoiseTrace samples");
        var cancel = TestContext.Current.CancellationToken;
        SessionData[] analysed = [Fixtures.AnalysedRecording(180), Fixtures.AnalysedChargerTest(), Fixtures.AnalysedMap()];
        foreach (var language in new[] { "en", "zh-CN" })
        {
            var exporter = Fixtures.Exporter(language);
            var target = Path.Combine(folder, language);
            foreach (var session in analysed)
                foreach (var format in new[] { ExportFormat.Html, ExportFormat.Pdf, ExportFormat.Json })
                    await exporter.ExportAsync(format, session, Path.Combine(target, exporter.SuggestFileName(format, session, new RedactionOptions())), new RedactionOptions(), Fixtures.Options, cancel);
            foreach (var format in Enum.GetValues<ExportFormat>())
            {
                var path = Path.Combine(target, exporter.SuggestFileName(format, Fixtures.Simulated, new RedactionOptions()));
                Assert.True((await exporter.ExportAsync(format, Fixtures.Simulated, path, new RedactionOptions(), Fixtures.Options, cancel)).IsWritten);
            }
            await exporter.ExportAsync(ExportFormat.Pdf, Fixtures.EveryKind(Fixtures.Simulated), Path.Combine(target, "every finding, Letter, redacted.pdf"),
                RedactionOptions.Everything, Fixtures.Options with { Paper = PaperSize.Letter }, cancel);
            var bare = Fixtures.With(Fixtures.Simulated, analysis: _ => null, features: false, spectrogram: false, telemetry: new(), events: []);
            await exporter.ExportAsync(ExportFormat.Pdf, bare, Path.Combine(target, "nothing recorded.pdf"), new RedactionOptions(), Fixtures.Options, cancel);

            foreach (var kind in Enum.GetValues<SessionChartKind>())
                foreach (var theme in Enum.GetValues<ChartTheme>())
                    await exporter.ExportChartAsync(kind, Fixtures.Simulated, Path.Combine(target, "charts", $"{kind} {theme}.png"), new RedactionOptions(),
                        new ChartRenderOptions { Theme = theme }, cancellationToken: cancel);
        }
    }
}
