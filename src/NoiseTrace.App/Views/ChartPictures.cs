using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Charts;

namespace NoiseTrace.App.Views;

/// <summary>A view model whose charts do not show the live source and that knows where its data comes from.</summary>
public interface IChartOrigin
{
    /// <summary>Null when nothing is shown.</summary>
    bool? ShowsSimulatedData { get; }
}

/// <summary>
/// Saves charts as PNG files: one chart from its context menu, or all charts of an area. A line under the picture says when
/// and with what it was made, and whether the data is simulated.
/// </summary>
public sealed class ChartPictures(MonitorService monitor, FileDialogs files, IDialogService dialogs)
{
    private const double StripHeight = 32;

    /// <summary>Adds the context menu to every chart of a window.</summary>
    public void Attach(Window window) => window.AddHandler(Control.ContextRequestedEvent, (_, e) =>
    {
        if ((e.Source as Visual)?.FindAncestorOfType<InteractiveChart>(includeSelf: true) is not { } chart) return;
        new MenuFlyout { Items = { new MenuItem { Header = Loc.T("chart.save"), Command = new AsyncRelayCommand(() => SaveAsync(chart)) } } }.ShowAt(chart, showAtPointer: true);
        e.Handled = true;
    }, RoutingStrategies.Bubble);

    public async Task SaveAsync(Control area)
    {
        // Taken before the dialog opens, so the picture shows what was on screen when the user asked for it.
        using var picture = Capture(area);
        var name = $"NoiseTrace {DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture)}.png";
        if (await files.SaveAsync("chart.save", name, "filetype.png", "png") is not { } path) return;
        try
        {
            picture.Save(path, new PngBitmapEncoderOptions());
            dialogs.Toast(Loc.T("export.done", Path.GetFileName(path)), StatusKind.Accent);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await dialogs.ShowErrorAsync(Loc.T("history.exportFailed"), Loc.T("history.exportFailed.hint"), e.Message);
        }
    }

    public RenderTargetBitmap Capture(Control area)
    {
        var scale = TopLevel.GetTopLevel(area)?.RenderScaling ?? 1;
        var dpi = new Vector(96 * scale, 96 * scale);
        var content = area.Bounds.Size;
        using var charts = new RenderTargetBitmap(PixelSize.FromSize(content, scale), dpi);
        charts.Render(area);

        var origin = area.GetVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<IChartOrigin>().FirstOrDefault();
        var simulated = origin is not null ? origin.ShowsSimulatedData == true : monitor.IsSimulatedSound;
        var full = new Size(content.Width, content.Height + StripHeight);
        var picture = new RenderTargetBitmap(PixelSize.FromSize(full, scale), dpi);
        using var context = picture.CreateDrawingContext();
        context.FillRectangle(Brush(area, "NtSurfaceBrush"), new Rect(full));
        context.DrawImage(charts, new Rect(charts.Size), new Rect(content));
        var caption = Text(area, $"NoiseTrace  ·  {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}", "NtTextSecondaryBrush");
        var y = content.Height + (StripHeight - caption.Height) / 2;
        context.DrawText(caption, new Point(16, y));
        if (simulated)
        {
            var badge = Text(area, Loc.T("demo.badge"), "NtVioletBrush");
            context.DrawText(badge, new Point(content.Width - badge.Width - 16, y));
        }
        return picture;
    }

    private static IBrush Brush(Control area, string key) => area.TryFindResource(key, area.ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;

    private static FormattedText Text(Control area, string text, string brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(TopLevel.GetTopLevel(area)?.FontFamily ?? FontFamily.Default), 12, Brush(area, brush));
}
