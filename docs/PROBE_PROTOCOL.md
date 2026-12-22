# Phone probe protocol, versions 1 and 2

How a phone sends microphone audio to NoiseTrace on a PC in the same local network. Two clients exist:

| Version | Client | Difference |
|---|---|---|
| 1 | the browser page in `src/NoiseTrace.Probe/wwwroot` | cannot check who the PC is; a new code for every session |
| 2 | the Android app in `android/` | recognises the PC by its key, has a key of its own, may return without a new code, sends recordings |

Transport, time, audio and positions (sections 1, 5, 6, 7) are the same. Sections 2 to 4 and 8 describe version 1; section 9
describes what version 2 does instead, and section 10 an optional addition to version 2. Key words: *must* is checked by the PC,
*should* is not.

## 1. Transport

- HTTPS and WebSocket (`wss`) on one IPv4 address and one TCP port. HTTP/1.1 only, TLS 1.2 or 1.3.
- The certificate is self-signed: ECDSA P-256, the bound address as its only subject alternative name, serverAuth,
  valid for 397 days, renewed when less than 30 are left. All certificates of a PC, for every address and after every
  renewal, are made with the same key: the identity of the PC. "Reset" makes a new key.
- The WebSocket is at `/ws`. The sub-protocol selects the version: `noisetrace-probe.v1` or `noisetrace-probe.v2` (one is
  required).
- Every request must carry `Host: <ip>:<port>`; the upgrade must carry exactly one `Origin: https://<ip>:<port>`
  (without the port when it is 443). Native clients set these headers themselves. Wrong host: 421. Wrong or missing
  origin: 403. Missing sub-protocol: 400.
- No compression. Largest message 64 KiB, largest text message 8 KiB.

Text messages are JSON objects with a `type`. Receivers ignore unknown types and unknown properties. Binary messages
are audio. Secrets, nonces and MACs are base64url without padding.

## 2. Pairing link (QR code)

`https://<ip>:<port>/#<token>.<version>.<pin>`

| Part | Meaning |
|---|---|
| `token` | One-time secret, 16 random bytes (22 characters). Valid for one pairing and for 300 seconds |
| `version` | Highest protocol version of the PC, now `2`. A native client refuses a number it does not know |
| `pin` | SHA-256 of the public key of the PC (SubjectPublicKeyInfo, DER), 43 characters |

One code serves both clients. A camera app opens it as a link, the page uses the token and ignores the rest; the native app
reads all of it. Everything after `#` stays on the phone: browsers never send the fragment, and a client must not transmit the
token. The pin is public. Sharing the code is no weaker than two codes: whoever sees it has the token either way, and the PC user
confirms every new phone. A native client must refuse addresses outside private networks, whoever made the code.

## 3. Handshake

The client opens the WebSocket and has 10 seconds to finish `hello` and `auth`.

```
phone → PC   {"type":"hello","proto":1,"mode":"pair","nonce":"<16 bytes>","clock":"<id>"}
PC → phone   {"type":"challenge","proto":1,"nonce":"<16 bytes>"}
phone → PC   {"type":"auth","mac":"<32 bytes>"}
PC → phone   {"type":"welcome", ...}
```

With `K` = token, `Ns` = nonce of the PC, `Nc` = nonce of the phone (raw bytes) and

`MAC(label) = HMAC-SHA256(K, UTF-8(label) || 0x00 || Ns || Nc)`

| Value | Label |
|---|---|
| `mac` when pairing | `noisetrace-probe/1 pair` |
| `mac` when resuming | `noisetrace-probe/1 resume` |
| `proof` in `welcome` | `noisetrace-probe/1 server` |
| confirm code | `noisetrace-probe/1 confirm` |

The confirm code is the first four bytes of its MAC as a big-endian unsigned integer, modulo 10000, with leading zeros.
Both sides compute it; it is never transmitted.

`clock` names the timeline of the phone's monotonic clock. Use a new random value whenever that clock restarts
(page reload, reboot) and the same value otherwise.

`welcome`:

