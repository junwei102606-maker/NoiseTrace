# Test report

NoiseTrace 0.12.0, 22 December 2026. Everything here was run on **one desktop PC** (Intel processor, NVIDIA graphics card, 32 GB, Windows 11). **No microphone and no phone were
connected.** Older reports are kept: [0.11.0](evaluation/results/0.11.0/TEST_REPORT.md), [0.10.0](evaluation/results/0.10.0/TEST_REPORT.md).

| Kind of data | Meaning |
|---|---|
| Simulated | Synthetic sound and invented sensor values with a known right answer, or a pretended device |
| Hybrid | A real recording with invented sensor values. Counts as simulated for any claim about hardware |
| Real recording | Recorded by other people, published under an open licence, without sensor values |
| Processed recording | A real recording made harder on purpose: phone codec, distance, other sounds |
| Real interface | Real Windows drivers, sensors, decoders, browsers or Android emulators on this PC |

These kinds are never added up below. **None of the numbers says how often NoiseTrace is right on real PCs, and nothing here was verified with a real microphone or phone.** The
validation centre was built to change that; [docs/REAL_DEVICE_TEST.md](docs/REAL_DEVICE_TEST.md) needs one click to start.

## In short

| New locked cases nobody had looked at | 0.11.0 | 0.12.0 | |
|---|---|---|---|
| Right part named, simulated | 16 of 26 (62 %) | **19 of 26 (73 %)** | better, observed |
| Right part named, hybrid | 7 of 14 (50 %) | **11 of 14 (79 %)** | better, observed |
| Ordinary PC reported as noisy, simulated | 8 of 25 (32 %) | **6 of 25 (24 %)** | better; supported on the larger set of the first run (16 → 8 of 45) |
| Healthy PC called worth watching or unusual, simulated | 13 of 30 (43 %) | **8 of 30 (27 %)** | better; supported on the larger set (24 → 10 of 53) |
| Wrong attribution in the headline, simulated | 3 of 66 (5 %) | **2 of 66 (3 %)** | about the same |
| Sound described completely right, 38 real recordings | 20 (53 %) | **23 (61 %)** | better, observed |
| Bothersome noise called worth watching or unusual, simulated | **30 of 34 (88 %)** | 27 of 34 (79 %) | **worse** |
| Clear noise overlooked, simulated | **2 of 41 (5 %)** | 4 of 41 (10 %) | **worse** |

"Observed" means that chance could have produced it: these are few cases.

## The comparison of versions was wrong

The comparison published with 0.11.0 called two improvements "worse" and one "none". The numbers of every version were right, the verdict was not: cases to which a measure does not apply had been counted as
misses, and numbers of hits had been compared where the denominators differ. What was repaired, the three examples and all four versions side by side are in
[evaluation/results/0.12.0](evaluation/results/0.12.0/README.md); the rules are in [evaluation/README.md](evaluation/README.md). 26 tests cover the situations named there, among them equal and
different denominators, a better rate with more errors, no case in common, missing cases, an empty denominator, a version that never answers, and very few cases.

## How the diagnosis was measured

1. Everything locked for 0.11.0 became development data. The false alarms and misses in it were worked on, then the diagnosis was frozen.
2. An author who knew neither the analysis nor any earlier case wrote 185 cases and used 38 new recordings: 130 simulated, 35 hybrid, 38 real, 20 processed.
3. The first attempt **ended with an exception**: a PC with two fans of the same kind. That was a defect a user could have met. It was repaired before any result was seen.
4. First run on all 223 cases: ordinary PCs reported 8 instead of 16 of 45, but the right part named in 33 instead of 38 of 58, and 55 instead of 64 of 72 bothersome noises pointed out. **The lower number of
   false alarms had been bought with misses.**
5. 64 simulated cases, those with odd numbers, were opened. They showed that recordings below two minutes were never compared with the readings, that evenly spaced repeats could not count as evidence, and that
   the first device of a kind was compared even when it was idle. This was repaired and the diagnosis frozen again.
6. Final run on the 159 cases that had stayed locked. The table above is this run. Nothing in the diagnosis was changed afterwards.

