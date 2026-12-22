# NoiseTrace validation package, version 1.0

A `.ntverify` file holds the result of one run of the Hardware Validation Center, exported by a user on purpose. This page
is all you need to read it without NoiseTrace. The code is in `src/NoiseTrace.Verification/Packages`.

It is a ZIP file (stored or deflate, not encrypted) with these entries at its root. Names are exact; anything else is from a
newer version and can be ignored. The dates of the entries are always 1980-01-01.

| Entry | | Content |
|---|---|---|
| `verification.json` | required | the results, UTF-8 without BOM, at most 8 MB |
| `readme.txt` | optional | a note for people |
| `audio.wav` | optional | sound of a noise test, 16-bit mono. Only when the user switched it on for this export. It may contain voices |

## verification.json

```json
{
  "format": "ntverify",
  "version": "1.0",
  "fingerprint": "sha256:9c1f…",
  "included": { "hardwareNames": true, "deviceNames": false, "notes": true, "audio": false },
  "run": { }
}
```

**Version.** Read `format` and `version` first. The number before the dot changes when old readers would misunderstand the
file: refuse what is newer than you know. The number after it changes when something was added: ignore members you do not
know. A member that is missing means "not known" or "not allowed by the user" (see `included`), never zero.

**run**

| Member | |
|---|---|
| `mode` | `Quick`, `Full`, `Noise`, `SoundChain`, `Phone`, `Custom` |
| `startedUtc` | `2026-12-21T14Z`: the hour in universal time, nothing more exact |
| `seconds`, `appVersion` | length of the run, version of NoiseTrace |
| `origin` | `Real`, `Simulated`, `Imported`. **Everything that is not `Real` says nothing about hardware.** Checks and microphones have their own |
| `cancelled`, `interrupted` | stopped by the user; cut off by a crash |
| `notes` | what the user wrote |
| `system` | `os`, `architecture`, `runtime`, `processor`, `graphicsCards[]`, `logicalProcessors`, `memoryGigabytes`, `battery`, `virtualMachine`, `administrator`, `portable`, `microphones[]`, `sensors[]` |
| `checks[]` | one entry per planned check, in order |
| `performance[]` | arrays: seconds since the start, percent of one processor core, megabytes, lost blocks of sound, interruptions of the device |
| `noise` | only for noise tests |

**checks[]**: `id` (stable, such as `audio.capture`), `group`, `outcome`, `origin`, `seconds`, `summary`, `causes[]`, `advice[]`,
`measurements[]` (`id`, `value`, `unit`; without `value` nothing could be measured), `facts` (names and texts), `error`
(type and code, for example `IOException 0x80070070`).

`outcome` is `Passed`, `Attention`, `Failed`, `NotSupported`, `PermissionDenied`, `NotConnected`, `NotRun` or
`NeedsConfirmation`. Only `Passed` is a success. Leave out a check whose outcome you do not know; do not guess.

**Sentences** (`summary`, `causes`, `advice`, `headline`) are `{ "key", "args", "en" }`: the key in the text tables of NoiseTrace,
the values filled in, and the English sentence. Use `key` for counting and `en` for reading. An argument that starts with `@` is
another key, followed by its own values, separated by U+001F.

**noise**: `suspicion` and `customText` (what the user expected; the analysis never saw it), `diagnosedUtc`, `diagnosis`, `feedback`.
`diagnosis` has `headline`, `state`, `confidence`, `traits[]`, `sources[]` (`source`, `support`), `tones[]` (`hz`, `levelDb`, `prominenceDb`,
`shareOfTime`) and `bandLevels`: the median level per third of an octave, dBFS, for each situation (`environment`, `idle`, `active`,
`recovery`), in the order of `bandCentersHz`. `null` stands for no value.

`feedback` was always given after the diagnosis: `verdict`, `actualSource`, `actualText`, `evidence`, `evidenceText`, `givenUtc`. **It is a
known answer only when `evidence` is `ComparisonTest`, `Technician` or `KnownSource`.** `Guess` and `None` are opinions.

The names of all values are those of the enumerations in `src/NoiseTrace.Verification/Model.cs` and `src/NoiseTrace.Core`.

## Fingerprint

It recognises the same run exported twice, whatever the user allowed and also after the feedback was changed. It is the
SHA-256 of this text (UTF-8, lines end with `\n`, parts separated by one blank, numbers as the shortest decimal form that gives
the same 64-bit value, `-` for a missing one):

```
ntverify 1
<mode> <appVersion> <origin> <startedUtc> <seconds>
<id> <outcome> <origin>                       for every check except noise.feedback, each followed by
<measurement id> <value>                      its measurements
<value> <value> <value> <value> <value>       for every performance point
<situation> <level> <level> …                 for every situation of bandLevels, sorted by name
```

NoiseTrace refuses a file whose fingerprint does not fit. That finds damage and careless editing, not a forger: packages are
not signed, and what is in them is the word of the person who sent them.

## What is never in it

User and PC names, IP and MAC addresses, Wi-Fi names, serial numbers, ids of devices or of the recording, paths, keys of
the phone connection, the exact time. The document is built from a list of allowed members, not by removing something from a copy.
Every text passes a filter that replaces known names and everything that looks like one of these things: `[user]`,
`[computer]`, `[network]`, `[address]`, `[path]`, `[id]`, `[number]`, `[e-mail]`, `[link]`, `[key]`, `[device]`, `[processor]`,
`[graphics card]`, `[serial number]`. A nickname in a note cannot be recognised, so treat notes with care.

## Reading files of strangers

Never unpack by the names in the file. Count bytes while unpacking and compare the CRC. NoiseTrace refuses more than
32 entries, names that lead out of the package, a document above 8 MB, more than 1000 checks, texts above 8000
characters, and numbers that are not finite or larger than 10^12. Escape every text before you put it into HTML or a table.
