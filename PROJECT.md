# Project overview

**NoiseTrace** helps ordinary PC users find out where an annoying noise comes from, by measuring the sound and the
hardware readings on the same clock and comparing them honestly.

- Platform: Windows 10/11 x64. C#, .NET 10, Avalonia 12, SkiaSharp.
- Licence: MIT. Offline, no account, no telemetry.
- Languages: English, Simplified Chinese.

## Principles

1. Nothing invented: missing data is shown as missing, simulated data is always labelled.
2. Observations, evidence and possible sources are kept apart. Connections are not called causes.
3. Read only: no changes to hardware, drivers or system settings.
4. The microphone opens only when the user starts listening. Sound is saved only on request.

## Where to find what

| Document | Content |
|---|---|
| [README.md](README.md) | For users |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Modules, data flow, rules |
| [docs/DESIGN.md](docs/DESIGN.md) | Visual design system |
| [docs/PROBE_PROTOCOL.md](docs/PROBE_PROTOCOL.md) | Phone connection |
| [docs/VERIFY_FORMAT.md](docs/VERIFY_FORMAT.md) | Validation packages (`.ntverify`) |
| [docs/REAL_DEVICE_TEST.md](docs/REAL_DEVICE_TEST.md) | Short tutorial for testing on real devices |
| [docs/research](docs/research) | Why things were built this way, with sources |
| `src/*/README.md` | API of each module |
| [PROGRESS.md](PROGRESS.md), [TEST_REPORT.md](TEST_REPORT.md) | State and measured results |
| [KNOWN_ISSUES.md](KNOWN_ISSUES.md), [ROADMAP.md](ROADMAP.md) | Limits and plans |
| [HANDOFF.md](HANDOFF.md) | For whoever continues the work |