| Property | Meaning |
|---|---|
| `proto` | 1 |
| `proof` | Shows that the PC knows the token. The client should check it and leave if it is wrong |
| `session` | Session id, needed to resume. Not secret |
| `resume` | Resume secret (16 bytes). Only after pairing |
| `confirmed` | Whether the PC user has accepted this phone |
| `graceSeconds` | How long a session waits for a lost phone |
| `maxChunkFrames` | 8192 |
| `epoch`, `nextFrame` | Only if audio was received before: first frame the PC does not have (section 6) |
| `positions`, `position` | Section 7 |

The PC user compares the code. Until `{"type":"confirmed"}` arrives the phone must not send audio. After a resume of a
confirmed session, `confirmed` is already true in `welcome`.

### What this does and does not protect against

It keeps out devices that do not know the token, replays of an old token, and the wrong phone. It does **not** detect
somebody on the network path who intercepts the first page load: a browser client cannot check the certificate, and the
warning looks the same. The native app closes this gap (section 9).

## 4. Ending

`{"type":"bye","reason":"..."}` from the PC is followed by a WebSocket close. The phone may send `{"type":"bye"}` to leave
at once; a connection that just closes is treated as lost and may be resumed.

| Reason | Meaning |
|---|---|
| `expired` | Token expired or none on offer; or the session to resume no longer exists |
| `auth-failed` | Wrong MAC |
| `busy` | Another phone is connected |
| `rejected`, `timeout` | The PC user refused, or did not answer within 120 s |
| `disconnected`, `server-stopping` | The PC user disconnected the phone or switched the probe off |
| `locked` | Five failed attempts; the listener is off |
| `superseded` | The same session was resumed on another connection |
| `unsupported` | Unknown `proto` |
| `protocol` | Malformed or unexpected message |

Wrong MACs and malformed handshakes count as failed attempts while a token is on offer. `expired` and `busy` do not.
During a session, strangers cannot cause a lock-out.

## 5. Time

The PC sends `{"type":"ping","id":n}`, ten times at 200 ms after the handshake and every 2 s afterwards. The phone
answers immediately with `{"type":"pong","id":n,"t2":<ms>,"t3":<ms>}`: monotonic phone time when the ping was received and
when the pong was sent. A phone that sends nothing for 15 s is considered lost. A phone that hears nothing for 10 s should
reconnect.

With t1 = ping sent and t4 = pong received on the PC clock:
`offset = ((t2 - t1) + (t3 - t4)) / 2`, `delay = (t4 - t1) - (t3 - t2)`; the error is at most `delay / 2`. The PC trusts the
exchange with the smallest delay among the last 16.

The PC relates frame indices to phone time with the line below all (frame, time) pairs of the last 60 s (delays only
add), converts to its own clock, and subtracts the input latency the phone reported. Audio is never resampled.

## 6. Audio

One binary message per chunk: 32 bytes of header, then mono PCM. All values little-endian.

| Offset | Type | Field |
|---|---|---|
| 0 | u8 | 1 = audio |
| 1 | u8 | Format: 1 = 16-bit signed integer, 2 = 32-bit float |
| 2 | u8 | Channels, must be 1 |
| 3 | u8 | Flags: 1 = capture was interrupted before this chunk, 2 = dithered, 4 = page hidden |
| 4 | u32 | Epoch |
| 8 | u64 | Index of the first frame |
| 16 | u32 | Frames, 1 to 8192. The page uses 2048 |
| 20 | u32 | Sample rate in Hz, 8000 to 192000 |
| 24 | f64 | Phone monotonic time in ms when the chunk became available; same clock as `t2`, `t3` |

- **Frame index**: counts captured frames, also while nothing is sent. A jump tells the PC exactly what is missing.
- **Epoch**: increases whenever the frame counter restarts (microphone restarted). The sample rate must not change
  within an epoch. Chunks of older epochs and frames the PC already has are ignored, so resending is always safe.
- Float samples must be finite and within ±8; otherwise the chunk is discarded and counted as a gap.
- Audio that was not captured must not be replaced by silence. If the system mutes the microphone, skip the chunks and
  set flag 1 on the next one.

