# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), versions follow
[Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.12.0]

### Added

- **Hardware Validation Center**: checks on your PC whether microphone, sensors, analysis, storage and phone work. Quick (about a minute), full (about a quarter of an hour), with a
  real noise, with soft test sounds, with the phone, or your own selection. Pause, continue and cancel at any time; every problem comes with likely causes and advice.
  "Not supported", "not connected" and "not run" never count as passed
- Test with a real noise: room, rest, noise and rest again are recorded in steps, analysed without knowing what you expect, and only then compared with what you know.
  A guess is stored as a guess, never as the right answer
- Optional test sounds for the whole chain of loudspeaker, room and microphone: frequency, delay, range, clipping, automatic gain. At most −20 dBFS, after a sample you agree to, with a
  button that ends them at once; the volume of Windows is never changed
- Phone validation from the QR code to microphone, delay, lost packets, clock, reconnection, files and the screen switched off
- `.ntverify` packages with the results, for whoever wants to help. A preview shows everything that goes in. Sound only when switched on; names, addresses, serial numbers and
  paths never. Nothing is sent
- `NoiseTrace.VerifyTool`: reads many packages, finds damaged and repeated ones, and compares devices, versions, errors and feedback as CSV and HTML
- How loud the PC itself is playing is a reading, too. The sound of a game is no longer mistaken for a part that starts with the load

### Changed

- **"Something can be heard" is no longer "something is wrong".** Results say whether a sound is normal, was found, is worth watching or is unusual, or that the evidence does not
  suffice, apart from where it comes from. Fans that get louder under load and ordinary seeks of a disk count as normal
- The recording of the empty room at the start of a test is used as the background
- Regular ticking is recognised in more recordings, also when some clicks are missing, and as something that turns when its rate follows a fan
- "Changing sound" is no longer said of ticking, nor when the hardware explains the change
- Recordings of one to two minutes are compared with the hardware readings. Until now this silently did not happen, although the app only asked for one minute
- A few evenly spaced repeats, as in a guided test, count as evidence when the sound follows every one of them
- Where a PC has several devices of a kind (processor graphics and a graphics card, several case fans), the one that works is compared, not the first in the list
- Parts that nearly always work together are named together more often instead of one of them by chance

### Fixed

- Pressing record while the last recording was still being closed was ignored
- **The comparison of versions** counted cases to which a measure does not apply as misses and compared counts instead of rates. Improvements could be called "worse". All four
  versions were compared again; see `evaluation/README.md` and `evaluation/results/0.12.0`. The old reports are unchanged

## [0.11.0]

### Added

- Results start with the reasons, what speaks against them and what to do next; the same points open every report
- Timing as evidence: electrical noise answers a load at once, fans follow the heat after a while
- Moments in which only the graphics card or only the processor works tell the two and the power supply apart
- Whether a disk has platters, and how fast they turn, read from the inventory of Windows. Solid-state drives are no longer compared,
  and a mechanical disk is found even when it is not the first one
- Evaluation with stricter scoring, paired comparison of versions, cases with worse readings, and a new locked set
- 108 more real recordings under open licences, with notes on microphone, distance, coding and other sounds (not part of the repository or the app)

### Changed

- Noise that follows the activity of a disk is attributed to it, also when single clicks cannot be told apart
- The headline speaks for the finding whose source is known when several are equally noticeable
- Soft fan tones, brief tones and small level changes that every healthy PC has are no longer reported as findings; they are listed under
  "Nothing notable", so that nobody believes they were not heard
- The headline of a guided test speaks of the tone that appeared, not of a fraction of a decibel
- "The PC itself is not conspicuous" became "changing sounds that do not follow the PC": the old wording cleared PCs that did make the noise
- A wandering pitch is no longer a hint at a fan of the PC when its fans are measured and none fits
- Voices, music and the sound of a game come with the load as well; next to them the level alone names no source
- Hum is recognised when a motor turns a little slower than the grid or the clock of the recorder is off; dense clicking is recognised
- Low tones, rushing air and changing sounds are recognised more often
- "Phone probe" is called "phone connection" everywhere, and one Chinese word is used for level
- All texts have a contrast of at least 4.5 to 1

### Fixed

- Changing the microphone during a recording mixed two sources, and readings of the demo could stay behind after it was left
- An interruption of more than ten minutes, a driver that never answers, closing the window or ending a guided test elsewhere could leave
  the recording or the test stuck
- A recording started right after the program could lack all hardware readings
- Settings could be lost when the program ended while writing them; a data folder that cannot be written is reported
- Names of deleted recordings stayed in the library index, partly received phone recordings on the disk
- Short computer names, the time zone and file names were not hidden in exports with hidden names
- A phone clock that jumps no longer shifts the sound
- Equally supported sources could be listed in a different order depending on the order of the sensors

## [0.10.0]

### Added

- Analysis of sound and video files by drag and drop, file dialog or command line: WAV, MP3, FLAC, M4A, MP4, WMA, MKV, WebM, Ogg, Opus
  and others that Windows can decode. File sessions describe the sound only and say so on every page and in every report
- List of conspicuous frequencies with the average spectrum, and comparison of two parts, for every recording
- Android app: pairing by QR code with a pinned key instead of a certificate warning, live transmission, own recordings,
  spectrum, positions of the acoustic map, reconnection without lost time
- Description of what a recording sounds like (high or low tone, hum, air, regular or single clicks, changing sounds)
- Library of 92 real recordings under open licences (not part of the repository or the app) and an evaluation with
  independent cases and a locked test set
- Start page with the three usual tasks, tones in plain words, help for reading the charts

### Changed

- The diagnosis names several parts when they fit equally well, and says so in the headline
- A sound that does not follow the load is no longer said to come from outside the PC: pumps and disks behave the same way
- Rattling is compared with the disk activity, the hiss of fans is separated from tones
- Voices, traffic or typing are reported as surroundings instead of "nothing notable"; poor recordings are no all-clear
- Fan tones are confirmed only when frequency and speed keep a constant ratio over enough readings
- Works in windows down to 900 x 560, rarely used spectrum options are folded away

### Fixed

- The 120 Hz tone of a hard disk was taken for the processor fan
- The processor was blamed when the graphics card had no readings
- Playing a file in the live view stored the current sensor readings of the PC with it
- Long gaps in the sound moved everything after them to an earlier time
- After an interruption of more than a few seconds a recording showed a second gap that did not exist and could lose the first
  moments of the returning sound
- Screen readers now hear the names of all settings

## [0.9.0]

First version. See [KNOWN_ISSUES.md](KNOWN_ISSUES.md) for what still needs testing on real devices.

### Added

- Live monitor with waveform, spectrum, waterfall, band levels, level history and hardware readings; charts can be saved as pictures
- WASAPI capture with unprocessed audio where available, automatic recovery and checks of the input quality
- Read-only hardware monitoring for processor, graphics card, memory, disks, battery and power source
- Synchronised recording with event markers, replay, search, import and export; recordings cut off by a crash are completed
- Seven guided tests with repeated measurements
- Analysis with graded evidence, possible sources, next steps and stated limitations
- Phone as a wireless microphone through its browser, with pairing and encryption
- Acoustic map for towers, small PCs, laptops and own layouts
- Comparison of two recordings
- Reports as HTML and PDF; data as CSV, JSON, PNG and WAV; optional hiding of identifying details
- Demo Mode with nine simulated situations
- English and Simplified Chinese, dark and light theme, portable ZIP and per-user installer
