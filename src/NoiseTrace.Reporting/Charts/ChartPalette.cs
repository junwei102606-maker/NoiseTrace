using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>Colour scheme of a rendered chart.</summary>
public enum ChartTheme
{
    /// <summary>White background, dark ink: for reports and print.</summary>
    Light,
    /// <summary>Graphite background, as in the application's dark theme.</summary>
    Dark,
}

/// <summary>The colours of one chart theme, taken from the tokens in docs/DESIGN.md.</summary>
internal sealed class ChartPalette
{
    public required SKColor Background { get; init; }
    public required SKColor Plot { get; init; }
    public required SKColor Grid { get; init; }
    public required SKColor Frame { get; init; }
    public required SKColor Text { get; init; }
    public required SKColor TextSecondary { get; init; }
    public required SKColor TextMuted { get; init; }
    public required SKColor Accent { get; init; }
    public required SKColor Violet { get; init; }
    public required SKColor VioletSubtle { get; init; }
    public required SKColor Info { get; init; }
    public required SKColor InfoSubtle { get; init; }
    public required SKColor Attention { get; init; }
    public required SKColor Neutral { get; init; }
    /// <summary>Colour of event marker lines drawn on top of data.</summary>
    public required SKColor Marker { get; init; }
    public required SKColor[] Series { get; init; }
    public required ColorMap Spectrogram { get; init; }
    public required ColorMap Field { get; init; }
    public required bool IsDark { get; init; }

    public SKColor SeriesColor(int index) => Series[((index % Series.Length) + Series.Length) % Series.Length];

    public static ChartPalette For(ChartTheme theme) => theme == ChartTheme.Dark ? Dark : Light;

    /// <summary>Print palette: the light tokens on white paper, with a slightly stronger grid so it survives a laser printer.</summary>
    public static ChartPalette Light { get; } = new()
    {
        IsDark = false,
        Background = new SKColor(0xFF, 0xFF, 0xFF),
        Plot = new SKColor(0xF7, 0xF8, 0xFA),
        Grid = new SKColor(0xDC, 0xE0, 0xE4),
        Frame = new SKColor(0xBE, 0xC6, 0xCD),
        Text = new SKColor(0x16, 0x1A, 0x1E),
        TextSecondary = new SKColor(0x4A, 0x54, 0x5E),
        TextMuted = new SKColor(0x66, 0x71, 0x7B),
        Accent = new SKColor(0x0B, 0x9C, 0x89),
        Violet = new SKColor(0x6A, 0x55, 0xE0),
        VioletSubtle = new SKColor(0xE7, 0xE3, 0xFB),
        Info = new SKColor(0x1F, 0x78, 0xC8),
        InfoSubtle = new SKColor(0xDD, 0xEC, 0xF9),
        Attention = new SKColor(0xB9, 0x6A, 0x12),
        Neutral = new SKColor(0xAE, 0xB6, 0xBD),
        Marker = new SKColor(0x16, 0x1A, 0x1E),
        // DESIGN.md chart series order (mint, violet, amber, sky, rose, lime, orchid, ice), darkened for white paper.
        Series =
        [
            new SKColor(0x0B, 0x9C, 0x89), new SKColor(0x6A, 0x55, 0xE0), new SKColor(0xC2, 0x86, 0x14), new SKColor(0x1F, 0x78, 0xC8),
            new SKColor(0xCF, 0x4F, 0x74), new SKColor(0x74, 0x96, 0x1C), new SKColor(0xB0, 0x52, 0xC4), new SKColor(0x2F, 0x94, 0xB0),
        ],
        Spectrogram = ColorMap.Paper,
        Field = ColorMap.FieldLight,
    };

    public static ChartPalette Dark { get; } = new()
    {
        IsDark = true,
        Background = new SKColor(0x14, 0x18, 0x1C),
        Plot = new SKColor(0x0B, 0x0D, 0x10),
        Grid = new SKColor(0x23, 0x2B, 0x32),
        Frame = new SKColor(0x38, 0x42, 0x4B),
        Text = new SKColor(0xE7, 0xEB, 0xEE),
        TextSecondary = new SKColor(0xA5, 0xAF, 0xB8),
        TextMuted = new SKColor(0x8A, 0x95, 0x9F),
        Accent = new SKColor(0x3F, 0xD9, 0xC1),
        Violet = new SKColor(0x9D, 0x8C, 0xFF),
        VioletSubtle = new SKColor(0x27, 0x24, 0x47),
        Info = new SKColor(0x5A, 0xB0, 0xF2),
        InfoSubtle = new SKColor(0x16, 0x2C, 0x3F),
        Attention = new SKColor(0xF2, 0xA6, 0x5A),
        Neutral = new SKColor(0x5A, 0x65, 0x6F),
        Marker = new SKColor(0xE7, 0xEB, 0xEE),
        Series =
        [
            new SKColor(0x3F, 0xD9, 0xC1), new SKColor(0x9D, 0x8C, 0xFF), new SKColor(0xF2, 0xB3, 0x5A), new SKColor(0x5A, 0xB0, 0xF2),
            new SKColor(0xF2, 0x7A, 0x9B), new SKColor(0xB5, 0xD9, 0x5A), new SKColor(0xE0, 0x8C, 0xF0), new SKColor(0x7F, 0xD1, 0xE8),
        ],
        Spectrogram = ColorMap.Ember,
        Field = ColorMap.FieldDark,
    };
}
