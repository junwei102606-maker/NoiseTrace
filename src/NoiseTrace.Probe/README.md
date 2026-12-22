# NoiseTrace.Probe

A phone as a movable wireless microphone, through its browser or the NoiseTrace app for Android (`android/`). The PC listens on
one LAN address and serves one small HTTPS page; the phone pairs with a QR code and streams uncompressed audio that arrives as an
ordinary `IAudioSource`. One code serves both clients. The app additionally recognises this PC by its key (no certificate
warning), is remembered, shows the acoustic map, and can send recordings.
Wire protocol: `docs/PROBE_PROTOCOL.md`. Background: `docs/research/phone-probe.md`.

## Usage

```csharp
await using IProbeServer probe = new ProbeServer(loggerFactory);          // one per application; listens to nothing yet
probe.StatusChanged += status => ...;                                     // state changes, then about 1/s during a session
probe.PairingChanged += pairing => ...;                                   // new URL + QR, or null when none is on offer
probe.ConfirmationRequested += request => ...;                            // show request.Code, call Confirm() or Reject()
probe.PositionAnnounced += position => ...;                               // the user tapped "I am at ..."

try
{
    await probe.StartAsync(new ProbeServerOptions { CertificateDirectory = Path.Combine(dataRoot, "probe") });
}
catch (ProbeServerException e) { ShowError(localizer.Get(ProbeText.ErrorKey(e.Reason)), e.Message); }

DrawQr(probe.Pairing!.QrModules);                                         // [row, column], true = dark; add 4 light modules around it
probe.SetPositions([new ProbePosition("gpu", "Next to the graphics card")]);

await monitor.StartAsync(() => probe.CreateAudioSource());                // Engine.AudioMonitor, like any other source
...
probe.Disconnect();                                                       // end this phone, offer a new code
await probe.StopAsync();                                                  // port closed
```

For the app (all optional; the browser page ignores them):

```csharp
options with { RecordingsDirectory = Path.Combine(dataRoot, "probe", "received") }   // null = recordings are refused
probe.SetMap(new ProbeMap { LayoutId = "tower", Positions = [...], WantedPositionId = "psu", Measurement = ProbeMeasurementState.Ready });
probe.MeasurementRequested += request => ...;                              // "measure here" / "cancel" on the phone
probe.RecordingReceived += recording => Import(recording.Path);           // a complete, checked WAV file; the receiver owns it
probe.PairedDevices; probe.PairedDevicesChanged += ...; probe.ForgetDevice(id);
```

`SetMap` replaces `SetPositions` where the app is to show the drawing and the state of a measurement; call it whenever a part of
it changes. A tap on a position means "measure here" on the browser page and only "I am here" in the app: see
`ProbePositionAnnouncement.StartsMeasurement`. A returning phone goes straight to Connected, without `ConfirmationRequested`.

`RegeneratePairing()` replaces an expired code, `PairingRemaining` drives the countdown, `GetCandidateInterfaces()` fills a
network picker (best first; pass the choice as `options.Address`).

### For a validation

`server.Validation` (`IProbeValidation`) has what the validation centre needs beyond that: round trips one by one, a faster rate of questions, an
interruption on purpose, steps shown on the phone, a measurement of the speed, recordings and positions that stay apart from those of the
user. `Status.Client.Report` is what the app (from 0.12) says about its phone. The checks themselves are in
`NoiseTrace.Verification.Engine/Phone`. The browser page and older apps take no part; the calls then do nothing and say so.

### States

| `ProbeState` | Show |
|---|---|
| Off | Explanation (`probe.intro.*`) and the switch |
| Listening | QR, URL, countdown, steps (`probe.pair.*`). Also the state after a phone has left |
| AwaitingConfirmation | `PendingConfirmation.Code` with yes / no (`probe.confirm.*`); rejected automatically after 120 s |
| Connected | Phone accepted, microphone off or paused on the phone |
| Streaming | Audio arrives |
| Reconnecting | Link lost; resumes by itself within 60 s (`ReconnectSecondsRemaining`) |
| Error | `ErrorReason`; start again to retry |

`ProbeStatus` also has round trip, clock offset and its error bound, drift, latency, gaps, bytes/s, the client (browser,
sample rate, the three processing flags it reports), certificate fingerprint and announced position. Unknown numbers are NaN.

### The audio source

`CreateAudioSource()` may be called at any time; the caller disposes the source, which does not affect the phone session.
`StartAsync` does not throw for audio problems.

