# Test report

NoiseTrace 0.11.0, 21 December 2026. Everything here was run on **one desktop PC** (Intel processor, NVIDIA graphics card, 32 GB,
Windows 11), release build. **No microphone and no phone were connected.** The report of 0.10.0 is kept in
[evaluation/results/0.10.0](../0.10.0/TEST_REPORT.md).

| Kind of data | Meaning |
|---|---|
| Simulated | Synthetic sound and invented sensor values with a known right answer |
| Hybrid | A real recording with invented sensor values. Counts as simulated for any claim about hardware |
| Real recording | Recorded by other people, published under an open licence, without sensor values |
| Processed recording | A real recording made harder on purpose: phone codec, distance, other sounds |
| Real interface | Real Windows drivers, sensors, decoders, browsers or Android emulators on this PC |

These kinds are never added up below. **None of the numbers says how often NoiseTrace is right on real PCs.** No recording of a real
noisy PC with sensor values from the same moment was available.

## In short

| | 0.10.0 | 0.11.0 | |
|---|---|---|---|
| Right part named, new locked cases (simulated) | 23 of 39 (59 %) | **37 of 39 (95 %)** | better, almost only because of hard disks |
| Clear noise overlooked, same cases | 12 of 54 (22 %) | **0 of 54** | better |
| Ordinary PC reported as noisy, same cases | 17 of 40 (43 %) | **9 of 40 (23 %)** | better, still too many |
| One part named without evidence, same cases | 9 of 55 (16 %) | **6 of 55 (11 %)** | not clearly different |
| Right part named, hybrid, first locked set | 14 of 32 (44 %) | **20 of 32 (63 %)** | better, few recordings |
| Sound described completely right, 61 real recordings | 38 (62 %) | **44 (72 %)** | better |
| Something wrong in the description of the sound, simulated, first set | 23 of 153 (15 %) | **30 of 153 (20 %)** | **worse** |

## What was wrong with the numbers of 0.10.0

Its report said "0 of 74 false alarms" and "53 of 66 right". The scoring was too kind: it accepted a name whenever the case listed it as
acceptable, also where the data could not show the source; it ignored sets of candidates; and it let "a fan" pass for a whining graphics card.
Scored strictly, the same version on the same cases named the right part in 52 of 66. Where the data could not show the source, it named one
wrong part, one set of candidates that did not fit, two that did, and three times only a kind of source. It overlooked 9 of 123 clear noises
instead of 4, because "the PC itself is not conspicuous" had passed as a justified refusal. The original files are unchanged. The present
rules are in [evaluation/README.md](../../README.md).

## How the diagnosis was measured

1. The former locked set was opened, its misses were studied, and the diagnosis was improved and frozen.
2. 323 new locked cases ran **once**: 153 simulated, 65 hybrid, 61 real and 44 processed recordings. 0.10.0 and 0.9.0 ran on the same cases.
3. The summary showed two weak points: half of the ordinary PCs were still reported, and most hard disks were missed. These cases were
   opened and count as development since then. The diagnosis was changed and frozen again.
4. Another author, who knew neither the analysis nor the earlier cases, wrote 94 further cases: 40 ordinary PCs, 20 with a hard disk that can
   be named, 10 in which a disk is present but not to blame or not to be proven, and 24 other moderate noises. They ran on the final version.

Nothing in the diagnosis was changed after step 4. Every run is listed in [locked-runs.md](../locked-runs.md). Three things
to know:

- After step 4 one rule of the **scoring** was corrected for all versions alike. "Mostly sounds from the surroundings" had counted as right for
  an ordinary PC in the old wording and as a false alarm in the new one. Both are counted apart now (8 of 40 in 0.10.0 and in 0.11.0).
  With the uncorrected rule 0.11.0 would show 17 of 40 reported PCs, as many as 0.10.0.
- The labels of three real recordings that were meant to be locked became visible during development. They were moved to the development
  part before any run.
- The cases and the diagnosis were written by AI agents. They were kept apart, but may think alike.

### New locked cases: everyday PCs, disks, moderate noises (94, simulated, final version)

