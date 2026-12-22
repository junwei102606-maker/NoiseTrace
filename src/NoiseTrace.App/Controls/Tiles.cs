using Avalonia;
using Avalonia.Controls;

namespace NoiseTrace.App.Controls;

/// <summary>
/// Puts its children into columns of equal width, as many as fit, so that a row of choices becomes two or three rows in a narrow window.
/// A number of columns without gaps in the last row is preferred: four tiles stand as 4, 2 + 2 or 1, not as 3 + 1.
/// </summary>
public sealed class Tiles : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty = AvaloniaProperty.Register<Tiles, double>(nameof(MinColumnWidth), 240);
    public static readonly StyledProperty<int> MaxColumnsProperty = AvaloniaProperty.Register<Tiles, int>(nameof(MaxColumns), 4);
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<Tiles, double>(nameof(Spacing), 12);

    static Tiles() => AffectsMeasure<Tiles>(MinColumnWidthProperty, MaxColumnsProperty, SpacingProperty);

    public double MinColumnWidth { get => GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public int MaxColumns { get => GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    private List<Control> Shown => [.. Children.Where(c => c.IsVisible)];

    internal static int ColumnsFor(int count, double width, double minWidth, double spacing, int max)
    {
        var fitting = Math.Clamp(double.IsFinite(width) ? (int)((width + spacing) / (minWidth + spacing)) : max, 1, Math.Max(1, Math.Min(max, count)));
        for (var columns = fitting; columns > 1; columns--)
            if (count % columns == 0) return columns;
        return fitting;
    }

    /// <summary>Whole pixels: a border that begins between two of them would be cut off on one side.</summary>
    private double ColumnWidth(double width, int columns) => Math.Max(0, Math.Floor((width - (columns - 1) * Spacing) / columns));

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown;
        if (shown.Count == 0) return default;
        var columns = ColumnsFor(shown.Count, availableSize.Width, MinColumnWidth, Spacing, MaxColumns);
        var width = double.IsFinite(availableSize.Width) ? ColumnWidth(availableSize.Width, columns) : MinColumnWidth;
        foreach (var child in shown) child.Measure(new Size(width, double.PositiveInfinity));
        var rows = shown.Chunk(columns).ToList();
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : columns * width + (columns - 1) * Spacing, rows.Sum(r => r.Max(c => c.DesiredSize.Height)) + (rows.Count - 1) * Spacing);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown;
        if (shown.Count == 0) return finalSize;
        var columns = ColumnsFor(shown.Count, finalSize.Width, MinColumnWidth, Spacing, MaxColumns);
        var width = ColumnWidth(finalSize.Width, columns);
        var y = 0.0;
        foreach (var row in shown.Chunk(columns))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            // The last column takes the pixels that are left over, so that it ends where everything else on the page ends.
            for (var i = 0; i < row.Length; i++) row[i].Arrange(new Rect(i * (width + Spacing), y, i == columns - 1 ? finalSize.Width - i * (width + Spacing) : width, height));
            y += height + Spacing;
        }
        return finalSize;
    }
}