The phone should keep the last 10 s of chunks. When the link is slow, it may switch to 16-bit and finally drop the oldest
unsent chunks, then set flag 1 on the next chunk and send `{"type":"gap","frames":n,"reason":"overflow"}` before it.

## 7. Other messages

Phone to PC (at most 20 text messages per second on average, bursts of 100):

- `{"type":"capture","sampleRate":48000,"channelCount":1,"echoCancellation":false,"noiseSuppression":false,`
  `"autoGainControl":false,"latencyMs":10}` after the handshake and whenever capture starts. Leave out what is unknown.
- `{"type":"status","state":"capturing"|"idle","hidden":false}`
- `{"type":"position","id":"gpu"}`: the user says the phone is now at this position; `null` = at none of them. The PC
  answers with the same message, or with `positions` if the id is not on the list.

PC to phone:

- `{"type":"positions","positions":[{"id":"gpu","label":"..."}],"position":"gpu"}`: replaces the list. At most 64
  entries; show the labels as they are. More properties for the native app: section 9.

## 8. Resume

After a lost connection the phone opens a new one and sends `hello` with `"mode":"resume"` and `"session"`; the key `K` is
now the resume secret. It may try again (the page waits 250 ms, 500 ms, 1 s, then 2 s each time) until `graceSeconds` are over. After
`welcome` it continues with the first chunk that ends after `nextFrame` in `epoch`, so outages shorter than its
buffer lose nothing. A client that restarted its epoch counter must continue above `epoch`.

## 9. Version 2: the native app

### Who is who

- **The PC** is identified by its key. The app pins `pin` from the code: it accepts exactly the TLS server whose certificate
  carries that public key, compared in constant time, and checks the validity dates. It does so during the TLS handshake,
  before it sends anything. No other certificate is ever accepted, there is no fallback and no "continue anyway". The TLS
  handshake proves that the server has the private key. The host name check is replaced by the pin, because the PC has no
  name, its address may change, and the pin already names one machine.
- **The phone** is identified by an ECDSA P-256 key made in the Android Keystore, which never leaves it. The PC keeps the public
  key only, so its list of phones holds nothing that could be used to pose as a phone. The id of a phone is the SHA-256 of
  its public key (SubjectPublicKeyInfo), base64url.
- **The one-time token** connects the two once.

### Handshake

```
phone → PC   {"type":"hello","proto":2,"mode":"pair"|"device","nonce":"<16 bytes>","device":"<id>","clock":"<id>"}
PC → phone   {"type":"challenge","proto":2,"nonce":"<16 bytes>"}
phone → PC   {"type":"auth","sig":"<DER>"}                                          mode "device"
             {"type":"auth","sig":"<DER>","mac":"<32 bytes>","key":"<SPKI>","name":"Pixel 9"}   mode "pair"
PC → phone   {"type":"welcome", ...}
```

With `pin` = SHA-256 of the public key in the certificate **this connection really uses** and `H` = SHA-256 of the phone's public key:

`T(label) = UTF-8("noisetrace-probe/2 " + label) || 0x00 || Ns || Nc || pin || H`

| Value | Computation |
|---|---|
| `sig` | ECDSA-SHA256 with the phone's key over `T("device")`, always |
| `mac` | HMAC-SHA256(token, `T("pair")`), when pairing |
| `proof` in `welcome` | HMAC-SHA256(token, `T("server")`), when pairing. The app must check it |
| confirm code | from HMAC-SHA256(token, `T("confirm")`) as in section 3 |

Because both sides mix in the certificate they see, an answer relayed through somebody else's TLS server is worthless, even
if a phone failed to check the pin. New nonces make replays worthless.

`"mode":"pair"` needs a valid token and the confirmation of the PC user, who compares the code; only then is the phone put on the
list (at most 16; the one that was away longest makes room). `"mode":"device"` needs a phone on the list and no confirmation. While
a session exists, only its own phone may connect again; it then continues as in section 8, with its key instead of a resume secret.
`welcome` has no `resume`, no `proof` in mode `device`, and in addition `files` (true if recordings are accepted).

If no `epoch` is in `welcome`, the session is new to the PC: the app starts with the sound of now.