| Measure | 0.11.0 | 95 % interval | 0.10.0 | 0.9.0 |
|---|---|---|---|---|
| Right part, where the data allow one | **37 of 39 (95 %)** | 83–99 % | 23 (59 %) | 22 (56 %) |
| Refused although the data allow one | 2 of 39 (5 %) | 1–17 % | 15 (38 %) | 17 (44 %) |
| Wrong source, where the data allow one | 0 of 39 | 0–9 % | 0 | 0 |
| **One part named without evidence** | 6 of 55 (11 %) | 5–22 % | 9 (16 %) | 15 (27 %) |
| – of these right by luck | 1 | | 0 | 3 |
| Several reasonable candidates | 2 of 55 (4 %) | 1–12 % | 2 | 0 |
| Several candidates or a kind of source that do not fit | 4 of 55 (7 %) | 3–17 % | 4 | 0 |
| **Wrong attribution** in the headline, all cases | 9 of 94 (10 %) | 5–17 % | 13 (14 %) | 12 (13 %) |
| Main source among the named or hinted ones | 42 of 51 (82 %) | 70–90 % | 28 (55 %) | 27 (53 %) |
| No source named, all cases | 44 of 94 (47 %) | 37–57 % | 54 (57 %) | 57 (61 %) |
| – of these justified | 41 of 44 (93 %) | 82–98 % | 31 of 54 | 31 of 57 |
| Clear noise overlooked | 0 of 54 | 0–7 % | 12 (22 %) | 16 (30 %) |
| **Ordinary PC reported as noisy** | 9 of 40 (23 %) | 12–38 % | 17 (43 %) | 14 (35 %) |
| – of these with a source in the headline | 8 of 40 (20 %) | 10–35 % | 13 (33 %) | 11 (28 %) |

**The 95 % must not be taken for a general rate.** 22 of the 39 nameable cases are hard disks, because they were the weak point; of these
0.11.0 finds 20, 0.10.0 found 7. The other 17 are clear cases that all versions solved, except for one miss of 0.10.0.

### First locked set

The first run was made before the last changes. The final version ran once more on what had not been opened.

| Measure | 0.9.0 | 0.10.0 | 0.11.0, first run | Without the opened cases: first run → final |
|---|---|---|---|---|
| Simulated: right part | 37 of 71 (52 %) | 38 of 71 (54 %) | **53 of 71 (75 %)** | 49 → 48 of 55 |
| Simulated: one part without evidence | 18 of 82 | 6 of 82 | 7 of 82 | 1 → 1 of 45 |
| Simulated: wrong attribution | 17 of 153 | 7 of 153 | 7 of 153 | |
| Simulated: clear noise overlooked | 21 of 121 | 16 of 121 | 6 of 121 | 3 → 5 of 100 |
| Simulated: ordinary PC reported | 17 of 32 | 17 of 32 | 15 of 32 | opened |
| Hybrid: right part | 12 of 32 (38 %) | 14 of 32 (44 %) | **20 of 32 (63 %)** | 14 → 15 of 19 |
| Hybrid: one part without evidence | 5 of 33 | 0 of 33 | 0 of 33 | 0 → 0 of 20 |
| Hybrid: wrong attribution | 4 of 65 | 1 of 65 | 0 of 65 | |
| Hybrid: clear noise overlooked | 5 of 55 | 2 of 55 | 1 of 55 | 1 → 2 of 39 |
| Hybrid: ordinary PC reported | 4 of 10 | 4 of 10 | 4 of 10 | opened |

Right parts per source in the first run:

| Source | Simulated: 0.10.0 → 0.11.0 | Hybrid: 0.10.0 → 0.11.0 |
|---|---|---|
| Whining graphics card | 6 → **14** of 15 | 2 → 2 of 2 |
| Hard disk | 3 → 4 of 15 | 1 → **6** of 13 |
| All others | 29 → 35 of 41 | 11 → 12 of 17 |

