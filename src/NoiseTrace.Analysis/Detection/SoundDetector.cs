using NoiseTrace.Analysis.Common;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Detection;

/// <summary>What to analyse, facts supplied by the user, and the thresholds of every detector.</summary>
public sealed record DetectionOptions
{
    /// <summary>Analyse only this part of the session (session seconds). Null = everything.</summary>
    public double? StartTime { get; init; }
    public double? EndTime { get; init; }
    /// <summary>Blade count per fan sensor id, when known.</summary>
    public IReadOnlyDictionary<string, int> FanBladeCounts { get; init; } = new Dictionary<string, int>();
    /// <summary>Blade count of fans without an entry; null = unknown.</summary>
    public int? DefaultFanBladeCount { get; init; }
    /// <summary>50 or 60 when known; null = detect.</summary>
    public int? MainsFrequencyHz { get; init; }

    public ToneTrackerOptions Tones { get; init; } = new();
    public HarmonicOptions Harmonics { get; init; } = new();
    public MainsOptions Mains { get; init; } = new();
    public OrderOptions Orders { get; init; } = new();
    public BroadbandChangeOptions BroadbandChanges { get; init; } = new();
    public BurstOptions Bursts { get; init; } = new();
    public RepetitionOptions Repetitions { get; init; } = new();
    public QualityOptions Quality { get; init; } = new();

    /// <summary>Takes over the time range, blade counts and mains frequency of an analysis run.</summary>
    public static DetectionOptions From(AnalysisOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new DetectionOptions
        {
            StartTime = options.StartTime,
            EndTime = options.EndTime,
            FanBladeCounts = options.FanBladeCounts,
            DefaultFanBladeCount = options.DefaultFanBladeCount,
            MainsFrequencyHz = options.MainsFrequencyHz,
        };
    }
}

/// <summary>All structured observations of one session (or a part of it). Numbers only, no text.</summary>
public sealed record DetectionResult
{
    /// <summary>First and last feature frame analysed, session seconds; both 0 without frames.</summary>
    public double StartTime { get; init; }
    public double EndTime { get; init; }
    /// <summary>Feature frames analysed.</summary>
    public int FrameCount { get; init; }

    /// <summary>Tones by start time, with harmonic group and number filled in.</summary>
    public IReadOnlyList<ToneTrack> ToneTracks { get; init; } = [];
    /// <summary>Stability, persistence and full trajectories, in the order of <see cref="ToneTracks"/>.</summary>
    public IReadOnlyList<ToneTrackDetail> ToneDetails { get; init; } = [];
    /// <summary>Harmonic families among the tones.</summary>
    public IReadOnlyList<HarmonicFamily> HarmonicFamilies { get; init; } = [];
    /// <summary>Tones on the mains grid.</summary>
    public MainsAssessment Mains { get; init; } = MainsAssessment.None;
    /// <summary>Tones against fan and pump speeds.</summary>
    public OrderAnalysis Orders { get; init; } = OrderAnalysis.Empty;
    /// <summary>Lasting level changes.</summary>
    public IReadOnlyList<BroadbandChange> BroadbandChanges { get; init; } = [];
    /// <summary>Clicks and knocks.</summary>
    public BurstAnalysis Bursts { get; init; } = BurstAnalysis.NotAssessed;
    /// <summary>Dense clicking in which single events cannot be counted.</summary>
    public Crackle Crackle { get; init; }
    /// <summary>Periodic impulses, modulations, and the test for modulation at the frame rate.</summary>
    public RepetitionAnalysis Repetitions { get; init; } = RepetitionAnalysis.NotAssessed;
    /// <summary>Health of the recording.</summary>
    public RecordingQuality Quality { get; init; } = RecordingQuality.NoData;

    /// <summary>The details of a tone track, or null.</summary>
    public ToneTrackDetail? DetailOf(int trackId) => ToneDetails.FirstOrDefault(d => d.TrackId == trackId);
}

/// <summary>
/// Runs all session-level detectors. Stateless and thread-safe; meant for a background thread. Missing parts of a
/// session (no envelope, no telemetry, no frames) leave the corresponding results empty or marked as not assessed.
/// </summary>
public static class SoundDetector
{
    /// <summary>Analyses a loaded session.</summary>
    public static DetectionResult Detect(SessionData session, DetectionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Detect(session.Features, session.Envelope, session.Telemetry, options, session.Spectrogram, cancellationToken);
    }

    /// <summary>Analyses recorded series. All of them must use the same time axis.</summary>
    /// <param name="features">Feature frames; null when missing.</param>
    /// <param name="envelope">Level envelope; null when missing.</param>
    /// <param name="telemetry">Sensors; null when missing.</param>
    /// <param name="options">Time range, user facts and thresholds.</param>
    /// <param name="spectrogram">Only refines the bandwidth estimate.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    public static DetectionResult Detect(FeatureSeries? features, EnvelopeSeries? envelope, TelemetrySeries? telemetry,
        DetectionOptions? options = null, SpectrogramSeries? spectrogram = null, CancellationToken cancellationToken = default)
    {
        options ??= new DetectionOptions();
        if (options.StartTime is not null || options.EndTime is not null)
        {
            features = features is null ? null : SeriesSlice.Of(features, options.StartTime, options.EndTime);
            envelope = envelope is null ? null : SeriesSlice.Of(envelope, options.StartTime, options.EndTime);
            telemetry = telemetry is null ? null : SeriesSlice.Of(telemetry, options.StartTime, options.EndTime);
        }

        if (features is not { Count: > 0 }) features = null;
        var result = new DetectionResult();
        IReadOnlyDictionary<string, int> blades = options.FanBladeCounts;
        var mainsHz = options.MainsFrequencyHz;
        if (features is not null)
        {
            var binHz = features.Config.BinHz;
            var tones = ToneTracker.Track(features, options.Tones, cancellationToken: cancellationToken);
            var grouped = HarmonicGrouper.Group(tones, binHz, options.Harmonics, cancellationToken);
            tones = tones with { Tracks = grouped.Tracks };
            var mains = MainsAnalyzer.Analyze(tones, binHz, options.MainsFrequencyHz, options.Mains);
            var orders = telemetry is null
                ? OrderAnalysis.Empty
                : OrderAnalyzer.Analyze(tones, features, telemetry, options.FanBladeCounts, options.DefaultFanBladeCount, options.Orders, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            blades = orders.Fans.Where(f => f.BladeCount is not null).ToDictionary(f => f.SensorId, f => f.BladeCount!.Value);
            if (mains is { Evidence: MainsEvidence.Family, Ambiguous: false }) mainsHz ??= mains.GridHz;
            result = result with
            {
                StartTime = features.Time[0],
                EndTime = features.Time[^1],
                FrameCount = features.Count,
                ToneTracks = tones.Tracks,
                ToneDetails = tones.Details,
                HarmonicFamilies = grouped.Families,
                Mains = mains,
                Orders = orders,
                BroadbandChanges = BroadbandChangeDetector.Detect(features, tones.Tracks, options.BroadbandChanges),
                Quality = RecordingQualityAnalyzer.Analyze(features, spectrogram, telemetry, options.Quality),
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (envelope is null) return result;
        var repetitions = RepetitionDetector.Analyze(envelope, features, telemetry, blades, mainsHz, result.ToneTracks, options.Repetitions, cancellationToken);
        return result with
        {
            Repetitions = repetitions,
            Bursts = BurstDetector.Detect(envelope, features, repetitions.PeriodicImpulses, options.Bursts),
            Crackle = CrackleDetector.Detect(envelope),
        };
    }
}
