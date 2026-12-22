# NoiseTrace.Dsp

Frame-level signal processing: turns blocks of mono audio into spectra, levels, recorded features and input checks.
References only `NoiseTrace.Core`, no packages. Pure managed code. Following tones across frames and all session-level
reasoning belong to `NoiseTrace.Analysis`.

> API changes since the first version of this file: additions only; no signature changed.

**Scales.** Spectra and tones: dBFS, a full-scale sine reads 0 dBFS with any window and FFT size. RMS and band levels:
AES17, a full-scale sine reads 0 dBFS. Peaks: |x| = 1 reads 0 dBFS. Everything is clamped at `Db.Floor` (-160). NaN means
"not measured". Nothing here is dB SPL.

**Threading.** `Process` of a class is called by one thread at a time and belongs on the analysis thread, not in the
capture callback. `Options`, `Latest`, `TryGetLatest`, `Version` and `Reset` of the live classes may be used from any
thread; `FeatureExtractor` is single-threaded throughout. Blocks may have any length. A block flagged `Discontinuity`
restarts the window; NaN or infinite samples are treated like lost samples.

## Live display

```csharp
var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions
{
    FftSize = 4096, Window = WindowKind.Hann,  // 1024..65536, power of two
    UpdatesPerSecond = 30, AveragingSeconds = 0.15, PeakHoldSeconds = 5, PeakDecayDbPerSecond = 20,
});
analyzer.Process(in block);                                   // AudioBlock, or (span, sampleRate, timestamp, flags)
analyzer.SpectrumReady += (live, peakHold) => store.Publish(live); // analysis thread; frames are reused, copy them
long version = 0; SpectrumFrame a = new(), b = new();
if (analyzer.TryGetLatest(ref version, a, b)) { }              // any thread; true = newer; reuses the arrays
```

- `Options` can be replaced while running (`analyzer.Options = analyzer.Options with { FftSize = 16384 }`); audio already
  received is reused, so the display does not go blank. `Reset()` withdraws the spectrum, `ResetPeakHold()` restarts peaks.
- `SpectrumFrame.Time` is the centre of the window on the block clock and never goes backwards. No sound is skipped at low
  update rates: several transforms are averaged per published spectrum when needed.

`LevelMeter` (`Process`, `Latest`, `Version`, `Reset`) gives a `LevelSnapshot`: `FastRmsDb` (125 ms), `SlowRmsDb` (1 s),
`PeakDb` (last 100 ms), `PeakHoldDb`, `Clipped` (last 100 ms), `ClippedSamples` (running count), `LastClipTime`,
`Presence` (`Unknown`, `Present`, `VeryLow` = below -70 dBFS for 1 s, `None` = constant samples for 1 s), `Time`. Levels are
NaN before the first block. RMS excludes DC, the sample peak includes it. Clipping is recognised by shape (flat runs at the
extreme), so a loud clean sine is not reported and a signal clipped before a gain stage is.

`LogSpectrumMapper(binCount, binHz, columns, minHz, maxHz, FrequencyScale)` maps bins to display columns: `Map(db, columns)`,
`HzAt(column + 0.5)`, `ColumnAt(hz)`. Maximum of the bins in a column, interpolation where columns are finer, NaN above the
last bin. Same log spacing as `SpectrogramSeries.RowToHz`.

## Recorded analysis: `FeatureExtractor`

```csharp
var extractor = new FeatureExtractor(AnalysisConfig.ForSampleRate(48000), sink); // sink : IFeatureSink
extractor.Process(in block);      // throws ArgumentException when the block has another sample rate

void OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb);   // frame is yours; column valid during the call
void OnEnvelope(double time, float broadband, float highBand);         // 250 per second, linear RMS, time = block centre
```

`FeatureCollector` is an in-memory sink for files and tests: `FeatureCollector.Analyse(config, samples, startTime)`, then
`Frames`, `ToFeatureSeries()`, `ToSpectrogram()`, `ToEnvelope()` (lost stretches become NaN). Results do not depend on the
block size. Definitions beyond the documentation in Core:

- `Time` is the window centre, from the block timestamps averaged over the window. `RmsDb`, `PeakDb`, `ClipFraction` and
  `Kurtosis` describe the hop-sized middle of the window, so consecutive frames cover the stream without overlap.
- A 5 Hz DC blocker precedes everything except `PeakDb` and `ClipFraction`.
- `FluxDb`: mean rise of sixth-octave levels, about 0.4 in steady noise. It is 0 for the first frame and after a
  discontinuity (no previous frame). `Flatness`: 100 Hz to 8 kHz in groups of 8 bins; white 0.9, pink 0.5, tone near 0.
