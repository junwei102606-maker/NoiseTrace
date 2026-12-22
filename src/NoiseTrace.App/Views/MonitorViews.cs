using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NoiseTrace.App.ViewModels;

namespace NoiseTrace.App.Views;

public partial class SessionView : UserControl
{
    public SessionView()
    {
        InitializeComponent();
        Timeline.TimeClicked += (_, e) => (DataContext as SessionViewModel)?.SeekTo(e.Time);
        Spectrogram.TimeClicked += (_, e) => (DataContext as SessionViewModel)?.SeekTo(e.Time);
        // Without hardware curves the timeline needs little room; the spectrogram gets it.
        DataContextChanged += (_, _) => ChartRows.RowDefinitions = new RowDefinitions(DataContext is SessionViewModel { Tracks.Count: <= 1 } ? "Auto,2*,3*" : "Auto,3*,2*");
    }
}

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
        foreach (var box in new[] { NameBox, NotesBox }) box.LostFocus += (_, _) => (DataContext as HistoryViewModel)?.CommitEditsCommand.Execute(null);
        NameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) (DataContext as HistoryViewModel)?.CommitEditsCommand.Execute(null); };
    }
}

public partial class DiagnosticsView : UserControl
{
    public DiagnosticsView()
    {
        InitializeComponent();
        // An emptied field, or a number that is not allowed, would leave the field blank while the test uses the last valid number.
        SecondsBox.LostFocus += (_, _) => { if (SecondsBox.Value is null && DataContext is DiagnosticsViewModel vm) SecondsBox.Value = vm.CustomSeconds; };
        RoundsBox.LostFocus += (_, _) => { if (RoundsBox.Value is null && DataContext is DiagnosticsViewModel vm) RoundsBox.Value = vm.Rounds; };
    }
}

public partial class ReportView : UserControl
{
    public ReportView() => InitializeComponent();
}

public partial class ProbeView : UserControl
{
    public static readonly Avalonia.StyledProperty<bool> IsPartOfStepProperty = Avalonia.AvaloniaProperty.Register<ProbeView, bool>(nameof(IsPartOfStep));
    /// <summary>Shown below a step of the validation centre, which says itself what is going on; only what the step needs is shown then.</summary>
    public bool IsPartOfStep { get => GetValue(IsPartOfStepProperty); set => SetValue(IsPartOfStepProperty, value); }
    public ProbeView() => InitializeComponent();
}

public partial class DemoBarView : UserControl
{
    public DemoBarView() => InitializeComponent();
}

public partial class MapView : UserControl
{
    public MapView()
    {
        InitializeComponent();
        HeatMap.LayoutClicked += (_, e) => (DataContext as MapViewModel)?.AddPosition(e.X, e.Y);
    }
}

public partial class CompareView : UserControl
{
    public CompareView() => InitializeComponent();
}

public partial class ComparisonView : UserControl
{
    public ComparisonView() => InitializeComponent();
}

public partial class FilesView : UserControl
{
    public FilesView() => InitializeComponent();
}

public partial class FrequenciesView : UserControl
{
    public FrequenciesView() => InitializeComponent();
}

public partial class PartsView : UserControl
{
    public PartsView()
    {
        InitializeComponent();
        Timeline.SelectionChanged += (_, e) =>
        {
            if (!e.IsFinal || e.Range is not { } range || DataContext is not PartsViewModel vm) return;
            Timeline.Selection = null; // from now on the part itself is drawn there
            vm.Drag(range);
        };
        foreach (var box in new[] { StartA, EndA, StartB, EndB })
        {
            box.LostFocus += (_, _) => (DataContext as PartsViewModel)?.ApplyCommand.Execute(null);
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) (DataContext as PartsViewModel)?.ApplyCommand.Execute(null); };
        }
    }
}

public partial class OverviewView : UserControl
{
    public OverviewView() => InitializeComponent();
}

public partial class LiveView : UserControl
{
    public LiveView() => InitializeComponent();
    private void OnSavePicture(object? sender, RoutedEventArgs e) => _ = (DataContext as SpectrumPageViewModel)?.Pictures.SaveAsync(Charts);
}

public partial class SpectrumPage : UserControl
{
    public SpectrumPage() => InitializeComponent();
    private void OnSavePicture(object? sender, RoutedEventArgs e) => _ = (DataContext as SpectrumPageViewModel)?.Pictures.SaveAsync(Charts);
}

/// <summary>A question mark that explains the charts in plain words.</summary>
public partial class ChartHelp : UserControl
{
    public ChartHelp() => InitializeComponent();
}

public partial class DevicesView : UserControl
{
    public DevicesView() => InitializeComponent();
}

public partial class StatusBarView : UserControl
{
    /// <summary>Width of the window from which on there is room for the level bar beside the buttons.</summary>
    public const double NarrowBelow = 1040;
    public bool IsNarrow { set => Meter.IsVisible = !value; }

    public StatusBarView()
    {
        InitializeComponent();
        // The list closes like a menu once something was marked.
        MarkPanel.AddHandler(Button.ClickEvent, (_, _) => MarkButton.Flyout?.Hide());
        MarkText.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not StatusBarViewModel { Recording.MarkCustomCommand: { } mark } || !mark.CanExecute(null)) return;
            mark.Execute(null);
            MarkButton.Flyout?.Hide();
            e.Handled = true;
        };
    }
}
