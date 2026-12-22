# NoiseTrace research: prior art, licensing and release hygiene

Research date: 2026-12-20. Scope: (1) prior art, (2) explainable machine-acoustics research, (3) licence compatibility for an MIT project shipping binaries, (4) release hygiene, (5) name check.

Evidence convention: `[verified: <url>]` = read from that page during this research session. `[from memory - unverified]` = not checked today, treat as a lead only. Nothing here is legal advice; the licensing section is an engineer's reading of primary licence texts.

## 0. Conclusions in one screen

- No tool was found (open or closed) that records microphone audio and PC hardware telemetry on one timeline and computes their relationship. The claim to make publicly is "we found none", not "none exists". Closest neighbours: OCCT 15's coil-whine load test (no microphone), an offline `whinelab.py` WAV scorer published inside blog articles (no telemetry), and the crowd-sourced `coil-whine-db`.
- Every mature desktop analyser worth learning from is GPL (Friture, Spek, Sonic Visualiser, Audacity, sndpeek, phyphox) or closed (Spectrum Lab, Baudline, Visual Analyser). None can donate code to an MIT project. Reimplement from papers and standards only.
- The planned stack is licence-compatible with MIT distribution, but three items need deliberate handling: LibreHardwareMonitorLib (MPL-2.0, embeds LGPL-2.1 PawnIO module blobs and needs the separately installed GPL PawnIO driver), the Windows .NET runtime (`coreclr.dll` is under the Microsoft .NET Library License, not MIT), and QRCoder (pulls `System.Drawing.Common` on net8+).
- Package versions have moved far beyond mid-2025 knowledge: NAudio 3.4.0, Avalonia 12.2.2, SkiaSharp 4.159.0, HarfBuzzSharp 15.0.0.100, Serilog 4.4.2, QRCoder 1.10.0, Inno Setup 7.1.1, .NET 10.0.16, actions/checkout v7.
- The name "NoiseTrace" is already used by at least four small products in the sound-measurement space (two mobile decibel-meter apps, one paid Android sound detector, one MIT GitHub project). No registered trademark was found, but no official register was searched. Decide before the first public release.

## 1. Prior art

### 1.1 General-purpose spectrum / spectrogram analysers

