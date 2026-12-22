# Phone probe: an Android phone as a wireless microphone over the LAN

Research date: 2026-12-20. Scope: NoiseTrace (MIT, Windows 10/11 x64 first, .NET 10, offline, no accounts).
Claim marking: `[verified: url]` = read in a primary source during this research; `[from memory - unverified]` = not re-checked, treat as a hypothesis.
Nothing in this report was tested on a physical phone; section 11 lists what must be.

## 0. Verdict

**The browser route is feasible and is the right v1**, with three unavoidable frictions and one honest security caveat:

1. One certificate warning on the phone ("Your connection is not private" -> Advanced -> Proceed). There is no offline, account-free, no-developer-mode way to avoid it.
2. One Windows Defender Firewall consent on the PC the first time the listener opens.
3. The phone screen must stay on and the page in the foreground while measuring.
4. Caveat: a click-through self-signed certificate does **not** authenticate the PC. An attacker who can already redirect traffic on the same LAN at pairing time can impersonate it. A verification code on both screens does not fix this (section 5.3). It must be stated plainly in the UI and limited by design.

Audio caveat: mobile browsers cannot guarantee unprocessed capture. Chrome for Android deliberately uses the `GENERIC` input preset (OEM tuning, usually with AGC) when all processing constraints are off. The phone probe is therefore a **relative** instrument (frequency identification, A/B position comparison within one session), not an SPL meter.

Recommended stack: Kestrel (HTTP/1.1 + TLS, self-signed ECDSA P-256 leaf with IP SAN) bound to one LAN IPv4 only while the feature is enabled; static capture page; `getUserMedia` -> `AudioWorklet` -> dedicated Worker -> same-origin `wss://`; raw PCM (Float32 default, Int16 fallback) with sample-index timestamps; one-time 128-bit token in the QR URL fragment; NTP-style clock offset over the socket.

## 1. Browser route: secure-context and certificate facts

### 1.1 Rules that drive everything

