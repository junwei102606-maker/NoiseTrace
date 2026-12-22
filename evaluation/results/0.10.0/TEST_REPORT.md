# Test report

NoiseTrace 0.10.0, 21 December 2026. Everything here was run on **one desktop PC** (Intel processor, NVIDIA graphics card, 32 GB,
Windows 11), release build. **No microphone and no phone were connected.**

| Kind of data | Meaning |
|---|---|
| Simulated | Synthetic sound and invented sensor values with a known right answer |
| Hybrid | A real recording with invented sensor values. Counts as simulated for any claim about hardware |
| Real recording | Recorded by other people, published under an open licence, without sensor values |
| Real interface | Real Windows drivers, sensors, decoders, browsers or Android emulators on this PC |

These kinds are never added up below.

## How often the diagnosis is right

Version 0.9.0 reported ten simulated cases, nearly all correct. They were the same cases its thresholds had been developed on, so that
said nothing about its accuracy. For 0.10.0 independent cases were written without looking at the analysis code. One part served
development, the other stayed locked. The diagnosis was improved on the first part and frozen (commit 385de0d), then the locked cases
were run for the first time. Nothing was changed because of the result. Later corrections outside the diagnosis left every number as
it was, which a second run on the final code confirmed.

### Locked test set: simulated sound and sensors (140 cases)

| Measure | 0.10.0 | 95 % interval | 0.9.0 on the same cases |
|---|---|---|---|
| Right source, where the data allow one | **53 of 66 (80 %)** | 69–88 % | 51 of 66 (77 %) |
| Miss: no source named although the data allow one | 12 of 66 (18 %) | 11–29 % | 14 of 66 (21 %) |
| Wrong source, where the data allow one | 1 of 66 (2 %) | 0–8 % | 1 of 66 (2 %) |
| **False alarm: source named where none can be known** | **0 of 74 (0 %)** | 0–5 % | 4 of 74 (5 %) |
| Named sources that are right | 57 of 58 (98 %) | 91–100 % | 57 of 62 (92 %) |
| No source named, all cases (rejection) | 79 of 140 (56 %) | 48–64 % | 78 of 140 (56 %) |
| Clear noise overlooked | 4 of 123 (3 %) | 1–8 % | 20 of 123 (16 %) |
| Ordinary PC reported as noisy, without blaming a part | 5 of 17 (29 %) | 13–53 % | 5 of 17 (29 %) |
| Wrong weak hint somewhere in the report | 17 of 140 (12 %) | 8–19 % | 15 of 140 (11 %) |

The rate of right sources is not clearly better than before; the intervals overlap. What improved are the false alarms and the overlooked
noises.

### Locked test set: real recordings with invented sensor values (37 cases)

| Measure | 0.10.0 | 95 % interval | 0.9.0 on the same cases |
|---|---|---|---|
| Right source, where the data allow one | **8 of 16 (50 %)** | 28–72 % | 10 of 16 (63 %) |
| Miss: no source named although the data allow one | 8 of 16 (50 %) | 28–72 % | 5 of 16 (31 %) |
| Wrong source, where the data allow one | 0 of 16 | 0–19 % | 1 of 16 (6 %) |
| **False alarm: source named where none can be known** | **0 of 21** | 0–15 % | 1 of 21 (5 %) |
| No source named, all cases (rejection) | 28 of 37 (76 %) | 60–87 % | 23 of 37 (62 %) |
| Clear noise overlooked | 4 of 36 (11 %) | 4–25 % | 8 of 36 (22 %) |

The new version is more careful here and pays for it with two right answers. All four hard disks were missed. The numbers of cases are
small and the intervals wide.

### Locked test set: real recordings without sensor values (54 recordings)

Only the description of the sound is judged. **This says nothing about hardware diagnosis.** A specific part of a PC was named in 0 of
54 recordings, as it should be (0.9.0: 2).