The 13 hybrid disk cases use only three recordings, nine of them the same one, so they are far from 13 independent ones. In 0.10.0 the drop from
63 % to 50 % on hybrid cases came from disks alone: the headline went to a tone without a source, and no rule linked the level to the disk.
On these opened cases the final version finds 9 of 15 simulated and 7 of 13 hybrid disks, which proves nothing, because it was changed on them.

### Real recordings, only the description of the sound

**This says nothing about hardware diagnosis.** One particular part was named in 0 of 105 recordings, as it should be (0.9.0: 9).

| Character | Real (61): recognised | 0.10.0 | Reported although absent | Processed (44): recognised | 0.10.0 |
|---|---|---|---|---|---|
| High tone | 7 of 9 | 7 | 0 | 6 of 9 | 6 |
| Low tone | 20 of 22 | 16 | 0 | 17 of 18 | 15 |
| Hum | 9 of 11 | 8 | 0 | 8 of 10 | 6 |
| Rushing air | 24 of 28 | 23 | 1 | 14 of 19 | 13 |
| **Regular clicks** | **0 of 2** | 0 | 2 | **0 of 3** | 0 |
| Irregular clicks | 17 of 18 | 14 | 2 | 8 of 11 | 6 |
| Changing sound | 10 of 10 | 10 | 0 | 6 of 8 | 6 |
| All right, nothing wrong | 44 (72 %) | 38 (62 %) | | 24 (55 %) | 18 (41 %) |

Eight of the 61 are machines of the MIMII data set, whose makers mixed them with factory noise. Regular ticking was not recognised in any
of the few new recordings that have it. The labels come from descriptions and spectra; nobody listened to the recordings.

### Better

| Weak point of 0.10.0 | Before | Now | |
|---|---|---|---|
| Hybrid cases | 14 of 32 | 20 of 32 | 7 better, 1 worse, p = 0.07 |
| Hard disks, newest set | 7 of 22 | 20 of 22 | |
| Hum recognised, real and processed recordings | 14 of 21 | 17 of 21 | few cases |
| Irregular clicks recognised, real and processed recordings | 20 of 29 | 25 of 29 | **in simulated cases still 4 of 21** |
| Ordinary PCs reported, newest set | 17 of 40 | 9 of 40 | 9 better, 1 worse, p = 0.02; not solved |
| Wrong weak hints | 24 of 153 simulated, 10 of 61 real | 22 of 153, 6 of 61 | |

### Worse

- Something wrong is said about the sound in 30 instead of 23 of 153 simulated cases of the first set (p = 0.04), mostly "changing sound" where the label
  has none (18 instead of 12 of 58). In the newest set it is 35 instead of 32 of 54.
- High tones are recognised in 28 instead of 31 of 54 simulated and 10 instead of 12 of 15 hybrid cases.
- One part was named without evidence in 7 instead of 6 of 82 simulated cases of the first set.
- The rule that soft fan tones are normal has a price: in the rest of the first set the final version overlooks 7 clear noises; before that rule it was 4.
  0.10.0 overlooked 12, but none of them in a hybrid case, where it is 2 now.
- Of 20 real recordings of PC parts none gets a hint at the source any more; it was 1.

### Development cases and worse readings

These cases were used for tuning and prove nothing; they show that nothing broke. Former locked set: 58 of 66 simulated and 14 of 16 hybrid cases
right (0.10.0: 52 and 7), 0 of 17 ordinary PCs reported (0.10.0: 5).

The same 257 cases with spoilt readings, final version:

| Readings | Right part (119 cases) | Only the kind | Wrong where nameable | Named without evidence (138 cases) |
|---|---|---|---|---|
| Every 4 s only | 100 | 5 | 1 | 1 |
| 3 s late | 95 | 5 | 0 | 2 |
| Noisy | 100 | 5 | 0 | 3 |
| Without fan speeds | 76 | 15 | 0 | 0 |

### Leakage and other checks of the diagnosis

