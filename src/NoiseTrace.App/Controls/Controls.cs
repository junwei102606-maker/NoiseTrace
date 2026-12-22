using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace NoiseTrace.App.Controls;

/// <summary>Draws a 24 x 24 outline icon (Lucide geometry) with a constant 1.5 px stroke in the inherited foreground.</summary>
[PseudoClasses(":neutral", ":accent", ":violet", ":attention", ":critical", ":info")]
public sealed class Icon : Control
{
    public static readonly StyledProperty<StatusKind?> KindProperty = AvaloniaProperty.Register<Icon, StatusKind?>(nameof(Kind));
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 16);
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();
    public static readonly StyledProperty<bool> FilledProperty = AvaloniaProperty.Register<Icon, bool>(nameof(Filled));

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, ForegroundProperty, FilledProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    /// <summary>Fills the outline as well (record and play symbols).</summary>
    public bool Filled { get => GetValue(FilledProperty); set => SetValue(FilledProperty, value); }
    /// <summary>Draws it in the colour of a meaning. The text beside it has to say the same.</summary>
    public StatusKind? Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != KindProperty) return;
        PseudoClasses.Set(":neutral", Kind == StatusKind.Neutral);
        StatusClasses.Apply(PseudoClasses, Kind ?? StatusKind.Neutral);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data || Foreground is not { } brush) return;
        var scale = Size / 24;
        var offset = new Point((Bounds.Width - Size) / 2, (Bounds.Height - Size) / 2);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset.X, offset.Y)))
            context.DrawGeometry(Filled ? brush : null,
                new Pen(brush, 1.5 / scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), data);
    }
}

/// <summary>A bordered block with an optional header line and header actions.</summary>
[PseudoClasses(":noheader")]
public sealed class Section : HeaderedContentControl
{
    public Section() => PseudoClasses.Set(":noheader", true);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HeaderProperty || change.Property == ActionsProperty)
            PseudoClasses.Set(":noheader", Header is null && Actions is null);
    }

    public static readonly StyledProperty<object?> ActionsProperty = AvaloniaProperty.Register<Section, object?>(nameof(Actions));
    public static readonly StyledProperty<string?> DescriptionProperty = AvaloniaProperty.Register<Section, string?>(nameof(Description));

    public object? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }
    public string? Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
}

public enum StatusKind { Neutral, Accent, Violet, Attention, Critical, Info }

/// <summary>Small status label with a coloured dot. The text always carries the meaning; the colour only supports it.</summary>
[PseudoClasses(":accent", ":violet", ":attention", ":critical", ":info")]
public sealed class StatusChip : ContentControl
{
    public static readonly StyledProperty<StatusKind> KindProperty = AvaloniaProperty.Register<StatusChip, StatusKind>(nameof(Kind));

    public StatusKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty) StatusClasses.Apply(PseudoClasses, Kind);
    }
}

/// <summary>Message strip inside a page: what is going on and what the user can do.</summary>
[PseudoClasses(":accent", ":violet", ":attention", ":critical", ":info")]
public sealed class InfoBar : ContentControl
{
    public static readonly StyledProperty<StatusKind> KindProperty = AvaloniaProperty.Register<InfoBar, StatusKind>(nameof(Kind), StatusKind.Neutral);
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<InfoBar, string?>(nameof(Title));
    public static readonly StyledProperty<string?> MessageProperty = AvaloniaProperty.Register<InfoBar, string?>(nameof(Message));

    public StatusKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Message { get => GetValue(MessageProperty); set => SetValue(MessageProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty) StatusClasses.Apply(PseudoClasses, Kind);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>The texts belong to the template, which screen readers do not see. The strip says them itself.</summary>
    private sealed class Peer(InfoBar owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetNameCore() => string.Join(" ", new[] { owner.Title, owner.Message }.Where(t => !string.IsNullOrEmpty(t)));
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}

internal static class StatusClasses
{
    public static void Apply(IPseudoClasses classes, StatusKind kind)
    {
        classes.Set(":accent", kind == StatusKind.Accent);
        classes.Set(":violet", kind == StatusKind.Violet);
        classes.Set(":attention", kind == StatusKind.Attention);
        classes.Set(":critical", kind == StatusKind.Critical);
        classes.Set(":info", kind == StatusKind.Info);
    }
}

/// <summary>Caption, value and unit. Without a value it shows an em dash, never a zero, and explains why on hover.</summary>
[PseudoClasses(":unavailable")]
public sealed class Readout : TemplatedControl
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<Readout, string?>(nameof(Label));
    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<Readout, string?>(nameof(Value));
    public static readonly StyledProperty<string?> UnitProperty = AvaloniaProperty.Register<Readout, string?>(nameof(Unit));
    public static readonly StyledProperty<string?> NoteProperty = AvaloniaProperty.Register<Readout, string?>(nameof(Note));
    public static readonly DirectProperty<Readout, string> DisplayValueProperty =
        AvaloniaProperty.RegisterDirect<Readout, string>(nameof(DisplayValue), o => o.DisplayValue);

    private string _displayValue = "—";

    public Readout() => PseudoClasses.Set(":unavailable", true);

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    /// <summary>Formatted value, or null when there is no reading.</summary>
    public string? Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string? Unit { get => GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    /// <summary>Small text under the value; also the place for the reason when there is no reading.</summary>
    public string? Note { get => GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
    public string DisplayValue { get => _displayValue; private set => SetAndRaise(DisplayValueProperty, ref _displayValue, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ValueProperty) return;
        var missing = string.IsNullOrEmpty(Value);
        DisplayValue = missing ? "—" : Value!;
        PseudoClasses.Set(":unavailable", missing);
    }
}

/// <summary>Placeholder for an area without content: what belongs here and one action to get it.</summary>
public sealed class EmptyState : ContentControl
{
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<EmptyState, Geometry?>(nameof(Icon));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));
    public static readonly StyledProperty<string?> MessageProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Message));

    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Message { get => GetValue(MessageProperty); set => SetValue(MessageProperty, value); }
}

