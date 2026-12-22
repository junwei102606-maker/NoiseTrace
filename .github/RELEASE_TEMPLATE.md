<!-- Copy into the GitHub release form. Take the changes from CHANGELOG.md and the checksums from release/SHA256SUMS.txt. -->

## NoiseTrace X.Y.Z

One or two sentences: what is new for users.

### Changes

- …

### Downloads

| File | Use |
|---|---|
| `NoiseTrace-Setup-win-x64.exe` | Installer for the current user, no administrator rights needed |
| `NoiseTrace-Portable-win-x64.zip` | Unpack and run `NoiseTrace.exe`; data stays in the same folder |

Windows 10 (1809 or later) or Windows 11, 64-bit. .NET is included.

**The files are not code-signed.** SmartScreen may warn about an unknown publisher. Compare the checksum:

```
<contents of SHA256SUMS.txt>
```

### Known limits

See [KNOWN_ISSUES.md](../KNOWN_ISSUES.md). Say here what was tested on real hardware for this release, and what was not.

### Before publishing

- [ ] `test.ps1` passes, `TEST_REPORT.md` is up to date
- [ ] Version in `Directory.Build.props`, `CHANGELOG.md` and the tag agree
- [ ] Portable ZIP and installer were started on a clean Windows
- [ ] `THIRD-PARTY-NOTICES.md` matches the packages in use
