using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NoiseTrace.App.Localization;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.App.Views;

public partial class MainWindow : Window
{
    private readonly Dictionary<PageViewModel, Control> _views = [];
    private readonly ShellViewModel? _shell;
    private readonly ISettingsStore? _settings;
    private readonly ShortcutRegistry? _shortcuts;
    private readonly StatusBarView? _status;
    private IInputElement? _focusBefore;

    /// <summary>For the XAML previewer.</summary>
    public MainWindow() => InitializeComponent();

    public MainWindow(ShellViewModel shell, ISettingsStore settings, ShortcutRegistry shortcuts, StatusBarViewModel status, DemoViewModel demo) : this()
    {
        _shell = shell;
        _settings = settings;
        _shortcuts = shortcuts;
        DemoBar.DataContext = demo; // before the window's own context, which it would inherit otherwise
        DataContext = shell;
        ShortcutList.ItemsSource = shortcuts.Items;
        StatusHost.Content = _status = new StatusBarView { DataContext = status };
        PageHost.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new CubicEaseOut() }];

        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Page)) ShowPage(shell.Page);
            if (e.PropertyName == nameof(ShellViewModel.Dialog)) MoveFocus(DialogScrim, shell.Dialog is not null);
            if (e.PropertyName == nameof(ShellViewModel.IsShortcutHelpOpen)) MoveFocus(ShortcutScrim, shell.IsShortcutHelpOpen);
        };
        RestoreSize(settings.Current);
        ShowPage(shell.Page);
        shell.SetWidth(Width);
        _status.IsNarrow = Width < StatusBarView.NarrowBelow;
        AcceptFiles();
        Loc.Current.LanguageChanged += LayOutAgain;
        Closed += (_, _) => Loc.Current.LanguageChanged -= LayOutAgain;
    }

    /// <summary>
    /// Every text has another width after the language has changed. Avalonia does not move the children of a panel that is
    /// measured from outside in the same pass and keeps its own size (seen with the tabs of the history page), so everything
    /// is laid out anew.
    /// </summary>
    private void LayOutAgain() => Dispatcher.UIThread.Post(() =>
    {
        foreach (var control in this.GetVisualDescendants().OfType<Avalonia.Layout.Layoutable>()) control.InvalidateMeasure();
    }, DispatcherPriority.Loaded);

    /// <summary>
    /// A question takes the keyboard, otherwise Enter and Tab would still work on the page behind it. Afterwards the focus is
    /// where it was. The first button is the harmless one.
    /// </summary>
    private void MoveFocus(Panel overlay, bool isOpen)
    {
        if (isOpen) _focusBefore = FocusManager?.GetFocusedElement();
        Dispatcher.UIThread.Post(() =>
        {
            if (isOpen && overlay.IsVisible) overlay.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.TemplatedParent is null or Avalonia.Controls.Presenters.ContentPresenter)?.Focus();
            else if (!isOpen) _focusBefore?.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Files were dropped somewhere on the window.</summary>
    public event Action<IReadOnlyList<string>>? FilesDropped;

    private void AcceptFiles()
    {
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) =>
        {
            var accepts = _shell?.Dialog is null && e.DataTransfer.Contains(DataFormat.File);
            e.DragEffects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
            DropHint.IsVisible = accepts;
            e.Handled = true;
        });
        DragDrop.AddDragLeaveHandler(this, (_, _) => DropHint.IsVisible = false);
        DragDrop.AddDropHandler(this, (_, e) =>
        {
            DropHint.IsVisible = false;
            if (_shell?.Dialog is not null) return;
            var paths = (e.DataTransfer.TryGetFiles() ?? []).OfType<IStorageFile>().Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (paths.Count > 0) FilesDropped?.Invoke(paths);
            e.Handled = true;
        });
    }

    private void ShowPage(PageViewModel? page)
    {
        if (page is null) return;
        if (!_views.TryGetValue(page, out var view))
        {
            view = ViewFactory.Create(page);
            view.DataContext = page;
            _views[page] = view;
        }
        PageHost.Opacity = 0;
        PageHost.Content = view;
        Dispatcher.UIThread.Post(() => PageHost.Opacity = 1, DispatcherPriority.Loaded);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ClientSizeProperty) return;
        _shell?.SetWidth(ClientSize.Width);
        if (_status is not null) _status.IsNarrow = ClientSize.Width < StatusBarView.NarrowBelow;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _shell is null) return;
        if (e.Key == Key.Escape)
        {
            if (_shell.Dialog is { HasCancel: true } dialog) dialog.CancelCommand.Execute(null);
            else if (_shell.Dialog is { } message) message.ConfirmCommand.Execute(null);
            else if (_shell.IsShortcutHelpOpen) _shell.IsShortcutHelpOpen = false;
            else return;
            e.Handled = true;
            return;
        }
        if (_shell.Dialog is not null) return;
        // Plain keys belong to the text box that has the focus.
        if (e.KeyModifiers == KeyModifiers.None && FocusManager?.GetFocusedElement() is TextBox && e.Key is < Key.F1 or > Key.F12) return;
        e.Handled = _shortcuts!.TryExecute(e.Key, e.KeyModifiers);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_settings is null) return;
        _settings.Current.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            _settings.Current.WindowWidth = Width;
            _settings.Current.WindowHeight = Height;
        }
        _settings.Save();
    }

    /// <summary>Restores the last size, limited to what fits the primary screen. The window always opens centred.</summary>
    private void RestoreSize(AppSettings settings)
    {
        var area = Screens.Primary is { } screen
            ? new Size(screen.WorkingArea.Width / screen.Scaling, screen.WorkingArea.Height / screen.Scaling)
            : new Size(1366, 728);
        // A small screen with large text has less room than the pages would like; they scroll then. A window that reaches
        // beyond the screen would be worse. The title bar is not part of Height.
        (MinWidth, MinHeight) = (Math.Min(MinWidth, area.Width), Math.Min(MinHeight, area.Height - 32));
        Width = Math.Clamp(settings.WindowWidth ?? Width, MinWidth, Math.Max(MinWidth, area.Width));
        Height = Math.Clamp(settings.WindowHeight ?? Height, MinHeight, Math.Max(MinHeight, area.Height - 32));
        if (settings.WindowMaximized) WindowState = WindowState.Maximized;
    }
}

public static class ViewFactory
{
    private static readonly Dictionary<Type, Func<Control>> Factories = new()
    {
        [typeof(SettingsViewModel)] = () => new SettingsView(),
        [typeof(HistoryViewModel)] = () => new HistoryView(),
        [typeof(DiagnosticsViewModel)] = () => new DiagnosticsView(),
        [typeof(MapViewModel)] = () => new MapView(),
        [typeof(CompareViewModel)] = () => new CompareView(),
        [typeof(OverviewViewModel)] = () => new OverviewView(),
        [typeof(LiveViewModel)] = () => new LiveView(),
        [typeof(SpectrumViewModel)] = () => new SpectrumPage(),
        [typeof(DevicesViewModel)] = () => new DevicesView(),
        [typeof(FilesViewModel)] = () => new FilesView(),
        [typeof(VerificationViewModel)] = () => new VerificationView(),
    };

    public static void Register<TViewModel>(Func<Control> factory) where TViewModel : PageViewModel =>
        Factories[typeof(TViewModel)] = factory;

    public static Control Create(PageViewModel page) => Factories.TryGetValue(page.GetType(), out var factory)
        ? factory()
        : new TextBlock { Text = $"No view for {page.GetType().Name}" };
}