Every run is listed in [locked-runs.md](evaluation/results/locked-runs.md). Cases, labels and diagnosis were made by AI agents that were kept apart but may think alike. Nobody listened to the recordings.

### Worse than 0.11.0

- Bothersome noises that are not pointed out: 7 of 34 instead of 4. Mostly soft hum of fans and transformers, soft crackling of a disk, and single knocks. In the first run on all cases this was the one setback
  supported by statistics (p = 0.004).
- Clear noises overlooked: 4 of 41 instead of 2.
- A wrong part with moderate support somewhere in the report, not in the headline: 7 of 66 instead of 4.
- One wrong attribution in 35 hybrid cases, none before.

### Robustness

| Check | Result |
|---|---|
| 257 development cases with readings every 4 s, 3 s late, noisy, without fan speeds | right part in 101, 97, 99 and 76 of 119 (undisturbed: 106); wrong in 1, 1, 1 and 0 of all |
| The same cases with a second, idle device of every kind | as many right as without. Before the repair it was about half |
| Unrelated sounds and readings, 2000 simulated recordings of 60 to 240 s per kind, 24 pairs each | any connection reported as moderate in 0 to 3 % of recordings, as strong in at most 0.4 % |
| A true change of 6 dB, recordings of 100 s | found in 96 %; with the rules of 0.11.0 never |
| The analysis refers to the simulator or to the cases | no, checked by tests |
| The same recording with every possible answer to "What do you hear?" | identical results; no trace of the answer in any stored file |

## Validation centre

| Part | How it was tested | Kind |
|---|---|---|
| Runner and 25 checks of PC, microphone, sensors, speed, storage | no microphone, permission refused, microphone busy, silent, unplugged at every stage, clock drift, lost sound, missing, frozen and failing sensors, full disk, failing export, a check that hangs, cancelling at 12 points, pausing, a crash, damaged files. After every run nothing may be left: no microphone, no recording, no file | Simulated |
| Quick validation in the window on this PC | 7 checks passed; 4 were "not connected", because there is no microphone, and were not counted as passed | Real interface |
| Full validation, noise test and sound check in Demo Mode | walked through automatically: 29 of 33 passed, 1 needs attention, 3 not run (nothing can be unplugged or minimised there) | Simulated |
| Test sounds | in simulated rooms: frequency error at most 0.002 %, delay within 0.3 ms, automatic gain, band limits, overload and wrong sample rates recognised. Silent within 0.1 s after stopping | Simulated |
| Real loudspeakers | one tone of 0.2 s at −60 dBFS, volume of Windows unchanged | Real interface |
| Phone, PC side | scripted phone on a network with delay, jitter, stalls, breaks; phones that vanish, lie or flood | Simulated |
| Phone, Android app | all 11 steps on an emulator with Android 17, short and in full length. **Nothing passed, as it should be: an emulator is no phone** | Real interface |
| Packages | 16 combinations of options with 20 kinds of private data planted in every field, and the real names, addresses and paths of this PC: nothing found in the files. 360 damaged files, wrong versions, an unpacking bomb: no exception | Simulated |
| Tool for packages | 500 generated packages, hostile texts, repeated and damaged ones, both languages; started as a single file without .NET | Simulated |

Found and repaired while putting the parts together: noise in the room was taken for distortion of the loudspeaker; the QR code lay below the visible part of a low window; feedback given later followed
other rules than during the run; checks that need the agreed volume could be chosen without it.

## Automated tests

Built from the source archive in another folder: 0 warnings, 0 errors. **1957 tests, 1957 passed**, in 12 minutes with five projects at a time.

| Project | Passed | Project | Passed | Project | Passed |
|---|---|---|---|---|---|
| Verification | 322 | Hardware | 143 | Reporting | 92 |
| Dsp | 219 | Statistics | 137 | Probe | 80 |
| Analysis | 193 | Charts | 124 | Simulation | 77 |
| Audio | 168 | Storage | 123 | Engine | 76 |
| App | 155 | | | Evaluation, Core | 26 + 22 |

Three more entries are no tests but helpers that are only started by others or by hand.

Tests with the real interfaces of this PC, run separately: 19 passed, **2 skipped, because there is no microphone**.

This was not the first attempt. The two runs before had 3 and 1 failures, all in the validation centre and all only while the PC was busy:

- **A wrong verdict.** On uneven Wi-Fi the phone check said "Some sound arrived in the wrong order" and asked for an error report. The sound was complete and in order; its time had been corrected. It now
  says so and needs attention instead of failing.
- **A promise that was too good.** The uncertainty of the difference between the clocks of phone and PC left out the one of the network: 35 ± 83 millionths where 180 was right. It is included now, and when it is
  too large the answer is "not known" instead of "passed". The test had hidden this with an allowance, which is gone.
- **Two tests** expected fixed lengths that depend on the speed of the PC. They now compare with what really happened.

Afterwards the tests of the validation centre were run nine times, three at once: 322 of 322 every time. The tests that wait for real time can still depend on the load of a much slower PC.

## Android app

| What | Result |
|---|---|
| Unit tests on the PC, one of them against the real desktop server | 43 passed |
| Lint of the release build | 0 findings |
| Instrumented tests on an emulator with Android 17 | 9 passed |
| The published APK (shrunk code) on the emulator | installed, scanned the QR code through the emulated camera, showed the same digits as the PC, sent sound, recorded and sent the recording, went through all 11 steps of the validation. No crash |
| 0.11.0 app with the PC side of 0.12.0, and the other way round | connect and send sound; what the older side cannot do is "not supported" |
| Size | 1.9 MB |
| **Real phones** | **not tested** |

The run with the published APK found a wrong verdict: sound that arrived late after the app had come back from the background was reported as "counted twice" and failed the check. Repaired.

## Performance

Real window, Demo Mode, live monitor with all charts, three runs of 45 s per version in turns. Percentages are of **one** of 20 logical processors.

| | 0.12.0 | 0.11.0 |
|---|---|---|
| Processor time | 26.7 to 28.4 % | 23.7 to 28.5 % |
| Memory | 321 to 325 MB | 321 to 323 MB |
| Waterfall pictures per second | 20 | 20 |
| Lost audio blocks | 0 | 0 |

No difference can be seen. The table shows memory that is really in use (working set). The validation centre also counts reserved memory and therefore shows more, 638 MB at most in a quick validation. The
window appears after 0.7 to 0.8 s. The effect on the frame rate of a real game was **not measured**.

## Installation and release files

| Step | Result |
|---|---|
| 0.11.0 installed silently without administrator rights, then 0.12.0 over it | exit code 0 twice; one entry under "Installed apps", no program files of the old version left; starts and closes |
| A recording of three minutes made with 0.11.0 | opens and is analysed again in 0.12.0 |
| Silent removal | program folder and "Installed apps" entry gone, user data kept |
| Portable ZIP unpacked to a path with spaces and Chinese characters | starts, Demo Mode runs, a sound file with such a name given on the command line is analysed; data stays in its own folder |
| Tool for packages, published as one file | imports the samples and writes the report without an installed .NET |
| Validation centre operated in the real window through the accessibility interface | quick validation with export preview; phone validation shows the code, and after cancelling no network port stays open |
| Source archive built in another folder | builds with 0 warnings and 0 errors; all 1957 tests pass there |
| Traces of this PC in the release files | none found by `build\check-private.ps1` in 2130 files |
| Back to an older version | 0.11.0, 0.10.0 and 0.9.0 lie in `release\archive`; all checksums verified |

These steps were run by a development tool whose container may redirect registry and AppData access, so one installation by hand is still worthwhile. The wizard pages, the question about deleting data and
SmartScreen were not seen.

## Not tested on real devices

Microphones, loudspeaker to microphone, phones, Wi-Fi, firewall, laptops with battery and charger, AMD and Intel graphics, PawnIO, RTSS with a game, Windows 10, several monitors, screen readers. No person who
does not know the project has used it. Most of it is covered by [docs/REAL_DEVICE_TEST.md](docs/REAL_DEVICE_TEST.md), the rest is in [docs/HARDWARE_CHECKLIST.md](docs/HARDWARE_CHECKLIST.md).

What was measured with earlier versions and has not changed since (file formats, WASAPI through loopback, comparison with `nvidia-smi`, long runs) is in the
[report of 0.11.0](evaluation/results/0.11.0/TEST_REPORT.md).