The PC listens on the same port as last time when a phone is on the list, because that is where the phone looks for it. After a change
of address the user scans a new code; a PC that is already known then needs no confirmation.

### Additional reasons in `bye`

| Reason | Meaning |
|---|---|
| `unknown-device` | Not on the list: never paired, forgotten, or the PC has a new identity |
| `revoked` | Removed from the list while connected |

After an interruption the app tries again by itself (250 ms, 500 ms, 1 s, then every 2 s, after a minute every 5 s, for 10 minutes). After
`bye` it does not.

### Capture

`capture` has one more property, `source`: `unprocessed`, `voice-recognition`, `mic`, or `test-signal`. The last one is the artificial signal of
a debug build; the PC marks it as simulated data. `time` in the chunk header is the moment at which the last frame was captured,
from the time stamps of the audio system, so `latencyMs` is left out.

### Acoustic map

`welcome` and `positions` carry more for this client. The page ignores it.

| Property | Meaning |
|---|---|
| `positions[].x`, `.y` | Place on the drawing, 0 to 1, y downwards |
| `positions[].measured` | true if there is a measurement |
| `layout` | `tower`, `sff`, `laptop` or `custom`; the app has the same drawings |
| `wanted` | The position the PC would like next |
| `measure` | `{"state":"unavailable"|"ready"|"settling"|"measuring","id":"gpu","seconds":8}`; `seconds` is the length of the phase |

`{"type":"position","id":"gpu"}` only says where the phone is. `{"type":"measure","start":true,"id":"gpu"}` asks for a measurement and
`{"type":"measure","start":false}` cancels it. If the state does not allow it, the PC answers with `positions`.

### Recordings

A confirmed phone may send WAV files it recorded on its own, one at a time, between the sound:

```
phone → PC   {"type":"file-offer","id":"<id>","bytes":123456,"sha256":"<32 bytes>","name":"...","startedAt":<unix ms>,"seconds":12.3,
              "layout":"tower","position":"gpu","positionLabel":null,"source":"unprocessed","gaps":[{"start":3.2,"seconds":0.5}]}
PC → phone   {"type":"file-accept","id":"<id>"}   or   {"type":"file-refuse","id":"<id>","reason":"..."}
phone → PC   binary messages: u8 2, 7 zero bytes, u64 offset (little-endian), then 1 to 32768 bytes, in order, without gaps
PC → phone   {"type":"file-done","id":"<id>"}     or   file-refuse
```

Reasons: `disabled`, `busy`, `too-large` (over 4 GiB), `no-space` (less than 1 GiB would remain), `not-wav`, `hash`, `storage`.
`{"type":"file-cancel"}` ends a transfer. The PC chooses folder and file name, writes to a temporary file, and keeps it only if length
and SHA-256 are right. After an interruption the app offers the file again. `name` and everything else in the offer is a description
by the phone and must be treated as untrusted text.

### What this protects against

| Attack | Result |
|---|---|
| Somebody on the network answers instead of the PC, at pairing or later | TLS handshake fails, nothing is sent |
| Somebody relays between phone and PC | the same; signatures would not fit either |
| A photographed or reused code | the token works once, for five minutes, and the PC user confirms the phone |
| A stolen list of phones or a copied id | contains public keys only |
| A lost phone | "Forget" on the PC ends its session and refuses it from then on |
| Guessing | 128-bit token; five failures while a code is on offer switch the listener off |

It does not protect against a PC or phone that is itself under somebody else's control, nor against a user who scans a code that
an attacker shows them; the app at least never connects to an address outside the local network.

## 10. Validation (optional, NoiseTrace 0.12)

The validation centre of the PC checks how well a phone works as a microphone. For that, the phone says more about itself and shows what
its user has to do. The addition belongs to version 2 and has a version of its own, now `1`. Either side may lack it, and then nothing of
it is sent:

- The PC announces it with `"check":1` in `welcome`. An older app ignores the property.
- The app answers with `device` once the PC user has accepted the phone, never before. A PC that announced nothing gets no `device` and no
  new properties.
- The browser page (version 1) has no part in this. What can be measured without it (answers to pings, sound, interruptions, positions) is
  measured there as well.

