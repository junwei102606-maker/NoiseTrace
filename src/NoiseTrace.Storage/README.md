# NoiseTrace.Storage

The session library: records sessions to disk, lists, loads, edits, exports and imports them, and redacts what leaves the
machine. Implements `ISessionStore` and `ISessionRecorder` from Core. Depends on Core, Microsoft.Data.Sqlite and the logging
abstractions. The files are specified in `docs/SESSION_FORMAT.md`. Application settings live in the app, not here.

## Use

```csharp
using var store = new SessionStore(paths.DefaultSessionDirectory, logger: logger);
store.RecoverInterrupted();                       // once at start: closes what a crash left open
store.LibraryChanged += () => Dispatcher.UIThread.Post(Refresh);

await using var recorder = store.BeginSession(manifest, AnalysisConfig.ForSampleRate(48000), monitor.Sensors,
    new RecordingOptions { SaveAudio = true });
recorder.AppendFeature(frame);                    // from any thread, never waits for the disk
recorder.AppendSpectrogramColumn(frame.Time, db);
recorder.AppendEnvelope(time, broadband, highBand);
recorder.AppendTelemetry(sample);
recorder.AddEvent(new TimelineEvent { Time = t, Kind = EventKind.LoadStarted });
SessionManifest done = await recorder.CompleteAsync("Fan test");   // or DiscardAsync()

SessionData data = store.Load(done.Id);           // columnar, see Core
store.SaveAnalysis(done.Id, report);
await store.ExportAsync(done.Id, @"D:\fan.ntsession", new SessionExportOptions { Redaction = RedactionOptions.Everything });
Guid copy = await store.ImportAsync(@"D:\fan.ntsession");
```

## Public types

| Type | Purpose |
|---|---|
| `SessionStore` | `ISessionStore`, plus `GetSessionDirectory`, `IsRecording`, `RebuildIndex` ("rescan library") |
| `ISessionRecorderDiagnostics` | every recorder implements it (`recorder as ISessionRecorderDiagnostics`): `Loss`, `LossChanged`, `Fault`, `QueueFill`, `WaitForDrain`, `FlushAsync` |
| `SessionStoreOptions`, `SessionImportLimits` | flush interval, queue sizes, import limits, names and language for redaction. The defaults suit the app |
| `SessionStorageException` | an `IOException` with a `Code` and a localisable `Text`; `Message` is the English text |
| `SessionRedactor`, `RedactionContext` | redacted copies of a loaded session, also for other exporters |
| `SessionJson` | `JsonSerializerOptions` of the format |

Register the strings (`storage.*`) with `localizer.RegisterAssembly(typeof(SessionStore).Assembly)`.

## Behaviour to know

**Threads.** Every member of `SessionStore` and of a recorder may be called from any thread. The recorder copies data into
bounded queues; one writer thread per recorder passes them to the system ten times a second and forces them onto the disk
once a second. `LibraryChanged` is raised on the thread that made the change; after `CompleteAsync` that is a pool thread.
`BeginSession`, `Load`, `Delete`, `SaveAnalysis` and the like do file work on the calling thread: keep them off the UI thread.

**Crash.** If the process dies, at most the last second or so is lost; `RecoverInterrupted` turns the rest into a normal session with
the state `Recovered`. It never touches a session that is being recorded, in this or another process. Damaged records are
recognised by their checksum and skipped. A damaged stream or document makes that part of `SessionData` null or empty; the
rest still loads. A session whose `manifest.json` is unreadable is not listed (a warning is logged, its files stay).

**Overload.** When a queue is full the data is refused and counted in `Loss`; the caller is never blocked. Refused audio
is replaced by silence of the same length and marked with a `DataGap` event. Defaults hold 4 s of audio and at least 50 s
of everything else. If the disk fails, `Fault` is set, everything from then on counts as lost, and `CompleteAsync` still closes
the session with what was stored. Data without a usable time (NaN, outside -60 .. 1e7 s) is refused and counted as well.

Code that produces data faster than real time must wait, or it will overflow the queues:

```csharp
var health = (ISessionRecorderDiagnostics)recorder;
if (health.QueueFill > 0.5) health.WaitForDrain(TimeSpan.FromSeconds(30));
```

**Envelope.** May be appended one value at a time; consecutive values are packed. `EnvelopeSeries` is evenly spaced: gaps of
two or more periods are filled with NaN, so `StartTime + i / Rate` is the time of element i within 20 ms. Analysis code has
to expect NaN.

**Deleting** is all or nothing. While a file of the session is open (playback, export) it throws `SessionInUse` and nothing
is removed; dispose `WavReader`s first.

**Markers.** `SaveEvents` replaces the user's markers only; automatic and guided-test markers stay as recorded.

**Import** treats a file as hostile: everything is checked before the session appears in the library, see "What an import
refuses" in the format document. Duration, counts and levels are measured again. `DataOrigin` is kept, so simulated data
stays marked.

**Redaction** works on every text of a session, not only on the fields the names come from. Product names are also found in
the forms people use ("RTX 4080", "13700K"). Sensor ids are changed consistently, associations keep pointing at their
sensor. Set `SessionStoreOptions.RedactionContext` to `RedactionContext.FromEnvironment(localizer)` to get the generic labels in the
user's language (default: English). Not recognised: nicknames, descriptions, other people's names, anything spoken in the
audio. Sensor ids and provider names still tell the brand of the graphics card ("nvml/...").

## Measured

Two-hour session, 48 kHz, 40 sensors, no audio (desktop PC, SSD, release build): 29.2 MB per hour (features 10.8, spectrogram
10.8, envelope 7.1, telemetry 0.6), loaded in about 0.15 s with 60 MB allocated, recovered in about 0.1 s. A library of 1000 sessions opens in
about 0.15 s. Audio adds 330 MB per hour at 16 bit.

## Limits

- `audio.wav` ends at 4 GiB (12 hours at 48 kHz, 16 bit); later audio is counted as lost, everything else goes on.
- A stream above 2 GB cannot be loaded, which is more than a week of recording.
- Changes made to the folders by other programs are noticed at the next start or with `RebuildIndex`.
- The session format has no encryption. Whoever can read the folder can read the sessions.

## Tests

`tests/NoiseTrace.Storage.Tests`, about 40 s. The crash tests start copies of the test program and kill them; those two
helper tests are marked explicit and do not run by themselves. `LongSessionTests` prints the figures above.
