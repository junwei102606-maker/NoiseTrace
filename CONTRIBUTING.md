# Contributing to NoiseTrace

Bug reports, test results from real hardware, translations and code are all welcome.

## Getting started

You need Windows 10/11 x64 and the .NET 10 SDK. If you do not have the SDK, `.\build\bootstrap.ps1` places a copy
inside the repository without touching your system.

```powershell
.\build.ps1
.\test.ps1
```

`.\test.ps1 -IncludeHardware` also runs tests that use your microphone and sensors.

The scripts switch off the build-time statistics of the .NET SDK and of Avalonia. If you build from an IDE, set
`AVALONIA_TELEMETRY_OPTOUT=1` and `DOTNET_CLI_TELEMETRY_OPTOUT=1` yourself. Neither affects the finished app.

Read `ARCHITECTURE.md` first, then the `README.md` of the module you want to change.

## Rules that are not negotiable

1. **No invented data.** A reading that could not be taken is shown as unavailable with a reason.
2. **Simulated data is always labelled.**
3. **Correlation is not presented as cause**, and no fault probabilities are made up.
4. **Read-only hardware access.** No fan, voltage, power-limit, firmware or driver changes.
5. **Nothing leaves the PC** without an explicit action by the user.
6. **Clean-room.** Friture, Spek, Sonic Visualiser, Audacity and similar projects are GPL. Learn from papers and
   standards, not from their source code.

## Code

- Match the surrounding style; `.editorconfig` covers formatting.
- Detectors and statistics need tests with known answers, including cases that must *not* trigger.
- User-facing text goes into the `Strings` JSON files in English and Simplified Chinese.
- Keep dependencies few. Allowed licences: MIT, Apache-2.0, BSD, ISC, and MPL-2.0 as unmodified binaries.

## Recordings

Recordings can contain speech. Do not attach raw audio to public issues unless you have listened to all of it.

By contributing you agree that your work is released under the MIT License.
