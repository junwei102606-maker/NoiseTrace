using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NoiseTrace.App.Controls;

/// <summary>Draws QR modules black on white in every theme, with the quiet zone scanners need.</summary>
public sealed class QrCode : Control
{
    private const int QuietZone = 4;

    public static readonly StyledProperty<bool[,]?> ModulesProperty = AvaloniaProperty.Register<QrCode, bool[,]?>(nameof(Modules));

    static QrCode() => AffectsRender<QrCode>(ModulesProperty);

    /// <summary>[row, column], true = dark.</summary>
    public bool[,]? Modules { get => GetValue(ModulesProperty); set => SetValue(ModulesProperty, value); }

    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        context.DrawRectangle(Brushes.White, null, new Rect(0, 0, side, side), 4, 4);
        if (Modules is not { } m) return;
        var count = m.GetLength(0);
        // Whole device pixels per module keep the edges sharp.
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var module = Math.Floor(side * scaling / (count + 2 * QuietZone)) / scaling;
        var origin = Math.Round((side - module * count) / 2 * scaling) / scaling;
        for (var row = 0; row < count; row++)
        for (var column = 0; column < count; column++)
        {
            if (!m[row, column]) continue;
            // Joins a horizontal run into one rectangle, so no seams show between modules.
            var start = column;
            while (column + 1 < count && m[row, column + 1]) column++;
            context.FillRectangle(Brushes.Black, new Rect(origin + start * module, origin + row * module, (column - start + 1) * module, module));
        }
    }
}