| Check | Result |
|---|---|
| The analysis refers to the simulator or to the cases | no, checked by a test |
| Names and order of the sensors, name of the recording changed | same conclusions. **This test found a real defect:** equally supported sources changed places with the order of the sensors |
| Sound 12 dB louder or quieter | same conclusions |
| Sound of one recording with the readings of another | no part named |
| A drive that Windows reports as solid-state, busy while something else makes the noise | never named |

## Recordings

200 real recordings, 108 of them new: 53 from the Internet Archive, 34 from Zenodo (among them MIMII, FSD50K, DEMAND, RealDESED), 13 from
Wikimedia Commons, 8 from Work With Sounds. All 200 checksums were verified again. Licences: public domain, CC0, CC BY, CC BY-SA. 47 of the new ones are
for development, 61 locked; no uploader, data set or device is on both sides. Sites that forbid automated access or whose licence does not fit
were left out (BigSoundBank, Mendeley Data, MIMII DUE and DG).

**Not found under a suitable licence:** PC power supplies, laptop chargers, coil whine, water pumps of PCs. Only five new recordings contain a
hard disk.

## Automated tests

`build.ps1`: 0 warnings, 0 errors. `test.ps1`: **1505 tests passed, 0 failed.** With `-IncludeHardware` 14 more passed and 2 were skipped because
they need a microphone.

| Project | Passed | Project | Passed |
|---|---|---|---|
| Core | 22 | Engine | 76 |
| Audio | 157 + 5 | Storage | 123 |
| Dsp | 219 | Reporting | 92 |
| Hardware | 143 + 6 | Probe | 74 + 3 |
| Statistics | 123 | Charts | 124 |
| Analysis | 175 | App | 100 |
| Simulation | 77 | | |

The App tests take ten minutes, because they go through every control and really measure in the guided tests.

When all projects ran at once on a busy PC, two tests failed now and then. They expected a certain speed of the PC (four rounds in four seconds, clocks aligned
before the first sound). They wait for the condition now; three complete runs of everything but App passed afterwards.

## Quality check

Agents that had not written the code looked for defects. What they found was repaired; most repairs are guarded by tests.

| Area | Checked with | Found and repaired |
|---|---|---|
| Sound capture | Scripted drivers and sources: gap of 15 minutes, another microphone in the middle, invalid samples, a driver that never returns | 5 defects, among them two sources mixed into one recording and a stop button that hung |
| Pairing of phones | Broken and random messages, silent connections, clocks that jump by hours, replay and guessing | 3 defects. Nobody got access. Strangers in the same network can still prevent a pairing |
| Privacy | Library searched byte by byte after deleting 40 recordings; exports searched for 31 terms, except WAV files | names of deleted recordings stayed in the index; short names, folder names and the time zone were not hidden |
| Network | ports and connections of the running app watched for 18 s; files that point to network addresses imported | no connection |
| Long runs | 25 minutes twice, with recording | nothing: no lost blocks, memory constant at 174 to 180 MB |
| Crash | app killed five times while recording and twice while importing; damaged and locked settings | every recording recovered; two defects of the settings |
| Failing sensors | readings that hang, throw, or return nonsense | nothing |
| Every control in 15 situations | a test uses each button, switch and list and looks for an answer | dead controls and controls disabled without a reason |
| Simulated label | demo entered and left in every order, files and phone opened in the demo | real sound could appear as simulated, demo results stayed visible without a label |
| Layout and texts | 16 situations, two languages, sizes from 900 × 560 to 2560 × 1400; about 105 pictures looked at | texts cut off or touching, names that did not follow the language |
| Contrast | all pairs of text and background | several below 4.5 to 1, the lowest 2.9 to 1 |

Not checked: a really full disk, a power cut, sleep of a real PC, a real screen reader, high-contrast mode.

## Performance

Real window, Demo Mode, live monitor with all charts, three runs of 45 s per version in turns. Percentages are of **one** of 20 logical processors.

| | 0.11.0 | 0.10.0 |
|---|---|---|
| Processor time | 18.8 to 21.1 % | 14.2 to 19.1 % |
| Memory | 323 MB | 322 to 324 MB |
| Waterfall pictures per second | 20 | 20 |
| Lost audio blocks | 0 | 0 |
| Processor cycles on fixed cores, million per second, four runs | 634, 971, 949, 866 | 626, 593, 917, 933 |