/// <summary>
/// <c>c:WhenDisabled.Reason</c>: what the tooltip of a control says while the control is disabled, so that nobody has to guess
/// what is missing. While it can be used the ordinary tooltip is back.
/// </summary>
public static class WhenDisabled
{
    public static readonly AttachedProperty<string?> ReasonProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Reason", typeof(WhenDisabled));
    private static readonly AttachedProperty<IDisposable?> ShownProperty = AvaloniaProperty.RegisterAttached<Control, IDisposable?>("Shown", typeof(WhenDisabled));

    static WhenDisabled()
    {
        ReasonProperty.Changed.AddClassHandler<Control>((control, _) => Update(control));
        InputElement.IsEffectivelyEnabledProperty.Changed.AddClassHandler<Control>((control, _) => Update(control));
    }

    public static string? GetReason(Control control) => control.GetValue(ReasonProperty);
    public static void SetReason(Control control, string? value) => control.SetValue(ReasonProperty, value);

    private static void Update(Control control)
    {
        if (!control.IsSet(ReasonProperty)) return;
        control.GetValue(ShownProperty)?.Dispose();
        // Covers the ordinary text instead of replacing it, which would end its binding.
        control.SetValue(ShownProperty, control.IsEffectivelyEnabled || GetReason(control) is not { Length: > 0 } reason ? null
            : control.SetValue(ToolTip.TipProperty, reason, BindingPriority.Animation));
        ToolTip.SetShowOnDisabled(control, true);
    }
}

/// <summary>One settings line: label and description on the left, the editor on the right.</summary>
public sealed class SettingRow : ContentControl
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Label));
    public static readonly StyledProperty<string?> DescriptionProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Description));

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string? Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ContentProperty && change.Property != LabelProperty && change.Property != DescriptionProperty) return;
        // The editor has no text of its own, so a screen reader would only say "combo box".
        if (Content is not (ComboBox or ToggleSwitch or NumericUpDown)) return;
        var editor = (Control)Content;
        AutomationProperties.SetName(editor, Label);
        AutomationProperties.SetHelpText(editor, Description);
    }
}

/// <summary>Four-step bar for evidence strength. Level 0 to 3; always shown next to the word.</summary>
public sealed class StrengthBar : Control
{
    public static readonly StyledProperty<int> LevelProperty = AvaloniaProperty.Register<StrengthBar, int>(nameof(Level));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<StrengthBar, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<StrengthBar, IBrush?>(nameof(Track));

    static StrengthBar() => AffectsRender<StrengthBar>(LevelProperty, FillProperty, TrackProperty);

    public int Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(60, 6);

    public override void Render(DrawingContext context)
    {
        const double gap = 2;
        var width = (Bounds.Width - 2 * gap) / 3;
        var y = (Bounds.Height - 6) / 2;
        for (var i = 0; i < 3; i++)
            context.DrawRectangle(i < Level ? Fill : Track, null, new Rect(i * (width + gap), y, width, 6), 1.5, 1.5);
    }
}

/// <summary>Horizontal level bar in dBFS with a peak tick. Redraws only itself; fed at display rate.</summary>
public sealed class LevelBar : Control
{
    public static readonly StyledProperty<double> LevelProperty = AvaloniaProperty.Register<LevelBar, double>(nameof(Level), double.NaN);
    public static readonly StyledProperty<double> PeakProperty = AvaloniaProperty.Register<LevelBar, double>(nameof(Peak), double.NaN);
    public static readonly StyledProperty<double> MinimumProperty = AvaloniaProperty.Register<LevelBar, double>(nameof(Minimum), -100);
    public static readonly StyledProperty<bool> IsClippingProperty = AvaloniaProperty.Register<LevelBar, bool>(nameof(IsClipping));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<LevelBar, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> ClipFillProperty = AvaloniaProperty.Register<LevelBar, IBrush?>(nameof(ClipFill));
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<LevelBar, IBrush?>(nameof(Track));

    static LevelBar() => AffectsRender<LevelBar>(LevelProperty, PeakProperty, MinimumProperty, IsClippingProperty,
        FillProperty, ClipFillProperty, TrackProperty);

    /// <summary>dBFS; NaN draws an empty track.</summary>
    public double Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public double Peak { get => GetValue(PeakProperty); set => SetValue(PeakProperty, value); }
    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public bool IsClipping { get => GetValue(IsClippingProperty); set => SetValue(IsClippingProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? ClipFill { get => GetValue(ClipFillProperty); set => SetValue(ClipFillProperty, value); }
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        var radius = Math.Min(2, size.Height / 2);
        context.DrawRectangle(Track, null, new Rect(size), radius, radius);
        var brush = IsClipping ? ClipFill : Fill;
        if (double.IsFinite(Level))
        {
            var w = Fraction(Level) * size.Width;
            if (w > 0) context.DrawRectangle(brush, null, new Rect(0, 0, w, size.Height), radius, radius);
        }
        if (double.IsFinite(Peak) && Fraction(Peak) is > 0 and var p)
            context.FillRectangle(brush ?? Brushes.Transparent, new Rect(Math.Min(p * size.Width, size.Width - 2), 0, 2, size.Height));
    }

    private double Fraction(double db) => Math.Clamp((db - Minimum) / -Minimum, 0, 1);
}
