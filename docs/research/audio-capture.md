# Real-time microphone capture on Windows from .NET — research for NoiseTrace

Research date: 2026-12-20. Target: Windows 10/11 x64, C# on .NET 10, fully offline.
Claim tags: `[verified: <url>]` = read in a primary source during this research; `[from memory - unverified]` = not re-checked, treat as a hypothesis.
Where a source was only seen through a search-result snippet it is tagged `[search snippet: <url>]` (lower confidence than verified).
Nothing was installed or compiled; all code is an uncompiled sketch against the documented NAudio 3.4.0 API.

## 0. Decisions in one page

| Topic | Recommendation |
|---|---|
| Runtime | `net10.0` (LTS, supported to 2028-11-14). .NET 8 and .NET 9 both went out of support on 2026-11-10. [verified: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core] |
| Capture library | `NAudio.Wasapi` 3.4.0 (MIT), using the new `WasapiRecorder` / `WasapiRecorderBuilder`, not the obsolete `WasapiCapture`. Reference `NAudio.Wasapi` directly, not the `NAudio` meta-package. |
| Share mode | Shared, event-driven, engine default period (10 ms). Exclusive mode only as an opt-in "high sample rate" feature. No IAudioClient3 low-latency mode. |
| Processing | Request RAW (`WithRawMode()`) whenever the endpoint supports it; otherwise category `Other` (default mode) and show a warning. Never Communications/Speech. |
| Format | Take the engine mix format unchanged (no `WithFormat`, so no resampling). Convert to float32 ourselves; never assume float. |
| Time base | QPC in 100 ns units for everything. Per packet keep `devicePosition`, `qpcPosition`, `flags`. |
| Effects detection | WinRT `AudioEffectsManager.CreateAudioCaptureEffectsManager(id, MediaCategory.Other, AudioProcessing.Raw/Default)` plus `PKEY_AudioEndpoint_Disable_SysFx`. NAudio does not cover this; small own module. |
| Device changes | `MMDeviceEnumerator.CreateNotificationClient()` + `RecordingStopped` + data watchdog feeding one supervisor state machine; full teardown and re-open; new "segment" on every re-open. |
| Permission | Pre-check with `DeviceAccessInformation` (AudioCapture), treat `E_ACCESSDENIED` (0x80070005) on open as ground truth, deep-link `ms-settings:privacy-microphone`. |
| Units | dBFS with the AES17 convention (full-scale sine = 0 dBFS RMS). Never label anything dB SPL unless the user calibrated that device at that gain. |

## 1. Library choice

### 1.1 NAudio — the situation changed in 2026

- NAudio 3 exists. Latest stable is **NAudio 3.4.0, published 2026-12-17, MIT**; the package ships a single `net9.0` target and NuGet lists `net10.0` as computed-compatible. Dependencies of the meta-package: `NAudio.Core`, `NAudio.Midi`, `NAudio.Wasapi`, `NAudio.WinMM` (all >= 3.4.0). `NAudio.Wasapi` 3.4.0 depends only on `NAudio.Core` >= 3.4.0. [verified: https://www.nuget.org/packages/NAudio] [verified: https://www.nuget.org/packages/NAudio.Wasapi]
- Release history: 2.3.0 (12 Mar 2026), 3.0.0 (15 Aug), 3.0.1 (18 Aug), 2.4.0 (26 Aug, legacy line for .NET Framework / netstandard2.0), 3.1.0 (7 Sep), 3.2.0 (15 Oct), 3.3.0 (19 Oct), 3.4.0 (17 Dec). [verified: https://github.com/naudio/NAudio/releases]
- NAudio 3 minimum target is `net9.0`; .NET Framework and .NET Standard 2.0 are dropped. `NAudio.Wasapi` targets plain `net9.0`, is Windows-only at runtime via `[SupportedOSPlatform("windows")]`, and is marked `IsAotCompatible=true` (enforced in CI). [verified: https://github.com/naudio/NAudio/releases/tag/v3.0.0]
- Maintenance: last commit on `main` 2026-12-17; 8 open issues, 4 open PRs; the README FAQ still calls it "a spare time project". [verified: https://github.com/naudio/NAudio/commits/main] [verified: https://github.com/naudio/NAudio]
- Maturity caveat: the 3.x line is four months old and was a large rewrite. Capture-relevant regressions were fixed after 3.0.0: "`WasapiRecorder` and `WasapiCapture` failing with `AUDCLNT_E_ALREADY_INITIALIZED` when restarted", "left in the `Starting` state when initialization throws", "not able to re-start after successfully stopping" (all 3.3.0); `WaveFormat` marshalling for WASAPI was broken under Native AOT until 3.1.0. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/RELEASE_NOTES.md]
- Cross-platform angle: NAudio 3 now also ships `NAudio.Alsa` (Linux) and a pre-release `NAudio.MacOS` (Audio Queue based since 3.4.0). [verified: https://github.com/naudio/NAudio] [verified: https://github.com/naudio/NAudio/releases]

### 1.2 What NAudio 3.4.0 gives us (exact API)

`WasapiRecorderBuilder` (all chainable) [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorderBuilder.cs] [verified: https://raw.githubusercontent.com/naudio/NAudio/main/Docs/WasapiRecorder.md]:

| Method | Notes |
|---|---|
| `WithDevice(MMDevice)` | default: system default capture device |
| `WithSharedMode()` / `WithExclusiveMode()` | default shared |
| `WithEventSync()` / `WithPollingSync()` | default event |
| `WithBufferLength(int ms)` | default 100 ms; this is the WASAPI buffer duration |
| `WithFormat(WaveFormat)` | default = device mix format; in shared mode a different format is converted by the engine |
| `WithMmcssThreadPriority(string taskName = "Pro Audio")` | off unless called |
| `WithLowLatency(bool required = false)` | IAudioClient3 minimum period; needs shared + event + format == mix format |
| `WithRawMode()` | `AUDCLNT_STREAMOPTIONS_RAW`; cannot be combined with communications mode, AEC reference or process loopback |
| `WithCommunicationsMode()`, `WithEchoCancellationReferenceEndpoint(...)` | AEC/NS/AGC pipeline — the opposite of what NoiseTrace wants |
| `WithDefaultDeviceStreamRouting()` | follows default device; requires `BuildAsync()`; not with `WithDevice`, exclusive, low latency |
| `WithLoopbackCapture()`, `WithProcessLoopback(pid, mode)` | not needed for microphone capture |
| `Build()` / `BuildAsync()` | |

`WasapiRecorder` [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs]:

```csharp
public delegate void CaptureDataAvailableHandler(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags,
                                                 long devicePosition, long qpcPosition);
public event CaptureDataAvailableHandler? DataAvailable;
public event EventHandler<StoppedEventArgs>? RecordingStopped;
// properties: WaveFormat, CaptureState, DeviceId, DeviceFriendlyName, LowLatencyActive,
//             LowLatencyUnavailableReason, LatencyMilliseconds, AverageLatency, CurrentLatency
[Flags] public enum AudioClientBufferFlags { None, DataDiscontinuity = 0x1, Silent = 0x2, TimestampError = 0x4 }
```

- Raw mode is implemented exactly as `Client.SetClientProperties(AudioStreamCategory.Other, AudioClientStreamOptions.Raw)` before `Initialize`; communications mode as `SetClientProperties(AudioStreamCategory.Communications)`. With neither option, `SetClientProperties` is not called at all. There is no builder method to set an arbitrary category. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs]
- The span is the WASAPI buffer itself (zero-copy) and is valid only during the callback. Silent packets are replaced by a zero-filled buffer of the same length and the `Silent` flag is passed through. `DataDiscontinuity` and `TimestampError` are passed through untouched. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs]
- Pitfall: `CaptureAsync()` (the `IAsyncEnumerable<AudioBuffer>` path) heap-copies every packet and **skips silent packets entirely**, which breaks a continuous timeline. Use `DataAvailable`. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs]
- Shared-mode streams are always initialised with `AutoConvertPcm | SrcDefaultQuality`; harmless when the format equals the mix format, but it means `WithFormat(other rate)` silently inserts the Windows resampler. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs]
- Capture thread: background thread named "NAudio WasapiRecorder Capture", no priority change unless MMCSS is requested; errors end the loop, `Stop`/`Reset` are attempted and `RecordingStopped` is raised with the exception (device removal no longer crashes the process). `RecordingStopped` is posted to the `SynchronizationContext` captured at construction if there was one. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs] [verified: https://github.com/naudio/NAudio/releases/tag/v3.0.0]
- Lower level, still public: `MMDevice.CreateAudioClient()`, `AudioClient.IsFormatSupported(shareMode, format, out WaveFormat? closest)`, `MixFormat`, `DefaultDevicePeriod`, `MinimumDevicePeriod`, `SetClientProperties(category, options)`, `Initialize(...)`, `GetSharedModeEnginePeriod`, `AudioCaptureClient`, `AudioClockClient`. The raw COM interfaces (`IAudioClient`, `IMMNotificationClient`, ...) are now `internal`. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/AudioClient.cs] [verified: https://raw.githubusercontent.com/naudio/NAudio/main/Docs/MigratingFromNAudio2.md]
- Not provided: `IAudioEffectsManager`, a `GetService<T>` escape hatch, a predefined key for `RawProcessingSupported`, an FX property store accessor. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/PropertyKeys.cs] [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/MMDevice.cs]

