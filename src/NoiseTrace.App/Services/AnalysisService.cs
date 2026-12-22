using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.App.Services;

/// <summary>Analyses stored sessions on a background thread and keeps the result with the session.</summary>
public sealed class AnalysisService(ISessionStore store, ISessionAnalyzer analyzer, ISettingsStore settings)
{
    /// <summary>Options taken from what the user entered in the settings.</summary>
    public AnalysisOptions DefaultOptions => new()
    {
        FanBladeCounts = new Dictionary<string, int>(settings.Current.FanBladeCounts),
        DefaultFanBladeCount = settings.Current.DefaultFanBladeCount,
        MainsFrequencyHz = settings.Current.MainsFrequencyHz,
        BandLowHz = settings.Current.DetectionBandLowHz,
        BandHighHz = settings.Current.DetectionBandHighHz,
    };

    public Task<AnalysisReport> AnalyseAsync(Guid sessionId, AnalysisOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= DefaultOptions;
        return Task.Run(() =>
        {
            var session = store.Load(sessionId);
            var report = analyzer.Analyze(session, options, cancellationToken);
            // Parts the user has compared by hand stay with the report.
            report = WithParts(report, (session.Analysis?.Comparisons ?? []).FirstOrDefault(IsParts));
            store.SaveAnalysis(sessionId, report);
            return report;
        }, cancellationToken);
    }

    /// <summary>Makes a comparison of two parts belong to the report of a recording, in place of an earlier one; null removes it. Analyses the recording first if necessary.</summary>
    public async Task<AnalysisReport> KeepPartsAsync(Guid sessionId, AnalysisReport? report, ConditionComparison? comparison)
    {
        report = WithParts(report ?? await AnalyseAsync(sessionId), comparison);
        await Task.Run(() => store.SaveAnalysis(sessionId, report));
        return report;
    }

    public static bool IsParts(ConditionComparison comparison) => IntervalComparer.Ranges(comparison) is not null;

    private static AnalysisReport WithParts(AnalysisReport report, ConditionComparison? comparison) =>
        report with { Comparisons = [.. report.Comparisons.Where(c => !IsParts(c)), .. comparison is null ? [] : (ConditionComparison[])[comparison]] };
}