- Digital silence: levels at the floor, no tones, `CentroidHz`, `Flatness`, `Kurtosis` and `FluxDb` 0.
- The first envelope block after a start or discontinuity is left out (the 2 kHz high-pass settles).
- Bands below about 100 Hz are only 2 to 8 bins wide: noise levels are right, a tone leaks into the neighbours.

**Tones.** Peaks are found on the current spectrum (strong, new or drifting tones, no delay) and on a 16-frame average
(weak steady tones; these are measured over the last 4 frames and take up to 1.4 s to appear). `LevelDb` is the power of
the tone alone, `ProminenceDb` the ECMA-418-1 tone-to-noise ratio; below 1 kHz a weaker tone within the proximity distance,
from 1 kHz on any weaker tone in the critical band, is added to the stronger one's ratio. Outside 89 Hz to 11.2 kHz the
formulas are extrapolated. `CriticalBand` exposes them, including the "prominent" criterion. Measured: ratio within 0.5 dB
on average at 0 to 12 dB; at most 0.4 % of frames with a false peak in white, pink and 1/f² noise. Lowest ratio at which a
steady tone is reported in at least 95 % of frames (white noise, 48 kHz; people hear tones from about -4 dB):

| 250 Hz | 1 kHz | 4 kHz | 12 kHz |
|---|---|---|---|
| -4 dB | -6 dB | -12 dB | -20 dB |

Limits: tones closer than about 4 bins (12 Hz) merge; a loud transient hides weak tones for up to 1.4 s; a tone that moves too
fast is smeared and not reported (measured limits: 50 Hz/s at 250 Hz, 130 at 1 kHz, 400 at 4 kHz, 1000 at 12 kHz).

## Input checks: `InputHealthMonitor`

Live: `new InputHealthMonitor(60)`, `Process`, read `Latest` (refreshed every second, covers the last 60 s). Offline: pass
`double.PositiveInfinity` and call `Evaluate()` after the last block. `report[InputHealthIssue.X]` is an `InputHealthCheck`
with `State` (`NotAssessable`, `Ok`, `Suspected`, `Detected`), `Confidence`, `Value` (unit per issue in the XML docs) and
localised `Title` / `Message` (`Strings/dsp.*.json`; register this assembly with the localizer). `report.Problems` lists
what to show; `report.EffectiveBandwidthHz` is the highest usable frequency.

- **Gain control** needs abrupt level changes followed by 0.6 s of quiet, otherwise `NotAssessable`. A uniform recovery
  after a sound ends counts 1, an overshoot 0.5; confidence = 1 - 0.5^count, scaled by the share of regulated steps.
- **Noise suppression**: share of cells switching independently of their neighbours (`Suspected` from 0.1 %, `Detected` from
  0.2 %; untouched signals stay below 0.04 %), or steady noise fading by 8 dB or more after the start (`Suspected` only).
  Smooth suppressors leave no such trace: `Ok` means "nothing found".
- **Bandwidth**: a cliff of at least 15 dB in the quietest second of every bin. A very dense harmonic comb that stops
  abruptly can look like one.
- Confidence is a rule-based rating, not a probability. All thresholds were tuned on synthetic signals only.

## Building blocks and synthesis

`Fft` (real, 16..2^20), `SpectralWindow`, `PowerSpectrum` (linear power, full-scale sine = 1), `BiquadCoefficients`,
`BiquadFilter`, `DcBlocker`, `ClipDetector`: one instance per thread, no allocation while processing.

`NoiseTrace.Dsp.Synthesis`, seeded and reproducible: `Signals` (sines, combs, white / pink / shaped noise, sweeps, AM / FM,
`GatedResonance`, `Bursts` with `PeriodicTimes` / `PoissonTimes`, `Mix`, `WithGain`), `Effects` (`HardClip`, `Compress`,
`SpectralGate`, `BrickWallLowPass`), `NoiseRandom`. Feeding them into the application requires `DataOrigin.Simulated`.

Cost on the development machine (`tools/NoiseTrace.DspBench`, Release, 48 kHz): `FeatureExtractor` 0.8 % of one core,
`SpectrumAnalyzer` 0.1 % (4096, 30/s) to 4 % (65536, 60/s), `LevelMeter` 0.1 %, `InputHealthMonitor` 0.3 %.