| State / issue | Meaning |
|---|---|
| Recovering / DeviceNotFound | Waiting for the first audio from a phone; continues by itself |
| Running / None | Capturing. Blocks of 2048 samples at the phone's rate (48000 or 44100 Hz), flagged `TimestampEstimated` |
| Recovering / None | Phone connected, microphone off or paused there |
| Recovering / ConnectionLost | May resume. Up to 10 s of audio are sent afterwards, so a short outage leaves no gap |
| Stopped / ConnectionLost or None | The phone session ended. Start a source again for the next phone |

The `AudioText` hints talk about Windows devices. For `AudioSourceKind.PhoneProbe`, show the `probe.state.*` texts instead.

## Threading

All members are thread-safe. Server events are raised one at a time, in order, on the thread pool; marshal to the UI thread.
Handlers may call back into the server. `BlockAvailable` runs on the thread that reads the WebSocket (see
`NoiseTrace.Audio`): copy and return. `Status` is cheap enough to poll from a render tick.

## Security

- Off by default. While on: one IPv4 address, one port, HTTP/1.1 over TLS, the embedded page plus `/ws`, nothing from disk. The
  address is chosen automatically only if it is private; a public one must be passed explicitly.
- A phone needs the one-time token (128 bit, 300 s, challenge-response) **and** confirmation on the PC. One phone at a time.
  Five failed attempts switch the listener off. Host, origin, message sizes, rates and sample values are checked.
- **The app** pins the public key of this PC from the QR code and refuses everybody else during the TLS handshake. It proves itself with the
  one-time token and a key of its own; the PC stores the public half (`probe-devices.bin`) and can forget the phone. All
  certificates share one persistent key (`probe-identity.bin`), so renewal and a new address change nothing for a paired phone;
  `ForceNewCertificate` does. While a phone is on the list the last port is used again.
- Files from the app: only from a confirmed phone, one at a time, at most 4 GiB, 1 GiB of the disk stays free, name and folder are
  chosen here, length and SHA-256 are checked before the file gets its final name. Its description is untrusted text.
- The browser warns because the certificate is self-signed. **The code does not prove the PC's identity**: somebody on the
  network path during the first page load could pose as the PC and listen to the phone. Show `probe.intro.trust` and
  `probe.warning.*`; do not tell users that the warning is harmless. `CertificateSha256` allows a manual check.
- Certificates, identity key and list of phones are encrypted with DPAPI for the current user. Tokens and codes are not logged.

### What Windows asks

The first time the probe listens, Windows Defender Firewall may ask whether NoiseTrace may communicate on the network.
NoiseTrace creates no firewall rule and needs no elevation. If the user declines (or cannot approve), Windows creates
blocking rules and does not ask again: the phone then cannot load the page until the user allows NoiseTrace under "Allow an app through
firewall". The rule is tied to the path of the executable. The probe cannot detect a block; `probe.help.*` has the advice.

## Limitations

- After a change of the PC's address the app has to scan a new code once (no confirmation needed). There is no discovery in the network.
- Levels are not comparable between phones. Browsers switch their own processing off, but phones may still apply automatic
  gain or filtering, and the page cannot tell. Frequencies are reliable; levels above about 8 kHz depend on the phone.
- The browser page must stay in the foreground with the screen on; the app need not. A call or another app using the microphone becomes a gap.
- Timestamps: the network part is accurate to about half the round trip. The phone's input latency is subtracted as far as
  the browser reports it (often only part of it), so blocks may be late by tens of milliseconds.
- On a change of network the listener stops with `NetworkChanged`; start it again to get a new code.

## Tests

`tests/NoiseTrace.Probe.Tests` runs the real listener on loopback with a scripted phone, and the clock estimators against
simulated clocks. The `Category=Browser` tests (also tagged `Hardware`, so off by default) drive the real page in an installed Edge or
Chrome, headless, with a WAV file as microphone and through the real certificate warning. Set
`NOISETRACE_PROBE_SCREENSHOTS` to a folder to keep pictures of the page.

`NativeTests` plays the app's side of the protocol; the real app is tested from `android/` against this server (`android/tools/ProbeBench`).
`ScriptedApp` plays the whole app over time, on a network that can be made slow, narrow or dead; `NoiseTrace.Verification.Tests` uses it as well.

Never tested on a physical phone so far. To check there: the warning page, microphone permission and `wss` in Chrome, Firefox and Samsung
Internet; automatic gain per phone; screen lock, calls, app switching; Wi-Fi dropouts; the firewall prompt.
