using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NoiseTrace.App.ViewModels;

namespace NoiseTrace.App.Views;

public partial class VerificationView : UserControl
{
    private VerificationViewModel? _page;

    public VerificationView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_page is not null) _page.PropertyChanged -= OnPageChanged;
            _page = DataContext as VerificationViewModel;
            if (_page is not null) _page.PropertyChanged += OnPageChanged;
        };
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VerificationViewModel.Stage)) Dispatcher.UIThread.Post(EnterStage, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Every step begins at its top; only the start page stays where the user has left it. The button that led here is gone, and without a
    /// new place for the keyboard the Tab key would begin again at the navigation.
    /// </summary>
    private void EnterStage()
    {
        if (_page is null || !IsEffectivelyVisible) return;
        if (!_page.IsHome && Stages.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.IsEffectivelyVisible && s.TemplatedParent is null) is { } scroll) scroll.Offset = default;
        var focus = TopLevel.GetTopLevel(this)?.FocusManager;
        if (focus?.GetFocusedElement() is InputElement { IsEffectivelyVisible: true } focused && focused is not TopLevel) return;
        this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true, Focusable: true } && b.TemplatedParent is null)?.Focus();
    }
}

public partial class VerificationHomeView : UserControl
{
    public VerificationHomeView() => InitializeComponent();
}

public partial class VerificationOptionsView : UserControl
{
    public VerificationOptionsView()
    {
        InitializeComponent();
        // An emptied field would stay blank while the run uses the last valid number.
        RoundsBox.LostFocus += (_, _) => { if (RoundsBox.Value is null && DataContext is VerificationViewModel vm) RoundsBox.Value = vm.Rounds; };
    }
}

public partial class VerificationRunView : UserControl
{
    public VerificationRunView() => InitializeComponent();
}

public partial class VerificationDiagnosisView : UserControl
{
    public VerificationDiagnosisView() => InitializeComponent();
}

public partial class VerificationFeedbackView : UserControl
{
    public VerificationFeedbackView() => InitializeComponent();
}

public partial class VerificationResultView : UserControl
{
    public VerificationResultView()
    {
        InitializeComponent();
        NotesBox.LostFocus += (_, _) => (DataContext as VerificationResultViewModel)?.CommitNotes();
        // The view is used again for the next result, which is as folded as the first one was.
        DataContextChanged += (_, _) => { foreach (var expander in this.GetLogicalDescendants().OfType<Expander>()) expander.IsExpanded = false; };
    }
}

public partial class VerificationExportView : UserControl
{
    public VerificationExportView() => InitializeComponent();
}
