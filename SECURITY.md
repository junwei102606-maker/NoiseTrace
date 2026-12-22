# Security policy

## Supported versions

Only the latest release receives fixes. Self-contained builds include the .NET runtime, so runtime security updates
also arrive through new NoiseTrace releases.

## Reporting a vulnerability

Please do not open a public issue. Use GitHub's private vulnerability reporting ("Security" tab, "Report a
vulnerability") on the repository.

## Areas worth particular attention

- **Phone probe.** It opens an HTTPS/WebSocket server on one local network address, only while switched on. The Android app
  pins the key of the PC from the QR code; any way to make it accept another key is a vulnerability. A browser cannot do
  that: the certificate is self-signed, and someone able to intercept traffic on the same network during pairing could
  impersonate the PC. Use the browser page only on networks you trust.
- **Files from the phone and media files.** Names, lengths and contents are untrusted. Decoding happens in Windows components and
  two managed libraries.
- **Imported `.ntsession` files.** These are zip archives from possibly untrusted sources.
- **Sensor access.** NoiseTrace reads hardware sensors and must never write to hardware, install a driver or raise
  its own privileges. Any path that does is a vulnerability.
- **Exports.** Redaction options must remove what they say they remove.
