using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.App.ViewModels;

/// <summary>The first nine have the shortcuts Ctrl+1 to Ctrl+9.</summary>
public enum PageId { Overview, Live, Spectrum, Diagnostics, Compare, Map, History, Devices, Settings, Files, Verification }

/// <summary>Base of all page view models. Pages live as long as the app; charts and timers run only while active.</summary>
public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel() => Loc.Current.LanguageChanged += OnLanguageChanged;

    public bool IsActive { get; private set; }

    public void Activate(object? parameter)
    {
        IsActive = true;
        OnActivated(parameter);
    }

    public void Deactivate()
    {
        IsActive = false;
        OnDeactivated();
    }

    protected virtual void OnActivated(object? parameter) { }
    protected virtual void OnDeactivated() { }

    /// <summary>Texts composed in code are re-read: an empty name tells every binding to refresh.</summary>
    protected virtual void OnLanguageChanged() => OnPropertyChanged(string.Empty);
}

public sealed partial class NavItem : ObservableObject
{
    private readonly string _key;

    public NavItem(PageId page, string key, string iconKey, string shortcut)
    {
        Page = page;
        _key = key;
        IconKey = iconKey;
        Shortcut = shortcut;
        Loc.Current.LanguageChanged += () =>
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Hint));
        };
    }

    public PageId Page { get; }
    public string Key => _key;
    public string IconKey { get; }
    public string Shortcut { get; }
    public Geometry? Icon => Application.Current?.FindResource(IconKey) as Geometry;
    public string Title => Loc.T($"nav.{_key}");
    public string Hint => $"{Title}  ({Shortcut})";

    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>A question shown over the window. Completes with true when confirmed.</summary>
public sealed partial class DialogViewModel(string title, string message, string confirmText, string? cancelText, bool isDanger)
    : ObservableObject
{
    private readonly TaskCompletionSource<bool> _result = new();

    public string Title { get; } = title;
    public string Message { get; } = message;
    public string ConfirmText { get; } = confirmText;
    public string? CancelText { get; } = cancelText;
    public bool IsDanger { get; } = isDanger;
    public bool IsPlain => !IsDanger;
    public bool HasCancel => CancelText is not null;
    /// <summary>Technical text for error dialogs.</summary>
    public string? Details { get; init; }
    public Task<bool> Result => _result.Task;

    [RelayCommand] private void Confirm() => _result.TrySetResult(true);
    [RelayCommand] private void Cancel() => _result.TrySetResult(false);
}

public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false);
    Task ShowErrorAsync(string title, string message, string? details = null);
    /// <param name="message">Shown for four seconds, or ten when there is something to click.</param>
    /// <param name="kind">Colour.</param>
    /// <param name="actionText">Text of a button in the message.</param>
    /// <param name="action">What the button does.</param>
    void Toast(string message, StatusKind kind = StatusKind.Neutral, string? actionText = null, Action? action = null);
}

public interface INavigationService
{
    PageId Current { get; }
    void Navigate(PageId page, object? parameter = null);
}

public sealed partial class ShellViewModel : ObservableObject, IDialogService, INavigationService
{
    public const double CollapseBelowWidth = 1280;

    private readonly Func<PageId, PageViewModel> _createPage;
    private readonly ISettingsStore _settings;
    private readonly Dictionary<PageId, PageViewModel> _pages = [];
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private bool _userCollapsed;
    private double _width = 1440;
    private int _toastVersion;

    public ShellViewModel(Func<PageId, PageViewModel> createPage, ISettingsStore settings)
    {
        _createPage = createPage;
        _settings = settings;
        Loc.Current.LanguageChanged += () => OnPropertyChanged(string.Empty);
    }

    public ObservableCollection<NavItem> Items { get; } =
    [
        new(PageId.Overview, "overview", "Icon.gauge", "Ctrl+1"),
        new(PageId.Live, "live", "Icon.activity", "Ctrl+2"),
        new(PageId.Spectrum, "spectrum", "Icon.audio-lines", "Ctrl+3"),
        new(PageId.Diagnostics, "diagnostics", "Icon.stethoscope", "Ctrl+4"),
        new(PageId.Files, "files", "Icon.folder-open", "Ctrl+O"),
        new(PageId.Compare, "compare", "Icon.git-compare", "Ctrl+5"),
        new(PageId.Map, "map", "Icon.map", "Ctrl+6"),
        new(PageId.History, "history", "Icon.history", "Ctrl+7"),
        new(PageId.Devices, "devices", "Icon.monitor-smartphone", "Ctrl+8"),
        new(PageId.Verification, "verification", "Icon.clipboard-check", "Ctrl+0"),
    ];

