# NoiseTrace.Audio and NoiseTrace.Audio.Wasapi

Audio input for NoiseTrace. Everything that delivers audio implements `IAudioSource` (Core) and emits mono `float` blocks
stamped on `MonotonicClock.Shared`.

| Project | Contents |
|---|---|
| `NoiseTrace.Audio` (any OS) | `PushAudioSource`, `ManualAudioSource`, `WavFileAudioSource`, `AudioBlockQueue`, `AudioRingBuffer`, `SampleConverter`, `SampleFormat`, `IMediaFileDecoder`, `WavMediaReader`, `OggFiles`, `RateConverter`, `AudioText` + string tables |
| `NoiseTrace.Audio.Wasapi` (Windows) | `WasapiDeviceService`, `WasapiAudioSource`, `WindowsMediaDecoder` |
| `tools/NoiseTrace.MicProbe` | Console diagnostics: `micprobe list`, `micprobe capture` |

## Capturing a microphone

```csharp
using var devices = new WasapiDeviceService();                  // one per application
devices.DevicesChanged += () => { /* thread pool: re-read devices.GetDevices() */ };

await using IAudioSource source = devices.Open(null, new AudioCaptureOptions()); // null = follow the Windows default
using var queue = new AudioBlockQueue(sampleCapacity: 1 << 18); // about 5 s at 48 kHz

source.BlockAvailable += (in AudioBlock block) => queue.TryEnqueue(block);       // capture thread: copy and return
source.StatusChanged += status => { /* thread pool: show status.State / status.Issue */ };
await source.StartAsync();

// analysis thread
while (running)
{
    if (!queue.WaitForData(200)) continue;
    while (queue.TryDequeue(out var block))                     // valid until the next TryDequeue
        Analyse(block.Samples.Span, block.SampleRate, block.Timestamp, block.Flags);
}
await source.StopAsync();
```

**`StartAsync` does not throw for audio problems.** It completes after the first attempt to open the device; look at `Status`:

| State | Issue | Meaning |
|---|---|---|
| Running | None | Capturing. `Format`, `RawModeActive`, `SystemEffectsEnabled`, `EndpointVolume(Db)`, `EndpointMuted`, `LatencyMs` are filled in |
| Running | DefaultDeviceChanged | Capture moved to another device (stays set until the next reopen or stop) |
| Recovering | DeviceNotFound / DeviceUnplugged | Waiting for a device; continues by itself when it appears |
| Recovering | DeviceInUseExclusively | Another application holds the device; retried every 5 s |
| Recovering | None / Unknown | Stream broke (format changed, audio service restarted, no data for 2 s); reopened with back-off |
| Faulted | PermissionDenied | Never retried. Offer `OpenPrivacySettings()`, then call `StartAsync` again |
| Faulted | DeviceInUseExclusively / FormatNotSupported | An exclusive-mode request was refused |
| Faulted | Unknown | Ten retries in a row failed |

After a recovery the first block carries `Discontinuity`, `Reconnects` is incremented, and **`SampleRate`, `Device` and
`Format` may have changed**: use `block.SampleRate`, not a value cached at start. `SampleIndex` keeps running.

`Status.Detail` is technical English for logs or a "details" expander. For user-facing text use the keys from `AudioText`
(`StateKey`, `IssueKey`, `IssueHintKey`, `FormFactorKey`, `DeviceDisplayName` ...) after
`localizer.RegisterAssembly(typeof(AudioText).Assembly)`.

### Options as implemented

- Shared mode always runs at the Windows mix format; nothing is resampled. `SampleRate` is honoured in exclusive mode only
  (in shared mode a different value is ignored and mentioned in `Status.Detail`).
- `PreferRaw` requests the unprocessed stream unless the endpoint says it has none; if the driver refuses, the normal stream is opened.
- `BufferMilliseconds` is raised to at least 200 ms. The buffer only absorbs scheduling stalls; it does not add latency.
- `Channel` beyond the stream's channels falls back to the average and is mentioned in `Status.Detail`.
- `FollowDefaultDevice` with an explicit id starts on that device and moves when the default changes or the device disappears.
- Exclusive mode: `RawModeActive` says whether the RAW option was granted; `SystemEffectsEnabled` is `No` because the Windows
  audio engine is bypassed.

