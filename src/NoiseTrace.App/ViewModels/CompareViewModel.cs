using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Views;
using NoiseTrace.Core;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.App.ViewModels;

/// <summary>Compares two recordings: overall level, level per band, and tones.</summary>
public sealed partial class CompareViewModel : PageViewModel, IChartOrigin
{
    private readonly ISessionStore _store;
    private readonly ILogger _log;
    private SessionComparison? _comparison;
    private bool _showDifference;
    private int _version;

    public CompareViewModel(ISessionStore store, ILogger<CompareViewModel> log)
    {
        _store = store;
        _log = log;
        store.LibraryChanged += () => Dispatcher.UIThread.Post(() => { if (IsActive) _ = RefreshAsync(); });
    }

    public ChoiceList Sessions { get; } = [];
    [ObservableProperty] public partial Choice? SelectedA { get; set; }
    [ObservableProperty] public partial Choice? SelectedB { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; private set; }
    public bool HasTooFew => Sessions.Count < 2;
    public bool HasEnough => !HasTooFew;
    public bool HasResult => Result is not null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResult))] public partial ComparisonResult? Result { get; private set; }
    [ObservableProperty] public partial bool? ShowsSimulatedData { get; private set; }

    /// <summary>Why there is no result although two recordings are chosen.</summary>
    [ObservableProperty] public partial string? Problem { get; private set; }
    private string? _problemKey;
    private void SetProblem(string? key) => Problem = (_problemKey = key) is null ? null : Loc.T(key!);

    [RelayCommand]
    private void Swap() => (SelectedA, SelectedB) = (SelectedB, SelectedA);

    protected override void OnActivated(object? parameter) => _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        var all = await Task.Run(_store.List);
        Sessions.Update([.. all.Where(m => m.State != SessionState.Recording).Select(m => new SessionItem(m)).Select(i => new Choice(i.Id, () => i.IsSimulated ? $"{i.Name}  ·  {i.Detail}  ·  {Loc.T("session.simulated")}" : $"{i.Name}  ·  {i.Detail}"))]);
        if (SelectedA is null || !Sessions.Contains(SelectedA)) SelectedA = Sessions.Count > 1 ? Sessions[1] : null;
        if (SelectedB is null || !Sessions.Contains(SelectedB)) SelectedB = Sessions.FirstOrDefault(s => s != SelectedA);
        if (Result is { } shown && (shown.NameA, shown.NameB) != (SelectedA?.Text, SelectedB?.Text)) ShowResult(); // renamed meanwhile
        OnPropertyChanged(nameof(HasTooFew));
        OnPropertyChanged(nameof(HasEnough));
    }

    partial void OnSelectedAChanged(Choice? value) => _ = CompareAsync();
    partial void OnSelectedBChanged(Choice? value) => _ = CompareAsync();

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        SetProblem(_problemKey);
        ShowResult();
    }

    private void ShowResult()
    {
        if (Result is { } old) _showDifference = old.ShowDifference;
        Result = _comparison is { } c ? new ComparisonResult(c, SelectedA?.Text ?? "", SelectedB?.Text ?? "", ofParts: false) { ShowDifference = _showDifference } : null;
    }

    private async Task CompareAsync()
    {
        var version = ++_version;
        _comparison = null;
        ShowResult();
        SetProblem(null);
        ShowsSimulatedData = null;
        if (SelectedA?.Value is not Guid a || SelectedB?.Value is not Guid b) return;
        if (a == b)
        {
            IsBusy = false;
            SetProblem("compare.same");
            return;
        }
        IsBusy = true;
        try
        {
            var (result, simulated) = await Task.Run(() =>
            {
                var (first, second) = (_store.Load(a), _store.Load(b));
                return (SessionComparer.Compare(first, second), first.Manifest.Origin == DataOrigin.Simulated || second.Manifest.Origin == DataOrigin.Simulated);
            });
            if (version != _version) return;
            (_comparison, ShowsSimulatedData) = (result, simulated);
            ShowResult();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException or UnauthorizedAccessException)
        {
            _log.LogWarning(e, "Recordings could not be compared");
            if (version == _version) SetProblem("compare.failed");
        }
        finally
        {
            if (version == _version) IsBusy = false;
        }
    }
}
