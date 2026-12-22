# Decoding sound and video files

Date: 2026-12-21. Question: how can NoiseTrace read MP3, FLAC, M4A, MP4 and similar files without shipping patented codecs,
large native libraries or anything that adds duties for whoever distributes it?

## Decision

| Files | Decoder | Shipped with NoiseTrace | Licence and duties |
|---|---|---|---|
| WAV (PCM 8 to 32 bit, float) | own reader (`WavReader`) | yes, own code | none |
| MP3, AAC (M4A, MP4, MOV, 3GP), FLAC, ALAC, WMA, AC-3, MKV, WebM, AVI, compressed WAV | Windows Media Foundation | no, part of Windows | none for us: the codecs and their patent licences come with Windows |
| Ogg with Opus | Concentus 2.2.3, managed code | yes, 0.4 MB | BSD-3-Clause: keep copyright, conditions and disclaimer (`licenses/Concentus.txt`) |
| Ogg with Vorbis | NVorbis 0.10.5, managed code | yes, 0.1 MB | MIT: keep copyright and licence text |

`WindowsMediaDecoder` looks at the first bytes of the file, not at its extension. The calls to Media Foundation are a small
hand-written interface (`Interop/MediaFoundation.cs`). NAudio, which the project uses anyway, contains a reader as well, but it
does not say which codec a file uses, and the remarks about lossy compression need that.

## Why not something else

- **FFmpeg** reads everything, but adds 30 to 100 MB of native code. LGPL builds oblige the distributor to offer the source
  and allow relinking, GPL builds do not fit an MIT program, and patent licences for AAC and others would be the
  distributor's own business.
- **Ogg through Windows**: the store package "Web Media Extensions" was installed on the test PC (version 2.1.51), yet
  Media Foundation refused all four Ogg files with 0xC00D36C4 ("byte stream type not supported") when a normal desktop
  program asked. Voice messages of common messengers are Ogg/Opus, so leaving them out was not an option.
- `Concentus` can load a native libopus that it happens to find. NoiseTrace switches that off
  (`OpusCodecFactory.AttemptToUseNativeLibrary = false`).

## Tested on this PC (Windows 11 Pro, build 26300)

Read back with a 1 kHz tone on the left and a 3 kHz tone on the right at -12 dBFS; frequency, level (within 0.2 dB, 0.7 dB for
the files made by a browser) and channel order were checked.

| File | Written with | Result |
|---|---|---|
| MP3 32, 44.1, 48 kHz; AAC in .m4a and .mp4; FLAC 44.1, 48 kHz; WMA 44.1 kHz | Media Foundation encoders | read |
| MP3, FLAC 96 and 192 kHz 24 bit, RF64 | libsndfile 1.2.2 | read |
| MP4 (H.264 + AAC), MP4 (H.264 + Opus), M4A (AAC), M4A (Opus), WebM (VP8 + Opus), MKV (H.264 + Opus) | `MediaRecorder` of Microsoft Edge | read |
| Ogg Vorbis 44.1, 48 kHz; Ogg Opus | libsndfile 1.2.2 | read by the managed decoders |
| µ-law in WAV | NAudio | read through Media Foundation |
| AIFF, CAF, W64 | libsndfile 1.2.2 | refused by Windows: the user is told to convert the file |

Not tested for lack of files: MOV, 3GP, AMR, ALAC, AC-3, AVI, HE-AAC, copy-protected files, Windows N editions, recordings of
real phones.

- Start of the sound after decoding: FLAC, AAC and WMA exact, MP3 14 ms late (padding of the encoder that Windows does not
  remove). Session time is therefore up to a few hundredths of a second off for MP3, which does not matter here.
- Files with the wrong extension or none are read correctly. Names with spaces, `#`, `%` and Chinese characters work.
- Damaged files: cut and scrambled copies of every format either gave a shorter recording with a remark or a refusal; none
  crashed. MP3 decoders conceal damage silently, so a cut MP3 file cannot be recognised as such.
- Windows N editions lack Media Foundation. The missing library is detected, and the message names the "Media Feature Pack".

## What happens to the sound before the analysis

- **Channels are not mixed.** The channel with the most energy (without its constant offset) is analysed. Two channels in
  opposite phase would cancel each other in a mix. A remark names the channel when the channels differ.
- **Sample rates from 8 to 192 kHz are kept.** Higher ones are divided by a whole number after a low-pass, lower ones
  multiplied. Interpolation adds nothing above the original range (below -60 dB in the test).
- **NaN, infinity and values beyond +24 dBFS** are treated as missing sound and reported.
- **At most six hours** of a file are analysed, because a session is loaded into memory as a whole.
- Remarks stored with the session say what limits the conclusions: lossy codec, video, low sample rate, damage.
