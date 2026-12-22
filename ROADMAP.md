# Roadmap

Ideas in rough order of usefulness. Nothing here is promised, and nothing here is in the current version.

## Next

- Collect validation packages from real PCs, microphones and phones ([docs/REAL_DEVICE_TEST.md](docs/REAL_DEVICE_TEST.md)) and correct the thresholds that were only reasoned or
  tuned on synthetic signals. `NoiseTrace.VerifyTool` summarises them.
- Code signing.
- A check for new versions, off by default. It needs a public place to ask, which does not exist yet.
- Finer resolution below 100 Hz for hum and slow fans.
- New independent cases before the diagnosis is changed again; the locked ones of 0.12.0 have been used.
- Real recordings of power supplies, laptop chargers, coil whine and water pumps. Hardly any exist under an open licence.
- Speech and music next to the PC: tell a tone in the music of a game from a whine.

## Later

- Optional elevated helper process for sensors that need administrator rights, so the app itself stays unprivileged.
- Recordings with synchronised sensor values contributed by users, to measure the diagnosis on real PCs. None exist yet
  under an open licence.
- Microphone calibration files, for users who own a calibrated microphone.
- More languages. All texts are in JSON files.

## Possible, undecided

- Linux. Capture, sensors and the installer are Windows-specific; the rest is not.
- Windows on Arm.

## Not planned

- Built-in stress tests, fan control or overclocking.
- Cloud features, accounts or telemetry.
