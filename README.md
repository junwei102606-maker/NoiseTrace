<p align="center"><img src="assets/brand/logo-mark.svg" width="88" alt="NoiseTrace"></p>
<h1 align="center">NoiseTrace</h1>
<p align="center"><b>Hear the noise. Trace the source.</b><br>Find out where the whine, buzz, hum or ticking of your PC comes from.</p>
<p align="center">English | <a href="README.zh-CN.md">简体中文</a></p>

NoiseTrace listens to your PC through a microphone or a phone, reads the hardware sensors at the same time, and shows
whether the sound changes together with the graphics card, a fan, the charger or nothing in the PC at all.

**v0.12.0 is the first public beta.** Core analysis runs locally. No account is required, there is no analytics telemetry, and private recordings are never uploaded automatically. Optional phone streaming is to a PC you pair with on your local network.

![A game starts and the whine appears together with graphics card power, simulated data](docs/images/demo.gif)
<p align="center"><sub>Demo Mode: the violet bar marks simulated data.</sub></p>

![NoiseTrace running on Windows: live spectrum and hardware telemetry, simulated data](docs/images/live.png)
<p align="center"><sub>Actual NoiseTrace UI; the signal and hardware readings shown are simulated.</sub></p>

## What it does

- **Live monitor:** waveform, spectrum, waterfall, band levels and hardware readings, with the waterfall and the hardware
  curves aligned in time.
- **Recording:** sound measurements and sensor readings share one clock. Mark events such as "game started".
  The sound itself is saved only if you ask for it.
- **Guided tests:** for electrical whine, graphics cards, laptop chargers, fans, ticking and gaming, or your own
  comparison. You follow the steps; NoiseTrace repeats the comparison and evaluates it.
- **Sound and video files:** drop a recording from your phone into the window (WAV, MP3, FLAC, M4A, MP4 and more). See
  what kind of sound it is, which frequencies stand out and when, and compare two parts of it.
- **Results you can check:** every finding lists its measurements, possible sources, what is not ruled out, and what to
  try next. No invented percentages, and "cannot be determined" when that is the truth.
- **Normal or unusual:** every result says whether a sound is normal for a PC, worth watching or possibly unusual, apart from where it comes from. Something you
  can hear is not a defect.
- **Validation:** one click checks whether microphone, sensors, storage and phone work on your PC, with causes and advice. If you want to help, hand the developers a package
  without sound or personal data.
- **Phone as a wireless microphone:** with the small Android app, or in the phone's browser without installing anything.
  Scan the QR code to connect. The app also records and shows the spectrum on its own.
- **Acoustic map:** measure several positions around the case and see where the noise is loudest.
- **History and reports:** replay, compare, and export as HTML, PDF, CSV, JSON, PNG, WAV or a NoiseTrace file. Names and
  hardware details can be hidden.
- English and Simplified Chinese, dark and light.

| Result of a guided test | Acoustic map |
|---|---|
| ![Findings with measurements and next steps, simulated data](docs/images/result.png) | ![Loudest position on a drawing of the case, simulated data](docs/images/map.png) |

![The validation centre in Demo Mode](docs/images/validation.png)
<p align="center"><sub>The validation centre in Demo Mode, with a simulated PC.</sub></p>

![The Android app: start, sending sound, choosing the position (artificial test signal)](docs/images/phone.png)
<p align="center"><sub>The Android app on an emulator with an artificial test signal.</sub></p>

## Download and start

Requires Windows 10 (1809 or later) or Windows 11, 64-bit. .NET does not need to be installed.

[View the v0.12.0 pre-release and SHA-256 checksums](https://github.com/junwei102606-maker/NoiseTrace/releases/tag/v0.12.0). The Android client is [source-only](android/README.md) for this beta; no development-signed APK is published.

| File | Use |
|---|---|
| `NoiseTrace-Setup-win-x64.exe` | Installer. Installs for your user account, no administrator rights needed |
| `NoiseTrace-Portable-win-x64.zip` | Unpack anywhere and run `NoiseTrace.exe`. Data stays in that folder |

**The files are not code-signed.** Windows SmartScreen may warn that the publisher is unknown, and Smart App Control may
block the app. Compare the SHA-256 checksum, or build it yourself.

No microphone at hand? Choose **Try the demo** to see everything with a simulated PC.

## Getting a useful result

1. Use a microphone you can place 10 to 20 cm from the noise, or a phone. Headset microphones often filter out
   steady noise.
2. Turn off noise suppression and automatic gain for the microphone. NoiseTrace warns you when it notices them.
3. Start with a guided test. Repeating the comparison matters more than a long recording.

## What it cannot do

- **It shows connections, not causes.** A sound that follows the graphics card's power points to the card. It does not
  prove which part makes it.
- **A file says nothing about hardware.** Without readings from the same moment NoiseTrace describes the sound and names no
  part.
- **It can be wrong.** Findings are leads for troubleshooting, not a diagnosis. The [test report](TEST_REPORT.md) separates simulated and hybrid tests from actual device validation; field accuracy is unknown.
- **Levels are relative (dBFS).** The microphone is not calibrated, so there are no dB SPL values.
- **Some sensors need a driver.** CPU temperature and motherboard fan speeds are available only if you have installed
  [PawnIO](https://pawnio.eu) yourself and start NoiseTrace as administrator. NoiseTrace never installs drivers. Missing
  readings are shown as missing, with the reason.
- It only reads sensors. It never changes fan speeds, voltages or power limits, and it has no stress test.

See [KNOWN_ISSUES.md](KNOWN_ISSUES.md) for what has not been tested on real devices yet.

## Build

```powershell
.\build\bootstrap.ps1   # only if the .NET 10 SDK is not installed
.\build.ps1
.\test.ps1
.\package.ps1           # all release files (needs Inno Setup 6.5 or later; -SkipAndroid without an Android SDK)
```

The Android app has its own [README](android/README.md). How the diagnosis is measured is described in
[evaluation](evaluation/README.md).

[ARCHITECTURE.md](ARCHITECTURE.md) explains the structure, [CONTRIBUTING.md](CONTRIBUTING.md) how to help.
Test results from real hardware are especially welcome, and [one click is enough to start](docs/REAL_DEVICE_TEST.md).

## Help test on real hardware

Open **Validation → Quick validation** to run the one-click check, then review the privacy preview before saving a `.ntverify` package. Compatibility results are welcome, including checks that could not run. For a public issue, share a short, redacted summary. Do not post raw audio, identifying device details or other sensitive information. See the [real-device test guide](docs/REAL_DEVICE_TEST.md), [simulated samples](samples/verification/README.md) and [security policy](SECURITY.md). Physical microphones and phones still need broader verification.

## Licence

[MIT](LICENSE). Third-party components keep their own licences: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
