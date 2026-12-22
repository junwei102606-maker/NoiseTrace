using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// The colours a chart draws with. Normally resolved from the application's <c>Nt…Brush</c> / <c>Nt…Color</c>
/// theme resources (see docs/DESIGN.md); every token has a built-in dark and light fallback so the charts also
/// work in an application that defines none of them. Immutable.
/// </summary>
public sealed record ChartTheme
{
    private const int SeriesCount = 8;

    /// <summary>True for the dark variant.</summary>
    public bool IsDark { get; init; } = true;

    /// <summary>Panel surface the chart sits on (used when a chart is rendered to a file).</summary>
    public SKColor Surface { get; init; }

    /// <summary>Raised surface: hover read-out tags, badges.</summary>
    public SKColor SurfaceRaised { get; init; }

    /// <summary>Plot area background (the "SurfaceSunken" token).</summary>
    public SKColor PlotBackground { get; init; }

    /// <summary>Thin borders.</summary>
    public SKColor Border { get; init; }

    /// <summary>Stronger borders: tag outlines, zero lines.</summary>
    public SKColor BorderStrong { get; init; }

    /// <summary>Chart grid lines.</summary>
    public SKColor GridLine { get; init; }

    /// <summary>Primary text.</summary>
    public SKColor TextPrimary { get; init; }

    /// <summary>Secondary text: legends, units.</summary>
    public SKColor TextSecondary { get; init; }

    /// <summary>Muted text: axis labels.</summary>
    public SKColor TextMuted { get; init; }

    /// <summary>Brand mint: the live trace and the selection.</summary>
    public SKColor Accent { get; init; }

    /// <summary>Subtle accent fill.</summary>
    public SKColor AccentSubtle { get; init; }

    /// <summary>Violet: second data series, reference traces, simulated-data marking.</summary>
    public SKColor Violet { get; init; }

    /// <summary>Subtle violet fill.</summary>
    public SKColor VioletSubtle { get; init; }

    /// <summary>Orange: things worth attention.</summary>
    public SKColor Attention { get; init; }

    /// <summary>Subtle attention fill.</summary>
    public SKColor AttentionSubtle { get; init; }

    /// <summary>Red: reserved for clipping and capture failure.</summary>
    public SKColor Critical { get; init; }

    /// <summary>Subtle critical fill.</summary>
    public SKColor CriticalSubtle { get; init; }

    /// <summary>Blue: neutral information.</summary>
    public SKColor Info { get; init; }

    /// <summary>The eight-colour series palette, in order: accent, violet, amber, sky, rose, lime, orchid, ice.</summary>
    public IReadOnlyList<SKColor> Series { get; init; } = [];

    /// <summary>Built-in dark theme (the dark column of the design tokens).</summary>
    public static ChartTheme Dark { get; } = CreateDark();

    /// <summary>Built-in light theme (the light column of the design tokens).</summary>
    public static ChartTheme Light { get; } = CreateLight();

    /// <summary>Series colour for an index (wraps around the palette).</summary>
    public SKColor SeriesColor(int index)
    {
        if (Series.Count == 0) return Accent;
        var i = index % Series.Count;
        return Series[i < 0 ? i + Series.Count : i];
    }

    /// <summary>
    /// Resolves a theme from resources visible to <paramref name="host"/> for a theme variant. For each token the
    /// brush resource <c>Nt&lt;Name&gt;Brush</c> is tried first, then <c>Nt&lt;Name&gt;Color</c>, then the built-in value.
    /// Must be called on the UI thread.
    /// </summary>
    public static ChartTheme FromResources(IResourceHost? host, ThemeVariant? variant)
    {
        var dark = variant != ThemeVariant.Light;
        var fallback = dark ? Dark : Light;
        if (host is null) return fallback;

        var accent = Find(host, variant, "Accent", fallback.Accent);
        var violet = Find(host, variant, "Violet", fallback.Violet);
        var series = new SKColor[SeriesCount];
        for (var i = 0; i < SeriesCount; i++) series[i] = fallback.Series[i];
        series[0] = accent;
        series[1] = violet;

        return new ChartTheme
        {
            IsDark = dark,
            Surface = Find(host, variant, "Surface", fallback.Surface),
            SurfaceRaised = Find(host, variant, "SurfaceRaised", fallback.SurfaceRaised),
            PlotBackground = Find(host, variant, "SurfaceSunken", fallback.PlotBackground),
            Border = Find(host, variant, "Border", fallback.Border),
            BorderStrong = Find(host, variant, "BorderStrong", fallback.BorderStrong),
            GridLine = Find(host, variant, "GridLine", fallback.GridLine),
            TextPrimary = Find(host, variant, "TextPrimary", fallback.TextPrimary),
            TextSecondary = Find(host, variant, "TextSecondary", fallback.TextSecondary),
            TextMuted = Find(host, variant, "TextMuted", fallback.TextMuted),
            Accent = accent,
            AccentSubtle = Find(host, variant, "AccentSubtle", fallback.AccentSubtle),
            Violet = violet,
            VioletSubtle = Find(host, variant, "VioletSubtle", fallback.VioletSubtle),
            Attention = Find(host, variant, "Attention", fallback.Attention),
            AttentionSubtle = Find(host, variant, "AttentionSubtle", fallback.AttentionSubtle),
            Critical = Find(host, variant, "Critical", fallback.Critical),
            CriticalSubtle = Find(host, variant, "CriticalSubtle", fallback.CriticalSubtle),
            Info = Find(host, variant, "Info", fallback.Info),
            Series = series,
        };
    }