0.11.0 took a little more processor time in all three pairs. The cycles, which do not depend on the clock rate, scatter more than the versions differ, so
a small increase can neither be shown nor ruled out. The window appears after 0.8 to 0.9 s.

**Correction to the report of 0.10.0:** it said that 0.10.0 needs about four points more than 0.9.0. Measured in processor cycles on fixed cores,
both versions need the same (646 and 645 million per second, five runs each).

The effect on the frame rate of a real game was **not measured**.

## Android app

Only texts changed since 0.10.0.

| What | Result |
|---|---|
| Unit tests on the PC, some of them against the real desktop server | 39 passed |
| Lint | 0 findings |
| The published APK (shrunk code) on an emulator with Android 17 | installed and started; scanned the QR code through the emulated camera, showed the same digits as the PC, sent 8 s of the emulated microphone without a gap, recorded, and the PC received the recording; no crash |
| Size | 1.9 MB |
| Instrumented tests on emulators with Android 17 and 8.0 | passed with 0.10.0, not repeated |
| **Real phones** | **not tested**: microphones, Wi-Fi, firewall, calls, battery |

## Installation and release files

| Step | Result |
|---|---|
| 0.10.0 installed silently without administrator rights, then 0.11.0 over it | exit code 0 twice; one entry under "Installed apps", no files of the old version left; starts in 0.8 s and closes |
| Silent removal | program folder, start menu entry and "Installed apps" entry gone, user data kept |
| Portable ZIP unpacked to a path with spaces and Chinese characters | starts, Demo Mode runs, a sound file given on the command line is imported and analysed; data stays in its own folder |
| A recording made with 0.10.0 | opens and is analysed again in 0.11.0. The index of the library is rebuilt once |
| Operated in a real window at 200 % scaling through the Windows accessibility interface | demo, chart help, recording, marking, opening the result, export panel, spectrum, files, leaving the demo, real sensors of this PC found again |
| Source archive built in another folder with spaces and Chinese characters | 0 warnings, 0 errors; tests of all projects but App, see above for the two that depended on speed |
| Traces of this PC in the release files | none found by `build\check-private.ps1` |
| Back to an older version | 0.10.0 and 0.9.0 lie in `release\archive` with their checksums |

These steps ran on a package with the same program code; afterwards only tests and documents changed. They were run by a development tool whose container may
redirect registry and AppData access, so one installation by hand is still worthwhile. The wizard pages, the question about deleting data and SmartScreen were
not seen. Reading the interface through the accessibility interface fails now and then while a list changes, in 0.10.0 as well; a second attempt succeeds.

## Measured with earlier versions

The code behind these has not changed, and the tests that guard it pass.

| What | Measured |
|---|---|
| Real encoded files: WAV (also µ-law and RF64), MP3, AAC, FLAC up to 192 kHz, WMA, MKV, WebM, Ogg Vorbis, Ogg Opus | read; frequency, level and channel checked for the main ones |
| One hour of sound | read in 38 to 66 s, analysed in 6 to 7 s |
| Quietest steady tone found in 95 % of frames, tone-to-noise ratio | -4 dB at 250 Hz, -6 dB at 1 kHz, -12 dB at 4 kHz, -20 dB at 12 kHz |
| Unrelated data that look related, 4000 simulated recordings per kind | moderate or above: 0 to 2.2 % |
| WASAPI capture through loopback | tone reproduced, 0 glitches, time stamps within 8 µs RMS |
| Graphics card power, load, temperature, fan, clocks | match `nvidia-smi` |

## Not tested on real devices

Microphones, phones, Wi-Fi, firewall, laptops with battery and charger, AMD and Intel graphics, PawnIO, RTSS with a game, Windows 10, several
monitors. No person who does not know the project has used it. The list to work through is
[docs/HARDWARE_CHECKLIST.md](../../../docs/HARDWARE_CHECKLIST.md).
