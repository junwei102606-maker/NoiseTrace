# NoiseTrace session format, version 1

This document specifies how NoiseTrace stores a session, in the library and in `.ntsession` files, so that other programs
can read and write it. `tests/NoiseTrace.Storage.Tests/FormatTests.cs` compares the program's output byte by byte with
files built from this text.

## Where things are

```
<library>\library.db                     index, a cache; see the end
<library>\<session id>\                  one folder per session, named by its GUID (lower case, with hyphens)
    manifest.json      required          what the library lists
    sensors.json       required          the telemetry columns
    features.bin       required          one record per analysis frame
    spectrogram.bin    required          one record per spectrogram column
    envelope.bin       required          level envelope, 250 values per second
    telemetry.bin      required          one record per poll of the sensors
    events.json        optional          timeline markers
    segments.json      optional          labelled stretches (guided tests, map positions)
    map.json           optional          layout and positions of an acoustic map
    analysis.json      optional          the last analysis report
    audio.wav          optional          only when the user chose to keep the audio
```

Folders starting with `.import-` or `.deleted-` are scratch data. A folder without `manifest.json` is not a session.

A `.ntsession` file is a zip archive (stored or deflate, not encrypted) with the same files at its root. Other entries are
ignored. Names are compared without regard to case and may occur only once.

All times are **session seconds** as a number: 0 is the first audio sample. Every time lies in -60 .. 10 000 000; records
with other times, NaN or infinity are not written, and an archive containing one is refused. Levels are dBFS.

## Binary streams

The four `.bin` files share one container. All numbers are little-endian; `f32`/`f64` are IEEE 754, `u`/`i` integers.

### Header

| Offset | Type | Content |
|---|---|---|
| 0 | 4 bytes | `NTRS` |
| 4 | 4 bytes | kind: `FEAT`, `SPEC`, `ENVL` or `TELE` |
| 8 | u16 | version, 1. Readers refuse a higher one |
| 10 | u16 | flags, 0 |
| 12 | u32 | header size H in bytes, including the checksum |
| 16 | u32 | record size R in bytes, including the checksum |
| 20 | H - 24 bytes | layout, different for each kind, see below |
| H - 4 | u32 | CRC-32C of bytes 0 .. H - 5 |

### Records

Records of exactly R bytes follow from offset H to the end of the file. The last 4 bytes of each record are the CRC-32C of
the R - 4 bytes before them. CRC-32C is the Castagnoli checksum (polynomial 0x1EDC6F41, reflected, initial value and final
XOR 0xFFFFFFFF); the checksum of the ASCII text `123456789` is 0xE3069283.

Files are only ever appended to. **Readers must expect a damaged end**: after a crash or a power failure the last record can
be incomplete or filled with zeros. Skip every record whose checksum is wrong and ignore a remainder shorter than R.

### features.bin (`FEAT`)

Layout (48 + 24 * B bytes). It is the complete analysis configuration.

| Offset in layout | Type | Content |
|---|---|---|
| 0 | i32 | sample rate, Hz (1 .. 10 000 000) |
| 4 | i32 | FFT size |
| 8 | i32 | hop size in samples |
| 12 | i32 | window: 0 rectangular, 1 Hann, 2 Hamming, 3 Blackman, 4 Blackman-Harris, 5 flat top |
| 16 | i32 | tones per record T (0 .. 255) |
| 20 | i32 | envelope rate, values per second |
| 24 | i32 | spectrogram rows (1 .. 65536) |
| 28 | f64 | lowest spectrogram frequency, Hz; above 0 and below half the sample rate |
| 36 | f32 | spectrogram floor, dB |
| 40 | f32 | spectrogram ceiling, dB; above the floor |
| 44 | i32 | bands B (0 .. 4096) |
| 48 + 24 b | 3 x f64 | band b: lower edge, upper edge, centre, Hz |

Record (R = 48 + 4 * B + 12 * T). NaN means "not measured".

| Offset | Type | Content |
|---|---|---|
| 0 | f64 | time of the centre of the analysis window |
| 8 | f32 | RMS level, dBFS (full-scale sine = 0) |
| 12 | f32 | sample peak, dBFS |
| 16 | f32 | fraction of clipped samples, 0 .. 1 |
| 20 | f32 | noise floor, dBFS per FFT bin |
| 24 | f32 | spectral centroid, Hz |
| 28 | f32 | spectral flatness, 0 .. 1 |
| 32 | f32 | spectral flux, dB |
| 36 | f32 | excess kurtosis |
| 40 | u8 | flags; bit 0: audio was lost immediately before this frame |
| 41 | u8 | number of tones in use N (0 .. T) |
| 42 | u16 | 0 |
| 44 | B x f32 | level of each band, dBFS |
| 44 + 4 B | T x 3 x f32 | tones: frequency Hz, level dBFS, prominence dB; only the first N are valid, the rest is 0 |

