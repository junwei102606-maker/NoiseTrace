using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Charts;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.App.ViewModels;

/// <summary>
/// Compares two parts of one recording. The parts are dragged out on the level curve or typed in; the result is stored with
/// the analysis and appears in exported reports.
/// </summary>
public sealed partial class PartsViewModel : ObservableObject
{
    private readonly SessionViewModel _session;
    private readonly AnalysisService _analysis;
    private readonly IDialogService _dialogs;
    private TimeRange? _a;
    private TimeRange? _b;
    private SessionComparison? _comparison;
    private int _version;
    private bool _isStored;
    private readonly SemaphoreSlim _saving = new(1, 1);

    public PartsViewModel(SessionViewModel session, AnalysisService analysis, IDialogService dialogs)
    {
        _session = session;
        _analysis = analysis;
        _dialogs = dialogs;
        // A comparison made earlier comes back with the recording.
        if (session.Analysis?.Comparisons.Select(IntervalComparer.Ranges).FirstOrDefault(r => r is not null) is { } stored)
        {
            (_a, _b) = (new TimeRange(stored.A.Start, stored.A.End), new TimeRange(stored.B.Start, stored.B.End));
            _isStored = true;
            WriteTexts();
            _ = CompareAsync(keep: false);
        }
    }

    public SessionViewModel Session => _session;
    /// <summary>Only the level curve: it shows best where the sound changes.</summary>
    public IReadOnlyList<TimelineTrack> Tracks => [.. _session.Tracks.Take(1)];
    public IReadOnlyList<ChartSegment> Segments =>
    [
        .. new[] { (Range: _a, Key: "intervals.a", Group: 0), (Range: _b, Key: "intervals.b", Group: 1) }.Where(p => p.Range is not null).Select(p => new ChartSegment(p.Range!.Value.Start, p.Range.Value.End, Loc.T(p.Key), p.Group)),
    ];

    /// <summary>Which part the next drag on the chart sets.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAActive))] public partial bool IsBActive { get; set; }
    public bool IsAActive { get => !IsBActive; set => IsBActive = !value; }