    internal static SKColor ToSk(Color color) => new(color.R, color.G, color.B, color.A);

    private static SKColor Find(IResourceHost host, ThemeVariant? variant, string token, SKColor fallback)
    {
        if (host.TryFindResource("Nt" + token + "Brush", variant, out var brush) && brush is ISolidColorBrush solid)
        {
            var c = solid.Color;
            return new SKColor(c.R, c.G, c.B, (byte)Math.Clamp((int)Math.Round(c.A * solid.Opacity), 0, 255));
        }

        if (host.TryFindResource("Nt" + token + "Color", variant, out var color) && color is Color value)
            return ToSk(value);
        return fallback;
    }

    private static ChartTheme CreateDark() => new()
    {
        IsDark = true,
        Surface = SKColor.Parse("#14181C"),
        SurfaceRaised = SKColor.Parse("#1A1F24"),
        PlotBackground = SKColor.Parse("#0B0D10"),
        Border = SKColor.Parse("#262E35"),
        BorderStrong = SKColor.Parse("#38424B"),
        GridLine = SKColor.Parse("#1E252B"),
        TextPrimary = SKColor.Parse("#E7EBEE"),
        TextSecondary = SKColor.Parse("#A5AFB8"),
        TextMuted = SKColor.Parse("#838E98"),
        Accent = SKColor.Parse("#3FD9C1"),
        AccentSubtle = SKColor.Parse("#143B37"),
        Violet = SKColor.Parse("#9D8CFF"),
        VioletSubtle = SKColor.Parse("#272447"),
        Attention = SKColor.Parse("#F2A65A"),
        AttentionSubtle = SKColor.Parse("#3A2A19"),
        Critical = SKColor.Parse("#F0616D"),
        CriticalSubtle = SKColor.Parse("#3D1C21"),
        Info = SKColor.Parse("#5AB0F2"),
        Series =
        [
            SKColor.Parse("#3FD9C1"), SKColor.Parse("#9D8CFF"), SKColor.Parse("#F2B35A"), SKColor.Parse("#5AB0F2"),
            SKColor.Parse("#F27A9B"), SKColor.Parse("#B5D95A"), SKColor.Parse("#E08CF0"), SKColor.Parse("#7FD1E8"),
        ],
    };

    private static ChartTheme CreateLight()
    {
        // Light theme: accent and violet have their own tokens; the other series hues are darkened by about 20 %.
        var dark = CreateDark();
        var series = new SKColor[SeriesCount];
        series[0] = SKColor.Parse("#09796B");
        series[1] = SKColor.Parse("#5E4AD4");
        for (var i = 2; i < SeriesCount; i++) series[i] = Colormap.ScaleLightness(dark.Series[i], 0.8);
        return new ChartTheme
        {
            IsDark = false,
            Surface = SKColor.Parse("#FFFFFF"),
            SurfaceRaised = SKColor.Parse("#F7F8FA"),
            PlotBackground = SKColor.Parse("#ECEEF1"),
            Border = SKColor.Parse("#DCE0E4"),
            BorderStrong = SKColor.Parse("#BEC6CD"),
            GridLine = SKColor.Parse("#E6E9EC"),
            TextPrimary = SKColor.Parse("#161A1E"),
            TextSecondary = SKColor.Parse("#4A545E"),
            TextMuted = SKColor.Parse("#626D77"),
            Accent = series[0],
            AccentSubtle = SKColor.Parse("#D8F3EE"),
            Violet = series[1],
            VioletSubtle = SKColor.Parse("#E7E3FB"),
            Attention = SKColor.Parse("#9A5A0E"),
            AttentionSubtle = SKColor.Parse("#FAEBD9"),
            Critical = SKColor.Parse("#B92C3C"),
            CriticalSubtle = SKColor.Parse("#FADDE0"),
            Info = SKColor.Parse("#1B6BB3"),
            Series = series,
        };
    }
}