Nothing about security changes: the same connection, the same key, the same confirmation. All messages below are only accepted from the one
confirmed phone with the native app, count towards the 20 messages per second, and stay within the sizes of section 1.

### The phone introduces itself

After every connection, and when something in it has changed:

```
{"type":"device","check":1,"maker":"Google","model":"Pixel 9","android":"17","api":37,"app":"0.12.0","emulator":false,
 "microphone":"allowed","inputs":["built-in","usb"],
 "sources":[{"source":"unprocessed","rates":[48000,44100]},{"source":"voice-recognition","rates":[48000,44100]}],
 "bufferMs":2000,"battery":"optimised","powerSave":false}
```

| Property | Meaning |
|---|---|
| `android`, `app` | Versions: digits and dots, at most 16 characters. Anything else is treated as not said |
| `emulator` | The app believes that it does not run on a phone. The PC also recognises emulators by their names; their results never pass |
| `microphone` | `allowed`, or left out |
| `inputs` | Kinds of connected microphones: `built-in`, `usb`, `wired`, `bluetooth`, `other`. Never their names |
| `sources` | Ways to the microphone that could be opened, with the sample rates they accepted. `source` as in `capture`. At most 8 with 16 rates |
| `bufferMs` | Audio buffer; left out while the microphone is off |
| `battery` | `unrestricted`, `optimised` (the normal state) or `restricted` |

All of it is optional and is what the phone says, not what is known. An app must not send serial numbers, the Android id, IMEI, MAC or IP
addresses, names of networks, persons or headsets; the PC has no place for them. The model is shown to the PC user and left out of exported
packages unless the user agrees.

`status` has two more properties: `"screen":true` while the screen is on, and `"visible":true` while the app is the one the user sees.
The app sends `status` whenever one of them changes.

### Steps

```
PC → phone   {"type":"check","state":"running","step":"screen-off","number":8,"count":11,"seconds":45}
PC → phone   {"type":"check","state":"done","passed":9,"attention":1,"failed":0,"open":1}
PC → phone   {"type":"check","state":"cancelled"}
phone → PC   {"type":"check-skip","step":"screen-off","reason":"user"}
```

The PC sends ids, never sentences: the app has its own words and shows "follow the hints on the PC" for a step it does not know. `seconds`
is the length of a step if it is known; the phone counts by itself. After an interruption the PC repeats the current step.

| Step | What happens |
|---|---|
| `connect`, `device`, `network` | Nothing to do |
| `microphone` | The user starts the microphone. The app stops it again at the end if it was off before |
| `listen`, `still` | The phone lies still |
| `screen-off`, `background`, `return` | The user switches the screen off; opens another app; comes back |
| `reconnect` | The PC drops the connection without a goodbye. The phone resumes as in section 8 |
| `wifi` | The user switches Wi-Fi off and on |
| `recording` | The app records for `seconds` (at most 60) and sends the file (below) |
| `positions` | The user lays the phone at the wanted place of the map and starts the measurement there (section 9) |

Reasons for `check-skip`: `user`, `denied` (Android refuses the microphone), `microphone` (it is off or taken), `storage`.

While a validation shows places of its own, the PC sends them in `positions` as usual, and requests to measure go to the validation instead of
the acoustic map.

### A recording for a validation

As in section 9, with `"check":true` in `file-offer`. Such a file is at most 64 MiB, is refused with `disabled` unless a validation is waiting
for it, and goes to a temporary folder that is removed afterwards. The app records only if the microphone is already on, and deletes the
file when it has been sent or refused.

### Speed of the connection

```
PC → phone   {"type":"check-data","bytes":4194304}
phone → PC   binary messages: u8 3, 7 zero bytes, u64 0, then 1 to 32768 meaningless bytes
PC → phone   {"type":"check-data","bytes":0}
```

The app sends as fast as it can, after messages, sound and files, until the number is reached or `0` arrives. At most 16 MiB; the app limits a
larger number itself. The PC counts the bytes and throws them away. More than was asked for, or data nobody asked for, is a protocol
violation. After an interruption the app does not continue.