    public NavItem SettingsItem { get; } = new(PageId.Settings, "settings", "Icon.settings", "Ctrl+9");

    public PageId Current { get; private set; } = (PageId)(-1);

    [ObservableProperty] public partial PageViewModel? Page { get; private set; }
    [ObservableProperty] public partial DialogViewModel? Dialog { get; private set; }
    [ObservableProperty] public partial string? ToastMessage { get; private set; }
    [ObservableProperty] public partial StatusKind ToastKind { get; private set; }
    [ObservableProperty] public partial bool IsShortcutHelpOpen { get; set; }

    public string PageTitle => Find(Current)?.Title ?? "";
    public bool IsCollapsed => _userCollapsed || _width < CollapseBelowWidth;
    public bool IsExpanded => !IsCollapsed;
    /// <summary>A narrow window has no room for the names of the pages, so there is nothing to choose.</summary>
    public bool CanToggleRail => _width >= CollapseBelowWidth;
    public double RailWidth => IsCollapsed ? 56 : 208;

    public event Action<PageId>? Navigated;

    public void SetWidth(double width)
    {
        _width = width;
        RaiseRail();
    }

    [RelayCommand]
    private void ToggleRail()
    {
        _userCollapsed = !_userCollapsed;
        RaiseRail();
    }

    [RelayCommand] private void Open(NavItem item) => Navigate(item.Page);
    [RelayCommand] private void ToggleShortcutHelp() => IsShortcutHelpOpen = !IsShortcutHelpOpen;

    public void Navigate(PageId page, object? parameter = null)
    {
        if (page == Current)
        {
            if (parameter is not null) Page?.Activate(parameter);
            return;
        }
        Page?.Deactivate();
        if (!_pages.TryGetValue(page, out var vm)) _pages[page] = vm = _createPage(page);
        if (Find(Current) is { } old) old.IsSelected = false;
        Current = page;
        if (Find(page) is { } now) now.IsSelected = true;
        Page = vm;
        OnPropertyChanged(nameof(PageTitle));
        vm.Activate(parameter);
        _settings.Current.LastPage = page.ToString();
        Navigated?.Invoke(page);
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false) =>
        ShowAsync(new DialogViewModel(title, message, confirmText, Loc.T("common.cancel"), danger));

    public Task ShowErrorAsync(string title, string message, string? details = null) =>
        ShowAsync(new DialogViewModel(title, message, Loc.T("common.close"), null, false) { Details = details });

    public async void Toast(string message, StatusKind kind = StatusKind.Neutral, string? actionText = null, Action? action = null)
    {
        var version = ++_toastVersion;
        ToastKind = kind;
        ToastMessage = message;
        (ToastActionText, _toastAction) = (action is null ? null : actionText, action);
        await Task.Delay(action is null ? 4000 : 10000);
        if (version == _toastVersion) HideToast();
    }

    internal void HideToast()
    {
        _toastVersion++;
        (ToastMessage, ToastActionText, _toastAction) = (null, null, null);
    }

    private Action? _toastAction;
    [ObservableProperty] public partial string? ToastActionText { get; private set; }

    [RelayCommand]
    private void RunToastAction()
    {
        var action = _toastAction;
        HideToast();
        action?.Invoke();
    }

    private async Task<bool> ShowAsync(DialogViewModel dialog)
    {
        await _dialogGate.WaitAsync();
        try
        {
            Dialog = dialog;
            return await dialog.Result;
        }
        finally
        {
            Dialog = null;
            _dialogGate.Release();
        }
    }

    private NavItem? Find(PageId page) => page == PageId.Settings ? SettingsItem : Items.FirstOrDefault(i => i.Page == page);

    private void RaiseRail()
    {
        OnPropertyChanged(nameof(IsCollapsed));
        OnPropertyChanged(nameof(IsExpanded));
        OnPropertyChanged(nameof(CanToggleRail));
        OnPropertyChanged(nameof(RailWidth));
    }
}