| Character | Recordings with it | Recognised | Reported although absent | Precision | Recall |
|---|---|---|---|---|---|
| High tone | 10 | 9 | 1 | 90 % | 90 % |
| Low tone | 23 | 15 | 0 | 100 % | 65 % |
| Hum | 7 | 3 | 0 | 100 % | 43 % |
| Rushing air | 22 | 18 | 1 | 95 % | 82 % |
| Regular clicks | 6 | 5 | 1 | 83 % | 83 % |
| Irregular clicks | 9 | 5 | 1 | 83 % | 56 % |
| Changing sound | 9 | 7 | 2 | 78 % | 78 % |

At least one right character in 49 of 54, nothing wrong in 48 of 54. The labels come from the descriptions of the uploaders and from
separate spectra, not from listening.

The full tables with confusion matrices are in [evaluation/results](..), the rules in
[evaluation/README.md](../../README.md).

**What these numbers do not show:** how often NoiseTrace is right on real PCs. No recording with synchronised sensor values of a real
noisy PC was available.

### Leakage and other checks of the diagnosis

| Check | Result |
|---|---|
| The analysis refers to the simulator or to the cases | no, checked by a test |
| Names and order of the sensors, name of the recording changed | same conclusions |
| Sound 12 dB louder or quieter | same conclusions |
| Sound of one recording with the readings of another | no part named. This found a real defect: 0.9.0 "confirmed" fans by coincidence |
| Assumptions shared by simulator and analysis | yes: the same law for fan noise, usual blade counts, a sensor for every source. That is why independent cases were needed |
| 120 Hz of a hard disk taken for the processor fan (the known error of 0.9.0) | fixed in the simulated cases |

On the development cases the final version names the right source in 29 of 30 simulated and 7 of 7 hybrid cases. The gap to the locked
cases (80 % and 50 %) shows how much tuning on known cases flatters a result.

How often unrelated data look related (4000 simulated ten-minute recordings per row, measured with 0.9.0, the calculation has not
changed since and its tests pass):

| Unrelated data | Weak or above | Moderate or above | Strong |
|---|---|---|---|
| White noise, linear trends | 0 % | 0 % | 0 % |
| Slowly wandering values, AR(0.9) / AR(0.98) | 2.4 % / 7.7 % | 0 % / 0.3 % | 0 % |
| On/off patterns on both sides | 8.0 % | 2.2 % | 0.1 % |

## Automated tests

`build.ps1`: 0 warnings, 0 errors. `test.ps1`: **1367 tests passed, 0 failed.** With `-IncludeHardware` 14 more passed and 2 were
skipped because they need a microphone. A few tests measure time. When all projects were started at once next to a long run, three of them
failed; alone they passed.

| Project | Passed | Project | Passed |
|---|---|---|---|
| Core | 22 | Engine | 69 |
| Audio | 146 + 5 | Storage | 122 |
| Dsp | 219 | Reporting | 87 |
| Hardware | 137 + 6 | Probe | 61 + 3 |
| Statistics | 123 | Charts | 123 |
| Analysis | 150 | App | 31 |
| Simulation | 77 | | |

## Sound and video files

| What | Result |
|---|---|
| Real encoded files | WAV (also µ-law and RF64), MP3, AAC in M4A and MP4, FLAC up to 192 kHz, WMA, MKV, WebM, Ogg Vorbis, Ogg Opus: read; frequency, level and channel checked for the main ones |
| Refused with an explanation | AIFF, broken, empty and too short files, files without sound |
| Not tried | MOV, 3GP, AMR, ALAC, AVI, HE-AAC, copy-protected files, Windows N, files from real phones, dragging with a real mouse |
| One hour of sound | read in 38 to 66 s with 53 to 73 MB of memory, analysed in 6 to 7 s |

## Android app

| What | Result |
|---|---|
| Unit tests on the PC, some of them against the real desktop server | 39 passed |
| Lint | 0 findings |
| Emulators with Android 17 and Android 8.0 | all instrumented tests passed: pairing, sending, cut connections without a lost or repeated sample, screen off, recording, sending a file, foreign certificate refused |
| Together with the whole desktop application, both emulators | paired, live recording, measurement of the acoustic map started from the phone, phone recording analysed on the PC and its sound deleted there afterwards |
| The published APK itself (shrunk code), Android 17 emulator | installed and started; scanned the QR code through the emulated camera, showed the same digits as the PC, sent 8 s of the emulated microphone without a gap, recorded, and the PC received the recording; no crash |
| Load on an emulator, not a phone | 7 % of one PC core with charts, 2 % with the screen off, about 35 MB |
| Size | 1.9 MB |
| **Real phones** | **not tested**: microphones, Wi-Fi, firewall, calls, battery |

