# NoiseTrace.Analysis

Session-level analysis. This file describes the **detection layer** (`Detection\`, helpers in `Common\`): it turns recorded
series into structured numbers and contains no user-facing text. Findings, associations and wording live in `Diagnosis\`.

References `NoiseTrace.Core`, `NoiseTrace.Dsp` (FFT, critical bands) and, for the diagnosis layer, `NoiseTrace.Statistics`.

## Use

```csharp
DetectionResult r = SoundDetector.Detect(session, DetectionOptions.From(analysisOptions), cancellationToken);
// or: SoundDetector.Detect(features, envelope, telemetry, options, spectrogram, ct) - every series may be null

foreach (ToneTrack tone in r.ToneTracks)                       // by start time, HarmonicGroup / HarmonicNumber filled in
{
    ToneTrackDetail d = r.DetailOf(tone.Id)!;                  // Stability, Persistence, FrequencyLocked, Prominent, full trajectory
    OrderRelation? fan = r.Orders.BestFor(tone.Id);            // null = no fan fits
    if (fan is { Outcome: RelationOutcome.Confirmed }) { }     // fan.SensorId, fan.NearestOrder, fan.Kind, fan.RSquared
}
```

| `DetectionResult` | From | Content |
|---|---|---|
| `ToneTracks`, `ToneDetails` | `ToneTracker` | same order in both lists |
| `HarmonicFamilies` | `HarmonicGrouper` | fundamental (may be missing), members, pattern, score |
| `Mains` | `MainsAnalyzer` | 50 / 60 Hz grid, lines, `EvenMultiplesOnly`, `Ambiguous` |
| `Orders` | `OrderAnalyzer` | `Fans` (blade count, fan law), `Relations` (every tone x every speed sensor) |
| `BroadbandChanges` | `BroadbandChangeDetector` | time, before / after band profile, gradual or not |
| `Bursts` | `BurstDetector` | events with height, duration, kurtosis, flux; `Periodic` or isolated |
| `Repetitions` | `RepetitionDetector` | `PeriodicImpulses`, `Modulations`, `FrameRates` |
| `Quality` | `RecordingQualityAnalyzer` | issues with number, limit and severity |

Every detector can be called on its own. Thresholds are in one options record per detector, each documented with its origin
(research section or "tuned on synthetic data"); limits in hertz scale with `AnalysisConfig`.

**Live tones:** `var t = new ToneTracker(config); t.Push(frame);` for every feature frame, then read `t.Active` (immutable
snapshot, strongest first). Call `Reset()` when the input changes. Strong tones appear after 8 frames (0.7 s), weak ones after 20.

## Threading

The detectors are static, stateless and thread-safe; run them on a background thread. They check the cancellation token.
`ToneTracker`: `Push` and `Reset` from one thread, `Active` from any. Memory of a live tracker is bounded.

## Reading the results

**Tones.** `Stability`: `Locked` (within 0.05 % or 0.05 bin), `Stable`, `Drifting` (smooth movement), `Jittery` (irregular, or the
level varies by more than 6 dB). A whine that follows the load is therefore `Jittery` with `FrequencyLocked = true`. A tone that
comes and goes at the same frequency is *one* track with low `Coverage`; `Times` / `Hz` contain NaN where it paused, so plots break.
Tracks include tones too weak to hear: show users only those with `MedianProminenceDb` of at least about -4 dB.

**Relations to fans** (`RelationOutcome`):

| Outcome | Meaning |
|---|---|
| `Confirmed` | frequency stayed proportional to the speed while it changed by 5 % or more; R² >= 0.9, whole-number order |
| `FollowsSpeed` | proportional, but no whole-number order: another fan in step, or a bearing |
| `ConsistentUnconfirmed` | numbers fit at constant speed. Show `CoincidenceProbability` (about 16 % with unknown blade count) |
| `NotRelated` | speed changed and the tone did not follow, the tone moved alone, or it sounded with the fan at rest |
| `Inconclusive`, `NotAssessable` | neither; `Limitation` says why |

`AlsoConfirmedFor` names fans that ran in step: the tone cannot be attributed to one of them. `PooledAcrossTracks` marks
confirmation from several constant speeds. `BladeCount` is null when the orders leave it open (`BladeCountCandidates`). Orders 4, 8
and 12 are treated as motor noise. A `FrequencyLocked` tone with only a `ConsistentUnconfirmed` relation is unlikely to be a fan.

**Fan law.** Background noise flattens the measured slope, so `FollowsFanLaw` uses the model "background + 50 log10(speed)".

**Repetitions.** `Strength` is the share of the envelope's variation that repeats; `ModulationDepth` 1 = fully modulated sine.
- The envelope has 250 values per second. Rates above 125 Hz fold: 144 Hz is reported as 106 Hz. See `AliasRatesHz`. Matching against
  the frame rate takes this into account. Near 250 Hz nothing can be seen.
- `FrameRates` is the better test for coil whine when the frame rate varies. `Inconclusive` often means "only part of the time".
- `ExplainedByTrackIds` not empty: the modulation is the beat or wave form of those tones, not a separate phenomenon.
- `StartTime` / `EndTime` are accurate to about the window length (8 s; 32 s below 1.8 Hz).
- The mains never counts as `Confirmed`, because it cannot be varied.

**Quality.** Without `GainStepsExamined` the absence of a gain-control issue means "not assessable". The live `InputHealthMonitor`
(NoiseTrace.Dsp) sees the audio and recognises more, for example noise suppression, which is not checked here.

## Measured on synthetic signals (48 kHz, development PC)

- False alarms: none of any kind in 90 minutes of white, pink and 1/f² noise (9 recordings); no track in 60 minutes of random peaks at
  one per frame, 250 times the rate the extractor produces in noise.
- Fan ramp 800 to 1600 RPM with 1 % tachometer noise and 1 s delay: orders 1, 9, 18, 27 recognised, 9 blades, fixed decoy tone rejected.
- Run time for a 10 minute session: 0.65 s (noise) to 2.6 s (117 tone tracks, four fans, frame rate).

## Limitations

- All thresholds were tuned on synthetic signals. None has been checked on recordings of real machines.
- A tone that changes faster than the extractor can follow disappears during the change. A fan that jumps between speeds gives
  several tracks (which the order analysis judges together).
- Tones closer than about 12 Hz are one tone. Crossing tones are separated by their slopes before and after; with several tones
  crossing at once the identities may be mixed up.
- One loud knock can hide weak tones for up to 1.4 s. A tone must last about 1 s (strong) or 2 s (weak) to be found.
- Ticks are found as a train only while the rate changes by less than about 5 % per window; during faster changes they are still
  recognised as `Periodic` bursts.
- Sidebands around a modulated tone (6700, 6800, 6900 Hz) are three separate tracks; the modulation itself is in `Repetitions`.
- A few seconds of dense clicks, such as disk seeks, count as broadband changes.