    [ObservableProperty] public partial string StartA { get; set; } = "";
    [ObservableProperty] public partial string EndA { get; set; } = "";
    [ObservableProperty] public partial string StartB { get; set; } = "";
    [ObservableProperty] public partial string EndB { get; set; } = "";
    /// <summary>What is wrong with the entered times.</summary>
    [ObservableProperty] public partial string? Problem { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResult), nameof(HasNoResult))] public partial ComparisonResult? Result { get; private set; }
    public bool HasResult => Result is not null;
    public bool HasNoResult => Result is null;

    /// <summary>Takes a stretch dragged out on the chart.</summary>
    public void Drag(TimeRange range)
    {
        range = new TimeRange(Math.Round(range.Start, 1), Math.Round(range.End, 1)); // what the fields can show
        if (IsBActive) _b = range;
        else _a = range;
        // The second drag sets the other part, which is what comes next.
        IsBActive = !IsBActive && _b is null;
        WriteTexts();
        _ = CompareAsync();
    }

    /// <summary>Reads the four time fields after one of them was edited.</summary>
    [RelayCommand]
    private void Apply()
    {
        var (a, b) = (Read(StartA, EndA), Read(StartB, EndB));
        static bool Same(TimeRange? x, TimeRange? y) => x is { } p && y is { } q ? Math.Abs(p.Start - q.Start) + Math.Abs(p.End - q.End) < 0.01 : x is null && y is null;
        if (Same(a, _a) && Same(b, _b))
        {
            Problem = FindProblem();
            return;
        }
        (_a, _b) = (a, b);
        _ = CompareAsync();
    }

    private bool HasPart() => _a is not null || _b is not null || StartA.Length + EndA.Length + StartB.Length + EndB.Length > 0;
    partial void OnStartAChanged(string value) => RefreshButtons();
    partial void OnEndAChanged(string value) => RefreshButtons();
    partial void OnStartBChanged(string value) => RefreshButtons();
    partial void OnEndBChanged(string value) => RefreshButtons();
    private void RefreshButtons()
    {
        SwapCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(HasPart))]
    private void Swap()
    {
        (_a, _b) = (_b, _a);
        WriteTexts();
        _ = CompareAsync();
    }

    [RelayCommand(CanExecute = nameof(HasPart))]
    private void Clear()
    {
        (_a, _b, IsBActive) = (null, null, false);
        WriteTexts();
        _ = CompareAsync();
    }

    public void RefreshTexts()
    {
        ShowResult();
        OnPropertyChanged(string.Empty);
    }

    private static TimeRange? Read(string start, string end) => TimeText.TryParse(start, out var s) && TimeText.TryParse(end, out var e) ? new TimeRange(s, e) : null;

    private void WriteTexts()
    {
        static string Text(double? t) => t is { } seconds ? TimeText.Format(seconds, tenths: true) : "";
        (StartA, EndA, StartB, EndB) = (Text(_a?.Start), Text(_a?.End), Text(_b?.Start), Text(_b?.End));
    }

    private string? FindProblem()
    {
        var texts = new[] { StartA, EndA, StartB, EndB };
        if (texts.Any(t => t.Length > 0 && !TimeText.TryParse(t, out _))) return Loc.T("intervals.problem.format");
        foreach (var range in new[] { _a, _b })
        {
            if (range is not { } r) continue;
            if (r.End - r.Start < IntervalComparer.ShortestSeconds) return Loc.T("intervals.problem.short");
            if (r.End > _session.FullRange.End + 0.1) return Loc.T("intervals.problem.outside", TimeText.Format(_session.FullRange.End, tenths: true));
        }
        return _a is { } a && _b is { } b && a.Start < b.End && b.Start < a.End ? Loc.T("intervals.problem.overlap") : null;
    }

    private async Task CompareAsync(bool keep = true)
    {
        var version = ++_version;
        OnPropertyChanged(nameof(Segments));
        Problem = FindProblem();
        _comparison = null;
        if (Problem is not null || _a is not { } a || _b is not { } b)
        {
            ShowResult();
            if (_isStored) await KeepAsync(null, version);
            return;
        }
        try
        {
            var result = await Task.Run(() => IntervalComparer.Compare(_session.Data, (a.Start, a.End), (b.Start, b.End),
                new LocalizedText("interval.a", TimeText.Format(a.Start, true), TimeText.Format(a.End, true)), new LocalizedText("interval.b", TimeText.Format(b.Start, true), TimeText.Format(b.End, true))));
            if (version != _version) return;
            _comparison = result;
            ShowResult();
            if (keep) await KeepAsync(result.Comparison, version);
        }
        catch (InvalidDataException)
        {
            if (version != _version) return;
            Problem = Loc.T("intervals.problem.noSound");
            ShowResult();
        }
    }

    /// <summary>Stores the comparison with the analysis of the recording, so that reports contain it.</summary>
    private async Task KeepAsync(Core.Analysis.ConditionComparison? comparison, int version)
    {
        await _saving.WaitAsync();
        try
        {
            if (version != _version) return; // a newer comparison is on its way
            _isStored = comparison is not null;
            var report = await _analysis.KeepPartsAsync(_session.Manifest.Id, _session.Analysis, comparison);
            if (version == _version) _session.Analysis = report;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException)
        {
            await _dialogs.ShowErrorAsync(Loc.T("intervals.notKept"), Loc.T("history.exportFailed.hint"), e.Message);
        }
        finally
        {
            _saving.Release();
        }
    }

    private void ShowResult() =>
        Result = _comparison is { } c ? new ComparisonResult(c, Loc.T("intervals.a"), Loc.T("intervals.b"), ofParts: true) { ShowDifference = Result?.ShowDifference ?? false } : null;
}
