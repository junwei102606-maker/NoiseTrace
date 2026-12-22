# NoiseTrace for Android

A phone as a movable microphone for NoiseTrace on a PC, and a small recorder and spectrum viewer on its own. No account, no
Google services, no advertising, no statistics. The app talks to one computer: the PC it was paired with.

- Pairs with the QR code that NoiseTrace shows under "Phone"; the same code also works for the browser page.
- Sends uncompressed sound (48 kHz, 32-bit float) over the local network, survives interruptions, marks what is really missing.
- Records to WAV (24 bit) with or without a PC; play, rename, share, save, send to the PC.
- Shows loudness, spectrum, its course over time, and the strongest tone.
- Knows the positions of the acoustic map and can start a measurement there.
- Leads through the phone validation of the PC: one step at a time, opened by the PC, with hints for phones that stop apps in the background.

Android 8.0 (API 26) or later. English and Simplified Chinese, light and dark.

## Build

Everything stays below the repository, nothing is installed globally. The scripts below take `-Tools <folder>` when `.tools` is somewhere else.

1. Unpack a JDK 21 (for example Eclipse Temurin) to `.tools\jdk21`.
2. `powershell -File android\tools\install-sdk.ps1 -JavaHome .tools\jdk21` lists the Android SDK packages it would install. They come
   from Google under the Android SDK License Agreement; run it again with `-AcceptAndroidSdkLicense` if you accept that.
3. `powershell -File build\android.ps1` runs the unit tests and lint and puts the signed APK into `artifacts\android`.

With an SDK and JDK of your own, `gradlew :app:assembleDebug` in this folder is enough. `gradlew :core:test -PcoreOnly` needs no SDK.

**Signing.** The script makes a development key in `.tools\android-signing` (not in the repository) on first use. Android installs updates only
if they are signed with the same key, so whoever publishes the app has to make a key of their own first, keep it safe, and
name it with `-Pnoisetrace.signing=<file>`. The application id `io.github.noisetrace.probe` is a placeholder until then; it cannot be
changed afterwards either.

## Test

| What | How |
|---|---|
| Protocol, pinning, buffer, spectrum, WAV | `gradlew :core:test -PcoreOnly` |
| The same client against the real PC server | `build\android.ps1 -EndToEnd` (starts `tools\ProbeBench`) |
| The app on an emulator or phone | `build\android-emulator.ps1 -Serial <serial>` |
| The same with the complete desktop application | `build\android-emulator.ps1 -Serial <serial> -Desktop` (starts `tools\DesktopBench`) |
| A validation with the real checks of the PC | part of the above; `-Full -Class io.github.noisetrace.probe.AppTest#validation_in_full_length` for full length with the microphone |
| Pictures of all pages | `build\android-emulator.ps1 -Serial <serial> -Pictures <folder>` |

An emulator is created and started like this (PowerShell; each device takes several GB below `.tools\android-avd`):

```powershell
$t = "$PWD\.tools"; $env:JAVA_HOME = "$t\jdk21"; $env:ANDROID_HOME = "$t\android-sdk"; $env:ANDROID_USER_HOME = $env:ANDROID_EMULATOR_HOME = "$t\android-home"
$env:ANDROID_AVD_HOME = "$t\android-avd"; $env:ANDROID_ADB_SERVER_PORT = "5137"   # an adb server of its own, away from other Android tools
"no" | & "$t\android-sdk\cmdline-tools\latest\bin\avdmanager.bat" create avd -n nt37 -k "system-images;android-37.0;default;x86_64" -d pixel_5
& "$t\android-sdk\emulator\emulator.exe" -avd nt37 -port 5556 -no-audio -no-snapshot -no-metrics
```

Tests on an emulator use an artificial signal that exists in debug builds only
(`adb shell settings put global noisetrace_test_signal pure`, or `demo`). It is labelled in the app, and the PC marks what it gets as
simulated data. The microphone of the PC is never used.

## Architecture

- `core`: Kotlin without Android. `Pairing` (QR link, handshake), `PinnedTls` (the only place that touches certificates), `WebSocket`,
  `ProbeClient` (connection, reconnecting, uploads), `Audio` (chunks, buffer, timeline), `Spectrum`, `Recordings` (WAV and its description),
  `Positions`.
- `app`: `Engine` holds everything that goes on, independent of any screen; `Microphone` (AudioRecord), `Phone` (what a validation may know about
  it), `KeystoreKey`, `CaptureService` (foreground service while sound is recorded or sent), `ui` (Jetpack Compose).
- `tools/ProbeBench`: the real server of the desktop application and the phone part of its validation centre, with a control channel for tests. Not
  shipped.
- `tools/DesktopBench`: the whole desktop application without a window, for the joint test. Not shipped.

The microphone is opened as `UNPROCESSED` if the phone has that path, otherwise as `VOICE_RECOGNITION`, and what the phone really does is reported
to the PC. Times come from `AudioRecord.getTimestamp`. If the system takes the microphone away, or sound is lost because the phone was
too busy, that becomes a gap on the PC and in the description of a recording; it is never passed off as silence.

## Security in brief

The QR code carries a one-time secret and the SHA-256 of the PC's public key. The app accepts exactly the server that owns this key,
checks it during the TLS handshake before it sends anything, and has no way around it. The phone identifies itself with a key made in the
Android Keystore; the PC stores only its public half and can forget a phone at any time. Addresses outside private networks are refused.
Details, message formats and limits: [docs/PROBE_PROTOCOL.md](../docs/PROBE_PROTOCOL.md), section 9.

Android has no permission for "local network only", so the app has to ask for `INTERNET`; from Android 17 on it also asks for access to
nearby devices. Recordings and the pairing are excluded from cloud backup and device transfer.

## Libraries in the app

| Library | Version | Licence |
|---|---|---|
| Kotlin standard library, kotlinx.coroutines | 2.5.0, 1.9.0 | Apache-2.0 |
| AndroidX Core, Activity, Lifecycle and their parts | 1.20.0, 1.13.1 | Apache-2.0 |
| Jetpack Compose (UI, Foundation, Material 3) | BOM 2026.09.00 | Apache-2.0 |
| CameraX (camera2, lifecycle, compose), contains libyuv | 1.7.0 | Apache-2.0, BSD-3-Clause |
| Dagger and Guava, a few classes used by CameraX | 2.59, 33.2.1 | Apache-2.0 |
| ZXing core | 3.6.0 | Apache-2.0 |
| Lucide icons (as drawables) | | ISC |

The full texts are in the app (Info page, `app/src/main/res/raw/licences.txt`).

Build and test only: Gradle, Android Gradle Plugin, JUnit 4 (EPL-1.0), AndroidX Test with UI Automator (Apache-2.0).
