using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Charts;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.App.ViewModels;

/// <summary>A frequency that stands out in a recording.</summary>
public sealed record StandoutRow(double Hz, string Frequency, string Level, string Prominence, int Strength, string StrengthText, string When, IReadOnlyList<int> TrackIds);

/// <summary>The spectrum of a recording, or of its selected part, and the tones in it.</summary>
public sealed partial class FrequenciesViewModel : ObservableObject
{
    private const int MaxRows = 15;
    private readonly SessionViewModel _session;
    private readonly SpectrumStore _spectrum = new(1);
    private readonly Action<StandoutRow> _show;
    private bool _queued;

    public FrequenciesViewModel(SessionViewModel session, Action<StandoutRow> show)
    {
        _session = session;
        _show = show;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SessionViewModel.Selection) or nameof(SessionViewModel.Analysis)) Queue();
        };
        Refresh();
    }

    public ISpectrumSource Spectrum => _spectrum;
    public FrequencyScale FrequencyScale => _session.FrequencyScale;
    public double NyquistHz => _session.NyquistHz;
    public string Scope => _session.Selection is { Duration: > 0 } s ? Loc.T("frequencies.scope.part", TimeText.Format(s.Start), TimeText.Format(s.End)) : Loc.T("frequencies.scope.all");
    public bool HasSelection => _session.Selection is { Duration: > 0 };
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRows))] public partial IReadOnlyList<StandoutRow> Rows { get; private set; } = [];
    public bool HasRows => Rows.Count > 0;
    public bool IsAnalysed => _session.Analysis is not null;
    public bool HasNoTones => IsAnalysed && !HasRows;

    [RelayCommand] private void Show(StandoutRow row) => _show(row);
    [RelayCommand] private void ShowAll() => _session.Selection = null;

    /// <summary>Dragging a selection changes it many times per second; the figures follow when the user interface has time.</summary>
    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _queued = false;
            Refresh();
        }, DispatcherPriority.Background);
    }

    public void Refresh()
    {
        var range = _session.Selection is { Duration: > 0 } s ? s : _session.FullRange;
        if (_session.Spectrogram is { Columns: > 0 } spectrogram) _spectrum.Publish(Average(spectrogram, range), LineHz(spectrogram), 0);
        Rows = Standouts(_session.Analysis?.ToneTracks ?? [], range, _session.FullRange.Duration);
        OnPropertyChanged(string.Empty);
    }

    private const int Lines = 8192;
    private static double LineHz(SpectrogramSeries s) => s.MaxHz / (Lines - 1);

    /// <summary>
    /// Mean power per frequency within a time range. The recording keeps logarithmic rows about 3 % apart; the chart wants
    /// evenly spaced lines, so the levels are interpolated between the rows.
    /// </summary>
    internal static float[] Average(SpectrogramSeries s, TimeRange range)
    {
        var toPower = new double[256];
        for (var i = 0; i < 256; i++) toPower[i] = Math.Pow(10, s.ByteToDb((byte)i) / 10);
        var sums = new double[s.Bins];
        var columns = 0;
        for (var c = 0; c < s.Columns; c++)
        {
            if (!range.Contains(s.Time[c])) continue;
            columns++;
            var column = s.Data.AsSpan(c * s.Bins, s.Bins);
            for (var r = 0; r < column.Length; r++) sums[r] += toPower[column[r]];
        }
        var rows = Array.ConvertAll(sums, p => columns == 0 ? s.FloorDb : (float)(10 * Math.Log10(p / columns)));
        var lines = new float[Lines];
        for (var i = 0; i < Lines; i++)
        {
            var row = Math.Clamp(i == 0 ? 0 : s.HzToRow(i * LineHz(s)), 0, s.Bins - 1);
            var below = Math.Min((int)row, s.Bins - 2);
            lines[i] = (float)(rows[below] + (rows[below + 1] - rows[below]) * (row - below));
        }
        return lines;
    }

    /// <summary>Tones by how clearly they stand out. A tone that pauses consists of several tracks and is one row.</summary>
    internal static IReadOnlyList<StandoutRow> Standouts(IReadOnlyList<ToneTrack> tracks, TimeRange range, double total)
    {
        var groups = new List<List<ToneTrack>>();
        var heard = tracks.Where(t => t.StartTime < range.End && t.EndTime > range.Start).ToList();
        // Codecs leave traces far below anything a microphone can pick up.
        var faintest = heard.Count == 0 ? 0 : heard.Max(t => t.MedianLevelDb) - 70;
        foreach (var track in heard.Where(t => t.MedianLevelDb >= faintest).OrderByDescending(Heard))
        {
            var home = groups.Find(g => Math.Abs(g[0].MedianHz / track.MedianHz - 1) < 0.02);
            if (home is null) groups.Add([track]);
            else home.Add(track);
        }
        return
        [
            .. groups.Select(g => (Tracks: g, Seconds: Together(g), Prominence: g.Max(t => t.MedianProminenceDb)))
                .Where(g => g.Seconds >= Math.Min(1, 0.2 * range.Duration))
                .OrderByDescending(g => g.Prominence * Math.Sqrt(Math.Min(1, g.Seconds / range.Duration) + 0.05)).Take(MaxRows).Select(g => Row(g.Tracks, g.Seconds, g.Prominence)),
        ];

        double Heard(ToneTrack t) => Math.Max(0, Math.Min(t.EndTime, range.End) - Math.Max(t.StartTime, range.Start)) * t.Coverage;

        // Tracks can run beside each other, for example along the edge of a wavering tone. That time counts once.
        double Together(List<ToneTrack> g)
        {
            double seconds = 0, end = range.Start;
            foreach (var t in g.OrderBy(t => t.StartTime))
            {
                var added = Math.Min(t.EndTime, range.End) - Math.Max(t.StartTime, end);
                if (added <= 0) continue;
                seconds += added * t.Coverage;
                end = t.EndTime;
            }
            return seconds;
        }

        StandoutRow Row(List<ToneTrack> g, double seconds, float prominence)
        {
            var c = CultureInfo.CurrentCulture;
            // Boundaries of ECMA-418-1: above 1 kHz a tone is prominent from 8 dB on, below it takes more.
            var clear = g[0].MedianHz >= 1000 ? 8 : 8 + 8.33 * Math.Log10(1000 / Math.Max(90, g[0].MedianHz));
            var strength = prominence >= clear ? 3 : prominence >= clear / 2 ? 2 : 1;
            var share = seconds / range.Duration;
            var when = share >= 0.9 ? Loc.T("frequencies.always") : Loc.T("frequencies.part", (100 * share).ToString(share < 0.1 ? "0.#" : "0", c),
                TimeText.Format(Math.Max(range.Start, g.Min(t => t.StartTime)), tenths: total < 60), TimeText.Format(Math.Min(range.End, g.Max(t => t.EndTime)), tenths: total < 60));
            return new StandoutRow(g[0].MedianHz, FrequencyBand.FormatHz(g[0].MedianHz), $"{g.Max(t => t.MedianLevelDb).ToString("0.0", c)} dBFS", $"{prominence.ToString("0", c)} dB", strength,
                Loc.T($"frequencies.strength.{strength}"), when, [.. g.Select(t => t.Id)]);
        }
    }
}

/// <summary>Times within a recording as people write them: "1:15", "0:07.5".</summary>
public static class TimeText
{
    public static string Format(double seconds, bool tenths = false)
    {
        var steps = (long)Math.Round(Math.Max(0, seconds) * 10);
        if (!tenths && steps % 10 != 0) steps = (long)Math.Round(steps / 10.0) * 10;
        var (whole, tenth) = (steps / 10, steps % 10);
        var text = whole >= 3600 ? $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}" : $"{whole / 60}:{whole % 60:00}";
        return tenth == 0 ? text : $"{text}.{tenth}";
    }

    /// <summary>Accepts "75", "75.5", "1:15" and "0:01:15"; the decimal sign may be a comma.</summary>
    public static bool TryParse(string? text, out double seconds)
    {
        seconds = 0;
        var parts = (text ?? "").Trim().Replace(',', '.').Replace('：', ':').Split(':');
        if (parts.Length > 3) return false;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var value)) return false;
            seconds = seconds * 60 + value;
        }
        return true;
    }
}