- `getUserMedia`, `AudioWorklet`, Screen Wake Lock and Web Bluetooth are secure-context-only. [verified: https://developer.mozilla.org/en-US/docs/Web/API/AudioWorklet] [verified: https://developer.mozilla.org/en-US/docs/Web/API/Screen_Wake_Lock_API] [verified: https://developer.mozilla.org/en-US/docs/Web/API/Web_Bluetooth_API] Chrome exposes `getUserMedia`/`enumerateDevices` only on secure origins since M74. [verified via search summary: https://groups.google.com/g/discuss-webrtc/c/QUdwwa-83K8]
- "Potentially trustworthy" is decided by **scheme/host**, not certificate state: `https`/`wss` scheme, `127.0.0.0/8`, `::1`, `localhost`, `*.localhost`, `file`. The spec algorithm has no step about certificate errors. [verified: https://w3c.github.io/webappsec-secure-contexts/] [verified: https://developer.mozilla.org/en-US/docs/Web/Security/Secure_Contexts]
- Consequence: `http://192.168.x.y` is never a secure context; `http://localhost` is, but is unreachable from a phone except through `adb reverse`.
- Chrome: "After the user has bypassed the interstitial, Chrome treats the page as secure" (Chrome engineer, 2018). [verified: https://lists.w3.org/Archives/Public/public-webpayments-specs/2018Dec/0026.html]
- Firefox: a proposal to make `isSecureContext` false for user-accepted self-signed certificates was closed WONTFIX ("isSecureContext should still be true"). [verified: https://bugzilla.mozilla.org/show_bug.cgi?id=1350125]
- Known exception that does **not** affect us: Chrome refuses Service Worker registration on a page with a certificate error even after the bypass. [verified via search summary: https://chromium.org/blink/serviceworker/service-worker-faq] Do not design around a Service Worker/PWA on the self-signed origin.

### 1.2 Self-signed HTTPS on a LAN IP, after the user proceeds

| Question | Chrome for Android | Firefox for Android | Samsung Internet |
|---|---|---|---|
| Can the user proceed? | Yes: Advanced -> Proceed (no HSTS on an IP host) [from memory - unverified for the 2026 UI] | Yes: Advanced -> Accept the Risk [verified exists: https://bugzilla.mozilla.org/show_bug.cgi?id=1813868] | Chromium-based, expected yes [from memory - unverified] |
| Secure context / `getUserMedia` / `AudioWorklet` after bypass | Yes [verified by statement above] | Yes [verified by bug above] | Expected same as Chromium [unverified] |
| Same-origin `wss://` (same host **and port**) | Works: Chrome reuses the accepted certificate for the host, a normal page load must come first [verified: https://bugzilla.mozilla.org/show_bug.cgi?id=594502 comments 1, 7] | Override is keyed to scheme/host/port; same-port reuse reported working, different port fails; there is no prompt for a bare `wss://` [verified: same bug, comments 1, 3] | Unverified |
| How long the bypass is remembered | 7 days: `kCertErrorBypassExpirationInSeconds = 604800`, keyed per host + error + SHA-256 chain fingerprint [verified: https://chromium.googlesource.com/chromium/src/+/refs/heads/main/components/security_interstitials/content/stateful_ssl_host_state_delegate.cc] | Forgotten when the browser restarts (open bug, reproduced on Firefox 145) [verified: https://bugzilla.mozilla.org/show_bug.cgi?id=1813868] | Unverified |

Design consequences:
- Serve page and WebSocket from **one origin (same IP, same port)**. Never put the WebSocket on a second port.
- Persist the certificate so Chrome's 7-day memory can apply on repeat sessions; Firefox users will see the warning every browser restart.
- Samsung does not publish the Chromium base of Samsung Internet for Android (v28 was reported as Chromium 130). [verified via search summary: https://forum.developer.samsung.com/t/why-have-browser-updates-to-upgrade-chromium-become-so-infrequent/42404] Treat it as "older Chrome" and test.
- In-app browsers / WebViews opened by QR scanner apps usually cannot bypass certificate errors or capture audio [from memory - unverified]; the page and the PC UI must say "open in Chrome/Firefox".
- Prior art confirms the pattern in production: MicYou's web mode serves `https://<desktop-ip>:8443/` with a self-signed certificate and a WebSocket with an Origin check. [verified: https://raw.githubusercontent.com/LanRhyme/MicYou/master/docs/web-private-networks.md]

### 1.3 Alternatives considered

| Alternative | Result | Reason |
|---|---|---|
| `http://localhost` exception | Not usable | Only loopback hosts are trustworthy; a phone cannot reach the PC's loopback. [verified: Secure Contexts spec] |
| `chrome://flags/#unsafely-treat-insecure-origin-as-secure` | Rejected | Weakens browser security; the command-line form needs root/dev mode on Android. [verified: https://www.chromium.org/Home/chromium-security/deprecating-powerful-features-on-insecure-origins/] |
| `adb reverse` / DevTools port forwarding (phone sees `http://localhost:port`) | Rejected as default | Requires remote debugging set up between PC and phone (Developer options + USB debugging) [verified: https://developer.chrome.com/docs/devtools/remote-debugging/local-server]. Acceptable only as a hidden expert option. |
| Public-CA wildcard certificate with a DNS name that resolves to the LAN IP (local-ip.sh, sslip.io, traefik.me style) | Rejected | local-ip.sh publishes the wildcard private key (`/server.key`) [verified: https://github.com/m5r/local-ip.sh], so it removes the warning without authenticating anything. Shipping/sharing a key is key compromise and the CA must revoke [verified: https://letsencrypt.org/docs/certificates-for-localhost/]; traefik.me's certificate was revoked in March 2025 [secondary source, unverified]. Needs internet DNS on the phone, leaks the LAN IP to a third-party DNS operator, and many home resolvers block public names that resolve to RFC 1918 addresses (DNS-rebind protection) [from memory - unverified]. Violates "fully offline". |
| Own domain + per-install ACME DNS-01 certificate (Plex-style) | Rejected | Requires a NoiseTrace-operated cloud service and internet; contradicts no-accounts/offline. |
| Let's Encrypt IP-address certificates (GA 2026-01-15, 160-hour lifetime) | Not applicable | Validation needs a publicly reachable address [verified GA: https://letsencrypt.org/2026/01/15/6day-and-ip-general-availability.html]; private ranges are not issuable [from memory - unverified]. |
| Locally generated root CA installed on the phone | Rejected for v1 | Multi-step Android settings flow with a scary system warning; Firefox for Android uses its own root store and needs a hidden setting [verified via search summary: https://connect.mozilla.org/t5/ideas/android-14-ca-user-certificates-only-firefox-mobile/idi-p/51709]. A user-installed root can sign any site: far worse risk than a click-through. |
| Public HTTPS page + `ws://<LAN IP>` using Chrome Local Network Access | Not v1; documented option | Chrome exempts `ws://`/`http://` to private IP literals from mixed-content blocking once the `local-network` permission is granted [verified: https://developer.chrome.com/docs/modern-web-guidance/guides/security/local-network-access]. No certificate warning and real MITM resistance becomes possible (authentic JS + key in QR fragment + WebCrypto). But it needs internet and a third-party host, is Chromium-only in practice, and breaks "fully offline". |
| WebRTC | Rejected for v1 | Does not remove the secure-context requirement for `getUserMedia`; media track means Opus (lossy); DataChannel PCM would need a full ICE/DTLS/SCTP stack on the PC. SIPSorcery 10.0.23 is BSD-3-Clause **plus an added use restriction** [verified: https://www.nuget.org/packages/SIPSorcery], a licensing concern for an MIT project. |
| Web Bluetooth | Rejected | Secure context required anyway; BLE GATT only, experimental, not in Firefox/Safari [verified: MDN Web Bluetooth]; throughput far below 768 kbit/s [from memory - unverified]. |
| USB tethering | Transport fallback only | Gives an IP path when Wi-Fi client isolation blocks phone-to-PC, but is still an `https://<private IP>` origin with the same warning. No developer mode needed. [from memory - unverified] |

### 1.4 Local Network Access (LNA) / Private Network Access, 2025-2026

- Chrome 142 (stable 2025-10-28) shipped the LNA permission prompt for public -> local/loopback `fetch`/subresource/subframe requests; the permission is secure-context-only. [verified: https://developer.chrome.com/blog/local-network-access]
- Chrome 145 split it into `local-network` and `loopback-network`; WebSockets were scheduled for Chrome 147 on desktop and Android after a delay from 144. [verified via search summary: https://groups.google.com/a/chromium.org/g/blink-dev/c/O6GMKt44Ups] WebRTC gating is at Intent-to-Prototype stage. [verified via search summary: https://groups.google.com/a/chromium.org/g/blink-dev/c/CDy8LAs-DoA]
- Checks apply only when a request goes from a less private to a more private address space; local -> local is not gated. PNA preflight headers are deprecated; do not implement them. [verified: https://developer.chrome.com/docs/modern-web-guidance/guides/security/local-network-access]
- **Our page is served from the LAN IP and talks only to its own origin, so no LNA prompt is expected.** [inference from the verified rule; confirm on device]
- Firefox is rolling out its own local-network prompt (desktop from 151; Android UI still in progress). [verified via search summary: https://support.mozilla.org/en-US/kb/control-personal-device-local-network-permissions-firefox]
- **Android 17 OS-level Local Network Protection**: apps targeting SDK 37 need the runtime permission `ACCESS_LOCAL_NETWORK` (NEARBY_DEVICES group) for any TCP/UDP to LAN addresses; without it TCP connections time out; WebViews inherit the host app's state. [verified: https://developer.android.com/privacy-and-security/local-network-permission] This applies to the browser app itself, so on Android 17+ the user may have to allow "Nearby devices" for Chrome/Firefox. Help text must cover "page never loads / times out".
- Chrome's "Always Use Secure Connections" default (announced 2026-10-21) does not warn for local IP addresses and concerns plain HTTP only. [verified: https://blog.google/security/chrome-now-warns-before-insecure-http-connections/] Irrelevant to an `https://` QR URL.

## 2. Audio quality constraints in mobile browsers

### 2.1 Does Android really disable processing?

Request: `{audio: {echoCancellation: false, noiseSuppression: false, autoGainControl: false, channelCount: {ideal: 1}}}`. [constraint names verified: https://developer.mozilla.org/en-US/docs/Web/API/MediaTrackConstraints]

| Browser | Platform capture path when all three are false | Source |
|---|---|---|
| Chrome (AAudio input, enabled by default; captured as `AAUDIO_FORMAT_PCM_FLOAT`) | `AAUDIO_INPUT_PRESET_GENERIC`. `VOICE_COMMUNICATION` is used only when echo cancellation is requested. The source comment says `UNPROCESSED` is deliberately **not** used "because the lack of automatic gain control results in quiet, sometimes silent, streams". | [verified: https://chromium.googlesource.com/chromium/src/+/refs/heads/main/media/audio/android/aaudio_stream_wrapper.cc] |
| Chrome (OpenSL ES fallback, e.g. old Unisoc devices) | `SL_ANDROID_RECORDING_PRESET_CAMCORDER` when no effects, else `VOICE_COMMUNICATION` | [verified: https://chromium.googlesource.com/chromium/src/+/refs/heads/main/media/audio/android/opensles_input.cc] |
| Firefox (cubeb AAudio backend, upstream master) | `VOICE_RECOGNITION` when the stream has the voice pref, otherwise `CAMCORDER`; platform processing params are not implemented in this backend | [verified: https://raw.githubusercontent.com/mozilla/cubeb/master/src/cubeb_aaudio.cpp]; whether Gecko sets the voice pref for getUserMedia is [from memory - unverified] |

What the presets mean:
- `VOICE_RECOGNITION`: the Android CDD says devices MUST disable noise reduction and AGC by default, SHOULD be flat +/-3 dB from 100 Hz to 4 kHz, and 90 dB SPL at 1 kHz SHOULD give RMS 2500 for 16-bit samples (-22.35 dBFS). [verified: https://android.googlesource.com/platform/compatibility/cdd/+/refs/heads/main/5_multimedia/5_4_audio-recording.md]
- `UNPROCESSED`: "an input with no effects ... will not have automatic gain control so the recorded volume may be very low". [verified: https://developer.android.com/ndk/reference/group/audio]
- `GENERIC`/`CAMCORDER`: no processing guarantees; OEM tuning (AGC, limiter, high-pass, wind/noise reduction, EQ) is allowed and device-specific.

Conclusions:
- The constraints switch off the **browser's** WebRTC processing. They do not switch off OEM/HAL processing. On Chrome, AGC is likely on many devices, which is fatal for level tracking and can pump the noise floor.
- `track.getSettings()` reports the browser's view (`echoCancellation`, `noiseSuppression`, `autoGainControl`, `sampleRate`, `channelCount`, `latency`). `false/false/false` is not proof of raw audio. Log the settings and the user agent into session metadata anyway.
- Firefox for Android may give the cleaner path (VOICE_RECOGNITION) but has had capture regressions (background noise with all processing off on Pixel 4a, Firefox 122-128, fixed by AAudio input buffering). [verified: https://bugzilla.mozilla.org/show_bug.cgi?id=1882846]
- Mitigation in the product: label phone data "uncalibrated, may be gain-controlled"; run a 10 s AGC check at session start (level stability of the room noise floor, or a two-level PC speaker tone and verify the captured level difference); never compare absolute levels across phones.

### 2.2 Sample rate, channels, frequency response

- Do **not** force `new AudioContext({sampleRate: 48000})`. Use the default context rate, read `ctx.sampleRate`, send it in the stream header. Chromium's Android default target is 48000 Hz and mono is the preferred input channel count. [verified: https://chromium.googlesource.com/chromium/src/+/refs/heads/main/media/audio/android/audio_manager_android.cc] Expect 48000, sometimes 44100; Nyquist 24 kHz / 22.05 kHz.
- If a device returns stereo, use channel 0 only. Summing two spaced mics produces comb filtering.
- MEMS capsules are flat through the audible band with a package resonance on the high side: one ST part is about -0.5 dB at 20 kHz, a competing top-port part about +5 dB at 10 kHz; port length, gasket and mesh move and damp the Helmholtz peak. [verified via search summary: https://www.digikey.com/en/ptm/s/stmicroelectronics/digital-mems-microphones---part-1/tutorial?slide=20 ; Knowles AN "Frequency response and latency of MEMS microphones"; Infineon AN557]
- The CDD gives **no usable guarantee above 4 kHz**: only "STRONGLY RECOMMENDED" within +/-30 dB from 4 kHz to 22 kHz and +/-20 dB from 5 Hz to 100 Hz relative to mid-band. [verified: CDD 5.4.6] Coil whine commonly sits in the 1-20 kHz range, so tone **frequency** is reliable, tone **level** above ~8 kHz is device-specific (peaks or cuts of many dB are both plausible).
- Built-in phone microphones vary by model, app and device age; external calibrated microphones bring agreement to about +/-1 dBA. [verified via search summary: https://cdc.gov/niosh/bulletin/2014/sound-app.html and NIOSH follow-ups]

### 2.3 AudioWorklet vs ScriptProcessor; PCM vs MediaRecorder

- `AudioWorklet` (baseline since April 2021 [verified: MDN]) runs on the audio render thread in 128-frame quanta (2.67 ms at 48 kHz) [from memory - unverified]; `ScriptProcessorNode` is deprecated, runs on the main thread and glitches when the page janks. For analysis the decisive property is gap-free, countable samples, not latency: use `AudioWorklet`.
- `WebSocket` is not available inside `AudioWorkletGlobalScope` [from memory - unverified]. Pipeline: worklet -> `MessagePort` (transfer `ArrayBuffer`s) -> dedicated Worker that owns the WebSocket. Main-thread jank then cannot stall the stream.
- `MediaRecorder` on Android produces Opus (lossy, psychoacoustic, band-limited, adds codec delay). It destroys exactly the narrow-band and high-frequency detail NoiseTrace analyses. Do not use it.
- Bandwidth: 48 kHz mono Int16 = 768 kbit/s = 96 kB/s = 345.6 MB/h. Float32 = 1536 kbit/s = 192 kB/s = 691.2 MB/h. WebSocket + TLS framing overhead is below 1% at 2048-frame chunks. Both are trivial for Wi-Fi 4 and later.
- Is Float32 worth it? Not for the microphone's dynamic range: a phone MEMS mic has roughly 60-70 dB SNR [from memory - unverified], and with the CDD gain staging (90 dB SPL at -22 dBFS) the 16-bit floor is below mic self-noise. It **is** worth it as the default because (a) gain staging is unknown and uncontrolled, and on a low-gain device a quiet tonal noise sits within a few LSB of 16-bit, (b) Chrome already captures float, so there is no conversion, clipping or dither code in the worklet, (c) 1.5 Mbit/s is irrelevant on a LAN. Keep Int16 with TPDF dither as an automatic fallback when `WebSocket.bufferedAmount` grows.

## 3. Keeping capture alive

- `AudioContext` created before a user gesture starts `suspended`; `resume()` must be called from a gesture. [verified: https://developer.chrome.com/blog/autoplay] Put `getUserMedia`, `audioCtx.resume()`, `wakeLock.request('screen')` and the WebSocket open behind one **Start** button.
- Screen Wake Lock: secure-context only, Baseline since March 2025; the sentinel is released when the document is not visible or the system decides (battery saver); re-request on `visibilitychange` -> `visible`. [verified: https://developer.mozilla.org/en-US/docs/Web/API/Screen_Wake_Lock_API]
- Background/screen-off capture in Android browsers is not dependable: reports conflict (Chrome stopping the microphone shortly after screen-off vs continuing with frozen video), and even projects with browser clients tell users to keep the page in the foreground with the screen on. [verified via search summary: https://lists.w3.org/Archives/Public/public-webrtc-logs/2020Mar/0129.html] [verified: https://docs.vdo.ninja/guides/keep-mic-active-in-background-on-android-browser] [verified: MicYou web-private-networks.md]
- Policy: treat `visibilitychange -> hidden`, `audioCtx.state != 'running'`, track `mute`/`ended` as a **pause**. Send a status message, keep the sample counter running if frames still arrive, and let the PC mark a gap. Never silently stitch.
- Wi-Fi power saving on the phone is a known cause of stutter in phone-mic apps. [verified: AndroidMic README] The wake lock plus continuous traffic normally prevents it.
- Feed the worklet output as silence into `ctx.destination` (zero-filled output or a zero-gain node) so the graph is always pulled; the phone must never emit sound. [pull behaviour of unconnected worklets: from memory - unverified]

## 4. Desktop side (.NET 10)

.NET 10 is LTS (released 2025-11-11, supported to 2028-11-14); `Microsoft.AspNetCore.App.Runtime.win-x64` 10.0.16 was published 2026-12-08. [verified: https://www.nuget.org/packages/Microsoft.AspNetCore.App.Runtime.win-x64] [verified via search summary: https://dotnet.microsoft.com/en-us/platform/support/policy]

### 4.1 Server options

| Option | Verdict | Facts |
|---|---|---|
| **Kestrel** via `<FrameworkReference Include="Microsoft.AspNetCore.App" />` in the desktop (or a separate class-library) project | **Recommended** | Works from a non-web SDK project; self-contained publish then carries the ASP.NET Core runtime pack [verified: https://weblog.west-wind.com/posts/2023/Nov/27/Embedding-a-minimal-ASPNET-Web-Server-into-a-Desktop-Application]. Runtime pack nupkg is 12.76 MB compressed, MIT [verified: nuget link above]; expect roughly +25-30 MB in an untrimmed folder publish and about +10-13 MB in a compressed single file [estimate - measure in CI]. WebSockets, StaticFiles and Minimal APIs are trim/AOT compatible [verified: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot?view=aspnetcore-10.0]. |
| Custom micro-server: `Socket` + `SslStream` + hand-written HTTP/1.1 GET/Upgrade + `WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, ... })` | **Fallback**, fully specified | API is in the base runtime, .NET 6+ [verified: https://learn.microsoft.com/en-us/dotnet/api/system.net.websockets.websocket.createfromstream]. Zero size, cross-platform. Cost: we own a LAN-exposed HTTP parser (keep it to a fixed grammar, 8 KiB header cap, fuzz it). Force ALPN `http/1.1`. |
| `HttpListener` | Rejected | Microsoft: "We strongly recommend that you don't use the HttpListener class"; on Windows it is HTTP.sys (certificates bound with netsh/HttpCfg, which needs admin; URL ACL for non-localhost prefixes [from memory - unverified]); the non-Windows managed implementation has no HTTPS and receives no security fixes. [verified: https://learn.microsoft.com/en-us/dotnet/api/system.net.httplistener] |
| EmbedIO 3.5.2 (MIT) | Rejected | Last release 2022-10-31. [verified: https://www.nuget.org/packages/EmbedIO] |
| Watson.Lite 6.6.0 | Not needed | TCP-based (CavemanTcp), TLS supported, updated 2026-03-22; WebSocket support not stated. [verified: https://www.nuget.org/packages/Watson.Lite] |
| GenHTTP.Core 11.3.0 (MIT) | Viable third choice | Active (2026-11-10). [verified: https://www.nuget.org/packages/GenHTTP.Core] Adds a dependency without beating Kestrel on assurance. |

Why Kestrel first: mature TLS/HTTP/WebSocket handling and close semantics, HTTP parser not written by us. Why keep the fallback: a self-contained app does not receive Microsoft's monthly servicing automatically, so Kestrel CVEs require a NoiseTrace re-release; if the measured size delta exceeds about 15 MB compressed or trimming conflicts with Avalonia, switch. Hide both behind `IProbeServer`.

Kestrel configuration that matters:
- `WebApplication.CreateSlimBuilder()` omits HTTPS; call `builder.WebHost.UseKestrelHttpsConfiguration()`. [verified: native-aot doc above]
- `options.Listen(lanIp, port, lo => { lo.Protocols = HttpProtocols.Http1; lo.UseHttps(cert); })`; no `0.0.0.0`, no IPv6, no HTTP/2 or HTTP/3. [API names from memory - unverified]
- `app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = 5 s, KeepAliveTimeout = 15 s, AllowedOrigins = { "https://<ip>:<port>" } })`. Defaults are 2 min interval, no timeout, all origins allowed; CORS does not apply to WebSockets. [verified: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/websockets?view=aspnetcore-10.0]
- Do not enable per-message compression (`DangerousEnableCompression`). [verified: same page]
- Limits: `MaxConcurrentConnections = 8`, `MaxConcurrentUpgradedConnections = 2`, `MaxRequestBodySize = 0`, `MaxRequestHeadersTotalSize = 8192`, `RequestHeadersTimeout = 5 s`, `AddServerHeader = false`. [property names from memory - unverified]
- Request handlers run on thread-pool threads; marshal to the Avalonia UI thread explicitly. Start the host only when the user enables the probe and `StopAsync` + dispose it when disabled or on exit.
- Serve the page (HTML, JS, worklet JS) from embedded resources as fixed byte arrays, with `Cache-Control: no-store`, `Content-Security-Policy: default-src 'self'; connect-src 'self' wss://<ip>:<port>`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`. No file-system access, no HSTS header.

### 4.2 Runtime certificate

- `CertificateRequest` + `SubjectAlternativeNameBuilder.AddIpAddress(IPAddress)` + `Build()` are available in .NET 10. [verified: https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.subjectalternativenamebuilder]
- Profile: ECDSA P-256 / SHA-256 leaf, `CN=NoiseTrace phone probe`, SAN = bound IPv4 (iPAddress), BasicConstraints CA=false (critical), KeyUsage DigitalSignature (critical), EKU serverAuth `1.3.6.1.5.5.7.3.1`, `notBefore = now - 2 days` (phone/PC clock skew), `notAfter = now + 397 days`. Chrome's 398-day limit is for publicly trusted CAs, but Chromium on Android has been reported to raise `ERR_CERT_VALIDITY_TOO_LONG` above 397 days for locally trusted certificates. [verified via search summary: https://chromium.googlesource.com/chromium/src/+/HEAD/net/docs/certificate_lifetimes.md ; mkcert PR 539]
- **Windows pitfall**: a certificate straight from `CreateSelfSigned` has an ephemeral key and SChannel fails with `0x8009030E No credentials are available in the security package`. Workaround: export to PKCS#12 and re-import. [verified: https://learn.microsoft.com/en-us/dotnet/core/extensions/sslstream-troubleshooting] [verified: https://github.com/dotnet/runtime/issues/23749] In .NET 9+ use `X509CertificateLoader.LoadPkcs12(tmp.Export(X509ContentType.Pkcs12), null, flags)`. [verified: https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.x509certificateloader] Dispose the certificate on shutdown so the temporary key container is removed [from memory - unverified].
- Persistence: store the PFX DPAPI-protected (`ProtectedData`, CurrentUser) under `%LOCALAPPDATA%\NoiseTrace\probe\`; regenerate if missing, if the bound IP is not in the SAN, if under 30 days remain, or on user request ("Reset probe certificate"). Abstract as `ICertificateStore` for other platforms.
- ECDSA vs RSA: Chrome's 2027-03-15 distrust applies to **CA keys on P-256 in chains to the Chrome Root Store** and explicitly not to locally trusted private PKI; a bypassed self-signed leaf is out of scope. [verified: https://blog.google/security/keeping-https-connections-safe-in-chrome/] Keep the key algorithm a setting with RSA-2048 as fallback and re-test after that date.

### 4.3 Windows Defender Firewall

[verified for all bullets unless marked: https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/rules]
- Inbound is blocked by default. With no allow rule, the first listen/launch shows a prompt. Admin user: allow (with elevation) or, on "No"/cancel, **block rules are created** (typically one TCP, one UDP). Non-admin user: block rules are created whatever is clicked. Once block rules exist the prompt never returns until they are deleted; explicit block beats allow.
- Rules are tied to the full executable path; a moved portable exe prompts again.
- Microsoft recommends scoping home-network apps to remote address `LocalSubnet` and creating rules before first use.
- An unsigned build shows an unknown publisher in the prompt [from memory - unverified]. On Windows 10 the prompt has Private/Public checkboxes and home Wi-Fi is often classified Public, so "Allow" with only Private ticked still blocks the phone [from memory - unverified; test].

Design:
1. Bind only when the user turns the probe on, after an in-app explainer (section 9).
2. Preferred: an "Allow on this network (administrator)" button that runs one elevated command creating a precise rule: program = NoiseTrace exe, direction in, TCP, remote address LocalSubnet, profiles Private+Public. This is narrower than what the OS prompt creates. Alternative: let the OS prompt appear and explain it.
3. Detect failure instead of guessing: read the firewall policy (COM `HNetCfg.FwPolicy2`) for a block rule on our exe path, read the active network category, and show a targeted fix. A loopback self-connect does not exercise the firewall.
4. Never disable the firewall, never add an "any port/any address" rule, remove the rule on uninstall.

### 4.4 Choosing the LAN interface

- Candidates: `NetworkInterface.GetAllNetworkInterfaces()` with `OperationalStatus.Up`, type Ethernet or Wireless80211, a unicast IPv4 in 10/8, 172.16/12 or 192.168/16, and a non-empty gateway list. Demote adapters without a gateway or whose description matches Hyper-V, WSL, VirtualBox, VMware, TAP/WireGuard/Tailscale.
- Tie-breaker without sending traffic: UDP `Socket.Connect()` to any public address and read `LocalEndPoint`; it returns the default-route source address and emits no packet [from memory - unverified]. With a VPN it returns the VPN address, so prefer the enumeration result when they disagree and show a dropdown when more than one candidate remains.
- IPv4 only in the QR (link-local IPv6 needs a zone id, unusable in URLs). Bind to that single address. On `NetworkChange.NetworkAddressChanged`, stop, re-issue certificate if needed, show a new QR.
- Troubleshooting text must cover: guest Wi-Fi/client isolation, phone on mobile data, VPN on either device, Public network profile, Android 17 local-network permission.

## 5. Pairing and authentication

### 5.1 Flow

1. PC: generate token `T` = 16 bytes from `RandomNumberGenerator` (128 bit, 22 base64url chars), valid 300 s, single use. QR payload: `https://192.168.1.23:51234/#<T>` (about 50 bytes; QR version 4-5 at ECC level M [capacity from memory - unverified]). Show the URL as text too.
2. Phone: scan, proceed through the warning, page loads. JS reads `location.hash`, immediately `history.replaceState(null, '', '/')` so the token leaves the address bar and history, and waits for the Start tap.
3. Start: open `wss://<same origin>/ws`. First message within 5 s: `hello {proto, nonceC}`; server replies `challenge {nonceS}`; client sends `auth {HMAC-SHA256(T, nonceS || nonceC)}`. Server compares with `CryptographicOperations.FixedTimeEquals`, consumes `T`, returns `welcome {code, resumeSecret R (128 bit), serverTime}`. The token itself never crosses the wire, so an interceptor that only relays learns nothing reusable.
4. Both screens show the 4-digit `code`; the PC asks "Does your phone show 4821?" and starts recording only after the user confirms on the PC.
5. Reconnects within the same probe-enabled period authenticate with `R` (kept in `sessionStorage`); a fresh QR is required after the probe is disabled.

### 5.2 Hardening rules

- Single active session; a second valid `hello` is rejected (not a takeover) and reported on the PC.
- 5 failed authentications or malformed handshakes: stop the listener, show a warning, require the user to re-enable. With a 128-bit token this is defence in depth, not the main control.
- Require `Host == <ip>:<port>` on every request (DNS-rebinding guard) and `Origin == https://<ip>:<port>` on the upgrade. The Origin header is not authentication. [verified: ASP.NET Core WebSockets doc]
- Timeouts: TLS handshake 10 s, request headers 5 s, auth 5 s. Max WebSocket message 64 KiB. Binary audio frames are validated (format, frame count, monotonic sample index) before use; the phone is untrusted input.
- Random high port per enable (new origin each time): a persistent microphone grant then never accumulates on a stable origin. Tell users to choose "Only this time"/"Allow this time" at the mic prompt (Chrome one-time permissions exist since Chrome 116 on desktop; Android availability [unverified]). [verified: https://developer.chrome.com/blog/one-time-permissions]
- No account, no cloud, nothing leaves the LAN; the listener exists only while the feature is on.

### 5.3 What the verification code does and does not do (residual risk)

Page JavaScript cannot read the TLS certificate or any channel binding, and the JavaScript itself arrives over the unauthenticated channel. An attacker who intercepts the **first page load** (ARP spoofing, rogue access point, malicious router) presents their own self-signed certificate (the same warning the user expects), serves modified JS, reads the fragment and relays everything, including the code. Therefore:

- The code defends against: the wrong device being paired, a second person who photographed or received the QR/URL, stale tabs. It makes the human confirm which phone is live.
- The HMAC challenge defends against passive relays and against token replay.
- Neither defends against an active on-path LAN attacker at pairing time. Consequences if that happens: the attacker hears the phone microphone while the page is open and can alter or fabricate the audio sent to NoiseTrace. They gain no code execution on the PC (given strict parsing) and nothing persistent on the phone beyond a possible stored mic permission for that origin.
- Not reachable from the internet: private address, LocalSubnet-scoped rule, listener off by default.
- Expert check (optional help page): compare the certificate SHA-256 fingerprint shown by NoiseTrace with the one in the browser's certificate viewer.
- Only a client that can pin the certificate fingerprint from the QR (native app), or authentic JS from a trusted origin with a QR-delivered key, closes this gap.

### 5.4 QR code libraries

| Package | Version (date) | License | Notes |
|---|---|---|---|
| **Net.Codecrete.QrCodeGenerator** | 3.2.1 (2026-09-07) | MIT | **Recommended.** No dependencies; netstandard2.0 + net6.0. Draw the module matrix with Avalonia/Skia ourselves. [verified: https://www.nuget.org/packages/Net.Codecrete.QrCodeGenerator] |
| QRCoder | 1.10.0 (2026-12-19) | MIT | Fine, but its net6.0/net8.0 targets depend on `System.Drawing.Common` (Windows-only since .NET 6 [from memory - unverified]); use only the byte/SVG renderers. [verified: https://www.nuget.org/packages/QRCoder] |
| ZXing.Net | 0.16.11 (2025-10-25) | Apache-2.0 | Encoder + decoder for many symbologies; more than needed; no explicit net10.0 target. [verified: https://www.nuget.org/packages/ZXing.Net] |

## 6. Transport and time alignment

### 6.1 Wire format

Text frames (JSON): `hello`, `challenge`, `auth`, `welcome`, `ping`, `pong`, `status`, `bye`. Binary frames: 32-byte little-endian header + PCM.

| Offset | Type | Field |
|---|---|---|
| 0 | u8 | type = 1 (audio) |
| 1 | u8 | format: 1 = s16le, 2 = f32le |
| 2 | u8 | channels (1) |
| 3 | u8 | flags: bit0 gap before this chunk, bit1 dither applied, bit2 page hidden |
| 4 | u32 | epoch (increments whenever the AudioContext is recreated) |
| 8 | u64 | index of first frame (`currentFrame` in the worklet) |
| 16 | u32 | frame count (default 2048 = 16 render quanta = 42.67 ms at 48 kHz) |
| 20 | u32 | sample rate (from `sampleRate` in the worklet) |
| 24 | f64 | phone monotonic time in ms (`performance.now()` in the Worker when the chunk arrived) |

About 23.4 messages/s; payload 8192 B (f32) or 4096 B (s16).

### 6.2 Clock model

- Offset between phone `performance.now()` and PC `Stopwatch` (QPC): NTP exchange over the socket. PC sends `t1`; phone echoes with `t2` (receive) and `t3` (send); PC records `t4`. `offset = ((t2 - t1) + (t3 - t4)) / 2`, `delay = (t4 - t1) - (t3 - t2)`. [verified: https://www.rfc-editor.org/rfc/rfc5905 section 8] Burst of 10 pings at 200 ms on start, then every 2 s; keep the last 16 and use the offset of the **minimum-delay** sample (error bound is delay/2) [filter rule from memory - unverified]. Browser timers are coarsened (about 0.1 ms in Chrome, 1 ms in Firefox) [from memory - unverified], which is negligible here.
- Sample clock: the frame index is the phone's audio clock. For each chunk the PC has (frame index n, phone time tw converted with the offset, PC arrival time). Delays only ever add, so fit the **lower envelope** of `tw - n/fs` against `n` over a sliding 60 s window (windowed minimum, then least squares). Slope = drift in ppm, intercept = stream start.
- Expected drift: crystal tolerance of tens of ppm per device [verified via search summary of patent literature]; 50 ppm at 48 kHz = 2.4 samples/s = 30 ms per 10 min = 180 ms per hour. Flag |drift| > 200 ppm as "dropped or resampled audio".
- Do **not** resample to the PC clock for analysis: 50 ppm shifts a 10 kHz tone by 0.5 Hz. Correct timestamps only: `t_pc(n) = t0 + n / (fs * (1 + drift)) - L_in`.
- `L_in` (ADC to worklet latency) is unknown and device-specific, typically tens of ms and sometimes above 100 ms [from memory - unverified]. Budget: **absolute alignment +/-50-100 ms** without calibration. This is sufficient because hardware telemetry is sampled at about 1-2 Hz. If sub-10 ms alignment is ever needed (coherence with the PC microphone), add an acoustic sync: cross-correlate a shared transient or a PC-emitted chirp (sound travels 2.9 ms per metre).

### 6.3 Jitter, loss, reconnect

- This is recording, not playback: no playout jitter buffer. Append by frame index; the live spectrogram simply renders 250 ms behind real time.
- TCP head-of-line: a lost Wi-Fi frame delays everything behind it until retransmission, so loss appears as a late burst, never as missing samples. The only real loss is sender-side overflow. Phone policy: if `bufferedAmount` exceeds 1 s of audio switch to s16; above 3 s drop whole chunks oldest-first and set the gap flag on the next one (the frame index keeps counting, so the PC knows exactly what is missing). [`bufferedAmount` semantics from memory - unverified]
- Reconnect: phone keeps capturing into a 10 s ring, reconnects with backoff 250 ms -> 2 s using `R`, then flushes; outages under 10 s lose nothing. A new AudioContext means a new epoch and a fresh envelope fit.
- PC storage: gaps are explicit (NaN/segment boundaries), never zero-filled silently. Store f32 as FLAC 24-bit or float WAV in the session folder.

## 7. Prior art

| Project | License | Approach | Lesson |
|---|---|---|---|
| MicYou (LanRhyme/MicYou) | GPL-3.0 with plugin exception | Native Android/iOS apps + Tauri/Rust desktop; also a **web mode**: QR -> `https://<desktop-ip>:8443/` with self-signed certificate, WebSocket audio, Origin check; "does not itself authenticate individual users"; advises foreground + unlocked phone. [verified: https://github.com/LanRhyme/MicYou and docs/web-private-networks.md] | The exact route works in a shipping product. We add what it lacks: one-time token, single session, confirm code, explicit gaps. |
| AndroidMic (teamclouday/AndroidMic) | GPL-3.0 | Native Android app + Rust desktop; TCP/UDP over Wi-Fi, USB serial, adb; 44.1/48 kHz, 16/24-bit; README mentions no encryption or authentication; tells users to click "Allow access" on the firewall prompt; Wi-Fi power saving causes stutter; Android 17 needs "Nearby devices". [verified: https://raw.githubusercontent.com/teamclouday/AndroidMic/main/README.md] | Firewall prompt and Android 17 permission are the top support issues; plan the copy. |
| VDO.Ninja | AGPL-3.0 | Browser WebRTC from a public HTTPS origin; README: "Phones and other remote clients need HTTPS even on a private LAN"; offline deployment needs certificate instructions. [verified: https://github.com/steveseguin/vdo.ninja] | Even the most mature browser project cannot avoid HTTPS on LAN. |
| Vwing/mic-server | none stated | Python WebRTC sender/receiver into VB-CABLE, no auth, no reconnect. [verified: https://github.com/Vwing/mic-server] | Minimal designs skip auth and reconnect; we should not. |
| WO Mic, DroidCam, AudioRelay | proprietary [from memory - unverified] | Native apps + drivers | Out of scope. |

GPL/AGPL code must not be copied into the MIT codebase; the above are design references only. NoiseTrace does not need a virtual audio device, which removes the largest dependency these tools have.

## 8. Recommended design (exact)

1. Feature off by default. Enabling it shows the explainer, selects the interface, loads or creates the certificate, binds Kestrel to `https://<lan-ipv4>:<random port 49152-65535>` (HTTP/1.1 only), handles the firewall, shows the QR with a 300 s token.
2. Phone page (three embedded files, no third-party code, about 15 kB): feature-detect `isSecureContext`, `mediaDevices`, `AudioWorklet`, `wakeLock`; one Start button; `getUserMedia` with all processing false; default-rate `AudioContext`; worklet batches 16 quanta and transfers buffers to a Worker; Worker owns the WebSocket, timestamps chunks, applies back-pressure policy; main thread handles wake lock, visibility, status UI (level meter, "keep this screen on").
3. Protocol and limits as in sections 5 and 6. Float32 default, automatic s16+TPDF fallback.
4. PC: `IProbeServer` (Kestrel implementation; SslStream implementation specified as fallback), `ProbeSession` (auth state machine, clock model, gap tracking), sink into the same analysis pipeline as the local microphone with source tag `phone`, metadata `{userAgent, getSettings(), sampleRate, drift ppm, gaps}`.
5. Stop: `bye`, close socket, stop host, release certificate handle, remove nothing from the phone (nothing was installed).

## 9. UX copy

PC, before enabling:
> **Use your phone as a second microphone**
> NoiseTrace will open a small private web page on this PC that only devices on your home network can reach. Nothing is sent to the internet.
> Two things will happen:
> 1. **Windows may ask whether to allow NoiseTrace on your network.** Choose **Allow**. This lets your phone reach this PC; you can remove it at any time in Windows Security.
> 2. **Your phone will warn that the connection is "not private".** This is expected. The page comes from your own PC, which cannot have the kind of certificate public websites use.
> Use this only on a network you trust (your home Wi-Fi), not on public Wi-Fi.

PC, next to the QR:
> 1. Scan with your phone camera and open the link in **Chrome** or **Firefox**.
> 2. Check that the address starts with **https://192.168.1.23:51234**.
> 3. On the warning page tap **Advanced**, then **Proceed to 192.168.1.23 (unsafe)** (Firefox: **Advanced**, then **Accept the Risk and Continue**).
> 4. Tap **Start** and allow the microphone. If offered, choose **Only this time**.
> Phone and PC must be on the same Wi-Fi. This code expires in 5 minutes.

Why the warning (expandable):
> Browsers show this warning whenever a site's identity is not confirmed by a public authority. Your PC created its own certificate a moment ago, so the browser cannot confirm it. The connection is still encrypted. What the browser cannot rule out is another device on the same network pretending to be your PC, which is why you should only do this on a network you trust and why NoiseTrace asks you to confirm a code. Never tap through this warning on a normal website.

Phone page, before Start:
> **NoiseTrace phone probe.** This page sends sound from this phone's microphone to your PC over your local network only. Keep this page open and the screen on while measuring. Put the phone down near the noise; do not hold it.

Confirm step (PC): "A phone connected. Does it show **4821**? [Yes, start] [No, disconnect]".
Phone hidden (PC): "Phone probe paused: the page is in the background or the screen is locked."
Timeout help: same Wi-Fi (not guest), mobile data off, VPN off, Windows network allowed, on Android 17 or later allow **Nearby devices** for the browser.

## 10. When a native Android client becomes necessary

Build one if any of these is met:
1. **Signal integrity**: AGC/noise-reduction artefacts are confirmed on a meaningful share of test phones, or users need calibrated or cross-device level comparisons. Native capture can request `MediaRecorder.AudioSource.UNPROCESSED` (API 24+) or `VOICE_RECOGNITION` (CDD: no NS/AGC by default). [verified: https://developer.android.com/reference/android/media/MediaRecorder.AudioSource]
2. **Long or unattended sessions**: screen-off/background capture (foreground service of type microphone).
3. **Authenticated pairing**: the certificate warning causes unacceptable drop-off or the residual MITM risk is not acceptable; a native client pins the certificate fingerprint from the QR and needs no warning.
4. **Platform drift**: a major browser removes the interstitial bypass for IP hosts, stops treating bypassed pages as secure contexts, or blocks same-origin `wss://` with a bypassed certificate.
5. **Timing**: multi-probe or PC-mic coherence needing under 5 ms alignment, or UDP transport.
6. **Connectivity**: need for USB transport where Wi-Fi isolation blocks LAN traffic.

Costs to weigh: store or sideload distribution, signing key custody, Android 17 `ACCESS_LOCAL_NETWORK`, a second codebase. Keep the wire protocol (section 6.1) client-agnostic so a native client reuses the PC side unchanged.

## 11. Must be verified on real devices before committing

- Chrome, Firefox, Samsung Internet (current stable, Android 13-17): bypass available for an IP host; `isSecureContext === true`; `getUserMedia`, `AudioWorklet`, wake lock and same-origin `wss://` all work after the bypass; no LNA prompt.
- Whether the bypass is remembered across sessions when the port changes but IP and certificate stay the same (Chrome keys by host).
- Whether microphone permission can be persisted on a bypassed origin and whether "Only this time" is offered on Android.
- `getSettings()` values and audible/measurable AGC or noise reduction per phone (at least Pixel, Samsung, Xiaomi) with all constraints false; Chrome vs Firefox on the same phone.
- Actual `ctx.sampleRate`, channel count, high-frequency response versus a reference microphone (pink noise or sweep).
- Behaviour on screen lock, app switch, incoming call, battery saver; whether frames keep arriving while hidden.
- Whether an `AudioWorkletNode` is pulled without a path to `destination` on each browser.
- Windows 10 and 11 firewall prompt wording, profile behaviour on a Public-classified Wi-Fi, standard-user behaviour, unsigned vs signed exe.
- Size delta of `FrameworkReference Microsoft.AspNetCore.App` in the real single-file publish, with and without trimming.
- ECDSA P-256 self-signed leaf still bypassable in Chrome after 2027-03-15.
- Drift (ppm) and `L_in` spread over several phones; 30-minute soak for gaps on congested 2.4 GHz Wi-Fi.

## Sources

- https://w3c.github.io/webappsec-secure-contexts/
- https://developer.mozilla.org/en-US/docs/Web/Security/Secure_Contexts
- https://www.chromium.org/Home/chromium-security/deprecating-powerful-features-on-insecure-origins/
- https://lists.w3.org/Archives/Public/public-webpayments-specs/2018Dec/0026.html
- https://bugzilla.mozilla.org/show_bug.cgi?id=1350125
- https://bugzilla.mozilla.org/show_bug.cgi?id=1813868
- https://bugzilla.mozilla.org/show_bug.cgi?id=1705543
- https://bugzilla.mozilla.org/show_bug.cgi?id=594502
- https://bugzilla.mozilla.org/show_bug.cgi?id=1882846
- https://bugzilla.mozilla.org/show_bug.cgi?id=1839885
- https://bugzilla.mozilla.org/show_bug.cgi?id=2091322
- https://chromium.googlesource.com/chromium/src/+/refs/heads/main/components/security_interstitials/content/stateful_ssl_host_state_delegate.cc
- https://chromium.googlesource.com/chromium/src/+/refs/heads/main/media/audio/android/aaudio_stream_wrapper.cc
- https://chromium.googlesource.com/chromium/src/+/refs/heads/main/media/audio/android/aaudio_input.cc
- https://chromium.googlesource.com/chromium/src/+/refs/heads/main/media/audio/android/opensles_input.cc
- https://chromium.googlesource.com/chromium/src/+/refs/heads/main/media/audio/android/audio_manager_android.cc
- https://raw.githubusercontent.com/mozilla/cubeb/master/src/cubeb_aaudio.cpp
- https://developer.chrome.com/blog/local-network-access
- https://developer.chrome.com/docs/modern-web-guidance/guides/security/local-network-access
- https://groups.google.com/a/chromium.org/g/blink-dev/c/O6GMKt44Ups (via search summary)
- https://groups.google.com/a/chromium.org/g/blink-dev/c/CDy8LAs-DoA (via search summary)
- https://support.mozilla.org/en-US/kb/control-personal-device-local-network-permissions-firefox (via search summary)
- https://developer.android.com/privacy-and-security/local-network-permission
- https://blog.google/security/chrome-now-warns-before-insecure-http-connections/
- https://blog.google/security/keeping-https-connections-safe-in-chrome/
- https://developer.chrome.com/blog/autoplay
- https://developer.chrome.com/blog/one-time-permissions (via search summary)
- https://developer.chrome.com/docs/devtools/remote-debugging/local-server
- https://developer.mozilla.org/en-US/docs/Web/API/Screen_Wake_Lock_API
- https://developer.mozilla.org/en-US/docs/Web/API/AudioWorklet
- https://developer.mozilla.org/en-US/docs/Web/API/MediaTrackConstraints
- https://developer.mozilla.org/en-US/docs/Web/API/Web_Bluetooth_API
- https://developer.android.com/reference/android/media/MediaRecorder.AudioSource
- https://developer.android.com/ndk/reference/group/audio
- https://android.googlesource.com/platform/compatibility/cdd/+/refs/heads/main/5_multimedia/5_4_audio-recording.md
- https://docs.vdo.ninja/guides/keep-mic-active-in-background-on-android-browser
- https://letsencrypt.org/docs/certificates-for-localhost/
- https://letsencrypt.org/2026/01/15/6day-and-ip-general-availability.html (via search summary)
- https://github.com/m5r/local-ip.sh
- https://doc-kurento.readthedocs.io/en/latest/knowledge/selfsigned_certs.html
- https://chromium.googlesource.com/chromium/src/+/HEAD/net/docs/certificate_lifetimes.md (via search summary)
- https://learn.microsoft.com/en-us/dotnet/api/system.net.httplistener
- https://learn.microsoft.com/en-us/dotnet/api/system.net.websockets.websocket.createfromstream
- https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.subjectalternativenamebuilder
- https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.x509certificateloader
- https://learn.microsoft.com/en-us/dotnet/core/extensions/sslstream-troubleshooting
- https://github.com/dotnet/runtime/issues/23749
- https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot?view=aspnetcore-10.0
- https://learn.microsoft.com/en-us/aspnet/core/fundamentals/websockets?view=aspnetcore-10.0
- https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/rules
- https://weblog.west-wind.com/posts/2023/Nov/27/Embedding-a-minimal-ASPNET-Web-Server-into-a-Desktop-Application
- https://www.nuget.org/packages/Microsoft.AspNetCore.App.Runtime.win-x64
- https://www.nuget.org/packages/QRCoder
- https://www.nuget.org/packages/Net.Codecrete.QrCodeGenerator
- https://www.nuget.org/packages/ZXing.Net
- https://www.nuget.org/packages/EmbedIO
- https://www.nuget.org/packages/Watson.Lite
- https://www.nuget.org/packages/GenHTTP.Core
- https://www.nuget.org/packages/SIPSorcery
- https://www.rfc-editor.org/rfc/rfc5905
- https://github.com/LanRhyme/MicYou
- https://raw.githubusercontent.com/LanRhyme/MicYou/master/docs/web-private-networks.md
- https://raw.githubusercontent.com/teamclouday/AndroidMic/main/README.md
- https://github.com/steveseguin/vdo.ninja
- https://github.com/Vwing/mic-server
- https://cdc.gov/niosh/bulletin/2014/sound-app.html (via search summary)
- https://www.digikey.com/en/ptm/s/stmicroelectronics/digital-mems-microphones---part-1/tutorial?slide=20 (via search summary)