### spectrogram.bin (`SPEC`)

Layout (28 bytes): i32 rows K (1 .. 65536), f64 lowest frequency, f64 highest frequency, f32 floor dB, f32 ceiling dB.

Record (R = 12 + K): f64 time, then K bytes from the lowest to the highest frequency. Row k is centred on
`low * (high / low) ^ ((k + 0.5) / K)`; a byte v stands for `floor + (ceiling - floor) * v / 255` dB.

### envelope.bin (`ENVL`)

Layout (12 bytes): f64 values per second (above 0, at most 1 000 000), i32 values per record V (1 .. 65535; NoiseTrace writes 64).

Record (R = 16 + 8 * V):

| Offset | Type | Content |
|---|---|---|
| 0 | f64 | time of the first value |
| 8 | u16 | number of value pairs in use N (1 .. V) |
| 10 | u16 | 0 |
| 12 | V x f32 | linear RMS of the whole band |
| 12 + 4 V | V x f32 | linear RMS above about 2 kHz |

Value i of a record belongs to `time + i / rate`. Records can be partly filled, and the time jumps where audio was lost.
NoiseTrace loads the stream as one evenly spaced series: a gap of two values or more becomes NaN, a record that starts five
values or more before the end of the previous one loses its overlapping part, smaller deviations are taken as jitter.

### telemetry.bin (`TELE`)

Layout (4 bytes): i32 sensors S (0 .. 65535). Record (R = 12 + 4 * S): f64 time, then S x f32 in the order of
`sensors.json`, NaN = no reading.

## JSON files

UTF-8. Property names are camelCase and correspond to the types in `NoiseTrace.Core` named below. Enumerations are written by
name (`"GpuPower"`). NaN and infinities are the strings `"NaN"`, `"Infinity"`, `"-Infinity"`. Members without a value are
left out; a list never contains `null`. Readers ignore properties they do not know and use the default for missing ones.

Localised text is `{ "key": "...", "args": ["...", ...] }`, `args` left out when empty. A key starting with `=` is literal
text; an argument starting with `@` is itself a key.

| File | Content |
|---|---|
| manifest.json | `SessionManifest`. `formatVersion` is 1, `state` is `Recording` while (or if never finished) the session is written, `origin` is `Real`, `Simulated` or `Imported` and must be kept by every program that copies a session |
| sensors.json | `{ "version": 1, "sensors": [SensorDescriptor, ...] }`, as many as `telemetry.bin` has columns |
| events.json | `{ "version": 1, "events": [TimelineEvent, ...] }`, sorted by time |
| segments.json | `{ "version": 1, "segments": [SessionSegment, ...] }`, sorted by start |
| map.json | `AcousticMapInfo` |
| analysis.json | `AnalysisReport` |

`durationSeconds`, `eventCount`, `findingCount`, `sensorCount`, `averageLevelDb` (energy average of the frame levels),
`peakLevelDb` and `sizeBytes` in the manifest are derived from the other files. NoiseTrace measures them again on import.

A session made from a sound file has the kind `ImportedAudio`, the origin `Imported`, no sensors and no machine summary.
`audio.deviceName` is the name of the file (never its path) and `audio.format` its codec. The optional `remarks` (a list of
texts, since 0.10) say what limits the conclusions, for example lossy compression. A comparison of two parts of a recording is
stored in `analysis.json` among the comparisons, with conditions of the form `interval:<start>-<end>` in seconds.

## audio.wav

Mono RIFF/WAVE: 16- or 24-bit PCM or 32-bit float, at the sample rate of the analysis, at most 4 GiB. Its position equals
session time: audio that was lost is replaced by silence and marked by a `DataGap` event. The sizes in the header are
updated once per second while recording; after a crash the file is valid up to that point.

## What an import refuses

Anything that is not a zip archive; more than 64 entries; names that are absolute or contain `..`, `:` or control
characters; a name that occurs twice; a missing required file; more than 64 MB for a JSON file (4 MB for the manifest), 2 GB
for a stream, 4 GB for the audio or 12 GB in total; wrong sizes or checksums; a newer format version; headers with impossible
sizes, rates or frequencies; JSON of the wrong shape; a number of sensors that does not match the telemetry; a stream that
consists mostly of damaged records. An archive is checked completely before it becomes visible in the library.

## Versions

Adding optional properties or files keeps the version. Anything an older reader would misread raises it, including new names
in an enumeration: an older program refuses a file with a name it does not know.

## library.db

A SQLite database with one row per session that caches the manifests. It contains nothing of its own and is rebuilt from
the folders when it is missing, damaged or out of date. Other programs should read the folders instead.
