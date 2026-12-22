using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.App.Tests;

/// <summary>
/// No text may be cut off or covered by another one, in any situation, language and window size. With the environment variable
/// NOISETRACE_PICTURES set to a folder every view is also saved as a picture, for a look by eye.
/// </summary>
public class LayoutTests
{
    private static readonly string? Pictures = Environment.GetEnvironmentVariable("NOISETRACE_PICTURES");

    /// <summary>From the smallest window that is allowed to a large screen; the sizes in between only for the pictures.</summary>
    private static readonly (int Width, int Height)[] Sizes = Pictures is null ? [(900, 560), (1097, 585), (1600, 1000)] : [(900, 560), (960, 600), (1097, 585), (1280, 720), (1600, 1000), (2560, 1400)];

    public static TheoryData<Situation> Situations => [.. Enum.GetValues<Situation>()];

    [AvaloniaTheory]
    [MemberData(nameof(Situations))]
    public void No_text_is_cut_off_or_covered(Situation situation)
    {
        using var host = new SituationHost(situation);
        var appearance = host.Get<AppearanceService>();
        var window = host.Test.Window;
        var problems = new SortedSet<string>();
        foreach (var (name, show) in host.Views)
        foreach (var language in new[] { "en", "zh-CN" })
        {
            appearance.SetLanguage(language);
            show();
            foreach (var (width, height) in Sizes)
            {
                (window.Width, window.Height) = (width, height);
                Settle(window);
                show(); // a list that belongs to a button closes when the window changes
                Settle(window);
                foreach (var problem in Problems(window)) problems.Add($"{name} {language} {width}: {problem}");
                foreach (var problem in ForeignTexts(window, language)) problems.Add($"{name} {language}: {problem}");
                if (Pictures is null) continue;
                File.AppendAllLines(Path.Combine(Directory.CreateDirectory(Pictures).FullName, $"texts-{language}-{situation}.txt"), window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 1 }).Select(t => t.Text!));
                // Both themes at one size are enough: the layout does not depend on the colours.
                foreach (var theme in width == 1280 ? new[] { ThemePreference.Dark, ThemePreference.Light } : [width is 960 or 1600 ? ThemePreference.Light : ThemePreference.Dark])
                {
                    appearance.SetTheme(theme);
                    Settle(window);
                    for (var i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                    var folder = Directory.CreateDirectory(Path.Combine(Pictures, $"{situation}")).FullName;
                    window.CaptureRenderedFrame()!.Save(Path.Combine(folder, $"{name}-{language}-{width}-{theme}.png".ToLowerInvariant()), new PngBitmapEncoderOptions());
                }
            }
        }
        if (Pictures is not null) File.WriteAllLines(Path.Combine(Pictures, $"{situation}.txt"), problems);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    /// <summary>
    /// A key instead of its text means that the text is missing; Chinese in the English interface was made in the other language and
    /// has not followed the change. Recordings keep the names they were given.
    /// </summary>
    private static IEnumerable<string> ForeignTexts(Window window, string language) => window.GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 1 } && t.GetVisualAncestors().OfType<Control>().All(a => a.Name != "Toast"))
        .Where(t => Regex.IsMatch(t.Text!, @"^[a-z][\w-]*(\.[\w-]+)+$") && Loc.Current.Keys("en").Contains(t.Text!) || language == "en" && Regex.IsMatch(t.Text!, @"\p{IsCJKUnifiedIdeographs}") && !t.Text!.Contains("录制 ") && t.Text != "简体中文")
        .Select(t => $"not translated: {Label(t)}");

    /// <summary>Texts that do not fit their place, reach out of what surrounds them, or lie on each other.</summary>
    internal static IEnumerable<string> Problems(Window window)
    {
        var shell = (ViewModels.ShellViewModel)window.DataContext!;
        var texts = window.GetVisualDescendants().OfType<TextBlock>()
            // Messages in the corner lie above the page on purpose and go away by themselves.
            .Where(t => t.IsEffectivelyVisible && t.GetVisualAncestors().OfType<Control>().All(a => a.Name != "Toast") && t.Bounds is { Width: > 0, Height: > 0 } && !string.IsNullOrWhiteSpace(t.Text) && t.FindAncestorOfType<ScrollBar>() is null).ToList();
        var seen = new List<(TextBlock Block, Rect Area, Visual? List)>();
        foreach (var text in texts)
        {
            var label = Label(text);
            var layout = text.TextLayout;
            var trimmed = layout.TextLines.Any(l => l.HasCollapsed);
            // Names of recordings, devices and files can have any length. They end in dots, and the tooltip has the full text.
            if (trimmed && !HasFullText(text)) yield return $"trimmed: {label}";
            var width = layout.TextLines.Max(l => l.Width);
            if (!trimmed && width > text.Bounds.Width + 1.5) yield return $"wider than its place ({width:0} in {text.Bounds.Width:0}): {label}";
            if (layout.Height > text.Bounds.Height + 1.5) yield return $"higher than its place ({layout.Height:0} in {text.Bounds.Height:0}): {label}";

            var area = new Rect(text.Bounds.Size).TransformToAABB(text.TransformToVisual(window)!.Value);
            var visible = area;
            var scrolledAway = false;
            for (var parent = text.GetVisualParent(); parent is not null && parent != window; parent = parent.GetVisualParent())
            {
                if (!parent.ClipToBounds) continue;
                var frame = new Rect(parent.Bounds.Size).TransformToAABB(parent.TransformToVisual(window)!.Value);
                if (parent is ScrollContentPresenter scroll)
                {
                    if (scroll.CanVerticallyScroll) { visible = visible.Intersect(new Rect(visible.X, frame.Y, visible.Width, frame.Height)); scrolledAway |= visible.Height <= 1; }
                    else if (area.Bottom > frame.Bottom + 1.5) { yield return $"below the visible part: {label}"; break; }
                    if (scroll.CanHorizontallyScroll) { visible = visible.Intersect(new Rect(frame.X, visible.Y, frame.Width, visible.Height)); scrolledAway |= visible.Width <= 1; }
                    else if (area.Right > frame.Right + 1.5) { yield return $"beyond the right edge: {label}"; break; }
                }
                else if (!scrolledAway && (visible.Right > frame.Right + 1.5 || visible.Bottom > frame.Bottom + 1.5 || visible.X < frame.X - 1.5 || visible.Y < frame.Y - 1.5))
                {
                    yield return $"cut off by {parent.GetType().Name}: {label}";
                    break;
                }
            }
            if (scrolledAway) continue;
            if (visible.Right > window.ClientSize.Width + 1 || visible.Bottom > window.ClientSize.Height + 1) yield return $"outside the window: {label}";
            if (shell.Dialog is not null || shell.IsShortcutHelpOpen) continue; // above the page as well
            // The panel of a button lies above the page as well, so only its own texts count.
            var list = text.FindAncestorOfType<OverlayPopupHost>();
            foreach (var other in seen.Where(o => o.List == list && o.Area.Intersects(visible)))
            {
                var both = other.Area.Intersect(visible);
                if (both is { Width: > 2, Height: > 3 }) yield return $"on another text: {label} / {Label(other.Block)}";
            }
            seen.Add((text, visible, list));
        }
        // Buttons and fields that reach out of the area that shows them cannot be used completely.
        foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(c => c is Button or ComboBox or TextBox or CheckBox && c.IsEffectivelyVisible && c.TemplatedParent is null or ContentPresenter))
        {
            var area = new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(window)!.Value);
            var frame = control.FindAncestorOfType<ScrollContentPresenter>() is { } scroll
                ? new Rect(scroll.Bounds.Size).TransformToAABB(scroll.TransformToVisual(window)!.Value) : new Rect(window.ClientSize);
            if (area.Right > frame.Right + 1 || area.X < frame.X - 1) yield return $"control beyond the edge: {control.GetType().Name} {control.Name} {string.Join(' ', control.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text))}";
        }
    }

    private static string Label(TextBlock text) => $"\"{(text.Text!.Length > 60 ? text.Text[..60] + "…" : text.Text)}\"";

    private static bool HasFullText(TextBlock text) => text.GetVisualAncestors().OfType<Control>().Prepend(text).Any(c => ToolTip.GetTip(c) is string tip && tip.Contains(text.Text!));
}
