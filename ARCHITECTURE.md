# NoiseTrace architecture

NoiseTrace listens to a PC through a microphone, records what the hardware is doing at the same moment, and looks
for relationships between the two. Everything runs locally.

## Layers

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ NoiseTrace.App (Avalonia, MVVM)      views, view models, theme, localisation   │
│ NoiseTrace.Charts                    custom-drawn waveform / spectrum /        │
│                                      waterfall / timeline / heat-map controls  │
├──────────────────────────────────────────────────────────────────────────────┤
│ NoiseTrace.Engine                    capture pipeline, synchronised timeline,  │
│                                      recording, playback, guided tests, map    │
│ NoiseTrace.Verification.Engine       runner and checks of the validation       │
│ NoiseTrace.Verification              centre; model, texts, .ntverify packages  │
├───────────────┬───────────────┬───────────────┬───────────────┬──────────────┤
│ Dsp           │ Analysis      │ Storage       │ Reporting     │ Probe        │
│ FFT, features │ tone tracks,  │ session       │ HTML/PDF/CSV/ │ HTTPS +      │
│ detectors,    │ associations, │ library,      │ JSON/PNG,     │ WebSocket    │
│ synthesis     │ findings      │ .ntsession    │ redaction     │ phone mic    │
│               │ Statistics    │ settings      │               │              │
├───────────────┴───────┬───────┴───────────────┴───────┬───────┴──────────────┤
│ Audio  (+ Audio.Wasapi)│ Hardware (+ Hardware.Windows) │ Simulation           │
│ sources, WAV           │ read-only telemetry providers │ Demo Mode + tests    │
├───────────────────────┴───────────────────────────────┴──────────────────────┤
│ NoiseTrace.Core        contracts, domain model, clock, localisation, settings  │
└──────────────────────────────────────────────────────────────────────────────┘
```

Rules of the dependency graph:

- `Core` depends on nothing. Every other project depends on `Core`.
- Platform code lives only in `*.Wasapi` / `*.Windows` projects behind `Core` interfaces
  (`IAudioDeviceService`, `IAudioSource`, `ITelemetryProvider`). Porting to another OS means adding siblings.
- `App` is the only composition root. `Engine` talks to audio, hardware and storage through `Core` interfaces.
- `Statistics` has no dependencies at all, so the numerical core can be tested and reused in isolation.

## One clock

All data is stamped on a single monotonic clock (`MonotonicClock.Shared`, QueryPerformanceCounter on Windows):

- Audio blocks carry the time of their first sample. WASAPI supplies the device's QPC position per packet, so audio
  time does not depend on when the capture thread happened to run. Sources that cannot do this flag the block
  `TimestampEstimated`.
- Telemetry samples are stamped when the poll completes; sensors that are known to lag (fan tachometers) are handled
  by lagged analysis rather than by pretending they are instantaneous.
- User markers are stamped when the key or button is pressed.

A recording converts clock seconds to session seconds (0 = start of the session). Wall-clock time is stored once in
the manifest and used only for display.

## Data flow while monitoring

```
IAudioSource ── AudioBlock (capture thread, copy) ──► bounded SPSC ring ──► analysis thread
                                                                           ├─ SpectrumAnalyzer  → live SpectrumFrame (display FFT, user settings)
                                                                           ├─ FeatureExtractor  → FeatureFrame + spectrogram column + envelope (fixed AnalysisConfig)
                                                                           └─ LevelMeter / quality monitor
IHardwareMonitor ── TelemetrySample (poll thread, ~1 Hz) ─────────────────► timeline buffers
                                                                           ├─ live UI snapshots (read by the UI at its own frame rate)
                                                                           └─ ISessionRecorder (when recording): features, spectrogram, envelope,
                                                                              telemetry, events, optional WAV
