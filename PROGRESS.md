# Progress

Only work that is finished **and checked** is marked done. Test counts and measurements are in
[TEST_REPORT.md](TEST_REPORT.md).

| Part | State | How it was checked |
|---|---|---|
| Core contracts, clock, texts, settings | Done | unit tests |
| Audio capture (WASAPI, WAV, recovery) | Done | unit tests; real Windows driver through loopback. **No physical microphone yet** |
| Hardware monitoring | Done | unit tests; readings compared with `nvidia-smi` and Windows counters on one PC |
| Signal processing | Done | against analytic values |
| Charts | Done | rendering and interaction tests |
| Statistics | Done | known answers and simulated error rates |
| Detection and diagnosis | Done | four independent sets of cases, one of them locked for 0.12.0; real recordings with invented readings. **No real PC with readings yet** |
| Normal, worth watching or unusual | Done | the same cases, labelled by whether somebody would complain. **Not judged by people on real PCs yet** |
| Comparison of versions | Corrected in 0.12.0 | tests for every situation named in `evaluation/README.md`; all four versions compared again |
| Validation centre: quick, full, noise, sound chain | Done | simulated devices with every fault that could be thought of; the quick mode in the real window on one real PC **without microphone**. On real loudspeakers only one inaudible tone (0.2 s at −60 dBFS) was played |
| Validation of the phone | Done | test phone, Android emulator. **No physical phone yet** |
| Validation packages and the tool for them | Done | damaged, foreign, newer and repeated packages; search for private data. Samples come from simulated devices |
| Library of real recordings | Done | 262 files, licences checked page by page, checksums; not in the repository |
| Analysis of sound and video files | Done | real encoded files of 15 formats, broken files, one-hour files |
| Simulator, Demo Mode | Done | unit tests, UI test, long run |
| Synchronised recording, guided tests, acoustic map | Done | end to end with real storage |
| Storage, crash recovery, redaction | Done | killed processes, cut files, hostile archives |
| Reports and exports | Done | unit tests, documents opened and looked at |
| Phone in the browser | Done | real Edge and Chrome on the same PC. **No physical phone yet** |
| Android app | Done | unit tests, Android 17 and 8.0 emulators, together with the whole desktop application. **No physical phone yet** |
| App: all eleven pages, both languages, both themes | Done | UI tests, workflow tests, screenshots, real window |
| Portable ZIP, installer | Done | started, installed and uninstalled on one PC |
| Tests on other PCs, laptops, phones, microphones | **Open** | [docs/HARDWARE_CHECKLIST.md](docs/HARDWARE_CHECKLIST.md) |

## Decisions that shape the code

- One monotonic clock for audio and telemetry. WASAPI QPC positions stamp the audio.
- Recorded analysis uses 16384-point FFTs with a quarter-window hop at 44.1/48 kHz, independent of display settings.
- `TonalPeak.ProminenceDb` is the ECMA-418-1 tone-to-noise ratio.
- Association results have six grades; sensors that moved together are reported as a group.
- NoiseTrace does not elevate, install drivers or write to hardware. CPU temperature and motherboard fan speed
  therefore depend on the user having PawnIO installed and starting the app elevated.
- Shared mode always runs at the Windows sample rate. A fixed rate therefore means exclusive use of the microphone.
- SkiaSharp stays on 3.x while Avalonia 12 does. PDF output uses SkiaSharp, not QuestPDF or PDFsharp (licences).
- The phone page is served by the PC over HTTPS with a self-signed certificate; the Android app accepts exactly this
  certificate because its key is in the QR code.
- File formats are decoded by Windows, so NoiseTrace ships no patented codec. Ogg is the exception (two small managed decoders).
- The diagnosis is frozen before locked cases run for the first time; `evaluation/results/locked-runs.md` lists every run.
- A tone counts as noticeable from 6 dB below what ECMA-418-1 calls prominent, or when it makes up a good part of what is heard. Fans that get a little
  louder under load are normal.
- The state of a sound (normal, worth watching, unusual) is decided apart from its source. A report is normal only when every noticeable finding is.
- A check that could not run is never counted as passed, and a validation never opens a second microphone or asks for administrator rights.
- What the user expects or says in a noise test is stored beside the result and never reaches the analysis.
- A solid-state drive is never named. Whether a disk has platters comes from the inventory of Windows, read once at the start.
- Names of enum values shown to users live in one table (`NoiseTrace.Core/Strings`), used by app, reports and analysis.
- The microphone is opened only by a user action; hardware sensors are read from the start.
- No update check: there is no public place to ask yet, and a switch without a function would be misleading.