### 1.3 Alternatives

| Option | Version / date | License | Verdict |
|---|---|---|---|
| CSCore | 1.2.1.2, last published 2017-10-22, targets .NET Framework 3.5 client | MS-PL (FFmpeg part LGPL) | Reject: unmaintained. [verified: https://www.nuget.org/packages/CSCore] [verified: https://github.com/filoe/cscore] |
| PortAudioSharp2 | 1.0.6 (2025-10-16), bundles prebuilt PortAudio incl. win-x64 | Apache-2.0 | Reject for Windows: a portable API hides QPC/device position, raw mode and effects discovery. Possible later for other OSes. [verified: https://www.nuget.org/packages/PortAudioSharp2] [verified: https://github.com/csukuangfj/PortAudioSharp2] |
| SoundFlow (miniaudio backend) | 1.4.2 (2026-10-22), `net8.0` | MIT | Viable cross-platform engine, but same abstraction problem (no raw flag, no WASAPI timestamps documented). Keep as a non-Windows candidate. [verified: https://www.nuget.org/packages/SoundFlow] |
| Other miniaudio bindings | many small packages (Miniaudio.Net 0.1.0, MiniAudioEx.NET 2.0.2, AlvorKit.MiniAudio.Native 0.11.25.14 ...) | mixed / unclear | Reject: fragmented, single-author. [search snippet: https://www.nuget.org/packages/AlvorKit.MiniAudio.Native/] |
| Silk.NET | 2.23.0 (2026-01-23); OpenAL / SDL bindings, no WASAPI binding found | MIT [from memory - unverified] | Reject: wrong layer. [search snippet: https://www.nuget.org/packages/Silk.NET] |
| Own WASAPI interop | `[GeneratedComInterface]` by hand or Microsoft.Windows.CsWin32 0.3.382 (MIT, 2026-12-18) | MIT | Fallback and the way to reach `IAudioEffectsManager`. About 8 interfaces for a full capture path. [verified: https://www.nuget.org/packages/Microsoft.Windows.CsWin32] |

**Choice: NAudio.Wasapi 3.4.0 behind our own `IAudioCaptureSource` abstraction**, version pinned exactly, with a device test matrix (section 9). Escalation path if `WasapiRecorder` misbehaves: (1) drive NAudio's public `AudioClient` / `AudioCaptureClient` with our own loop, (2) own interop. The second step is bounded work because the capture path is small.

## 2. WASAPI shared vs exclusive, event-driven capture, timestamps

### 2.1 Shared vs exclusive

| Aspect | Shared | Exclusive |
|---|---|---|
| Format | Engine mix format always works; same rate and channel count in integer form usually works; other rates need `AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM` (engine resampler) | Any format the driver accepts; app and device exchange data directly, bypassing the audio engine |
| Rate | The "Default Format" the user picked in the Sound control panel (Advanced tab) | Whatever `IsFormatSupported(EXCLUSIVE)` accepts |
| Coexistence | Other apps keep using the mic | Seizes the endpoint; other streams are silenced or fail; user can forbid exclusive mode per device (`AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED`); `AUDCLNT_E_DEVICE_IN_USE` if taken |
| Period | 10 ms default; smaller only via IAudioClient3 | device period, down to `GetDevicePeriod` minimum |
| Volume | endpoint volume applies (hardware or software) | only hardware volume applies; software volume is bypassed |

[verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/device-formats] [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/exclusive-mode-streams] [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize] [verified: https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume]

Microsoft's own current guidance is to evaluate shared mode before exclusive mode "unless you have a hard requirement for bit-exact output or custom sample rates". [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/exclusive-mode-streams]

For NoiseTrace shared mode is right: users will often run a game, a call or a stress test at the same time, and RAW shared mode already removes the software effects. The only real benefit of exclusive mode is a sample rate different from the user's shared default (e.g. 96 kHz).

### 2.2 Event-driven capture

- Set `AUDCLNT_STREAMFLAGS_EVENTCALLBACK` (0x00040000), call `SetEventHandle` after `Initialize` and before `Start`, wait on the event, then drain: loop `GetNextPacketSize` / `GetBuffer` / `ReleaseBuffer` until empty. Each `GetBuffer` returns exactly one packet; read all of it or none; `GetBuffer` and `ReleaseBuffer` must be on the same thread; do not hold a packet longer than one period or data may be lost. [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer] [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/audclnt-streamflags-xxx-constants]
- Exclusive + event: `hnsBufferDuration` must equal `hnsPeriodicity` (non-zero), two ping-pong buffers, possible `AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED` retry. The docs say shared + event callers "must set both hnsPeriodicity and hnsBufferDuration to 0". [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize] NAudio passes a non-zero buffer duration with periodicity 0 for both share modes [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs]; that is long-standing practice in shared mode [from memory - unverified], but exclusive + event through NAudio must be tested before we expose it (fallback: `WithPollingSync()`).
- A larger buffer does not add latency: "For a capture stream, the latency through the buffer is determined solely by the separation between the engine's write pointer and the client's read pointer." [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize]
- Engine period: 10 ms by default (480 frames at 48 kHz). IAudioClient3 allows smaller periods when the driver supports them; the inbox HDAudio driver supports 128 frames (2.67 ms at 48 kHz) to 480 frames. If one app requests small buffers, every stream on that endpoint and mode switches to them. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/low-latency-audio]
- **Do not use low-latency mode in NoiseTrace.** "Low latency means higher power consumption ... the CPU will wake up more often". [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/low-latency-audio] We measure noise against CPU/GPU load; perturbing wake-ups is the wrong trade, and timestamps make latency irrelevant.
- Thread priority: Microsoft recommends MMCSS ("Audio" / "Pro Audio") for buffer-servicing threads. [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/exclusive-mode-streams] NoiseTrace users will capture while a stress test saturates every core, so MMCSS is required here, not optional (our assessment).

### 2.3 Timestamps

- `pu64DevicePosition`: stream-relative frame index of the first frame of the packet. `pu64QPCPosition`: performance-counter value "at the time that the audio endpoint device recorded the device position of the first audio frame in the data packet", already converted to 100 ns units: `qpc100ns = 10,000,000 * t / f` (t = raw QPC ticks, f = QueryPerformanceFrequency). [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer]
- Flags: `AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY` = glitch (Windows 7+), `SILENT` = treat as silence, `TIMESTAMP_ERROR` = position/QPC not valid for this packet. [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer]
- `System.Diagnostics.Stopwatch` uses QPC; QPC is monotonic, consistent across cores, independent of wall-clock adjustments, and keeps counting across sleep; do not assume a particular frequency (often 10 MHz, not guaranteed). PC crystals are typically +/-30 to 50 ppm. [verified: https://learn.microsoft.com/en-us/windows/win32/sysinfo/acquiring-high-resolution-time-stamps]

Design rules (ours):

```csharp
// One clock for audio, telemetry and UI markers: QPC in 100 ns units.
static long NowQpc100ns() {
    long t = Stopwatch.GetTimestamp(), f = Stopwatch.Frequency;
    return (t / f) * 10_000_000 + (t % f) * 10_000_000 / f;   // no overflow, no precision loss
}
// time of sample n in a packet:      t(n) = qpcPosition + n * 10_000_000 / fs
// frames lost between packets k-1,k: devicePos[k] - (devicePos[k-1] + frames[k-1])   (expect 0)
// real sample rate over >= 60 s:     fsActual = dFrames / (dQpc100ns / 1e7)          (report ppm deviation)
```

- Timestamp telemetry samples with `NowQpc100ns()` at read time; store one UTC anchor per session for display only.
- Never derive long-run time from `n / fs`; the audio clock drifts against QPC (cheap USB devices can be off by hundreds of ppm [from memory - unverified]). Anchor each packet to its QPC value; when `TimestampError` is set, extrapolate from the previous packet.
- Accuracy expectation: driver-dependent; Microsoft notes that timestamp quality is hard for DSP pipelines. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/low-latency-audio] Hardware sensors update at roughly 0.5 to 2 Hz, so +/-10 ms audio timing is far better than needed [from memory - unverified for sensor rates].

## 3. RAW capture and system effects

### 3.1 What RAW means and how to request it

- Apps choose a category; drivers define modes; Windows maps category to mode. "Applications do not have the option to change the mapping ... They cannot find out what mode is used for each of their streams" — the only thing visible is RAW vs non-RAW. Modes: Raw, Default, Movies, Media, Speech, Communications, Notification. Drivers must support at least Raw or Default. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes]
- Driver requirement: "Raw capture streams must not include any time varying or adaptive processing, such as echo control, automatic gain control, or noise suppression. The only audio processing permitted in raw capture is linear equalization to flatten frequency response." [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes]
- `AUDCLNT_STREAMOPTIONS_RAW`: "bypasses all signal processing except for endpoint specific, always-on processing in the Audio Processing Object (APO), driver, and hardware" (Windows 8.1+). Set through `IAudioClient2::SetClientProperties(AudioClientProperties{cbSize, bIsOffload, eCategory, Options})` after activation and before `Initialize`. [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/ne-audioclient-audclnt_streamoptions] [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes]
- APO placement: stream effects (SFX) "are not used for raw streams"; Windows 10 "loads RAW MFX but not RAW SFX"; "An endpoint effect is always applied, even to raw streams." [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-processing-object-architecture]
- Capability: `System.Devices.AudioDevice.RawProcessingSupported` = `PKEY_Devices_AudioDevice_RawProcessingSupported`, fmtid `{8943B373-388C-4395-B557-BC6DBAFFAFDB}`, pid 2, Boolean. "If ... false, applications cannot set the 'use RAW' flag." [verified: https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-audiodevice-rawprocessingsupported] [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes]
- Failure code candidate: `AUDCLNT_E_RAW_MODE_UNSUPPORTED` = `AUDCLNT_ERR(0x027)` = 0x88890027 exists in the headers [verified: https://docs.rs/winapi/0.3.9/src/winapi/um/audioclient.rs.html]; which call returns it (SetClientProperties or Initialize) is not documented — verify on devices.
- Microsoft's caution on raw: "The capture signal might come in a format that the application can't understand" and "The latency might be improved." [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/low-latency-audio] In practice: raw multi-mic arrays may deliver more channels and un-equalised capsules.

**Does NAudio expose it? Yes.** `new WasapiRecorderBuilder().WithRawMode()`; or low level `AudioClient.SetClientProperties(AudioStreamCategory.Other, AudioClientStreamOptions.Raw)`. `AudioStreamCategory` contains Other=0 ... Communications=3 ... Speech=9, Movie=10, Media=11, FarFieldSpeech=12, UniformSpeech=13, VoiceTyping=14. NAudio's docs say `StartRecording` throws `InvalidOperationException` when raw is unsupported; the code path shown calls `SetClientProperties` directly, so catch `Exception` and inspect `HResult`. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/Docs/WasapiRecorder.md] [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/AudioStreamCategory.cs] [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs]

Reading the capability with NAudio (key not predefined): `device.Properties.TryGetValue<bool>(new PropertyKey(new Guid("8943B373-388C-4395-B557-BC6DBAFFAFDB"), 2), out var raw)`. `PropertyStore` exposes `Contains(PropertyKey)`, `TryGetValue<T>`, and an indexer that throws on a missing key. [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/PropertyStore.cs] Whether the IMMDevice endpoint store actually surfaces this key (the documented route is the WinRT `DeviceInformation` property of the same name) is [from memory - unverified]; fallback is "try raw, on failure reopen without it".

### 3.2 Detecting active effects

| Signal | How | Meaning / limits |
|---|---|---|
| `PKEY_AudioEndpoint_Disable_SysFx` `{1da5d803-d492-4edd-8c23-e0c0ffee7f0e}`,5, `VT_UI4` | `device.Properties` with `PropertyKeys.PKEY_AudioEndpoint_Disable_SysFx` (predefined in NAudio) | `ENDPOINT_SYSFX_ENABLED` / `ENDPOINT_SYSFX_DISABLED` for the shared-mode stream. "Applies only to the local-effects and global-effects APOs that were installed by the .inf file" of that adapter. [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/pkey-audioendpoint-disable-sysfx] [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/PropertyKeys.cs] Numeric values 0/1 and the link to the Settings "Audio enhancements" switch are [from memory - unverified]. |
| Effect list per category and RAW/Default, no stream needed | WinRT `Windows.Media.Effects.AudioEffectsManager.CreateAudioCaptureEffectsManager(deviceId, MediaCategory, AudioProcessing)` then `GetAudioCaptureEffects()`; event `AudioCaptureEffectsChanged`. Windows 10 10240+. | Returns `AudioEffectType`: AcousticEchoCancellation=1, NoiseSuppression=2, AutomaticGainControl=3, BeamForming=4, ConstantToneRemoval=5, Equalizer=6, ..., DynamicRangeCompression=17, FarFieldBeamForming=18, DeepNoiseSuppression=19. [verified: https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.audioeffectsmanager] [verified: https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.audiocaptureeffectsmanager] [verified: https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.audioeffecttype] Hardware DSP effects appear only if the driver advertises them through a proxy APO. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-processing-object-architecture] |
| Effect list and on/off state of our actual stream | Win32 `IAudioEffectsManager` from `IAudioClient::GetService` (Windows build 22000+): `GetAudioEffects` returns `AUDIO_EFFECT { id, canSetState, state }`; `SetAudioEffectState`; change-notification callback. | Lets an app turn off effects that report `canSetState` (errors `AUDCLNT_E_EFFECT_NOT_AVAILABLE`, `AUDCLNT_E_EFFECT_STATE_READ_ONLY`). Needs our own COM interop: NAudio keeps `IAudioClient` internal. [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nn-audioclient-iaudioeffectsmanager] |
| FX property store (which APO CLSIDs are registered) | Registry under the endpoint's `FxProperties`; Windows 11 adds Default / User / Volatile sub-stores | Diagnostics only. Sub-store structure [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/windows-11-apis-for-audio-processing-objects]; exact registry path and `PKEY_FX_*` ids [from memory - unverified]. |

- Deep Noise Suppression has its own effect GUID since Windows 11 24H2 (`AUDIO_EFFECT_TYPE_DEEP_NOISE_SUPPRESSION` `6f64add0-8211-11e2-8c70-2c27d7f001fa`); Microsoft's `IAudioEffectsManager` sample detects and disables exactly this effect. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes] [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nn-audioclient-iaudioeffectsmanager] That Windows Studio Effects "Voice Focus" is reported as this effect type is an inference [from memory - unverified].
- For NoiseTrace the harmful effects are NoiseSuppression, DeepNoiseSuppression, **ConstantToneRemoval** (documented as attenuating "constant background noise such as tape hiss, electric fans or hums" — precisely our signal), AutomaticGainControl, AcousticEchoCancellation, BeamForming/FarFieldBeamForming, DynamicRangeCompression. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes]

### 3.3 What an app cannot control or see

- The category-to-mode mapping and the actual mode in use. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes]
- Endpoint effects (EFX) and anything in the driver, codec DSP, USB/Bluetooth device firmware: always on, even for raw streams. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-processing-object-architecture]
- Vendor control panels (Realtek, Dolby, Waves, Intel Smart Sound, headset companion apps) and virtual microphones (NVIDIA Broadcast, Krisp, VoiceMeeter): their processing is outside the Windows properties above. [from memory - unverified]
- Writing the endpoint property store needs an administrative client (and we should not do it). [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/MMDevice.cs]
- Therefore also keep an empirical check (ours): a noise floor that is exactly zero or implausibly low, or a steady tone whose level decays within 2 to 10 s of onset, indicates gating/suppression regardless of what the properties claim.

## 4. Supported formats and input gain state

- There is no "list formats" call. Facts available: `IAudioClient::GetMixFormat` (always a `WAVEFORMATEXTENSIBLE`; the engine works in float), `PKEY_AudioEngine_DeviceFormat` (the shared-mode format the user selected in mmsys.cpl), `PKEY_AudioEngine_OEMFormat`, and `IsFormatSupported`. [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/device-formats] [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/PropertyKeys.cs]
- Shared: `S_OK` = supported, `S_FALSE` + closest match, `AUDCLNT_E_UNSUPPORTED_FORMAT`. The engine always supports the mix format and typically integer variants with the same rate and channel count; `ppClosestMatch` must be non-null. Exclusive: `S_OK` or `AUDCLNT_E_UNSUPPORTED_FORMAT`, queried from the driver. [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-isformatsupported]
- Driver quirk: for 1- or 2-channel PCM call `IsFormatSupported` twice, once with plain `WAVEFORMATEX` and once with `WAVEFORMATEXTENSIBLE`, because some drivers accept only one. [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/device-formats]
- NAudio: `AudioClient.IsFormatSupported(AudioClientShareMode, WaveFormat)` and the overload with `out WaveFormat? closestMatchFormat` (signature changed in 3.1.0). [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/AudioClient.cs]
- Shared-mode consequence: the sample rate we get is the user's "Default Format". If it is 48 kHz and the device can do 96 kHz, only the user (Sound settings) or exclusive mode can change that. A format change by the user invalidates the stream (`DisconnectReasonFormatChanged`), see section 5.

Probe procedure (run once per device on a throwaway `AudioClient`, before capture, cache by device id):

1. Record `MixFormat`, `DeviceFormat`, `OEMFormat`, `DefaultDevicePeriod`, `MinimumDevicePeriod`, raw support.
2. Exclusive matrix: rates {44100, 48000, 88200, 96000, 176400, 192000} x sample types {PCM16, PCM24 packed, PCM24-in-32 (`wValidBitsPerSample`=24), PCM32, IEEE float32} x channels {1, 2, mix-format count}, both descriptor styles for <= 2 channels.
3. Present only results that returned `S_OK`; label "driver-reported", since a format being accepted says nothing about acoustic bandwidth (section 7).

Input gain state = `IAudioEndpointVolume`, read-only for us:

- Methods: `GetMasterVolumeLevel` (dB), `GetMasterVolumeLevelScalar` (0.0 to 1.0, audio-tapered, non-linear), `GetMute`, `GetVolumeRange` (min/max/step dB, driver-dependent), per-channel variants, `QueryHardwareSupport`, `RegisterControlChangeNotify`. Hardware controls are used if present, otherwise the engine implements volume/mute in software (shared mode only). For shared-mode capture the session volume is tied to the endpoint volume. Microsoft warns against apps changing the master level. [verified: https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume]
- NAudio: `MMDevice.AudioEndpointVolume` with `MasterVolumeLevel`, `MasterVolumeLevelScalar`, `Mute`, `VolumeRange`, `Channels`, `StepInformation`, `HardwareSupport`, event `OnVolumeNotification` (posted to the captured SynchronizationContext, else raised on a COM thread). [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/AudioEndpointVolume.cs]
- Store dB, scalar, mute, range and hardware/software flag with every capture segment and write a marker on every change: levels before and after a gain change are not comparable. Separate "Microphone Boost" and driver AGC switches live in the device topology and may not be reflected here [from memory - unverified].

## 5. Hot-plug, default-device change, invalidation, recovery

- `IMMNotificationClient` callbacks: `OnDefaultDeviceChanged`, `OnDeviceAdded`, `OnDeviceRemoved`, `OnDeviceStateChanged`, `OnPropertyValueChanged`. Rules: callbacks must be non-blocking, must not call Register/Unregister, must not release the last reference to an MMDevice object; endpoint id strings are opaque. [verified: https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nn-mmdeviceapi-immnotificationclient]
- NAudio 3: `MMDeviceEnumerator.CreateNotificationClient(useSynchronizationContext)` returns `MMDeviceNotificationClient` with events `DefaultDeviceChanged` (flow, role, id), `DeviceAdded`, `DeviceRemoved`, `DeviceStateChanged` (id, new state), `PropertyValueChanged` (id, key). Without a sync context, handlers run on the Windows audio worker thread and must not call back into the audio stack (deadlock risk). [verified: https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/MMDeviceNotificationClient.cs] [verified: https://raw.githubusercontent.com/naudio/NAudio/main/Docs/MigratingFromNAudio2.md]
- `AUDCLNT_E_DEVICE_INVALIDATED`: device unplugged, or hardware "reconfigured, disabled, removed, or otherwise made unavailable". Session disconnect reasons: device removal, audio service shutdown, **format changed**, session logoff/disconnect, exclusive-mode override. Recovery per Microsoft: release `IAudioClient` and every service interface; default-device apps re-query the default endpoint and re-activate; specific-device apps retry the same device, then ask the user. [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/recovering-from-an-invalid-device-error] [verified: https://learn.microsoft.com/en-us/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessionevents-onsessiondisconnected]
- Other errors to classify: `AUDCLNT_E_RESOURCES_INVALIDATED`, `AUDCLNT_E_SERVICE_NOT_RUNNING`, `AUDCLNT_E_ENDPOINT_CREATE_FAILED`, `AUDCLNT_E_DEVICE_IN_USE`, `AUDCLNT_E_BUFFER_ERROR` (exclusive only), and a failed `Initialize` can poison the client so always create a new one. [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize] [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer]
- HRESULT values (code numbers from the header, facility prefix 0x8889): DEVICE_INVALIDATED 0x88890004, UNSUPPORTED_FORMAT 0x88890008, DEVICE_IN_USE 0x8889000A, EXCLUSIVE_MODE_NOT_ALLOWED 0x8889000E, ENDPOINT_CREATE_FAILED 0x8889000F, SERVICE_NOT_RUNNING 0x88890010, BUFFER_ERROR 0x88890018, RESOURCES_INVALIDATED 0x88890026, RAW_MODE_UNSUPPORTED 0x88890027. [verified: https://docs.rs/winapi/0.3.9/src/winapi/um/audioclient.rs.html]
- Automatic stream routing (Windows 10 1607+) exists: activate through `ActivateAudioInterfaceAsync` with `DEVINTERFACE_AUDIO_CAPTURE` and Windows moves the stream when the default changes; NAudio exposes it as `WithDefaultDeviceStreamRouting()`. [verified: https://learn.microsoft.com/en-us/windows/win32/coreaudio/automatic-stream-routing] **We should not use it**: a silent switch to another microphone changes sensitivity, bandwidth, raw support and gain in the middle of a measurement. Explicit re-open gives a clean segment boundary and a fresh capability probe (our assessment).
- Bluetooth trap: on Windows 11, when "an application opens the input (microphone) endpoint" the headset switches from A2DP to HFP (mono, 8 or 16 kHz) and the user's music degrades. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-classic-audio] Never auto-open a Bluetooth microphone; warn first.

Recovery pattern (ours):

```
Idle -> Opening -> Running -> Faulted(reason) -> Recovering(backoff) -> Running
                                              -> WaitingForDevice | PermissionDenied | UserActionNeeded
```

- One long-lived `MMDeviceEnumerator` + notification client. Every callback (`RecordingStopped`, device events, volume events, watchdog) only posts a small message to a `Channel<T>`; a single supervisor task owns all open/close calls, so no audio API is ever called from a callback and operations are serialised.
- Triggers: `RecordingStopped` with exception (classify by `HResult`), `DeviceStateChanged`/`DeviceRemoved` for our id, `DefaultDeviceChanged` (Flow=Capture, Role=Console) when the user chose "follow default" (debounce 300 ms; it fires once per role), watchdog "no packet for 2 s while Running", system resume.
- Action: dispose the recorder with `DisposeAsync` (never from a callback), re-resolve the device, re-probe capabilities, re-open, start a **new segment** (format may differ). Backoff 250 ms, 500 ms, 1 s, 2 s, then every 5 s; stop retrying on `E_ACCESSDENIED` and on "device not present" (wait for an event instead).
- Build the recorder on the supervisor (thread-pool, MTA, no SynchronizationContext) so that `RecordingStopped` is not marshalled through the UI thread.

## 6. Microphone privacy permission (unpackaged Win32)

- Settings structure: Windows 11 "Microphone access" (device), "Let apps access your microphone", per-app list for packaged apps, and one switch "Let desktop apps access your microphone"; Windows 10 has the same hierarchy with "Allow ..." wording. Stable Windows has no per-app switch for desktop apps. [verified: https://support.microsoft.com/en-us/windows/turn-on-app-permissions-for-your-microphone-94991183-f69d-b4cf-4679-c98ca45f577a]
- Failure mode: with the switch off, `IAudioClient::Initialize` returns `E_ACCESSDENIED` (0x80070005), per the cubeb/Firefox investigation, which also states that Windows offers no dedicated pre-check API. [verified: https://bugzilla.mozilla.org/show_bug.cgi?id=1752163] Microsoft documents the same pattern for cameras (check for `E_ACCESSDENIED` on initialisation, then send the user to Settings) and documents `AppCapability.CheckAccess()` only for packaged apps. [verified: https://learn.microsoft.com/en-us/windows/apps/develop/camera/camera-privacy-setting] [verified: https://learn.microsoft.com/en-us/uwp/api/windows.security.authorization.appcapabilityaccess.appcapability]
- Pre-check that works without opening the device: `Windows.Devices.Enumeration.DeviceAccessInformation.CreateFromDeviceClass(DeviceClass.AudioCapture).CurrentStatus` (Allowed / DeniedByUser / DeniedBySystem / Unspecified) plus the `AccessChanged` event (Windows 10 10240+). Electron uses exactly this for `systemPreferences.getMediaAccessStatus('microphone')` in unpackaged apps and falls back to "allowed" if the call fails. [verified: https://learn.microsoft.com/en-us/uwp/api/windows.devices.enumeration.deviceaccessinformation] [verified: https://raw.githubusercontent.com/electron/electron/main/shell/browser/api/electron_api_system_preferences_win.cc]
- Registry (undocumented, read-only diagnostics, do not write): `HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone` with `Value` = `Allow`/`Deny`; subkey `NonPackaged` for desktop apps, with per-executable subkeys whose names are the exe path with `#` in place of `\` and FILETIME values `LastUsedTimeStart` / `LastUsedTimeStop`; a machine-wide copy under HKLM. [search snippet: https://windowsforum.com/news/windows-11-check-last-recorded-camera-and-microphone-use.442164/] [search snippet: https://www.thewindowsclub.com/delete-last-accessed-timestamp-for-location-camera-microphone] Which exact value backs which Settings switch, and the Group Policy override, are [from memory - unverified].
- Deep link: `ms-settings:privacy-microphone` is the documented URI; related: `ms-settings:sound`, `ms-settings:sound-devices`, `ms-settings:sound-defaultinputproperties`, `ms-settings:sound-properties?endpointId={...}`. Launch with `Launcher.LaunchUriAsync` or `ShellExecute`. [verified: https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings-app] From .NET: `Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true })` [from memory - unverified].
- Upcoming change: Microsoft announced (2026-09-23) per-app camera/microphone/location controls for desktop apps, with a permission prompt on first use for newly installed apps and an "Unsigned" label for apps without a verifiable publisher; Experimental Insider channel only, no general-availability date. [verified: https://techcommunity.microsoft.com/blog/windows-itpro-blog/giving-you-more-control-over-camera-microphone-and-location/4559374] Implications: sign releases; start capture off the UI thread with a "waiting for Windows permission" state; expect denial per app, not only globally.

Flow (ours): pre-check; if denied show an explanation and the Settings button without touching the device; otherwise open; on `HResult == unchecked((int)0x80070005)` (check on any exception type) go to `PermissionDenied`; re-check on `AccessChanged` and on window activation. Add a "silent stream" hint: if every packet for 3 s is flagged `Silent` or is exactly zero, show "muted or blocked" with the mute state and access status.

## 7. Measurement limits

### 7.1 Bandwidth

- Sampling at fs represents content below fs/2 only: 48 kHz gives < 24 kHz, 44.1 kHz gives < 22.05 kHz. The ADC decimation filter needs a transition band, so trust roughly up to 0.45 fs (about 21.6 kHz at 48 kHz) [from memory - unverified]. Anything the anti-alias filter does not remove folds back to `f_alias = |f - round(f / fs) * fs|`, so an ultrasonic switching tone can appear as a phantom audible line. Practical test (ours): re-capture at another rate; real tones stay put, aliases move.
- A higher stream rate does not create bandwidth. If Windows resamples (shared mode with `AUTOCONVERTPCM`, or a Bluetooth endpoint), content above the device's native Nyquist is simply absent. Bluetooth Classic microphones use HFP: mono at 8 kHz (narrowband) or 16 kHz (wideband mSBC), i.e. at most about 4 or 8 kHz of audio bandwidth; A2DP has no microphone path. [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-classic-audio]
- Estimate the effective bandwidth at run time (ours): the highest frequency where the long-term noise floor is still within about 20 dB of the 1 to 4 kHz floor; show it and grey out the spectrum above it.

Typical device classes (orientation only):

| Device | Typical usable response | Notes |
|---|---|---|
| Laptop built-in array (MEMS) | about 100 Hz to 8-16 kHz after vendor tuning | strong DSP by default (beamforming, NS); chassis/fan-borne vibration couples directly; raw mode matters most here [from memory - unverified] |
| Webcam mic | about 100 Hz to 8-16 kHz | AGC in firmware is common and not switchable [from memory - unverified] |
| Analog/USB headset boom | about 100 Hz to 10-16 kHz | voice-shaped response; USB dongles often 16-bit / 48 kHz [from memory - unverified] |
| Bluetooth headset | <= 4 kHz or <= 8 kHz | HFP limits, see above [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-classic-audio] |
| USB condenser | 20 Hz to 20 kHz nominal | e.g. Blue Yeti: 20 Hz-20 kHz, 16-bit / 48 kHz, max SPL 120 dB [search snippet: https://www.bhphotovideo.com/c/product/857749-REG/Blue_YETI_Yeti_Multi_Pattern_USB_Microphone.html] |
| Phone MEMS (phone probe) | about 50 Hz to 20 kHz capsule; OS/browser processing dominates | high-frequency peak from port/cavity (Helmholtz) resonance, often in the 15-25 kHz region [search snippet: https://www.mouser.com/pdfDocs/Infineon-AN557_MEMS_microphone_mechanical_and_acoustical_implementation-AN-v01_01-EN.pdf] |

### 7.2 Noise floor

- MEMS data-sheet relations: equivalent input noise `EIN = 94 dB SPL - SNR`; dynamic range = acoustic overload point - EIN; AOP is commonly specified at 10 % THD. Examples: SNR 62 dB gives EIN 32 dB SPL; a part with AOP 120 dB SPL has sensitivity -26 dBFS at 94 dB SPL (peak-referenced). [search snippet: https://www.mouser.lt/pdfDocs/AN-1112-v11-3.pdf] [search snippet: https://www.mouser.com/applications/mems-microphones] So common microphones have 25 to 35 dB(A) of self-noise; a quiet PC at 0.5 m can be at or below that [from memory - unverified].
- Quantisation floor: dynamic range is about 6.02 n + 1.76 dB, i.e. 98.1 dB for 16 bit. [verified: https://en.wikipedia.org/wiki/DBFS] In practice the microphone and preamp, not the word length, set the floor.
- Tones survive below the broadband floor because an FFT concentrates a tone in one bin while spreading noise: `L_noise_per_bin = L_broadband - 10 log10((fs/2) / (ENBW_bins * fs / N))`. With fs = 48 kHz, N = 8192, Hann (ENBW 1.5 bins = 8.79 Hz) the per-bin noise is 34.4 dB below broadband; N = 16384 gives 37.4 dB (our arithmetic). Coil whine is therefore detectable even when broadband level changes are not.

### 7.3 dBFS conventions

- AES17 / IEC 61606: "the RMS value of a full-scale sine wave is designated 0 dB FS"; a full-scale square wave then reads about +3 dBFS. The other convention in the wild makes peak and RMS references identical, so a full-scale sine reads -3.01 dBFS RMS. True inter-sample peaks are written dBTP. [verified: https://en.wikipedia.org/wiki/DBFS] AES17 full scale is defined with a 997 Hz sine whose positive peak reaches positive full scale. [search snippet: https://rohde-schwarz.com/ae/_78704-30152.html]
- NoiseTrace convention (document it in the UI help and in exported files): with samples normalised to [-1, 1), `L_rms_dBFS = 20 log10(sqrt(2) * rms)`, `L_peak_dBFS = 20 log10(max|x|)`, spectral line `A_k = 2 |X_k| / (N * CG)` with coherent gain CG (Hann 0.5) so that a full-scale sine reads 0 dBFS in both the meter and the spectrum; noise densities scaled by ENBW and labelled dBFS/Hz.
- Integer to float: divide by 2^(bits-1) (32768, 8388608, 2147483648). Float streams may legitimately exceed +/-1.0 [from memory - unverified].

### 7.4 Clipping detection (ours)

- Hard clip: block peak >= -0.1 dBFS (|x| >= 0.9886) **and** a run of >= 3 consecutive samples within one 16-bit LSB (3.05e-5) of that peak.
- Upstream clip (ADC clipped before a gain stage or APO scaled it): flat-top runs of >= 4 near-identical consecutive samples at the block extreme while peak > -6 dBFS.
- Float overs: any |x| > 1.0.
- Warnings: peak > -3 dBFS "reduce input level"; RMS < -70 dBFS and not flagged silent "level very low"; exact digital zero for > 1 s "muted, blocked or gated".
- Report clipped-sample count per block and exclude clipped blocks from spectra (clipping creates harmonics that look like tonal noise).

### 7.5 Why not dB SPL

Digital level = sound pressure level + capsule sensitivity + analog/digital gain (endpoint volume, boost) + any processing gain, and every term is unknown and device-specific: endpoint volume ranges are "dependent on the audio driver" [verified: https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume], effects may be adaptive, the frequency response is not flat, and nothing meets a sound-level-meter standard such as IEC 61672 [from memory - unverified]. Rules: show dBFS and "dB relative to this session's baseline"; offer optional user calibration (reference calibrator or a trusted meter reading) stored per device id + gain + raw/effects state, labelled "estimated dB SPL (user-calibrated)", and invalidate it when any of those change.

## 8. Recommended capture design for NoiseTrace

Projects: `NoiseTrace.Core` (`net10.0`, platform-neutral: `IAudioCaptureSource`, `CaptureBlock`, `CaptureSegmentInfo`, DSP) and `NoiseTrace.Audio.Windows` (`net10.0-windows10.0.19041.0` for the WinRT calls [TFM detail from memory - unverified]; references `NAudio.Wasapi` 3.4.0). A later Linux/macOS backend implements the same interface (NAudio.Alsa / NAudio.MacOS or SoundFlow).

Open sequence (supervisor task):

1. Permission pre-check (section 6).
2. Resolve device: explicit id via `enumerator.GetDevice(id)` or default capture endpoint (`DataFlow.Capture`, `Role.Console`). If the endpoint is Bluetooth, require explicit user confirmation.
3. Probe and snapshot: friendly name, form factor, mix/device format, raw supported, `Disable_SysFx`, effect lists for (Other, Raw) and (Other, Default), endpoint volume dB/scalar/mute/range/hardware flag.
4. Build and start:

```csharp
var b = new WasapiRecorderBuilder()
    .WithDevice(device)
    .WithSharedMode()
    .WithEventSync()
    .WithBufferLength(200)                     // headroom against scheduling stalls; adds no latency
    .WithMmcssThreadPriority("Pro Audio");     // capture must survive 100 % CPU stress tests
if (rawSupported) b = b.WithRawMode();          // AudioStreamCategory.Other + AUDCLNT_STREAMOPTIONS_RAW
var rec = b.Build();                            // no WithFormat: take the mix format, no resampler
var fmt = rec.WaveFormat;                       // inspect encoding / bits / valid bits / channels
rec.DataAvailable += (buffer, flags, devicePosition, qpcPosition) => {
    var block = pool.Rent(buffer.Length);       // audio thread: copy + enqueue only
    buffer.CopyTo(block);
    queue.Writer.TryWrite(new CaptureBlock(block, buffer.Length, flags, devicePosition, qpcPosition));
};
rec.RecordingStopped += (_, e) => supervisor.Post(new CaptureStopped(e.Exception));
rec.StartRecording();
```

5. If step 4 fails with raw requested and the error is not access-denied or device-invalidated, retry once without `WithRawMode()` and mark the segment "processed (raw unavailable)".

Rules for the data path:

- Audio thread does a memcpy and a bounded-queue write, nothing else (no allocation beyond pooled buffers, no logging, no locks shared with the UI). If the queue is full, count the drop and insert a gap marker; never block.
- A consumer thread converts to float32 per channel (PCM16, PCM24 packed, PCM24-in-32, PCM32, float32), keeps channels separate (summing array microphones comb-filters), computes level/clipping per block, feeds the analysis ring buffer and the optional recorder.
- Every block carries `(segmentId, devicePosition, qpcPosition, flags, frames)`. `DataDiscontinuity`, a device-position gap, `TimestampError` and `Silent` become timeline markers; flagged blocks are excluded from statistics.
- Every (re)open starts a new segment with its own metadata snapshot. Endpoint volume/mute changes and effect-list changes add markers and set a "levels not comparable across this point" flag.
- UI honesty: show mode badge "RAW" / "Processed", list detected effects with the harmful ones highlighted, show effective bandwidth, sample rate and its measured ppm deviation, glitch count.

Defaults worth hard-coding: buffer 200 ms; engine period 10 ms (expect 480-frame packets at 48 kHz); watchdog 2 s; default-device debounce 300 ms; re-open backoff 250 ms / 500 ms / 1 s / 2 s / 5 s; analysis FFT 8192 or 16384 points Hann at 48 kHz (5.86 Hz or 2.93 Hz bins).

Optional later features: exclusive-mode "high-rate capture" (only after device tests); `IAudioEffectsManager` on Windows 11 to show real per-stream effect state and offer to switch off effects that allow it; alias check by re-capturing at a second rate.

## 9. Needs verification on real devices

1. Raw mode across device classes (Realtek/Intel SST laptop array, USB condenser, webcam, USB headset, Bluetooth): is `RawProcessingSupported` readable through NAudio's `MMDevice.Properties`; which call fails and with which HRESULT / exception type when raw is requested but unsupported.
2. Privacy denial on Windows 10 22H2 and Windows 11 23H2/24H2/25H2: which call fails (`Activate`, `Initialize`, `Start`), HRESULT and NAudio exception type, or a silent stream instead; `DeviceAccessInformation` status values for an unpackaged .NET 10 app; behaviour on the Insider per-app-consent builds (does `Initialize` block on the prompt).
3. NAudio 3.4.0 robustness: unplug during capture, default-format change during capture, sleep/resume, audio service restart, repeated stop/start, `DisposeAsync` timing; `RecordingStopped` exception `HResult` in each case.
4. Timestamp quality per device class: QPC jitter, frequency of `TimestampError` and `DataDiscontinuity`, measured sample-rate deviation; discontinuity rate under full CPU/GPU stress with and without MMCSS.
5. Whether endpoint volume (software and hardware) still applies to raw streams; what a hardware mute key / privacy shutter produces (Silent flag, zeros, or noise).
6. WinRT `AudioCaptureEffectsManager` from an unpackaged app: mapping from MMDevice endpoint id to the device-interface id it expects; results on Windows Studio Effects / Voice Focus machines for Raw vs Default; meaning of `Disable_SysFx` when "Audio enhancements" is set to Off in Windows 11.
7. Exclusive-mode probing: results while another app is capturing, with exclusive mode disallowed, on Bluetooth endpoints (does probing or activation already trigger the HFP switch); NAudio exclusive + event-driven initialisation.
8. Mix formats that are not float32 (NAudio docs warn this happens) and raw-mode channel counts on array microphones.
9. Aliasing behaviour of cheap PDM/MEMS paths (ultrasonic source test) and effective bandwidth per device class to replace the from-memory table in 7.1.

## Sources

Fetched and read:

- https://www.nuget.org/packages/NAudio
- https://www.nuget.org/packages/NAudio.Wasapi
- https://github.com/naudio/NAudio
- https://github.com/naudio/NAudio/releases
- https://github.com/naudio/NAudio/releases/tag/v3.0.0
- https://github.com/naudio/NAudio/commits/main
- https://github.com/naudio/NAudio/tree/main/src/NAudio.Wasapi
- https://github.com/naudio/NAudio/tree/main/src/NAudio.Wasapi/CoreAudioApi
- https://raw.githubusercontent.com/naudio/NAudio/main/RELEASE_NOTES.md
- https://raw.githubusercontent.com/naudio/NAudio/main/Docs/WasapiRecorder.md
- https://raw.githubusercontent.com/naudio/NAudio/main/Docs/MigratingFromNAudio2.md
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorderBuilder.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/WasapiRecorder.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/AudioClient.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/AudioClientBufferFlags.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/AudioStreamCategory.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/AudioEndpointVolume.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/MMDevice.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/MMDeviceNotificationClient.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/PropertyKeys.cs
- https://raw.githubusercontent.com/naudio/NAudio/main/src/NAudio.Wasapi/CoreAudioApi/PropertyStore.cs
- https://www.nuget.org/packages/CSCore
- https://github.com/filoe/cscore
- https://www.nuget.org/packages/PortAudioSharp2
- https://github.com/csukuangfj/PortAudioSharp2
- https://www.nuget.org/packages/SoundFlow
- https://www.nuget.org/packages/Microsoft.Windows.CsWin32
- https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer
- https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize
- https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-isformatsupported
- https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient2-setclientproperties
- https://learn.microsoft.com/en-us/windows/win32/api/audioclient/ne-audioclient-audclnt_streamoptions
- https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nn-audioclient-iaudioeffectsmanager
- https://learn.microsoft.com/en-us/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessionevents-onsessiondisconnected
- https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume
- https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nn-mmdeviceapi-immnotificationclient
- https://learn.microsoft.com/en-us/windows/win32/coreaudio/audclnt-streamflags-xxx-constants
- https://learn.microsoft.com/en-us/windows/win32/coreaudio/automatic-stream-routing
- https://learn.microsoft.com/en-us/windows/win32/coreaudio/device-formats
- https://learn.microsoft.com/en-us/windows/win32/coreaudio/devinterface-xxx-guids
- https://learn.microsoft.com/en-us/windows/win32/coreaudio/exclusive-mode-streams
- https://learn.microsoft.com/en-us/windows/win32/coreaudio/pkey-audioendpoint-disable-sysfx
- https://learn.microsoft.com/en-us/windows/win32/coreaudio/recovering-from-an-invalid-device-error
- https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-audiodevice-rawprocessingsupported
- https://learn.microsoft.com/en-us/windows/win32/sysinfo/acquiring-high-resolution-time-stamps
- https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes
- https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-processing-object-architecture
- https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/windows-audio-processing-objects
- https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/windows-11-apis-for-audio-processing-objects (partially read)
- https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/low-latency-audio
- https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-classic-audio
- https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.audioeffectsmanager
- https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.audiocaptureeffectsmanager
- https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.audioeffecttype
- https://learn.microsoft.com/en-us/uwp/api/windows.devices.enumeration.deviceaccessinformation
- https://learn.microsoft.com/en-us/uwp/api/windows.security.authorization.appcapabilityaccess.appcapability
- https://learn.microsoft.com/en-us/windows/apps/develop/camera/camera-privacy-setting
- https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/camera-privacy-setting
- https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings-app
- https://support.microsoft.com/en-us/windows/turn-on-app-permissions-for-your-microphone-94991183-f69d-b4cf-4679-c98ca45f577a
- https://techcommunity.microsoft.com/blog/windows-itpro-blog/giving-you-more-control-over-camera-microphone-and-location/4559374
- https://bugzilla.mozilla.org/show_bug.cgi?id=1752163
- https://raw.githubusercontent.com/electron/electron/main/shell/browser/api/electron_api_system_preferences_win.cc
- https://docs.rs/winapi/0.3.9/src/winapi/um/audioclient.rs.html
- https://en.wikipedia.org/wiki/DBFS

Seen only as search-result snippets (lower confidence, not opened or not retrievable):

- https://rohde-schwarz.com/ae/_78704-30152.html (AES17 full-scale definition)
- https://www.mouser.lt/pdfDocs/AN-1112-v11-3.pdf and https://www.mouser.com/applications/mems-microphones (microphone specifications, EIN = 94 - SNR)
- https://www.mouser.com/pdfDocs/Infineon-AN557_MEMS_microphone_mechanical_and_acoustical_implementation-AN-v01_01-EN.pdf (sound-port resonance)
- https://www.bhphotovideo.com/c/product/857749-REG/Blue_YETI_Yeti_Multi_Pattern_USB_Microphone.html (Blue Yeti specifications)
- https://windowsforum.com/news/windows-11-check-last-recorded-camera-and-microphone-use.442164/ and https://www.thewindowsclub.com/delete-last-accessed-timestamp-for-location-camera-microphone (ConsentStore registry layout)
- https://www.nuget.org/packages/Silk.NET and https://www.nuget.org/packages/AlvorKit.MiniAudio.Native/ (alternative packages)
- https://www.infineon.com/assets/row/public/documents/24/49/infineon-im69d130-datasheet-en.pdf, https://www.analog.com/en/resources/analog-dialogue/articles/understanding-microphone-sensitivity.html, https://www.ghacks.net/2026/08/20/windows-11-test-build-adds-per-app-camera-microphone-and-location-controls-for-desktop-programs/ (attempted, not readable)