```

- The capture thread never blocks and never allocates per block. If the analysis thread falls behind, the ring
  overflows, the loss is counted and the next block is flagged `Discontinuity`; data is never silently stretched.
- The UI never receives pushes at audio rate. Charts pull the latest snapshot on their own render tick, so UI frame
  rate and analysis rate are independent, and low-resource mode only has to slow the render tick.
- The *recorded* analysis stream uses fixed parameters chosen from the sample rate (`AnalysisConfig.ForSampleRate`),
  independent of the FFT size or smoothing the user picks for the live display, so sessions are comparable.

## What a session contains

| Part | Rate | Purpose |
|---|---|---|
| Manifest | – | identity, source, origin (real / simulated / imported), machine summary |
| Feature frames | ~11.7 /s at 48 kHz | level, bands (third-octave), tonal peaks, flatness, flux, kurtosis (0.34 s window, 2.9 Hz bins) |
| Spectrogram | one column per feature frame | 256 log-frequency rows, 8-bit, for replay and reports |
| Envelope | 250 /s | broadband and high-band RMS for periodic tick/knock analysis |
| Telemetry | 1–4 /s | every monitored sensor, NaN where no reading |
| Events, segments | – | user markers, automatic markers, guided-test phases, map positions |
| Analysis report | – | findings, tone tracks, associations, comparisons, map result |
| Audio (WAV) | sample rate | only when the user opts in |

By calculation, a session without audio is on the order of 25 MB per hour before compression (the measured figure
belongs in TEST_REPORT.md). `.ntsession` is a zip of the session folder with a format version in the manifest.

## Analysis principles

- Explainable signal processing and statistics only; every statement in a report points at numbers in the data.
- Observations ("a steady tone at 12.4 kHz that tracks GPU power") are separated from hypotheses ("consistent with
  electronic component noise"), and hypotheses carry a qualitative support level, never a fabricated probability.
- Association tests account for autocorrelation (surrogate tests, effective sample size), for sensors that never
  varied (not assessable), for several sensors moving together (confounded) and for multiple comparisons.
- Results are stored as message keys plus arguments (`LocalizedText`) so a saved report renders in either language.

## Honesty rules enforced in code

- `DataOrigin` travels with every source, sensor, session and report. Simulated data is always labelled.
- A missing sensor reading is `NaN` plus an `UnavailableSensor` reason, never `0`.
- Levels are dBFS (relative to digital full scale). Nothing is labelled dB SPL: the microphone is not calibrated.
- Hardware access is read-only. NoiseTrace does not control fans, voltages, power limits, firmware or drivers, does
  not request elevation by itself and does not install kernel drivers.
- No network traffic except the phone probe (off until the user turns it on, LAN only, paired and encrypted). There is
  no update check, no telemetry and no crash upload.
- A session without hardware readings never names a part of the PC.
- "Something can be heard" is not "something is wrong". Every finding carries a `SoundState` (normal, sound found, worth watching, unusual, not enough
  evidence) beside its possible sources and the support for them; a report is "normal" only when everything noticeable in it is.
- How loud the PC itself is playing is a reading like any other (`SensorRole.PlaybackLevel`, the output meter of Windows). Nothing that is played is recorded.

## Validation centre

It answers another question than the diagnosis: do microphone, sensors, storage and phone work on *this* PC?

- `Verification` holds what a run is (`VerificationRun`, `CheckResult`, `Outcome`), the texts and the package format. It refers to `Core` only, so the
  developer tool that reads packages needs neither the interface nor Windows.
- A check implements `ICheck`: an id, a group, the modes it belongs to, the time it expects and `RunAsync(CheckContext)`. `VerificationRunner` runs them in order,
  one run at a time, with pause, cancel and a time limit. It borrows the microphone from the app and gives it back, and deletes its own temporary files and
  recordings, after a crash at the next start.
- A `CheckOutcome` is one of passed, attention, failed, not supported, permission denied, not connected, needs confirmation, not run. **Only what really ran and
  was right counts as passed**; the summary never adds the others to it. Results from simulated devices are marked one by one.
- `IVerificationHost` is all a check can reach of the app: devices, hardware, the user (`IUserSteps`) and a temporary folder. Tests and the demo pass their own.
- Test sounds go through `ISpeakerOutput`, at most −20 dBFS, with soft edges, only after the user agreed, and never touch the volume of the system.
- The noise test asks for the user's opinion **after** the analysis has finished. It is stored beside the result and never reaches the analysis; "confirmed by a
  repair" and "just a guess" are different answers.
- `.ntverify` is a zip with one JSON file, a note for people and, only on request, the sound; a fingerprint finds damage and repeated exports ([docs/VERIFY_FORMAT.md](docs/VERIFY_FORMAT.md)). Names, addresses, serial numbers and paths are not collected in the first place, and what goes in is shown before.

## Outside the desktop application

- `android`: the phone app in Kotlin. It shares no code with the PC side, only the protocol in `docs/PROBE_PROTOCOL.md`.
- `tools/NoiseTrace.VerifyTool`: reads many `.ntverify` packages and counts what they say. For developers.
- `evaluation`: cases with known answers, real recordings and the program that measures the diagnosis. Nothing in `src` refers to it.

## Sound and video files

`FileImport` (Engine) reads a file twice through `IMediaFileDecoder`: first to find damage and the louder channel, then to measure
it with the same `FeatureExtractor` as a live recording. The result is a normal session of the kind `ImportedAudio` without
telemetry. Decoding is done by Windows (Media Foundation); see `docs/research/media-decoding.md`.

See `docs/research/` for the research behind these choices and `docs/DESIGN.md` for the visual system.