| Tool | Licence | Stack | Standout features | Weakness for PC-noise diagnosis | Activity |
|---|---|---|---|---|---|
| Friture | GPL-3.0 [verified: https://github.com/tlecomte/friture] | Python (pyproject/uv); PyQt + NumPy [from memory - unverified] | Live scope, FFT spectrum, rolling 2D spectrogram [verified: same]; dockable widget layout, octave bands, delay estimator, generator [from memory - unverified] | Instrument for people who already read spectra; no annotations, no events, no export of findings | v0.54, 2025-09-14; 1.1k stars [verified: https://api.github.com/repos/tlecomte/friture/releases/latest] |
| Spek | GPL-3.0 [verified: https://api.github.com/repos/alexkay/spek] | C++ (wxWidgets + FFmpeg [from memory - unverified]) | Drag a file, get one clean spectrogram image; zero configuration | File-only, no live input, no measurement cursors | Last push 2024-07-28; 3.5k stars [verified: same] |
| Sonic Visualiser | GPL-2.0 [verified: https://api.github.com/repos/sonic-visualiser/sonic-visualiser] | C++/Qt | Layered panes, annotation layers, peak-frequency spectrogram, Vamp plug-ins [from memory - unverified] | Offline, musicology vocabulary, steep learning curve | v5.2.3, 2026-12-15 [verified: https://api.github.com/repos/sonic-visualiser/sonic-visualiser/releases/latest] |
| Audacity | GPLv3 for the program; many files GPLv2-or-later [verified: https://github.com/audacity/audacity/blob/master/LICENSE.txt] | C++ | Spectrogram track view and Plot Spectrum; this is what PC guides tell users to use (4096-point FFT) [verified: https://techfuelhq.com/tools/coil-whine-analyzer/] | Editor, not analyser: record, stop, select, analyse; no live correlation | Very active; 19.4k stars [verified: https://api.github.com/repos/audacity/audacity] |
| Spectrum Lab (DL4YHF) | Closed freeware [verified: https://www.qsl.net/dl4yhf/speclab/index.htm via search] | Win32 | Extremely deep waterfall, scripting, triggers [from memory - unverified] | 1990s UI density; ham-radio vocabulary | Author states one or two releases per year; site modified 2026-07 [verified: https://qsl.net/dl4yhf/index.html via search] |
| Baudline | Closed; free 1.08 binary, no redistribution; 1.09 by subscription [verified: https://baudline.com/download.html via search, https://en.wikipedia.org/wiki/Baudline] | X11, Linux/macOS [from memory - unverified] | Scientific time-frequency browser | Not on Windows; effectively discontinued | Dormant |
| sndpeek | GPL (v2 per LinuxLinks) [verified: https://www.gewang.com/software/sndpeek/ via search] | C++/OpenGL | 3D waterfall, Lissajous, live spectral centroid / RMS / flux / roll-off | Demo-grade UI | v1.41, dormant |
| Visual Analyser | Closed freeware [verified: https://www.sillanumsoft.org/en/index.html via search] | Windows | Scope + spectrum + generator "virtual instrument" [from memory - unverified] | Lab-bench UX | Site lists 25.50 and 27.00 (inconsistent) |
| phyphox | GPL-3.0 (Android app) [verified: https://api.github.com/repos/phyphox/phyphox-android] | Android/iOS native | Audio spectrum and frequency-history experiments; remote control of the phone from a PC browser over LAN [from memory - unverified]. Recommended on Hacker News for hunting a fixed-pitch whine as "a line on the waterfall" [verified: https://hn.svelte.dev/item/42217017 via search] | Phone only; knows nothing about the PC | Active, pushed 2026-12-14 |
| Audio Spectrum Analyzer (woheller69) | Apache-2.0 [verified: https://api.github.com/repos/woheller69/audio-analyzer-for-android] | Android/Java | Live spectrum + spectrogram, on F-Droid; states "no calibration interface" [verified: https://f-droid.org/en/packages/org.woheller69.audio_analyzer_for_android/ via search] | Phone only | Pushed 2026-10-26; 420 stars |
| Spectroid | Closed free Android app [from memory - unverified; the Play Store page could not be read] | Android | Fast waterfall with peak labels; the app most often named in forum advice [from memory - unverified] | Phone only | Unknown |
| OpenSpeedy | GPL-3.0 [verified: https://api.github.com/repos/game1024/OpenSpeedy] | TypeScript/Tauri/Rust | Not an audio tool: "An open-source game speed modifier", 21.7k stars | Not prior art; the brief listed it by mistake or as a generic popular Windows OSS utility | Active |

Only Apache-2.0 code (woheller69) is licence-compatible for reuse, and it is Java/Android, so the practical value is as a reference for UX choices, not code.

UX patterns worth copying as ideas (ideas are not copyrightable expression; do not copy code, layouts verbatim, icons or text):

1. Spek: one obvious result with no setup. NoiseTrace's first screen should already be listening and drawing.
2. Friture: log-frequency axis and a rolling spectrogram as the default; linear is the option.
3. Sonic Visualiser: annotation layers on a time axis. NoiseTrace's equivalent is telemetry lanes (GPU load, fan RPM, power) under the spectrogram sharing one time axis.
4. Spectroid-style peak labels ("7.8 kHz") drawn on the plot instead of asking users to read axes.
5. phyphox: phone as a remote probe over the local network, no account.

Shared weakness of all of them: they output a picture and leave interpretation to the user. None says "this tone follows GPU load and ignores fan speed".

### 1.2 Tools aimed at coil whine or PC noise

| Item | What it does | Audio capture | Telemetry | Automatic correlation |
|---|---|---|---|---|
| OCCT v15 "Coil Whine" option (in 3D Adaptive, Oct 2025) | Applies varying GPU load patterns ("tunes"); the user listens. Closed; free for home use. Reviewer notes it runs at full load while whine often appears at lower loads [verified: https://www.hwcooling.net/en/occt-v15-adds-graphics-cards-coil-whine-detection-feature/] | No ("doesn't require a microphone" is the headline feature) | OCCT's own monitoring | No |
| `whinelab.py` (script printed inside 2026 how-to articles; no repository found) | Offline scoring of phone WAV recordings: 8192-point FFT, Hann, 50 % overlap, averaged power, band 1-16 kHz, peak frequency, prominence in dB, "lock %" steadiness. Verdicts at >= 20 dB strong, >= 12 dB audible, >= 6 dB faint. The article calls these its own heuristics [verified: https://shattered.io/fix-gpu-coil-whine-rtx-50-rx-9000-12-steps-2026/] | Phone, manual | Separate `nvidia-smi` 1 Hz CSV | No; user aligns timestamps by hand |
| TechFuelHQ coil-whine guide + `iBlessi/coil-whine-db` | Manual test log (CSV template), Audacity Plot Spectrum at 4096 points, rule of thumb "60/120 Hz mains harmonics vs 2-16 kHz coil whine", frame-cap A/B. Census: 0-4 audibility scale via GitHub issue form, >= 5 reports before a model is published; 47 reports across 44 models so far; CC BY 4.0; repo created 2026-08-12 [verified: https://techfuelhq.com/tools/coil-whine-analyzer/, https://hackaday.com/2026/09/01/crowdsourcing-an-investigation-into-coil-whine/, https://api.github.com/repos/iBlessi/coil-whine-db] | Manual | Manual (FPS counter, fan RPM "if available") | No |
| GitHub search "coil whine" (13 repositories) | Mitigation utilities (rustyx/nobuzz, stlk0/CoilWhineFix, k4yt3x/CoilWhineBeGone, visherua/gpu-mode-switcher) and "play music through coil whine" experiments (gfhdhytghd/p6ksing, acerix/whine, michalasobczak/mac-symphony) [verified: https://api.github.com/search/repositories?q=coil+whine&sort=stars&per_page=30] | No | Some | No |
| GitHub search "fan noise microphone spectrum pc diagnosis" | 0 results [verified: https://api.github.com/search/repositories?q=fan+noise+microphone+spectrum+pc+diagnosis&per_page=20] | - | - | - |

Novelty assessment (confidence: medium-high). Searches of GitHub, general web and recent hardware press found no product that captures audio and telemetry together and reports their relationship. The interest is current: the coil-whine census was covered by Hackaday on 2026-09-01 [verified: https://hackaday.com/2026/09/01/crowdsourcing-an-investigation-into-coil-whine/], and search results list matching Tom's Hardware and PC Perspective articles (not opened). Not searched: Chinese-language sites, Reddit itself (blocked to the fetch tool; only mirrored fragments were seen), vendor-internal tools.

The "music through coil whine" projects matter technically: they show that modulating GPU/CPU load produces a tone at a controllable frequency. That supports an optional active test in NoiseTrace (drive a known load pattern, look for the same pattern in the microphone signal), which is a stronger test than passive correlation.

### 1.3 How people diagnose today

- Frame-rate cap test: "Coil whine tracks load and framerate. Fan noise tracks temperature and fan speed." [verified: https://nzxt.com/blogs/news/gpu-coil-whine-explained via search]
- Unplug fans one at a time; briefly touch a fan hub and listen for a pitch change [verified: https://www.techpowerup.com/forums/threads/going-insane-over-identifying-psu-humming-noise-can-anyone-help.311229 via search; r/buildapc mirror via search].
- Cardboard tube / paper-towel roll as a stethoscope to localise [verified: r/buildapc "Simple Questions" thread mirror, via search].
- Phone spectrum app while changing load; HWiNFO for fan RPM; phone recording "for notes" [verified: search summaries of several repair guides; low-authority sources].
- Stated limits users run into: a frame cap alone cannot separate GPU from PSU; "a spectrum cannot tell a coil from a capacitor"; a louder spot says where it is louder, not which part is at fault; never put a phone inside a running PC [verified: https://techfuelhq.com/tools/coil-whine-analyzer/].

What users are implicitly asking for:

1. A verdict in plain words with the evidence visible ("7.8 kHz tone, 18 dB above its surroundings, present only when GPU power > 150 W").
2. Guided A/B experiments instead of free-form listening: idle baseline, load, frame cap, fan step, charger unplugged.
3. Automatic time alignment of sound and sensors (today done by hand with two CSV files).
4. A shareable artefact for RMA or forum posts (image + numbers), which the census project also wants as input.
5. Honest limits: which component family is likely, never "part X is faulty".

### 1.4 Product implications

- Keep the differentiator narrow and provable: time-aligned audio features plus telemetry plus guided experiments. Do not compete with Friture on analyser depth.
- Ship a tonal-prominence metric from day one; it is the one number every existing workflow (whinelab, the TechFuelHQ guide) converges on.
- Offer an export that matches the census 0-4 scale as an optional convenience; do not submit anything automatically.

## 2. Machine-acoustics research that is relevant and explainable

### 2.1 Order analysis (fans)

- Definition: "An order refers to a frequency that is a certain multiple of a reference rotational speed"; orders may be fractional; an RPM-frequency map smears when speed changes quickly, an order map (resampling at constant shaft-angle increments) does not [verified: https://www.mathworks.com/help/signal/ug/order-analysis-of-a-vibration-signal.html].
- Working formulas: `f_shaft = RPM / 60`; `f_order(k) = k * RPM / 60`; blade-pass frequency `BPF = N_blades * RPM / 60` and harmonics `m * BPF` [formula implied by the verified definition; blade-pass naming from memory - unverified].
- Example: 7-blade fan at 1500 RPM: shaft 25 Hz, BPF 175 Hz, harmonics 350 / 525 Hz. 9 blades at 2400 RPM: BPF 360 Hz.
- Use in NoiseTrace: draw predicted order lines from tachometer RPM on the spectrogram; score a peak as "fan-ordered" if it stays within a tolerance of `k * RPM / 60` while RPM changes. Tolerance must absorb sensor lag (telemetry is 0.5-2 Hz) and tach quantisation; start at +/- 3 % or +/- 2 FFT bins, whichever is larger [engineering proposal, not sourced].
- Pitfalls: blade count is unknown (let the user enter it, or infer the best-fitting integer 5-13); several fans share similar RPM; laptop tach readings are often missing; an order line that fits one fan fits any fan at that RPM.

### 2.2 Envelope analysis (bearings, rattles, modulated tones)

- Reference: Randall and Antoni, "Rolling element bearing diagnostics - A tutorial", MSSP 25 (2011) 485-520: bearing signals are stochastic rather than periodic; the envelope carries more diagnostic information than the raw signal; spectral kurtosis / kurtogram chooses the band to demodulate [verified: citation and abstract-level content via search, https://www.mathworks.com/help/predmaint/ug/Rolling-Element-Bearing-Fault-Diagnosis.html listed alongside; full text not read].
- Procedure: band-pass around a resonance band, take the Hilbert envelope (or square and low-pass), FFT the envelope, look for lines at the modulation rate [from memory - unverified in detail].
- Classic kinematic frequencies (n balls, shaft rate fr, ball diameter d, pitch diameter D, contact angle phi) [from memory - unverified]: `BPFO = (n/2) fr (1 - (d/D) cos phi)`, `BPFI = (n/2) fr (1 + (d/D) cos phi)`, `FTF = (fr/2)(1 - (d/D) cos phi)`, `BSF = (D/2d) fr (1 - ((d/D) cos phi)^2)`.
- Honest scope for a PC tool: the literature uses accelerometers on the housing, not an air microphone a metre away; most PC fans use sleeve, rifle or fluid-dynamic bearings with no rolling elements [from memory - unverified], and bearing geometry is never known. Do not print BPFO/BPFI verdicts. What transfers is the envelope spectrum as a detector of periodic modulation: a tick or rattle once per revolution shows a line at `RPM/60`; charger buzz shows 100/120 Hz amplitude modulation of a high-frequency carrier.

### 2.3 Tonality and correlation (coil whine, charger buzz)

- Tonal prominence: peak level minus the median (or neighbouring-band) level around it. Community heuristics today: ignore < 6-10 dB, "audible" >= 12 dB, "strong" >= 20 dB, search band 1-16 kHz [verified: https://shattered.io/fix-gpu-coil-whine-rtx-50-rx-9000-12-steps-2026/; self-described heuristics, not a standard]. Standardised equivalents exist (tone-to-noise ratio and prominence ratio in ECMA-74 Annex D / ECMA-418-1) [from memory - unverified]; use them as the formal definition after reading the standard.
- Mains-related hum sits at 50/60 Hz and 100/120 Hz harmonics; coil whine is typically reported in the 2-16 kHz range [verified: https://techfuelhq.com/tools/coil-whine-analyzer/]. Low-authority sites narrow this to 8-12 kHz; treat as anecdotal.
- Correlation that stays explainable: resample audio features (band level, peak frequency, prominence) onto the telemetry clock; report Spearman rank correlation between a feature and each sensor, the lag at the cross-correlation maximum, and the A/B difference between experiment phases with its spread. Show the scatter plot behind each number [engineering proposal].
- Guardrails: GPU load, GPU power, GPU temperature and fan RPM all rise together under load, so correlation with one is correlation with all. Only an intervention separates them (fix fan speed and vary load; fix load and vary fan speed; cap the frame rate). The UI must say "follows load, not fan speed" only after such a step.

### 2.4 Anomaly-detection datasets and why v1 should not use black-box ML

| Dataset | Content | Recording | Licence |
|---|---|---|---|
| MIMII (Hitachi, 2019) | Valves, pumps, fans, slide rails; normal + deliberately damaged | 8-channel array, 16 kHz, 16-bit; factory noise mixed at -6 / 0 / +6 dB SNR | CC BY-SA 4.0 [verified: https://zenodo.org/records/3384388] |
| ToyADMOS (NTT, 2019) | Toy car, toy conveyor, toy train; > 180 h normal and > 4000 anomalous samples per sub-dataset | 4 microphones, 48 kHz | See LICENSE.pdf in the record; not read [verified: https://arxiv.org/pdf/1908.03299 via search] |
| DCASE 2025 Task 2 | First-shot unsupervised anomalous sound detection; 7 development machine types incl. fan, bearing, gearbox; 990 source + 10 target normal clips per section, 10-12 s mono | Factory noise mixed in | Challenge terms [verified: https://dcase.community/challenge2025/task-first-shot-unsupervised-anomalous-sound-detection-for-machine-condition-monitoring] |

Reasons to prefer explainable DSP in the first version:

1. Domain shift defeats the state of the art. The DCASE 2025 autoencoder baseline reaches about 71 % AUC on fans in the source domain and about 39 % in the target domain (below chance); the official baseline score was 56.51 and the top-ranked system 61.63 [verified: DCASE 2025 Task 2 page]. A user's bedroom, microphone and PC are a new domain every time.
2. The task differs. These benchmarks answer "is this clip abnormal for this machine?" after training on roughly a thousand normal clips of that machine. NoiseTrace must answer "which subsystem does this sound follow?", which is an attribution question that telemetry answers directly.
3. No labelled corpus of PC coil whine / fan resonance / charger buzz exists; the census started in August 2026 collects ratings, not audio [verified: Hackaday article].
4. Bandwidth mismatch: MIMII is 16 kHz sampling (8 kHz Nyquist) while coil whine is reported up to 16 kHz.
5. Licensing: MIMII is share-alike (CC BY-SA 4.0). Whether weights trained on it can ship under MIT is unsettled; avoid the question.
6. Trust and support: a user facing an RMA decision needs "tone at 7.8 kHz appears only above 150 W" with a plot, not an anomaly score.
7. Cost: no model files, no inference runtime, smaller download, nothing that looks like data collection.

Sensible later step that stays explainable: a per-machine "quiet baseline" (per-band median and MAD captured at idle) and robust z-scores against it. That is the same idea as the Mahalanobis baseline, with statistics the user can inspect.

## 3. Licence compatibility for an MIT project distributing binaries

### 3.1 Rules by licence family

| Family | May it ship inside an MIT-licensed app's binary distribution? | What must accompany the binaries |
|---|---|---|
| MIT, BSD-2/3-Clause, ISC | Yes | Each copyright line + licence text [from memory - unverified wording; standard practice] |
| Apache-2.0 | Yes | A copy of the licence (4a); if the work ships a NOTICE file, a readable copy of its attribution notices in a NOTICE file, the documentation, or "a display generated by the Derivative Works, if and wherever such third-party notices normally appear" (4d); modified files must say so (4b) [verified: https://www.apache.org/licenses/LICENSE-2.0] |
| MPL-2.0 (file-level copyleft) | Yes, as a "Larger Work" under terms of your choice (3.3) | For executable form: the Covered Software must be available in source form and "You must inform recipients ... how they can obtain a copy of such Source Code Form by reasonable means in a timely manner" (3.2a); your licence must not limit recipients' rights in the MPL source (3.2b). Unmodified use: a link to the exact upstream source revision satisfies this. If you ever edit an MPL file, that file (not your app) must be published under MPL. Static linking into a differently licensed program is explicitly allowed [verified: https://www.mozilla.org/en-US/MPL/2.0/, https://www.mozilla.org/en-US/MPL/2.0/FAQ/ Q8-Q11] |
| LGPL-2.1 | Yes, with conditions | Prominent notice that the library is used and is under LGPL; a copy of the LGPL; your terms must permit modification for the customer's own use and reverse engineering for debugging such modifications; plus one of: ship the library source, use a shared-library mechanism that works with a modified interface-compatible version, or a written offer valid at least three years [verified: https://spdx.org/licenses/LGPL-2.1-only.html]. Static linking additionally requires providing object files for relinking [verified: https://www.gnu.org/licenses/gpl-faq.html#LGPLStaticVsDynamic] |
| GPL-2.0 / GPL-3.0 | No. A combined work "as a whole must be licensed under the GPL" [verified: https://www.gnu.org/licenses/gpl-faq.html#IfLibraryIsGPL] | Not applicable: no GPL code may be copied, translated or linked in. |
| SIL OFL-1.1 (fonts) | Yes, in software under any licence, including sold software (FAQ 1.3, 1.4) | Copyright statement, licence notice and licence text (FAQ 1.20). Fonts may not be sold by themselves (1.17). Unmodified fonts keep their names; modified fonts must respect Reserved Font Names (1.21, 5.3) [verified: https://openfontlicense.org/ofl-faq/] |
| Public domain (SQLite) | Yes | Nothing required; list it for completeness [from memory - unverified] |

.NET consequences of the LGPL row: a managed DLL loaded at run time behaves like dynamic linking, but single-file publishing, IL trimming of the library, IL merging and Native AOT all remove the user's ability to swap in a modified copy. If an LGPL managed library is ever added, keep it as a separate, untrimmed, replaceable file. Simplest policy: no LGPL code dependencies in v1.

### 3.2 Items that need deliberate handling

**(a) LibreHardwareMonitorLib 0.9.6, MPL-2.0** [verified: https://www.nuget.org/packages/LibreHardwareMonitorLib]

- Using the unmodified NuGet binary inside an MIT app is permitted. Obligation: notice + MPL-2.0 text + where to get the source (repository URL and the tag `v0.9.6`).
- Since v0.9.5 (2026-01-07) WinRing0 is replaced by PawnIO, used directly from the library [verified: https://api.github.com/repos/LibreHardwareMonitor/LibreHardwareMonitor/releases?per_page=3].
- The library embeds 14 PawnIO module blobs (`Resources\PawnIo\*.bin`: IntelMSR, AMDFamily17, RyzenSMU, LpcIO, SmbusI801, ...) [verified: https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/LibreHardwareMonitorLib/LibreHardwareMonitorLib.csproj]. PawnIO.Modules is LGPL-2.1 [verified: https://github.com/namazso/PawnIO.Modules; LibreHardwareMonitor THIRD-PARTY-NOTICES.txt]. NoiseTrace therefore redistributes LGPL-2.1 material inside an MPL DLL. The blobs are loaded into the PawnIO driver, not linked into our process. Handle as LGPL redistribution anyway: notice, LGPL-2.1 text, link to the module source at the matching version. This is the conservative reading, not a settled one.
- The PawnIO kernel driver is GPL-2.0-or-later with a special exception for "independent modules that communicate with PawnIO solely through the device IO control interface" [verified: https://github.com/namazso/PawnIO]. Do not bundle the driver in the NoiseTrace installer for v1; detect it and send the user to the official signed installer at pawnio.eu [verified: https://pawnio.eu/]. Bundling a GPL installer is arguably mere aggregation, but adds a GPL source-offer duty and silent kernel-driver installation to a privacy-first tool.
- Functional consequence: without PawnIO, consumers report no CPU temperature, CPU power, CPU frequency or motherboard (fan RPM) sensors [verified: OhmGraphite v0.36.0 notes via search, https://newreleases.io/project/github/nickbabcock/OhmGraphite/release/v0.36.0]. Some sensors also need administrator rights [verified: LibreHardwareMonitor README]. Fan RPM is central to NoiseTrace, so the degraded mode must be designed, not discovered.
- Transitive packages: HidSharp 2.6.4 is Apache-2.0 (Copyright 2010-2025 James F. Bellinger) [verified: https://www.nuget.org/packages/HidSharp/2.6.4/License]; DiskInfoToolkit, RAMSPDToolkit-NDD and BlackSharp.Core are MPL-2.0 [verified: nuget.org pages]. Upstream master (0.9.7-pre804) adds a second driver option, HAWK via BlackSharp.Driver, and targets net10.0/net11.0 [verified: csproj and README]. Re-audit on every bump.

**(b) .NET runtime in a self-contained Windows build**

- Source and library packages are MIT. Windows product binaries are not uniformly MIT: `coreclr.dll` and runtimes in single-file binaries are under the Microsoft .NET Library License, "due to extra telemetry included by .NET runtime in Windows Error Reporting crash reports"; the WPF natives are not relevant to Avalonia; "All other binaries and files are licensed with the MIT license" [verified: https://github.com/dotnet/core/blob/main/license-information.md, https://raw.githubusercontent.com/dotnet/core/main/license-information-windows.md].
- .NET Library License conditions for "Distributable Code": use it "in your applications and not as a standalone distribution"; "require distributors and external end users to agree to terms that protect it at least as much as this agreement"; indemnify Microsoft; no Microsoft trademarks in the application name; do not subject it to an "Excluded License" (one that requires source disclosure) [verified: https://dotnet.microsoft.com/dotnet_library_license.htm].
- Practical reading: redistribution with the app is allowed. State clearly that MIT covers NoiseTrace's own code and that bundled runtime files stay under their own terms; ship the .NET licence texts and `dotnet/runtime` THIRD-PARTY-NOTICES.TXT. The installer's licence page should show the third-party terms, not only MIT.
- Privacy wording: NoiseTrace sends nothing, but Windows Error Reporting may send crash data to Microsoft according to the user's OS settings. Say so.
- Self-contained apps do not roll forward to runtime security patches: "The .NET Runtime can only be upgraded by releasing a new version of the app" [verified: https://learn.microsoft.com/en-us/dotnet/core/deploying/]. Commit to re-releasing after .NET servicing updates (monthly Patch Tuesday cadence). Current: 10.0.16 of 2026-12-08; .NET 10 LTS is supported until 2028-11-14; .NET 11 STS (released 2026-11-10) ends the same day [verified: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core].
- ASP.NET Core (Kestrel) is part of the MIT-licensed .NET sources [verified: license-information.md, ".NET source uses the MIT license"].

**(c) Inno Setup 7.1.1** (2026-10-28) [verified: https://jrsoftware.org/isdl.php, https://api.github.com/repos/jrsoftware/issrc/releases/latest]

- Licence: use for any purpose including commercial; binary redistributions must keep the copyright notice and existing web-site addresses (e.g. in About boxes); do not misrepresent origin; mark modified versions [verified: https://jrsoftware.org/files/is/license.txt]. Consequence: leave the "About Setup" attribution intact and list Inno Setup in the notices (its loader stub is inside every installer).
- Commercial licences are requested from commercial users, defined as for-profit use with annual revenue above USD 5000, and "donations received ... for open-source/freeware software do count toward the revenue"; buying is "not strictly required"; "We're not requesting that non-commercial users purchase licenses" [verified: https://jrsoftware.org/isorder.php]. A no-revenue MIT project owes nothing; revisit if donations ever pass the threshold.
- CI note: the `windows-2025-vs2026` runner image preinstalls Inno Setup 6.7.1, not 7.x [verified: https://raw.githubusercontent.com/actions/runner-images/main/images/windows/Windows2025-VS2026-Readme.md]. Either build with the preinstalled 6.7.1 or install a pinned version in the workflow and verify its hash.

**(d) GPL prior art: inspiration only**

- No code, shaders, colour-map tables, icons or UI strings from Friture, Spek, Sonic Visualiser, Audacity, sndpeek or phyphox. Contributors who have read that code should implement from the cited paper or standard and say so in the PR.
- Colour maps: use ones with explicit permissive terms (matplotlib's viridis family is CC0 [from memory - unverified]) and record the origin in the source file.

### 3.3 Draft dependency-licence matrix

Versions are the latest stable on nuget.org on 2026-12-19/20. "Ships" = files end up in the user's install directory.

| Component | Verified version (date) | Licence | Ships | Obligation / note |
|---|---|---|---|---|
| NAudio (+ NAudio.Core, .Wasapi, .WinMM, .Midi) | 3.4.0 (2026-12-17); requires net9.0+; a 2.x line still gets previews | MIT | Yes | Notice. 3.x is a new major versus the 2.2.x most tutorials describe; check the API before coding. Reference only the sub-packages needed [verified: https://www.nuget.org/packages/NAudio] |
| LibreHardwareMonitorLib | 0.9.6 (2026-02-14); prerelease 0.9.7-pre804 | MPL-2.0 | Yes | Notice + MPL text + source URL at tag; see 3.2(a) |
| - HidSharp | 2.6.4 | Apache-2.0 | Yes | Licence text + copyright |
| - DiskInfoToolkit / RAMSPDToolkit-NDD / BlackSharp.Core | 2.2.2 / 1.6.4 / 1.3.3 (LHM 0.9.6 requires >= 1.1.2 / >= 1.4.2) | MPL-2.0 | Yes | Same as MPL row |
| - PawnIO.Modules (embedded blobs) | Modules 2.2 per LHM 0.9.6 notes | LGPL-2.1 | Yes (inside LHM DLL) | Notice + LGPL text + source link |
| - PawnIO driver | User-installed | GPL-2.0-or-later with IOCTL exception | No | Do not bundle; link to pawnio.eu |
| - System.Management, System.IO.Ports, Mono.Posix.NETStandard | 10.0.x / 1.0.0 | MIT (Microsoft library packages are MIT [verified: license-information.md]; Mono.Posix [from memory - unverified]) | Yes | Notice |
| Avalonia (+ .Desktop, .Skia, .Themes.Fluent, .Win32) | 12.2.2 (2026-12-15); 11.3.24 maintained in parallel | MIT | Yes | Notice. Check that no commercially licensed Avalonia add-on (Accelerate tooling) is referenced [from memory - unverified that such packages exist in the 12.x graph] |
| Avalonia.Fonts.Inter | 12.2.2 | Package MIT; Inter font is OFL-1.1 [verified: https://api.github.com/repos/rsms/inter] | Yes, if referenced | OFL text + Inter copyright line |
| SkiaSharp (+ NativeAssets.Win32) | 4.159.0 (2026-12-02) is latest; Avalonia.Skia 12.2.2 declares `SkiaSharp >= 3.119.4` [verified: https://www.nuget.org/packages/Avalonia.Skia] | MIT (wrapper); native Skia BSD-3-Clause plus bundled FreeType (FTL), libpng, expat (MIT), ICU, HarfBuzz (Old MIT), Adobe DNG SDK and others [verified: https://github.com/mono/SkiaSharp/blob/main/External-Dependency-Info.txt, partial read] | Yes | Copy SkiaSharp's own third-party notice file verbatim. Do not jump to SkiaSharp 4.x ahead of Avalonia without testing: a major-version native mismatch is a classic crash source |
| HarfBuzzSharp | 15.0.0.100 (2026-12-02) | MIT (wrapper), HarfBuzz "Old MIT" | Only if in the publish output | Avalonia.Skia 12.2.2 lists no HarfBuzzSharp dependency for net10.0; confirm from the actual publish folder |
| CommunityToolkit.Mvvm | 8.4.2 (2026-03-25) | MIT | Yes | Notice [verified: https://www.nuget.org/packages/CommunityToolkit.Mvvm] |
| Microsoft.Data.Sqlite | 10.0.16 for the .NET 10 line; 11.0.1 is newest and requires SQLitePCLRaw >= 3.0.5 | MIT | Yes | Notice [verified: https://api.nuget.org/v3-flatcontainer/microsoft.data.sqlite/index.json] |
| SQLitePCLRaw.bundle_e_sqlite3 (+ core, provider, native) | 3.0.5 (2026-07-27); 2.1.14 on the older line. Which line 10.0.16 pulls was not checked | Apache-2.0; SQLite itself public domain | Yes | Apache text + any NOTICE [verified: https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3] |
| Serilog (+ Serilog.Sinks.File) | 4.4.2 (2026-12-04) | Apache-2.0 (sink licence [from memory - unverified]) | Yes | Apache text [verified: https://www.nuget.org/packages/Serilog] |
| QRCoder | 1.10.0 (2026-12-19) | MIT | Yes | Its net8.0 group depends on `System.Drawing.Common >= 8.0.34`, which is Windows-only on modern .NET. Use `PngByteQRCode` / `SvgQRCode`, or render the module matrix with Skia; if cross-platform matters, consider generating the matrix with a dependency-free encoder [verified: https://www.nuget.org/packages/QRCoder] |
| ASP.NET Core shared framework | 10.0.16 | MIT | Yes (self-contained) | Covered by .NET notices |
| .NET runtime | 10.0.16 (2026-12-08) | MIT, except `coreclr.dll` etc. under .NET Library License on Windows | Yes (self-contained) | See 3.2(b) |
| Inno Setup | 7.1.1 (runner has 6.7.1) | Inno Setup License (permissive, attribution-preserving) | Stub only | Keep attribution; list in notices |

Verdict: nothing in the planned stack blocks MIT distribution. No GPL component is linked or bundled. The combined binary package is "MIT plus third-party terms", and the README should say that in those words.

### 3.4 THIRD-PARTY-NOTICES: content and tooling

Contents, per component: name, exact version, project URL, SPDX identifier, copyright line(s), full licence text (deduplicated: one copy of each licence text, referenced by components), plus for MPL/LGPL items the source location. Extra sections that no NuGet scanner will produce: SkiaSharp native third-party notices, PawnIO modules, Inter font, .NET runtime notices and the .NET Library License, SQLite, Inno Setup.

Placement: `THIRD-PARTY-NOTICES.md` in the repository root, copied next to the executable in both zip and installer, and reachable from the About dialog (that dialog is the "display ... where such third-party notices normally appear" for Apache 4d).

Tooling:

- `nuget-license` 4.0.21 (2026-12-14), Apache-2.0, .NET 10 tool, maintained at sensslen/nuget-license. Reads `project.assets.json` (restore first). Flags: `-i <sln|csproj>`, `-t` (transitive), `-o Table|Markdown|Json|JsonPretty`, `-fo <file>`, `-a <allowed list>`, `-ignore`, `-override`, `-mapping`, `-d <dir>` (download licence files), `--exclude-publish-false` [verified: https://www.nuget.org/packages/nuget-license, https://github.com/sensslen/nuget-license].
- `dotnet-project-licenses` (tomchavakis): last stable 2.7.1 from 2023-03-15, 3.0.0 alpha since 2022 [verified: https://www.nuget.org/packages/dotnet-project-licenses]. Treat as stale; do not adopt.
- Recommended split: the tool is the gate, the file is curated. CI runs `nuget-license -i NoiseTrace.sln -t -a allowed-licenses.json -o JsonPretty -fo artifacts/licenses.json` and fails on any licence outside the allow-list (MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, MPL-2.0, OFL-1.1). The notices file is maintained by hand from that inventory, because copyright lines, NOTICE files, native bundles and embedded blobs are not in NuGet metadata. Pin the tool in `.config/dotnet-tools.json`.
- A second CI check should diff the list of DLLs in the publish folder against the components named in the notices file, so that a new transitive dependency cannot ship unlisted.

## 4. Release hygiene checklist (state of practice, December 2026)

Repository files:

- [ ] `LICENSE` (MIT, "Copyright (c) NoiseTrace contributors") and `THIRD-PARTY-NOTICES.md`.
- [ ] `README.md` for a desktop app, in this order: one-sentence purpose; screenshot or short GIF; what it can and cannot tell you (limits first-class, not buried); download + verify instructions; SmartScreen note; requirements (Windows 10/11 x64, microphone, optional PawnIO, admin only for some sensors); 60-second quick start; privacy summary; how it works (link to docs); FAQ (antivirus flags, missing fan RPM, no microphone signal); build from source; contributing; licence + third-party notice link.
- [ ] `CHANGELOG.md` in Keep a Changelog 1.1.0 form: newest first, ISO 8601 dates, an `Unreleased` section, groups Added / Changed / Deprecated / Removed / Fixed / Security, `[YANKED]` tags, and a sentence stating SemVer adherence [verified: https://keepachangelog.com/en/1.1.0/].
- [ ] SemVer 2.0.0. The repository is at `VersionPrefix 0.9.0`; under 0.y.z "Anything MAY change at any time" [verified: https://semver.org/]. State what the public contract is for a GUI app: recording file format, SQLite schema, export formats, command-line switches. Tags `vMAJOR.MINOR.PATCH`; pre-releases `-rc.1`.
- [ ] `CONTRIBUTING.md`: build steps; coding style; inbound = outbound MIT; no code copied from GPL/LGPL/proprietary sources; new dependencies need a licence check; how to attach a recording safely (no speech).
- [ ] `CODE_OF_CONDUCT.md`: Contributor Covenant 3.0, with a real private contact. The text is CC BY-SA 4.0 and carries an attribution section [verified: https://www.contributor-covenant.org/version/3/0/code_of_conduct/]. Including it as a document does not affect the code licence.
- [ ] `SECURITY.md`: supported versions (latest release only), report via GitHub private vulnerability reporting, expected response time, threat-model scope (local HTTP server for the phone probe, driver access through PawnIO, file parsing). Enable the feature at Settings > Advanced Security > Private vulnerability reporting; an optional `.github/VULNERABILITY_REPORT.yml` customises the form [verified: https://docs.github.com/en/code-security/security-advisories/working-with-repository-security-advisories/configuring-private-vulnerability-reporting-for-a-repository].
- [ ] Issue forms in `.github/ISSUE_TEMPLATE/*.yml`: required keys `name`, `description`, `body`; optional `title`, `labels`, `assignees`, `projects`, `type`; body element types include `markdown`, `input`, `textarea`, `dropdown`, `checkboxes`, `upload`; still documented as public preview [verified: https://docs.github.com/en/communities/using-templates-to-encourage-useful-issues-and-pull-requests/syntax-for-issue-forms]. Suggested forms: bug report (app version, Windows build, audio device, hardware, PawnIO yes/no, log excerpt), "wrong diagnosis" report (exported session summary), feature request. Add `config.yml` with `blank_issues_enabled: false` and a contact link to Discussions [from memory - unverified keys].
- [ ] `.github/pull_request_template.md`: what/why, test evidence, checklist line "no third-party code copied; new dependencies and their licences listed".
- [ ] `.github/dependabot.yml` for `nuget` and `github-actions` [from memory - unverified].

CI (GitHub Actions), verified current majors:

| Action | Latest release | Use |
|---|---|---|
| actions/checkout | v7.0.1 (2026-07-20) | `@v7` |
| actions/setup-dotnet | v6.1.0 (2026-11-03) | `@v6` |
| actions/upload-artifact | v7.0.2 (2026-10-07) | `@v7` |
| actions/download-artifact | v8.0.2 (2026-10-07) | `@v8` |
| softprops/action-gh-release | v3.1.0 (2026-12-19); asset names must be unique, unverified uploads now fail | `@v3` |
| actions/attest | v4.2.2 (2026-08-04); `attest-build-provenance` is now a thin wrapper and new workflows "should use actions/attest" | `@v4` |

[verified: https://api.github.com/repos/actions/checkout/releases/latest and the equivalent endpoints for each action]

- `windows-latest` currently means Windows Server 2025 with Visual Studio 2026 (`windows-2025-vs2026`), image 20261213 has .NET SDKs 10.0.116 / 10.0.204 / 10.0.303 / 10.0.405 and 11.0.101; `-latest` labels migrate over 1-2 months [verified: https://github.com/actions/runner-images and the image readme]. Pin `runs-on: windows-2025`; the repository's `global.json` (10.0.100, `rollForward: latestFeature`) then selects a 10.0.x SDK.
- Pin third-party actions to a full commit SHA with the version in a comment; set top-level `permissions: contents: read` and raise per job [from memory - unverified; standard hardening advice].

Release workflow sketch (inputs from memory; validate against each action's README):

```yaml
on: { push: { tags: ['v*.*.*'] } }
permissions: { contents: read }
jobs:
  release:
    runs-on: windows-2025
    permissions: { contents: write, id-token: write, attestations: write }
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
        with: { global-json-file: global.json }
      - run: dotnet restore --locked-mode
      - run: dotnet test -c Release --no-restore
      - run: dotnet tool restore
      - run: dotnet nuget-license -i NoiseTrace.sln -t -a build/allowed-licenses.json
      - run: dotnet publish src/NoiseTrace.App -c Release -r win-x64 --self-contained true -o out/app   # placeholder project path
      - run: Compress-Archive out/app/* out/NoiseTrace-${{ github.ref_name }}-win-x64-portable.zip
      - run: iscc /DAppVersion=${{ github.ref_name }} installer/NoiseTrace.iss   # image ships Inno Setup 6.7.1; confirm ISCC is on PATH
      - run: Get-ChildItem out/*.zip,out/*.exe | Get-FileHash -Algorithm SHA256 |
               ForEach-Object { "$($_.Hash.ToLower())  $(Split-Path $_.Path -Leaf)" } |
               Set-Content out/SHA256SUMS.txt -Encoding ascii
      - uses: actions/attest@v4
        with: { subject-path: 'out/*.zip, out/*.exe' }
      - uses: softprops/action-gh-release@v3
        with: { draft: true, files: "out/*.zip\nout/*-setup.exe\nout/SHA256SUMS.txt" }
```

- Publish as a draft, download the assets on a clean Windows VM, verify, then publish by hand.
- Use `packages.lock.json` (`RestorePackagesWithLockFile`) so `--locked-mode` means something; `Deterministic` is already on in `Directory.Build.props`.
- Checksums: `SHA256SUMS.txt` plus README instructions (`Get-FileHash .\file -Algorithm SHA256`). GitHub's release-asset API object also carries a `digest` field [verified: https://docs.github.com/en/rest/releases/releases; the `sha256:` format is from memory - unverified]. A checksum hosted next to the download proves integrity, not origin; the attestation (`gh attestation verify`) is the origin evidence.

Unsigned binaries, stated honestly:

- Facts: with no signature the first run shows "Windows protected your PC" and the user must choose "Run anyway"; enterprise policy can remove that choice. "When a file is not signed, SmartScreen reputation must build for each new version of your files, starting with zero reputation." "EV certificates no longer bypass SmartScreen." On Windows 11, Smart App Control "will block execution of unsigned files unless the file has a positive reputation" and applies to all executables, not only downloads [verified: https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation].
- Draft README wording: "NoiseTrace releases are not code-signed. Windows SmartScreen will warn that the app is unrecognised, and the warning returns with every new version. Download only from this repository's Releases page and compare the SHA-256 value with SHA256SUMS.txt before running. On PCs with Smart App Control turned on, Windows may refuse to start unsigned programs and offers no override; NoiseTrace cannot run there until releases are signed. Do not turn off security features for this app."
- Separate risk: tools that read hardware sensors through kernel drivers draw antivirus attention; WinRing0 was flagged by Defender, which is why LibreHardwareMonitor moved to PawnIO [verified: OhmGraphite notes via search; Gamers Nexus coverage via search]. Add an FAQ entry and never ask users to add exclusions.
- Paths to signing later: Microsoft Artifact Signing (formerly Trusted Signing), from USD 9.99/month, identity validation required, reputation still accumulates over time [verified: same Microsoft page]; SignPath Foundation, free for OSS, conditions include OSI licence for all components, no proprietary components except system libraries, a "Code signing policy" page, MFA for the team, builds reproducible from the repository on CI, manual approval per release, and a fixed attribution line [verified: https://signpath.org/terms, marked draft]. Whether the .NET Library License runtime files count as "system libraries" there is an open question to ask before applying. Microsoft Store distribution avoids SmartScreen entirely but must be checked against admin/driver needs.

Privacy statement for a microphone-using app (draft points, each must be true in code):

1. Audio is processed in memory on this PC. Raw audio is written to disk only when the user presses Record, and the file location is shown.
2. No telemetry, analytics, crash upload, account or advertising. The app makes no network request unless the user turns on the update check or starts the phone probe.
3. Update check (off by default): one HTTPS GET to api.github.com; GitHub sees the IP address and a generic `User-Agent`; nothing about the PC, hardware or recordings is sent.
4. Phone probe: a local web server bound to the LAN interface only while the feature is on; session token in the QR code; audio from the phone goes to this PC only. (Engineering note: `getUserMedia()` works only in secure contexts; on plain `http://192.168.x.x` `navigator.mediaDevices` is `undefined` [verified: https://developer.mozilla.org/en-US/docs/Web/API/MediaDevices/getUserMedia], so the probe needs HTTPS with a locally generated certificate and a browser warning, or a non-microphone fallback.)
5. Hardware data collected: sensor names and values, device model strings. Exports can contain model names; serial numbers are excluded.
6. Recordings may contain speech. The app warns before recording and before export, and offers a spectrogram-only export without audio.
7. How to revoke: Windows 11 Settings > Privacy & security > Microphone > "Let desktop apps access your microphone" (Windows 10: Settings > Privacy > Microphone). Desktop apps cannot be toggled individually, Windows lists desktop apps that used the microphone, and a taskbar icon appears while it is in use [verified: https://support.microsoft.com/en-us/windows/windows-camera-microphone-and-privacy-a83257bc-e990-d54a-d212-b5e41beba857]. NoiseTrace should show its own always-visible "microphone live" indicator and a one-click stop.
8. Third parties: Windows Error Reporting may send crash reports to Microsoft under the user's Windows settings (see 3.2(b)).
9. Uninstall removes the program; state where recordings, the database and logs live and how to delete them.

Opt-in update check:

- Endpoint `GET https://api.github.com/repos/{owner}/{repo}/releases/latest` returns the most recent non-prerelease, non-draft release with `tag_name`, `html_url` and `assets[].browser_download_url` [verified: https://docs.github.com/en/rest/releases/releases].
- Unauthenticated limit: 60 requests per hour per originating IP; on exhaustion 403 or 429 with `x-ratelimit-remaining: 0`; wait until `x-ratelimit-reset` [verified: https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api]. Users behind a shared NAT can already be at zero, so failure must be silent.
- Conditional requests (`If-None-Match` with the stored `etag`) are free of the primary limit only when "correctly authorized with an Authorization header" [verified: https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api]. Never embed a token. Still send the ETag to save bandwidth.
- Policy: off by default; at most one automatic check per 24 h plus a manual "Check now"; timeout 5 s; `User-Agent: NoiseTrace/<version>` and no other identifying header (GitHub rejects requests without a User-Agent [from memory - unverified]); compare SemVer; show a link to the release page; never download or execute anything automatically.

## 5. Name check: "NoiseTrace"

| Finding | Kind | Relevance |
|---|---|---|
| "NoiseTrace: Decibel Meter", Google Play package `com.toolkk.zy.app`; marketing page lists Android and iOS, live dB, spectrum analyser, alerts, history [verified: https://www.toolkk.com/en/apps/noise-trace] | Mobile app, same broad field (sound measurement) | Closest conflict |
| "NoiseTrace 声迹" on the Apple App Store by ToneSight Studio: decibel meter, octave spectrum, recordings [verified: https://tonesight.com/] | Mobile app, same field | Closest conflict (possibly related to the previous entry; not established) |
| "NoiseTrace - Custom Sound Detector" v1.0, Android APK sold for USD 9 on itch.io [verified: https://asdfghjkm.itch.io/noisetrace] | Paid mobile app, sound recognition | Same field |
| "NoiseTrace 噪声源贡献归因台" (repo `tiezhu996/noise-source-attribution-platform`), MIT, Go + Vue, occupational-noise source attribution, 0 stars [verified: https://github.com/tiezhu996/noise-source-attribution-platform] | Open-source project, noise-source attribution | Same concept words, different audience |
| `jpjy/NoiseTrace`, Python course project on diffusion models, 0 stars, the only GitHub repository-name hit [verified: https://api.github.com/search/repositories?q=noisetrace] | Unrelated | Low |
| nuget.org and PyPI package id `noisetrace` | Both return 404 = unused [verified: https://api.nuget.org/v3-flatcontainer/noisetrace/index.json, https://pypi.org/pypi/noisetrace/json] | Free |
| Trademarks | A web search surfaced no "NOISETRACE" registration; nearby marks: NOISETRADE (live, music distribution), SOUNDTRACE (hearing-conservation software, filed 2023) [verified: search results from trademarks.justia.com] | USPTO, EUIPO and WIPO databases were not queried directly |

Assessment: no notable desktop product and no found registration, but the name is not unique in its own category. Two store-listed mobile decibel meters already use it, and unregistered use can still create rights in some jurisdictions. Consequences to expect: store-search confusion, users filing mobile-app issues in the wrong place, and a harder position if NoiseTrace ever wants a mobile companion or its own mark. Options: (a) keep the name, add a README line "not affiliated with the NoiseTrace mobile apps", and accept the risk for a non-commercial desktop tool; (b) run direct searches in USPTO, EUIPO and WIPO Global Brand Database before 1.0; (c) rename now while the cost is near zero (the repository has no public history yet). This is a product-owner decision.

## 6. Recommended policy list

1. Licence allow-list for dependencies: MIT, BSD-2-Clause, BSD-3-Clause, ISC, Apache-2.0, MPL-2.0 (unmodified binaries only), OFL-1.1 (fonts). Anything else needs a written decision. No GPL/AGPL; no LGPL code libraries in v1.
2. Never modify MPL-licensed files in-tree. If a LibreHardwareMonitor fix is needed, contribute upstream or maintain a public fork.
3. Do not bundle kernel drivers. Detect PawnIO, explain what is lost without it, link to the official installer.
4. Every release ships `LICENSE`, `THIRD-PARTY-NOTICES.md`, and an About dialog that shows both.
5. CI gates: licence allow-list (`nuget-license`), NuGet audit (already enabled), publish-folder-versus-notices diff, locked restore.
6. Clean-room rule for GPL prior art: ideas, papers and standards only; recorded in CONTRIBUTING and the PR template.
7. Releases are reproducible from a tag by CI only; assets are portable zip + installer + `SHA256SUMS.txt` + build attestation; published from draft after a manual smoke test.
8. Unsigned status and SmartScreen / Smart App Control behaviour are stated in the README and on each release page; revisit signing at the first stable release.
9. Privacy claims are testable: an automated test asserts that no socket is opened with default settings.
10. Diagnostic language policy: the app reports "consistent with" and names component families; it never declares a part defective, and every verdict links to the evidence plot.
11. Re-verify versions in section 3.3 at implementation time; they moved by whole majors in the last 18 months.
12. Re-release within a reasonable window after each .NET 10 servicing update, because self-contained builds do not pick up runtime patches.

## 7. Open items

- Which sensors LibreHardwareMonitorLib 0.9.6 returns on real hardware without PawnIO and without elevation (GPU via vendor APIs is expected to work; CPU temperature and motherboard fan RPM are expected to be missing).
- Whether an unsigned NoiseTrace build starts at all on a Windows 11 machine with Smart App Control enabled.
- Antivirus reaction to the published folder (LibreHardwareMonitorLib with embedded PawnIO modules) on VirusTotal-class scanners and Defender.
- Actual contents of the self-contained publish folder: is `libHarfBuzzSharp.dll` present, which SkiaSharp version resolves under Avalonia 12.2.2, which SQLitePCLRaw line Microsoft.Data.Sqlite 10.0.16 pulls.
- NAudio 3.4.0 API differences from 2.x for WASAPI capture.
- Legal review of: LGPL module blobs inside the MPL DLL, the .NET Library License "agree to terms" clause for an MIT-licensed installer, and the name.

## Sources

Prior art and user practice
- https://github.com/tlecomte/friture
- https://api.github.com/repos/tlecomte/friture/releases/latest
- https://api.github.com/repos/alexkay/spek
- https://api.github.com/repos/sonic-visualiser/sonic-visualiser
- https://api.github.com/repos/sonic-visualiser/sonic-visualiser/releases/latest
- https://api.github.com/repos/audacity/audacity
- https://github.com/audacity/audacity/blob/master/LICENSE.txt
- https://api.github.com/repos/phyphox/phyphox-android
- https://api.github.com/repos/woheller69/audio-analyzer-for-android
- https://api.github.com/repos/game1024/OpenSpeedy
- https://www.hwcooling.net/en/occt-v15-adds-graphics-cards-coil-whine-detection-feature/
- https://www.tomshardware.com/pc-components/gpus/occt-version-15-adds-coil-whine-detection-that-doesnt-require-a-microphone-popular-stress-tester-gets-genius-new-feature-to-silence-your-pc (headline only; body not retrievable)
- https://www.ocbase.com/
- https://hackaday.com/2026/09/01/crowdsourcing-an-investigation-into-coil-whine/
- https://techfuelhq.com/tools/coil-whine-analyzer/
- https://api.github.com/repos/iBlessi/coil-whine-db
- https://shattered.io/fix-gpu-coil-whine-rtx-50-rx-9000-12-steps-2026/
- https://api.github.com/search/repositories?q=coil+whine&sort=stars&per_page=30
- https://api.github.com/search/repositories?q=fan+noise+microphone+spectrum+pc+diagnosis&per_page=20
- Search-result summaries only (pages not opened): qsl.net/dl4yhf, baudline.com/download.html, en.wikipedia.org/wiki/Baudline, gewang.com/software/sndpeek, sillanumsoft.org, f-droid.org (woheller69 analyser), nzxt.com coil-whine explainer, techpowerup.com thread 311229, r/buildapc mirror, hn.svelte.dev/item/42217017, newreleases.io OhmGraphite v0.36.0

Research
- https://www.mathworks.com/help/signal/ug/order-analysis-of-a-vibration-signal.html
- https://dcase.community/challenge2025/task-first-shot-unsupervised-anomalous-sound-detection-for-machine-condition-monitoring
- https://zenodo.org/records/3384388
- Search-result summaries only: arxiv.org/pdf/1909.09347 (MIMII), arxiv.org/pdf/1908.03299 (ToyADMOS), Randall and Antoni 2011 (MSSP 25, 485-520)

Licensing
- https://www.mozilla.org/en-US/MPL/2.0/
- https://www.mozilla.org/en-US/MPL/2.0/FAQ/
- https://www.apache.org/licenses/LICENSE-2.0
- https://spdx.org/licenses/LGPL-2.1-only.html
- https://www.gnu.org/licenses/gpl-faq.html
- https://openfontlicense.org/ofl-faq/
- https://github.com/dotnet/core/blob/main/license-information.md
- https://raw.githubusercontent.com/dotnet/core/main/license-information-windows.md
- https://dotnet.microsoft.com/dotnet_library_license.htm
- https://learn.microsoft.com/en-us/dotnet/core/deploying/
- https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- https://jrsoftware.org/files/is/license.txt
- https://jrsoftware.org/isorder.php
- https://jrsoftware.org/isdl.php
- https://api.github.com/repos/jrsoftware/issrc/releases/latest
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor
- https://api.github.com/repos/LibreHardwareMonitor/LibreHardwareMonitor/releases?per_page=3
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/THIRD-PARTY-NOTICES.txt
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/LibreHardwareMonitorLib/LibreHardwareMonitorLib.csproj
- https://github.com/namazso/PawnIO
- https://github.com/namazso/PawnIO.Modules
- https://pawnio.eu/
- https://github.com/mono/SkiaSharp/blob/main/External-Dependency-Info.txt
- https://api.github.com/repos/rsms/inter
- https://github.com/sensslen/nuget-license

Packages (nuget.org)
- https://www.nuget.org/packages/NAudio
- https://www.nuget.org/packages/LibreHardwareMonitorLib
- https://www.nuget.org/packages/HidSharp and https://www.nuget.org/packages/HidSharp/2.6.4/License
- https://www.nuget.org/packages/RAMSPDToolkit-NDD
- https://www.nuget.org/packages/DiskInfoToolkit
- https://www.nuget.org/packages/BlackSharp.Core
- https://www.nuget.org/packages/Avalonia and https://api.nuget.org/v3-flatcontainer/avalonia/index.json
- https://www.nuget.org/packages/Avalonia.Skia
- https://www.nuget.org/packages/Avalonia.Fonts.Inter
- https://www.nuget.org/packages/SkiaSharp
- https://www.nuget.org/packages/HarfBuzzSharp
- https://www.nuget.org/packages/CommunityToolkit.Mvvm
- https://www.nuget.org/packages/Microsoft.Data.Sqlite and https://api.nuget.org/v3-flatcontainer/microsoft.data.sqlite/index.json
- https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3
- https://www.nuget.org/packages/Serilog
- https://www.nuget.org/packages/QRCoder
- https://www.nuget.org/packages/nuget-license
- https://www.nuget.org/packages/dotnet-project-licenses

Release hygiene
- https://keepachangelog.com/en/1.1.0/
- https://semver.org/
- https://www.contributor-covenant.org/ and https://www.contributor-covenant.org/version/3/0/code_of_conduct/
- https://docs.github.com/en/code-security/security-advisories/working-with-repository-security-advisories/configuring-private-vulnerability-reporting-for-a-repository
- https://docs.github.com/en/communities/using-templates-to-encourage-useful-issues-and-pull-requests/syntax-for-issue-forms
- https://api.github.com/repos/actions/checkout/releases/latest
- https://api.github.com/repos/actions/setup-dotnet/releases/latest
- https://api.github.com/repos/actions/upload-artifact/releases/latest
- https://api.github.com/repos/actions/download-artifact/releases/latest
- https://api.github.com/repos/softprops/action-gh-release/releases/latest
- https://api.github.com/repos/actions/attest/releases/latest
- https://api.github.com/repos/actions/attest-build-provenance/releases/latest
- https://github.com/actions/runner-images
- https://raw.githubusercontent.com/actions/runner-images/main/images/windows/Windows2025-VS2026-Readme.md
- https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation
- https://learn.microsoft.com/en-us/windows/security/operating-system-security/virus-and-threat-protection/microsoft-defender-smartscreen/
- https://learn.microsoft.com/en-us/azure/artifact-signing/overview
- https://signpath.org/terms
- https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api
- https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api
- https://docs.github.com/en/rest/releases/releases
- https://support.microsoft.com/en-us/windows/windows-camera-microphone-and-privacy-a83257bc-e990-d54a-d212-b5e41beba857
- https://developer.mozilla.org/en-US/docs/Web/API/MediaDevices/getUserMedia

Name check
- https://api.github.com/search/repositories?q=noisetrace
- https://www.toolkk.com/en/apps/noise-trace
- https://tonesight.com/
- https://asdfghjkm.itch.io/noisetrace
- https://github.com/tiezhu996/noise-source-attribution-platform
- https://api.nuget.org/v3-flatcontainer/noisetrace/index.json (404)
- https://pypi.org/pypi/noisetrace/json (404)
- Search-result summaries only: trademarks.justia.com (NOISETRADE, SOUNDTRACE)
