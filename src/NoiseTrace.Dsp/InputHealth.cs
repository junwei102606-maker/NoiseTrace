using NoiseTrace.Core.Localization;

namespace NoiseTrace.Dsp;

/// <summary>A property of the input that can spoil the analysis.</summary>
public enum InputHealthIssue
{
    /// <summary>The input delivers a constant value: muted, blocked or gated.</summary>
    NoSignal,
    /// <summary>The signal is so quiet that converter noise dominates.</summary>
    LevelTooLow,
    /// <summary>Samples are clipped, which adds harmonics that look like tones.</summary>
    Clipping,
    /// <summary>The signal carries a constant offset.</summary>
    DcOffset,
    /// <summary>Nothing arrives above some frequency well below Nyquist (Bluetooth, speech codec, resampled input).</summary>
    BandwidthLimited,
    /// <summary>The level is regulated: after a loud sound the gain recovers audibly.</summary>
    AutomaticGain,
    /// <summary>Noise is being removed: spectral holes or a steady noise that fades away after the start.</summary>
    NoiseSuppression,
}

/// <summary>Outcome of one check.</summary>
public enum InputHealthState
{
    /// <summary>The signal seen so far does not allow a statement. Not the same as "fine".</summary>
    NotAssessable,
    /// <summary>Checked, nothing found.</summary>
    Ok,
    /// <summary>There are signs, but other explanations are plausible.</summary>
    Suspected,
    /// <summary>The evidence is clear.</summary>
    Detected,
}

/// <summary>Result of one check with the number behind it.</summary>
/// <param name="Issue">What was checked.</param>
/// <param name="State">Outcome.</param>
/// <param name="Confidence">
/// How much the evidence supports <paramref name="State"/>, 0 to 1. A rule-based rating (documented in the README), not
/// a probability. 0 when not assessable.
/// </param>
/// <param name="Value">
/// The number behind the decision; NaN when not assessable. NoSignal: longest constant stretch in seconds.
/// LevelTooLow: median short-term RMS in dBFS. Clipping: clipped share of all samples (0 to 1). DcOffset: offset
/// relative to full scale (signed). BandwidthLimited: highest usable frequency in Hz. AutomaticGain: mean gain recovery
/// after level steps in dB. NoiseSuppression: share of time-frequency cells (0 to 1) that are switched on or off
/// independently of their neighbours, beyond what natural noise shows; the other sign of suppression is
/// <see cref="InputHealthReport.StartFadeDb"/>.
/// </param>
/// <param name="Message">One sentence for the user, resolved through the localizer.</param>
public sealed record InputHealthCheck(InputHealthIssue Issue, InputHealthState State, double Confidence, double Value,
    LocalizedText Message)
{
    /// <summary>Short name of the check for lists.</summary>
    public LocalizedText Title => new(InputHealthMonitor.Key(Issue) + ".title");

    /// <summary>Whether the user should be told.</summary>
    public bool IsProblem => State is InputHealthState.Suspected or InputHealthState.Detected;
}

/// <summary>Immutable result of an <see cref="InputHealthMonitor"/>.</summary>
public sealed record InputHealthReport
{
    /// <summary>Clock time of the newest sample; NaN before any audio.</summary>
    public double Time { get; init; } = double.NaN;
    /// <summary>Seconds of audio the report is based on.</summary>
    public double ObservedSeconds { get; init; }
    /// <summary>One entry per <see cref="InputHealthIssue"/>, in enum order.</summary>
    public required IReadOnlyList<InputHealthCheck> Checks { get; init; }
    /// <summary>Highest absolute sample in dBFS; NaN before any audio.</summary>
    public float PeakDb { get; init; } = float.NaN;
    /// <summary>Highest frequency that carries signal: the cut-off found, or Nyquist. NaN while unknown.</summary>
    public double EffectiveBandwidthHz { get; init; } = double.NaN;
    /// <summary>How far the spectrum drops at the cut-off, dB; NaN when no cut-off was found.</summary>
    public double BandwidthDropDb { get; init; } = double.NaN;
    /// <summary>Level steps that could be examined for gain regulation.</summary>
    public int LevelSteps { get; init; }
    /// <summary>Steps after which the whole spectrum drifted back together.</summary>
    public int RegulatedSteps { get; init; }
    /// <summary>How far a steady noise faded during the first seconds of the stream, dB; 0 = it did not, NaN = unknown.</summary>
    public double StartFadeDb { get; init; } = double.NaN;

    /// <summary>The check for an issue.</summary>
    public InputHealthCheck this[InputHealthIssue issue] => Checks[(int)issue];

    /// <summary>The checks the user should be told about.</summary>
    public IEnumerable<InputHealthCheck> Problems => Checks.Where(c => c.IsProblem);
}
