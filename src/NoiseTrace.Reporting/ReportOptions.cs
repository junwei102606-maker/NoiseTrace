using NoiseTrace.Reporting.Charts;

namespace NoiseTrace.Reporting;

/// <summary>Paper format of the PDF report (the HTML report prints on either).</summary>
public enum PaperSize
{
    /// <summary>210 x 297 mm (595.28 x 841.89 pt).</summary>
    A4,
    /// <summary>8.5 x 11 inch (612 x 792 pt).</summary>
    Letter,
}

/// <summary>Parts of a report that can be switched on and off. The header, the origin banner and the footer are always present.</summary>
[Flags]
public enum ReportSections
{
    None = 0,
    /// <summary>Headline and overall confidence.</summary>
    Summary = 1 << 0,
    /// <summary>Source, sample rate, RAW / effects state, duration, machine summary.</summary>
    Conditions = 1 << 1,
    /// <summary>Things about the recording that limit what can be concluded.</summary>
    DataQuality = 1 << 2,
    /// <summary>Spectrogram, level timeline, average spectrum and tone-track charts.</summary>
    Overview = 1 << 3,
    Findings = 1 << 4,
    Associations = 1 << 5,
    Comparisons = 1 << 6,
    AcousticMap = 1 << 7,
    Timeline = 1 << 8,
    /// <summary>Methodology and standing limitations.</summary>
    Methodology = 1 << 9,
    All = Summary | Conditions | DataQuality | Overview | Findings | Associations | Comparisons | AcousticMap | Timeline | Methodology,
}

/// <summary>What a report should contain and how it is laid out. Immutable; safe to share between threads.</summary>
public sealed record ReportOptions
{
    /// <summary>
    /// Language code of the report ("en", "zh-CN"). Null = the current language of the localizer passed in.
    /// When it differs from the localizer's language the report resolves text through a private string table and the
    /// caller's localizer is never switched (so the UI does not flip language while a report is written).
    /// </summary>
    public string? Language { get; init; }

    public ReportSections Sections { get; init; } = ReportSections.All;

    public PaperSize Paper { get; init; } = PaperSize.A4;

    /// <summary>Render charts into the report. Off = text and tables only (much smaller files).</summary>
    public bool IncludeCharts { get; init; } = true;

    /// <summary>Palette of the embedded charts. Reports are printed, so the light print palette is the default.</summary>
    public ChartTheme ChartTheme { get; init; } = ChartTheme.Light;

    /// <summary>Time stamp printed in the report. Null = now. Set it for reproducible output.</summary>
    public DateTimeOffset? GeneratedAt { get; init; }

    /// <summary>Application version printed in the report and stored in the PDF metadata. Null = <see cref="Core.AppInfo.Version"/>.</summary>
    public string? AppVersion { get; init; }

    /// <summary>Upper bound of rows in the event timeline table; the rest is summarised in one line. Keeps reports of long sessions readable.</summary>
    public int MaxTimelineRows { get; init; } = 200;

    /// <summary>
    /// Upper bound of rows in the associations table (strongest first); the rest is summarised in one line. An analysis
    /// easily tests forty pairs, most without a clear result; the JSON export has them all.
    /// </summary>
    public int MaxAssociationRows { get; init; } = 12;

    /// <summary>How many association scatter charts to draw (strongest first, one per reading).</summary>
    public int MaxAssociationCharts { get; init; } = 3;

    public static ReportOptions Default { get; } = new();
}
