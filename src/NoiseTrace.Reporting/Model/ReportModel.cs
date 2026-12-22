using NoiseTrace.Core;

namespace NoiseTrace.Reporting;

/// <summary>Visual weight of a badge or call-out. Colour is never the only carrier: every use also has text.</summary>
public enum ReportTone
{
    Neutral,
    Info,
    /// <summary>Worth knowing; typical of normal operation.</summary>
    Notice,
    /// <summary>Stands out; worth following up (orange).</summary>
    Attention,
    /// <summary>Reserved for severe, unambiguous problems (red).</summary>
    Critical,
    /// <summary>Marks simulated data (violet), as everywhere in NoiseTrace.</summary>
    Simulated,
}

public enum ParagraphStyle
{
    Normal,
    /// <summary>The headline sentence of a section.</summary>
    Lead,
    /// <summary>Secondary explanation in smaller, lighter type.</summary>
    Muted,
}

public enum ColumnAlign { Left, Right, Center }

/// <summary>
/// The complete, language-resolved and redacted content of a report. HTML and PDF are both rendered from this one
/// object, so they always say the same thing. Everything is plain text and bytes: no keys, no session references.
/// Immutable.
/// </summary>
public sealed record ReportModel
{
    /// <summary>Language code the text was resolved in.</summary>
    public required string Language { get; init; }
    /// <summary>Document title ("NoiseTrace report").</summary>
    public required string Title { get; init; }
    /// <summary>Session name shown under the title (may be empty).</summary>
    public required string SessionName { get; init; }
    public required string AppName { get; init; }
    public required string AppVersion { get; init; }
    public required string Tagline { get; init; }
    public required DateTimeOffset GeneratedAt { get; init; }
    /// <summary>"Generated 2026-12-20 14:03 (UTC+08:00)".</summary>
    public required string GeneratedText { get; init; }
    /// <summary>"NoiseTrace 0.9.0".</summary>
    public required string VersionText { get; init; }
    /// <summary>Worst origin of anything in the report: not <see cref="DataOrigin.Real"/> means a banner is shown.</summary>
    public required DataOrigin Origin { get; init; }
    /// <summary>Prominent banner for simulated or imported data; null for a real measurement.</summary>
    public CalloutBlock? OriginBanner { get; init; }
    public required PaperSize Paper { get; init; }
    public required IReadOnlyList<ReportSection> Sections { get; init; }
    /// <summary>Lines of the closing footer.</summary>
    public required IReadOnlyList<string> Footer { get; init; }
    /// <summary>Running header of PDF pages.</summary>
    public required string RunningHeader { get; init; }
    /// <summary>Composite format for page numbers: {0} = page, {1} = page count.</summary>
    public required string PageNumberFormat { get; init; }
    /// <summary>Short origin mark repeated on every PDF page ("SIMULATED DATA"); null for a real measurement.</summary>
    public string? OriginMark { get; init; }

    /// <summary>Section by id ("summary", "conditions", "quality", "overview", "findings", "associations", "comparisons", "map", "timeline", "methodology"), or null.</summary>
    public ReportSection? Section(string id) => Sections.FirstOrDefault(s => s.Id == id);
}

/// <summary>A titled part of the report.</summary>
public sealed record ReportSection
{
    /// <summary>Stable id, also used as the HTML anchor.</summary>
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required IReadOnlyList<ReportBlock> Blocks { get; init; }
}

/// <summary>Base of the content blocks a renderer has to support.</summary>
public abstract record ReportBlock;

/// <summary>Sub-heading inside a section (e.g. one finding) with an optional badge.</summary>
public sealed record HeadingBlock(string Text, string? Badge = null, ReportTone BadgeTone = ReportTone.Neutral) : ReportBlock;

/// <summary>A paragraph, optionally introduced by a bold label ("Observed:").</summary>
public sealed record ParagraphBlock(string Text, string? Label = null, ParagraphStyle Style = ParagraphStyle.Normal) : ReportBlock;

/// <summary>A boxed note that must not be overlooked.</summary>
public sealed record CalloutBlock(ReportTone Tone, string Title, string Text) : ReportBlock;

/// <summary>A bulleted list with an optional label above it.</summary>
public sealed record ListBlock(string? Label, IReadOnlyList<string> Items) : ReportBlock;

/// <summary>One row of a <see cref="KeyValueBlock"/>.</summary>
public sealed record ReportKeyValue(string Label, string Value);

/// <summary>A two-column label / value table.</summary>
public sealed record KeyValueBlock(IReadOnlyList<ReportKeyValue> Rows) : ReportBlock;

/// <summary>A table column. <paramref name="Weight"/> is the relative width.</summary>
public sealed record ReportColumn(string Header, ColumnAlign Align = ColumnAlign.Left, double Weight = 1);

/// <summary>
/// A table cell. <paramref name="Meter"/> (0..3) adds the four-step indicator none / weak / moderate / strong next
/// to the text; it is never shown without the word. <paramref name="Detail"/> is a second, lighter line under it.
/// </summary>
public sealed record ReportCell(string Text, int? Meter = null, bool Strong = false, string? Detail = null)
{
    public static implicit operator ReportCell(string text) => new(text);
}

/// <summary>A multi-column table. The header row is repeated when the table continues on another page.</summary>
public sealed record TableBlock : ReportBlock
{
    public required IReadOnlyList<ReportColumn> Columns { get; init; }
    public required IReadOnlyList<IReadOnlyList<ReportCell>> Rows { get; init; }
    public string? Caption { get; init; }
}

/// <summary>A labelled qualitative level: "Confidence [##-] moderate". <paramref name="Level"/> is 0..3.</summary>
public sealed record LevelBlock(string Label, int Level, string LevelText) : ReportBlock;

/// <summary>A rendered chart.</summary>
public sealed record ChartBlock : ReportBlock
{
    /// <summary>Stable id ("spectrogram", "timeline", "spectrum", "tones", "association-1", "comparison-1", "map").</summary>
    public required string Id { get; init; }
    public required string Caption { get; init; }
    /// <summary>Text alternative for readers who cannot see the image.</summary>
    public required string AltText { get; init; }
    public required byte[] Png { get; init; }
    public required int PixelWidth { get; init; }
    public required int PixelHeight { get; init; }
}
