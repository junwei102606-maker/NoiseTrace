# Handoff

For whoever continues this project, human or AI. Read in this order: `ARCHITECTURE.md`, `PROGRESS.md`,
`docs/DESIGN.md`, then the `README.md` inside the module you are changing. `docs/research` holds the reasoning.

## Build and test

```powershell
.\build\bootstrap.ps1   # only if no .NET 10 SDK is installed; fetches one into .tools
.\build.ps1
.\test.ps1              # add -IncludeHardware for microphone / sensor tests
.\package.ps1           # writes everything into release\, keeps an older version in release\archive
.\build\android.ps1     # Android app; see android\README.md for the JDK and SDK it needs
```

The diagnosis is measured with the program in `evaluation`; read its `README.md` before touching a threshold. The locked cases (`test`) have been
run twice on frozen versions of 0.12.0. Whoever changes the diagnosis works on the other sets and needs new locked cases afterwards.

The validation centre has its own rules (see `ARCHITECTURE.md`):

- A new check implements `ICheck` in `src/NoiseTrace.Verification.Engine`, gets a stable id, texts in both languages (`verify.check.<id>.*`, `verify.result.<id>.*`) and a
  place in the list in `AppHost.AddVerification`. A test compares the texts with the source.
- Names of devices go only under the keys of `CheckResult.SensitiveFacts`. What a package may contain is a list of allowed fields (`Packages/PackageDocument.cs`); a new field needs a
  higher minor version and a line in `docs/VERIFY_FORMAT.md`.
- Nothing of the noise test may tell the analysis what the user expects. `NoiseAnalysisCheck.Diagnose` gets the library and the id of the recording and nothing else.
- Thresholds of the checks (lost sound, clock, delay, load) are reasoned, not measured on many PCs. Packages from users are what they should be corrected with.

Options of the app that help while developing (none of them touches the user's settings except the first two):

| Option | Effect |
|---|---|
| `--demo [situation]` | Starts in Demo Mode |
| `--stats <file>` | Writes CPU, memory, chart frames and lost blocks every five seconds |
| `--screenshots <folder> --demo <situation>` | Renders every page in both themes and languages without a window |
| `--screenshots <folder> --demo <situation> --tour` | Runs a guided test, a map and a comparison and photographs each step |
| `--screenshots <folder> --validation` | Walks through the validation centre with the simulated PC, sound check and noise test included, and photographs each step |
| `--screenshots <folder> --import <files>` | Analyses sound files and photographs the page, the queue and every tab of the result |
| `--soak <minutes> <data folder>` | Long run with recording and chart rendering; checks the recording at the end |

`NOISETRACE_DATA_DIR` redirects settings, recordings and logs to another folder, `NOISETRACE_PICTURES` the folder for saved pictures of charts.

## Working rules

- Core contracts are shared by every module. Change them deliberately, then rebuild the whole solution.
- Simulated data always carries `DataOrigin.Simulated`. Missing readings are NaN with a reason, never zero.
- Levels are dBFS. Never write dB SPL: the microphone is not calibrated.
- Hardware access is read-only.
- No code, tables or text from GPL projects.
- Texts that stored reports refer to keep their keys (`tests/NoiseTrace.Engine.Tests/stored-keys-*.txt`).
- Release files must not name the PC they were built on; `build\check-private.ps1` looks for that.
- Do not mark anything verified in `PROGRESS.md` or `TEST_REPORT.md` without having run it.

## Resuming after an interruption

0. This PC has no global .NET. The SDK, Git and Inno Setup live in `.tools` (git-ignored). The build scripts find them.
   To start a Debug build directly, set `DOTNET_ROOT` to `.tools\dotnet` first; the published app needs nothing.
1. `git status` and `git log` show the last accepted state; uncommitted files are work in progress.
2. Module build output from parallel work sits in `.artifacts/<module>` and can be deleted.
3. Build the solution, run the tests, then continue with the open row in `PROGRESS.md` or with `ROADMAP.md`.

## Owner decisions still open

- The name "NoiseTrace" is already used by small sound-related apps (see `docs/research/prior-art-licensing.md`).
  Trademark registers were not searched.
- Publishing, creating a remote repository and code signing are left to the owner.
- The local commits use a placeholder identity. Set your own with `git config user.name` and `git config user.email`
  before publishing.
- Commits up to `v0.9.0` name parts of the PC the project was made on in documents and tests. The current files and the source
  archive do not. To publish without them, start a new repository from the source archive instead of pushing the history.
- The Android app needs an own signing key and a final application id before it is given to anybody. Neither can be changed later.
- 81 of the recordings in `evaluation/real-audio` come from Freesound, whose `robots.txt` excludes AI crawlers by name. They are
  licensed and lie on this PC only. Whether they stay is for the owner to decide; `evaluation/real-audio/README.md` has the details.
