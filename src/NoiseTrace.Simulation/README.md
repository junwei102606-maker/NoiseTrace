# NoiseTrace.Simulation

A virtual PC that makes noise. It provides Demo Mode (sound and telemetry in real time, controllable) and rendered
recordings with a known correct answer for testing the analysis. Both use the same engine. Everything it produces carries
`DataOrigin.Simulated`; the app must show that.

## Demo Mode

```csharp
localizer.RegisterAssembly(typeof(ScenarioCatalog).Assembly);        // simulation.*.json

var pc = new SimulatedPc("gpu-coil-whine", localizer);               // one per application; owns no threads, no disposal
SimulatedHardwareMonitor monitor = pc.CreateHardwareMonitor();       // an IHardwareMonitor
await monitor.StartAsync(TimeSpan.FromSeconds(1));
await audioMonitor.StartAsync(() => pc.CreateAudioSource());         // an IAudioSource, a new one for every start

pc.SelectScenario("laptop-charger-buzz");                            // also while running; source and monitor carry on
pc.Controls = pc.Controls with { ChargerConnected = false };         // null = follow the scripted timeline again
pc.Controls = pc.Controls with { Workload = Workload.Game, FrameCap = true };
pc.Controls = pc.Controls with { Probe = new ProbePosition(0.6, 0.6) };       // acoustic map; null = on the desk
pc.Controls = pc.Controls with { Processing = MicrophoneProcessing.AutomaticGain, MicrophoneGainDb = 0 };

SimulationStatus now = pc.GetStatus();       // effective workload, frame cap, charger, scenario time; for the controls
foreach (var s in ScenarioCatalog.All) { /* s.Id, localizer.Resolve(s.Name), localizer.Resolve(s.Description) */ }
```

- Each scenario repeats its timeline endlessly. `SelectScenario` starts it from the beginning and clears the workload,
  charger and frame-cap overrides; probe and microphone settings stay. Show the charger control only if `now.HasCharger`.
- **The sensor list depends on the kind of PC.** All scenarios except `laptop-charger-buzz` share one list. Changing
  between desktop and laptop replaces `Sensors`, `Unavailable` and `Machine`, then raises `SensorsChanged`, then delivers the
  first sample with the new list. Find sensors by id or role for every sample instead of keeping an index, and do not let the
  user change the scenario during a recording.
- The scenario pauses when neither a source nor a monitor has been running for two seconds, and after system sleep.
- Device names are taken from the localizer when a scenario is selected. Hardware names are ordinary text, for example
  "Simulated graphics card". Sensor names work with `HardwareText.SensorName`.

## Scenarios

| Id | What happens |
|---|---|
| `gpu-coil-whine` | Game starts and stops, one part with a 60 fps cap. 8.2 kHz whine follows GPU power at once, fans follow late |
| `laptop-charger-buzz` | Charger on and off every 15 s; 6.8 kHz buzz modulated at 100 Hz; fan without an RPM sensor |
| `fan-resonance` | Case fan ramps 630 to 1530 RPM and back; blade tone (9 blades) meets a 190 Hz resonance at 1267 RPM |
| `idle-hum` | Power supply hum 100 Hz, pump 45 / 270 Hz, hard disk 120 Hz with seek clicks |
| `periodic-tick` | CPU fan rubs once per turn, faster under processor load |
| `quiet-baseline` | Slow fans in a quiet room |
| `confounded-load` | GPU power, CPU load and case fan rise and fall together; the whine really depends on GPU power |
| `unrelated-tone` | Steady 2.4 kHz tone from elsewhere while the load changes (decoy) |
| `external-noise` | Random knocks and noises in the room |

Own scenarios: create a `ScenarioDefinition` or change a built-in one with `with { ... }` (phases, sources, room level).

## Rendering for tests

```csharp
SimulatedRecording r = ScenarioRenderer.Render("fan-resonance", new RenderOptions { Seconds = 120, Seed = 7 });
// r.Audio (mono float), r.SampleRate, r.Sensors, r.Telemetry, r.ToTelemetrySeries(), r.PowerEvents, r.Phases, r.Machine
SourceTruth fan = r.Truth.Source("case-fan");
float[] hz = fan.Tone("blade").FrequencyHz;      // at r.Truth.Time (10 per second); NaN = silent
float[] db = fan.LevelDb;                        // expected total level, dBFS, at the microphone
double[] ticks = fan.EventTimes;                 // start of every tick, click or event
IReadOnlyList<TrueLink> links = r.Truth.Links;   // the only real dependencies, e.g. gpu-coils - GpuPower - Level
```

The same scenario, options and seed give the same result bit for bit on one runtime and processor type.
`RenderOptions.ControlsAt` varies the overrides over time, for example a probe moving over the map. Sample rates: 8 to
192 kHz in multiples of 100 Hz. Truth levels include the probe position but not the microphone (bandwidth, processing, gain).

## Model

State advances in ticks of 10 ms; between ticks the sound interpolates linearly. Levels are dBFS with a full-scale sine = 0.

- **Power** follows load within 20 ms. **Temperatures** are first-order (22 s graphics card, 40 s processor heatsink, 0.5 s
  die). **Fans** follow a temperature curve, at most 4 % duty per second, with rotor lag of 0.9 s up and 1.6 s down. GPU
  fans stop when cool.
- **Sensors**: GPU and CPU power, loads, clock and disk activity are 1 s averages; tachometers refresh once per second in
  steps of 10 RPM with 0.3 % noise; temperatures are rounded to 1 °C; the frame rate is NaN outside a game.
- **Coil whine**: amplitude proportional to GPU power; two fixed tones plus resonant noise; switched at the frame rate, open
  while the GPU works on a frame.
- **Fans**: tones at RPM/60 and blades x RPM/60 with harmonics, plus air noise; all follow 50 log10 of the speed ratio.
- **Charger**: `(1 + m sin(2 pi 2f t)) sin(2 pi fc t)` plus hum at twice the mains frequency, only on external power.
- **Probe position**: free field on the flat layout drawing, 6 dB per doubling of the distance, softened below 0.15 units.
  No shadowing, reflections or frequency dependence. The map it produces is cleaner than a real one. Coordinates: 0 to 1, y
  downwards; tower seen from the side (x 0 = front), laptop from above (y 0 = hinge).
- **Microphone**: 40 Hz to 18 kHz, self-noise -84 dBFS. Gain control and noise suppression are rough imitations of typical
  driver effects.

## Threads and timing

- `SimulatedPc` is thread-safe. The audio source renders on its own thread (rules of `PushAudioSource`); the monitor raises
  samples, power events and `SensorsChanged` on one other thread. Do not touch the UI from handlers.
- Audio timestamps are exact; blocks of 10 ms arrive up to one timer tick (16 ms) after their end. A block missed by more
  than 0.5 s is skipped and flagged `Discontinuity`.
- Power events carry the exact time of the change and arrive at most about 60 ms later. The buzz starts or stops in the block
  that ends at the event time.
- Monitor interval: 250 ms to 5 s, clamped. `StopAsync` inside a handler is safe.
- Measured on the development PC at 48 kHz: rendering 93 times faster than real time; source plus monitor 1.25 % of one core.

## Limitations

- Levels and frequencies are plausible, not measured on real devices. Tests that pass here do not prove that the analysis
  works in a real room.
- One fan of each type, one GPU. No speech, no Bluetooth or narrow-band microphone (render at 8 or 16 kHz for that).