### Device list

`GetDevices()` is cached and cheap after the first call; `Refresh()` forces a new enumeration. Active endpoints come first;
unplugged and disabled ones are listed with `IsActive = false` and without format data. `SupportedSampleRates` are the rates the
driver accepts in exclusive mode plus the mix rate. Bluetooth endpoints are not probed (it could switch the headset to
hands-free mode) and report the mix rate only. Opening a Bluetooth microphone does switch the headset: warn the user first.

## Other sources

```csharp
// File playback. RealTime (default) is paced like a live device; Offline runs as fast as the subscribers.
await using var file = new WavFileAudioSource(path, new WavPlaybackOptions { Mode = WavPlaybackMode.Offline });
file.BlockAvailable += OnBlock;
await file.StartAsync();
await file.Completion;

// Code-fed source (simulator, phone probe). Set Origin truthfully; it travels with the data.
var source = new ManualAudioSource(new AudioDeviceInfo { Id = "sim", Name = "Simulator",
    Kind = AudioSourceKind.Simulator, Origin = DataOrigin.Simulated }, sampleRate: 48000);
await source.StartAsync();
source.Write(samples, timestamp);   // without a timestamp: arrival time, flagged TimestampEstimated
```

Derive from `PushAudioSource` (override `OnStartAsync` / `OnStopAsync`, call `Emit`) when the source has its own lifecycle.

## Sound and video files

```csharp
using IMediaFileReader file = new WindowsMediaDecoder().Open(path);   // throws MediaFileException with a Problem
var block = new float[4800 * file.Info.Channels];
for (int frames; (frames = file.Read(block)) > 0;) Use(block, frames); // interleaved, at the file's own sample rate
```

`EndedEarly` is known after the last block. Which formats work, and why nothing is bundled for most of them:
`docs/research/media-decoding.md`. `NoiseTrace.Engine.FileImport` turns a file into a session.

## Threading

- `BlockAvailable` runs on the capture thread (MMCSS "Pro Audio"). Copy and return. The capture path allocates nothing per block.
- `StatusChanged` and `DevicesChanged` run on the thread pool; marshal to the UI thread yourself. Status notifications are
  ordered, and a slow handler never delays capture.
- Start, Stop and Dispose may be called from any thread, are executed one after the other and are idempotent. `StopAsync` and
  `DisposeAsync` are safe inside handlers, also when waited for synchronously. After a completed `StopAsync` no handler runs any more
  (exception: when called inside a `BlockAvailable` handler it completes at once and that handler is the last one).
- Exceptions thrown by subscribers are swallowed and counted (`PushAudioSource.SubscriberFaults`).
- `AudioRingBuffer` and `AudioBlockQueue`: exactly one producer and one consumer thread. A full queue drops the new block,
  counts it and flags the next accepted one `Discontinuity`.

## Timestamps

A block's `Timestamp` is the device's QPC position of its first sample. Implausible values are replaced by an extrapolation and
the block is flagged `TimestampEstimated`. Never derive long-run time from `SampleIndex / SampleRate`: the audio clock drifts.

## Limitations

- `SystemEffectsEnabled` covers effects Windows knows about. Processing in device firmware, vendor control panels or virtual
  microphones is invisible, also in RAW mode.
- `MicrophoneAccessAllowed` is a pre-check. The reliable answer is `PermissionDenied` after `StartAsync`.
- Exclusive mode needs a driver that supports event-driven streams; there is no polling fallback.
- WAV files are limited to 4 GiB; see `WavReader` / `WavWriter` in Core.

## Verification

`tests/NoiseTrace.Audio.Tests`. Tests with `Category=Hardware` use the real Windows audio system: microphone tests skip without an
active microphone; loopback tests run the production capture stream on a non-default output with an inaudible tone, and skip if
there is none. `micprobe capture --loopback` does the same by hand on the default output. Loopback exists for verification only: it
is internal, and the application must not offer it as a source. No test writes audio to disk.