The instrumented tests send an artificial signal of the debug build, which the PC marks as simulated.

## Other measurements

Measured with 0.9.0; the code behind them has not changed apart from the handling of gaps, and the tests that guard it pass.

| What | Measured |
|---|---|
| Quietest steady tone found in 95 % of frames, tone-to-noise ratio | -4 dB at 250 Hz, -6 dB at 1 kHz, -12 dB at 4 kHz, -20 dB at 12 kHz |
| False peaks in white, pink and 1/f² noise | at most 0.4 % of frames |
| WASAPI capture through loopback | tone reproduced, 0 glitches, time stamps within 8 µs RMS |
| Graphics card power, load, temperature, fan, clocks | match `nvidia-smi` |
| Recording processes killed at random moments | at most 0.12 s lost each |
| Microphone, phone over Wi-Fi, laptop, AMD or Intel graphics, PawnIO, RTSS with a game | **not tested** |

## Performance

Real window, Demo Mode, 40 to 65 s per run. Percentages are of **one** of 20 logical processors. Other programs were running, so the runs
differ; most were made in turns with both versions.

| Situation | 0.10.0 | 0.9.0 |
|---|---|---|
| Live monitor, all charts | 26.2 to 28.4 % (7 runs), 322 MB, 20 waterfall pictures/s | 20.7 to 25.0 % (6 runs), 321 MB, 20/s |
| Live monitor, low resource use | 12.0 to 22.8 % (3 runs), 315 MB, 10/s | 16.2 to 25.1 % (2 runs), 318 MB, 10/s |
| Overview, not listening | 4.8 to 4.9 % (2 runs), 271 MB | not measured again |

No audio blocks were lost. The window appeared after 1.1 to 1.4 s. The live monitor needs about four points more than before; the reason
was not found.

Thirty minutes with recording and chart rendering (without a visible window, partly next to the automated tests): 9.6 to 29.6 % of one
core, 15.4 % on average, memory between 285 and 301 MB without growth, 0 lost blocks, 0 glitches, 1801 s of sound recorded and read back
without a gap.

The effect on the frame rate of a real game was **not measured**.

## Installation and release files

| Step | Result |
|---|---|
| 0.9.0 installed silently without administrator rights, then 0.10.0 over it | exit code 0 twice; one entry under "Installed apps", no files of the old version left, starts and closes |
| Silent removal | program folder, start menu entry and "Installed apps" entry gone, user data kept |
| Portable ZIP unpacked to a path with spaces and Chinese characters | starts in 1.4 s, Demo Mode runs, a sound file given on the command line is analysed; data stays in its own folder |
| Android app | signature valid, not debuggable; the published file itself was tried on an emulator, see above |
| Source archive built in another folder with spaces and Chinese characters | 0 warnings, 0 errors; the tests of Core, Reporting, App, Engine and Storage pass |
| Traces of this PC in the release files | none found by `build\check-private.ps1` |

The steps were run by a development tool whose container may redirect registry and AppData access. One installation by hand is
still worthwhile. The wizard pages, the question about deleting data and SmartScreen were not seen.

## Interface

All ten pages were rendered in both languages and themes at 1600 × 1000, 1280 × 720, 1097 × 585 and 960 × 600 (the last two correspond to
full-HD laptops at 175 % and more) and looked at, as were the steps of a guided test, a map, a comparison, the export panel, the file
analysis and the screens of the phone app. The app was also operated in a real window at 200 % scaling through the Windows accessibility
interface: demo, chart help, recording, marking, opening the result, export panel, file page, leaving the demo and searching for sensors
again. A test checks that every control has a name for screen readers. Other scalings in a real window, several monitors and Windows 10
were not tried. No person who does not know the project has used it yet.

## Compatibility with 0.9.0

A recording made with 0.9.0 opens and is analysed in 0.10.0. Recordings and reports written by 0.10.0 open in 0.9.0; reports with the
new kinds of findings have to be made again there.
