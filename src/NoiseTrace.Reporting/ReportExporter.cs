using System.Globalization;
using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting.Charts;
using NoiseTrace.Reporting.Data;
using NoiseTrace.Reporting.Html;
using NoiseTrace.Reporting.Pdf;
using NoiseTrace.Reporting.Text;

namespace NoiseTrace.Reporting;

/// <summary>File formats a session can be exported to (single charts: <see cref="ReportExporter.ExportChartAsync"/>).</summary>
public enum ExportFormat
{
    /// <summary>One self-contained .html file.</summary>
    Html,
    Pdf,
    /// <summary>The analysis with all numbers, see README.md for the schema.</summary>
    Json,
    /// <summary>Hardware readings, one column per sensor.</summary>
    TelemetryCsv,
    /// <summary>Sound levels and band levels, one row per analysis window.</summary>
    FeaturesCsv,
    /// <summary>Marks on the timeline.</summary>
    EventsCsv,
}

/// <summary>Outcome of an export. When nothing was written, <paramref name="Reason"/> says why in the report language.</summary>
public sealed record ExportResult(string? Path, string? Reason)
{
    public bool IsWritten => Path is not null;
}

/// <summary>
/// The entry point of this module: turns a session into reports, data files and chart images. Every output is
/// redacted first and marked when the data are simulated.
/// <para>Thread-safe and without state; one instance per application is enough. The session is only read. The
/// localizer's language is never switched. <c>Export...Async</c> work on the thread pool; the other methods are
/// synchronous and belong on a background thread (a full report takes around a second).</para>
/// </summary>
/// <param name="localizer">Supplies the texts of the other modules; all their string tables must be registered.</param>
/// <param name="environment">User and computer names to scrub; null = those of the running process.</param>
public sealed class ReportExporter(ILocalizer localizer, RedactionEnvironment? environment = null)
{
    private readonly ILocalizer _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));

    /// <summary>
    /// Writes a file. The target appears only when it is complete: an existing file is replaced at the end and stays
    /// untouched when the export fails or is cancelled.
    /// </summary>
    /// <returns>The path, or a reason when the session has nothing to put into this format.</returns>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder is not writable.</exception>
    public Task<ExportResult> ExportAsync(ExportFormat format, SessionData session, string path, RedactionOptions redaction,
        ReportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(redaction);
        return Task.Run(() =>
        {
            if (Unavailable(format, session, options?.Language) is { } reason) return new ExportResult(null, reason);
            WriteFile(path, stream => Write(format, session, stream, redaction, options, cancellationToken), cancellationToken);
            return new ExportResult(path, null);
        }, cancellationToken);
    }

    /// <summary>Writes one chart as PNG of the requested pixel size (64 to 8192 each way).</summary>
    public Task<ExportResult> ExportChartAsync(SessionChartKind kind, SessionData session, string path, RedactionOptions redaction,
        ChartRenderOptions render, SessionChartOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Task.Run(() =>
        {
            var chart = RenderChart(kind, session, redaction, render, options);
            if (chart.Png is null) return new ExportResult(null, chart.Reason);
            WriteFile(path, stream => stream.Write(chart.Png), cancellationToken);
            return new ExportResult(path, null);
        }, cancellationToken);
    }

    /// <summary>Renders one chart to PNG bytes.</summary>
    public ChartExportResult RenderChart(SessionChartKind kind, SessionData session, RedactionOptions redaction, ChartRenderOptions render,
        SessionChartOptions? options = null)
    {
        options ??= new SessionChartOptions();
        if (options.Environment is null) options = options with { Environment = environment };
        return SessionCharts.ExportPng(kind, session, _localizer, redaction, render, options);
    }

    /// <summary>The content of the HTML and PDF reports, for a preview or further processing.</summary>
    public ReportModel BuildModel(SessionData session, RedactionOptions redaction, ReportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(redaction);
        return ReportModelBuilder.Build(session, _localizer, redaction, options ?? ReportOptions.Default, environment, cancellationToken);
    }

    /// <summary>Writes a format to a stream, which stays open.</summary>
    /// <exception cref="ArgumentException">The session has no data for this format (see <see cref="Unavailable"/>).</exception>
    public void Write(ExportFormat format, SessionData session, Stream output, RedactionOptions redaction, ReportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(redaction);
        if (Unavailable(format, session, options?.Language) is { } reason) throw new ArgumentException(reason, nameof(session));
        options ??= ReportOptions.Default;

        switch (format)
        {
            case ExportFormat.Html:
                var html = BuildModel(session, redaction, options, cancellationToken);
                using (var writer = Utf8Writer(output)) HtmlReportRenderer.Render(html, writer);
                return;
            case ExportFormat.Pdf:
                PdfReportRenderer.Render(BuildModel(session, redaction, options, cancellationToken), output);
                return;
        }

        var text = new ReportText(_localizer, options.Language);
        var redacted = new Redactor(redaction, text, environment).Redact(session);
        cancellationToken.ThrowIfCancellationRequested();
        if (format == ExportFormat.Json)
        {
            JsonExport.Write(redacted, redaction, text, options.AppVersion ?? AppInfo.Version, options.GeneratedAt ?? DateTimeOffset.Now, output);
            return;
        }

        using var csv = new StreamWriter(output, CsvExport.Encoding, 1 << 16, leaveOpen: true);
        switch (format)
        {
            case ExportFormat.TelemetryCsv: CsvExport.Telemetry(redacted, csv); break;
            case ExportFormat.FeaturesCsv: CsvExport.Features(redacted, csv); break;
            case ExportFormat.EventsCsv: CsvExport.Events(redacted, text, csv); break;
            default: throw new ArgumentOutOfRangeException(nameof(format), format, null);
        }
    }

    /// <summary>Why a format makes no sense for this session (for example no hardware readings), or null when it can be exported.</summary>
    public string? Unavailable(ExportFormat format, SessionData session, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        var key = format switch
        {
            ExportFormat.TelemetryCsv when session.Telemetry.Count == 0 || session.Telemetry.Sensors.Count == 0 => "report.missing.telemetry.effect",
            ExportFormat.FeaturesCsv when session.Features is not { Count: > 0 } => "report.missing.features",
            ExportFormat.EventsCsv when session.Events.Count == 0 => "report.timeline.empty",
            _ => null,
        };
        return key is null ? null : new ReportText(_localizer, language).Get(key);
    }

    /// <summary>
    /// A file name for the save dialog: redacted session name, part, extension. Names of simulated sessions contain
    /// "SIMULATED".
    /// </summary>
    public string SuggestFileName(ExportFormat format, SessionData session, RedactionOptions redaction)
    {
        var (part, extension) = format switch
        {
            ExportFormat.Html => ("", ".html"),
            ExportFormat.Pdf => ("", ".pdf"),
            ExportFormat.Json => ("", ".json"),
            ExportFormat.TelemetryCsv => (" telemetry", ".csv"),
            ExportFormat.FeaturesCsv => (" levels", ".csv"),
            ExportFormat.EventsCsv => (" events", ".csv"),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };
        return BaseName(session, redaction) + part + extension;
    }

    /// <summary>A file name for a chart image.</summary>
    public string SuggestFileName(SessionChartKind kind, SessionData session, RedactionOptions redaction) =>
        BaseName(session, redaction) + " " + kind.ToString().ToLowerInvariant() + ".png";

    private string BaseName(SessionData session, RedactionOptions redaction)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(redaction);
        var name = new Redactor(redaction, _localizer, environment: environment).RedactText(session.Manifest.Name, session);
        var safe = new StringBuilder();
        foreach (var c in name)
            safe.Append(char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? ' ' : c);
        name = string.Join(' ', safe.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        if (name.Length > 80) name = name[..(char.IsHighSurrogate(name[79]) ? 79 : 80)].TrimEnd();
        if (name.Length == 0) name = session.Manifest.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH.mm", CultureInfo.InvariantCulture);
        return AppInfo.Name + " " + (SessionFacts.Origin(session) == DataOrigin.Simulated ? "SIMULATED " : "") + name;
    }

    private static StreamWriter Utf8Writer(Stream output) =>
        new(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 1 << 16, leaveOpen: true);

    private static void WriteFile(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temporary = full + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                write(stream);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, full, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The original error is the one worth reporting.
            }
            throw;
        }
    }
}
