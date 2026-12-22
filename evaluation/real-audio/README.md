# Real recordings for testing

Recordings of real computers, of machines that sound like parts of computers, and of real household sounds, made by other
people and published under open licences. NoiseTrace uses them to check whether its analysis recognises *what kind of sound*
a recording contains. 262 recordings: 92 from 0.10, 108 added for 0.11, 62 added for 0.12.

## What this library is not

**None of these recordings comes with sensor values that were measured at the same time.** They can show that a whine is
recognised as a whine and a tick as a tick. They can never show that NoiseTrace finds the right *part of a PC*, and must
not be used as evidence for that. Test cases that combine a recording with invented sensor values are called *hybrid* and
count as simulated.

Synthetic sounds and recordings made with a coil or an electromagnetic pickup are not included.

## Files

| File | Content |
|---|---|
| `catalogue.json` | One entry per recording: source page, licence, checksum, labels, limitations, split |
| `ATTRIBUTION.md` | Credits, made from the catalogue by `attribution.py` |
| `fetch.ps1` | Downloads the recordings into `files\` and checks every checksum |
| `convert.py` | Makes the mono WAV copies in `files\wav\` that the evaluation reads |
| `files\` | The recordings (not in Git) |

```powershell
powershell -ExecutionPolicy Bypass -File fetch.ps1             # download, check, convert
powershell -ExecutionPolicy Bypass -File fetch.ps1 -CheckOnly  # check only
```

Conversion needs Python 3 with `numpy` and `soundfile` (`pip install numpy soundfile`). If the library is somewhere else,
set the environment variable `NOISETRACE_REAL_AUDIO` to the folder that contains `catalogue.json`. Without the files the
evaluation simply has fewer cases.

Some data sets are ZIP files of up to 10 GB. For their entries `zipEntry` holds the place of the recording in the ZIP, and
`fetch.ps1` requests only that part. 7 hard disks were only published as a short video; the video is kept as it is and
`convert.py` takes the sound out of it. A complete download takes an hour or more: Zenodo asks for 10 seconds between requests
and archive.org can be slow. When a site answers "too many requests", the script leaves its other files alone; run it again
later, files that are already there are kept.

## Licences

Only public domain, CC0, CC BY and CC BY-SA. The page or the official metadata of every recording was read on the date given
in the catalogue and the licence text found there is quoted in `licenceTextSeen`. Recordings under NonCommercial or
NoDerivatives terms or without a clear licence were left out. The recordings belong to their authors; NoiseTrace's MIT
licence does not cover them. They are not part of any NoiseTrace release.

## Sources and their access rules

Read on 2026-12-21. Each server got one request at a time (archive.org: up to four slow downloads side by side), with pauses
and a neutral user agent. The two number columns are the recordings added for 0.11 and for 0.12.

| Source | 0.11 | 0.12 | Access rules found | What was done |
|---|---|---|---|---|
| archive.org, mostly the *radio aporee* sound map | 53 | 9 | `robots.txt` closes only `/control/` and `/report/`; search, metadata and download addresses are documented for programs. The page with the terms of use needs a browser and could not be read | Official search and metadata interface, then single files. aporee.org itself closes `/maps` to robots and was not used |
| Zenodo | 34 | 0 | `robots.txt` closes `/search` and `/api` except the file lists, asks for 10 s between requests; the terms ask to respect the licence of each record and allow non-military use | Record pages, file lists and files only, about 10 s apart. Data sets were found through DataCite, the public DOI register |
| Hugging Face, copy of FSD50K | 0 | 40 | `robots.txt` allows everything | FSD50K is published on Zenodo with a licence for every clip. The single clips were taken from its copy on Hugging Face, and the checksum of each was compared with the one in the ZIP file on Zenodo |
| Wikimedia Commons | 13 | 10 | The robot policy allows the Action API to programs, one request at a time; `robots.txt` leaves category pages open | API and single files. In 0.12 the search answered "too busy" most of the time, so Commons was searched only in part and may hold more; once the file server answered "too many requests"; after a pause of more than ten minutes the last files followed 45 s apart |
| Sounds of Changes / Work With Sounds (soundsofchanges.eu) | 8 | 3 | `robots.txt` closes nothing; the site offers its sounds for free use under CC BY 4.0 | Single sound pages and their download links |
| Mendeley Data | 0 | 0 | `robots.txt` leaves data set pages and files open, but downloads are guarded by a bot check that turns programs away | Not used. Several data sets of motors and bearings with faults (CC BY 4.0) were left out for this reason |
| Freesound | 0 | 0 | `robots.txt` excludes several AI crawlers by name, Anthropic's among them | Nothing new was taken. See below for the older entries |
| BigSoundBank / LaSonotheque | 0 | 0 | `robots.txt` closes the folder of the sound files to every robot | Not used |
| OpenGameArt | - | 0 | `robots.txt` names many AI crawlers | Not used |
| SoundBible | - | 0 | `robots.txt` asks for 2 s between requests | The list of pages was read; nothing suitable |
| MIMII DUE, MIMII DG, ToyADMOS2 (Zenodo) | 0 | 0 | NonCommercial or own terms | Not used |

81 of the 92 oldest entries are Freesound previews. Their pages were read one at a time and slowly, on behalf of the project
owner and by the rules for ordinary visitors. Whether that is acceptable is for the project owner to decide; until then
nothing more is downloaded from there. Four of the oldest, 8 of the 0.11 and 40 of the 0.12 recordings also come from
Freesound uploaders, but were taken from FSD50K, which its makers publish with a licence for every clip.

## How the labels were made

- `category` and `sources` come from what the uploader wrote. `sources` stays empty for machines that are not in a PC.
- `character` says what stands out in the signal. It was set from the description together with a long-term spectrum, a
  spectrogram and the rhythm of the envelope, made with a separate script and without NoiseTrace. Nobody listened to the
  recordings for this purpose. `alsoAcceptable` lists what is present too, but not the main impression.
- `labelReliability` is `high` when description and signal agree and the uploader says what was recorded, `medium` when
  one of them leaves room for doubt, `low` when the named sound can hardly be found in the signal. `labelReason` says why.

Since 0.12 new entries have two more fields:

- `eventsPerSecond`, only with `RegularClicks`: how many clicks there are in a second, measured from the times of the single
  clicks. When a clock says tick and tock, both are counted, so an analysis that finds half the rate is not wrong. `null`
  means that the recording has no single rate.
- `unusual`: would an attentive listener call this sound unusual if it came from a healthy PC? `true` for regular or strange
  clicking, knocking and dripping and for disks and fans that the uploader calls faulty; `false` for typing, rooms with PCs,
  ordinary fans and disks that start, read and stop as they should; `null` when it cannot be said with confidence, mostly for
  other machines. It is a judgement about the sound, not a diagnosis, and it was made without knowing what NoiseTrace says.

Meaning of the characters: `HighTone` steady narrow tones above about 1 kHz, `LowTone` steady tones between about 100 Hz
and 1 kHz, `Hum` tones on the mains frequency or its multiples, `Airflow` rushing without a dominant pitch,
`RegularClicks`, `IrregularClicks`, `Varying` changing sounds such as voices or a machine that starts and stops.

## Development and test

`split` has four values:

- `dev` may be looked at while the analysis is being improved.
- `former-test` was the test half of 0.10.0. Its results were looked into for 0.11, so it now counts as development.
- `locked` is the test part of 0.11. It has been used to measure finished versions.
- `locked12` is the test part added for 0.12. It measures finished versions only; whoever improves the analysis must not
  look at its entries or its single results.

The side of every new recording was fixed before its signal was looked at, by `origin`: a data set, an uploader and with
them the device, the microphone and the place belong to one side only. Radio aporee, Commons, the Internet Archive and
Freesound are collections of many independent people and are divided by uploader; data sets made by one team (MIMII, DEMAND,
RealDESED, Work With Sounds and the others) stay whole. No author of older entries appears in `locked`, none of any other
entry in `locked12`, and nothing more was taken from anyone who already is in `locked`.

After the look at the signals five of the files chosen for 0.11 were left out: two that could not be decoded, one that was
nearly silent, one that ended in digital silence, and a street pump that turned out to be worked by hand. For 0.12 38 were
left out: videos without sound, recordings in which the named sound could not be found or that had been processed too much,
and repetitions, above all more clocks with one click per second.

Three recordings of 0.11 changed their side once, before any version had been measured with `locked`: their labels became
visible to the person who was improving the analysis, in a listing of changes. They and everything else of their three
uploaders count as `dev` since then.

Recordings added for 0.12 and 0.11 and the older ones:

| Category | 0.12 `dev` | 0.12 `locked12` | 0.11 `dev` | 0.11 `locked` | Older `dev` | Older `former-test` |
|---|---|---|---|---|---|---|
| `hard-disk` | 1 | 6 | 2 | 3 | 9 | 12 |
| `fan` | 3 | 3 | 3 | 6 | 5 | 7 |
| `fan-faulty` | 0 | 3 | 2 | 6 | 2 | 3 |
| `pump` | 0 | 0 | 6 | 8 | 4 | 5 |
| `power-supply` | 0 | 0 | 0 | 0 | 3 | 3 |
| `coil-whine` | 0 | 0 | 0 | 0 | 0 | 2 |
| `charger` | 0 | 0 | 0 | 2 | 1 | 2 |
| `other-electronics` | 3 | 5 | 12 | 13 | 1 | 2 |
| `server-room` | 0 | 0 | 3 | 3 | 2 | 3 |
| `normal-pc` | 6 | 7 | 6 | 13 | 4 | 6 |
| `environment` | 11 | 14 | 13 | 7 | 7 | 9 |
| **All** | **24** | **38** | **47** | **61** | **38** | **54** |

What the 0.12 recordings add, in recordings and different people:

| Gap | `dev` | `locked12` | Together |
|---|---|---|---|
| Regular clicking, with a rate | 12 from 11 | 20 from 19 | 32 from 30 |
| Hard disks | 1 from 1 | 6 from 5 | 7 from 6 |
| Ordinary PCs, laptops and rooms with PCs | 6 from 6 | 7 from 7 | 13 from 13 |
| Two sources at once, or more | 8 from 6 | 16 from 16 | 24 from 22 |
| Recorded with a phone | 0 from 0 | 3 from 3 | 3 from 3 |
| Marked `unusual`: true | 13 from 11 | 21 from 20 | 34 from 31 |
| Marked `unusual`: false | 9 from 9 | 12 from 12 | 21 from 21 |
| Marked `unusual`: null | 2 from 2 | 5 from 5 | 7 from 7 |

Labelled main characters (one recording can have two):

| Character | 0.12 `dev` | 0.12 `locked12` | 0.11 `dev` | 0.11 `locked` |
|---|---|---|---|---|
| `HighTone` | 3 | 6 | 11 | 9 |
| `LowTone` | 4 | 5 | 20 | 22 |
| `Hum` | 1 | 1 | 8 | 11 |
| `Airflow` | 6 | 13 | 19 | 28 |
| `RegularClicks` | 12 | 20 | 1 | 2 |
| `IrregularClicks` | 5 | 8 | 11 | 18 |
| `Varying` | 0 | 2 | 8 | 10 |

## Conditions

Entries since 0.11 say in `recorder` what they were recorded with, as far as known, and in `conditions`, in fixed spellings:

| Prefix | Values |
|---|---|
| `mic:` | `phone`, `computer` (built-in, webcam or sound card), `usb`, `recorder` (hand-held field recorder, also with external microphones), `studio` (also microphones on a camera), `array`, `contact`, `unknown` |
| `distance:` | `close` (at the source), `far` (room or street), `unknown` |
| `codec:` | `none`, `mp3`, `vorbis`, `opus`; the coding of the file used here |
| `noise:` | `factory`, `traffic`, `voices`, `birds`, `insects`, `wind`; only where it is clearly there |
| `sources:` | `1`, `2`, `3+`; how many things sound, as far as description and signal tell |

| Condition | 0.12 `dev` | 0.12 `locked12` | 0.11 `dev` | 0.11 `locked` |
|---|---|---|---|---|
| `codec:mp3` | 7 | 5 | 26 | 31 |
| `codec:none` | 16 | 25 | 13 | 30 |
| `codec:opus` | 0 | 0 | 1 | 0 |
| `codec:vorbis` | 1 | 8 | 7 | 0 |
| `distance:close` | 20 | 37 | 27 | 44 |
| `distance:far` | 4 | 1 | 16 | 16 |
| `distance:unknown` | 0 | 0 | 4 | 1 |
| `mic:array` | 0 | 0 | 4 | 8 |
| `mic:computer` | 1 | 2 | 0 | 1 |
| `mic:contact` | 0 | 0 | 1 | 0 |
| `mic:phone` | 0 | 3 | 1 | 9 |
| `mic:recorder` | 7 | 8 | 18 | 21 |
| `mic:studio` | 1 | 5 | 2 | 1 |
| `mic:unknown` | 13 | 20 | 21 | 19 |
| `mic:usb` | 2 | 0 | 0 | 2 |
| `noise:birds` | 0 | 1 | 2 | 0 |
| `noise:factory` | 0 | 0 | 1 | 8 |
| `noise:insects` | 0 | 0 | 0 | 1 |
| `noise:traffic` | 0 | 3 | 4 | 7 |
| `noise:voices` | 0 | 2 | 3 | 3 |
| `noise:wind` | 0 | 2 | 0 | 1 |
| `sources:1` | 16 | 22 | 20 | 22 |
| `sources:2` | 7 | 13 | 15 | 25 |
| `sources:3+` | 1 | 3 | 12 | 14 |

## Known limitations

- Most Freesound recordings are the public MP3 previews of the uploaded files, because the originals need an account.
  The licence is the same. MP3 removes sound above roughly 16 to 19 kHz and alters very quiet parts. `lossy` marks them.
- The microphones are unknown or uncalibrated and many uploaders changed the level. Levels cannot be compared.
- Many disks are old and were recorded alone and close up, which is louder and clearer than a disk inside a PC. The disks
  added for 0.12 were filmed with their cover off: they show what starting, running, moving heads and a faulty start sound
  like, but a closed disk in a case is much quieter and duller. Four of the
  sound tracks have nothing above 5.5 kHz.
- **Hard disks stay scarce.** 0.11 found 5 recordings outside Freesound, 0.12 found 7 more from 6 people. Two videos
  of defective disks by one more person are published under the Free Art License, which is not one of the licences used here,
  and were left out. All but one of the new disks belong to `locked12`: the videos chosen for `dev` mostly turned out to have
  no sound.
- **Regular clicks come mostly from clocks, timers, turn signals and drops**, not from computers. Only 3 of the new
  ones are fans or vents. No recording of a PC fan that touches a cable was found under a suitable licence; a data set of
  exactly such a fan (Zenodo 24090898, CC BY 4.0) consists of pieces of 2.5 s, too short for the analysis.
- **Ordinary computers are mostly heard while someone types.** Recordings of nothing but a quiet, healthy PC hardly exist,
  because hardly anyone publishes them.
- **Phone recordings stay few.** 0.12 found 3, none of them of the noise of a PC itself. In one the phone clearly lowers the
  level in the pauses; whether the others were changed by automatic gain or noise suppression is not known.
- **No new recording of a PC power supply, of a laptop charger or of coil whine was found** for 0.11 or 0.12. The charger
  recordings of 0.11 are phone chargers from one data set. The older power supplies are all in the development part.
- No recording of a water-cooling pump with a suitable licence was found. The pumps are industrial, mine, aquarium and
  house pumps.
- Two thirds of the 0.12 recordings come from FSD50K. Its clips are mono at 44.1 kHz, at most 30 s long and some only 9 s; a few
  uploads were MP3 files, which the entry then says.
- People are told apart by their names on the sites. The same person under another name on another site cannot be excluded.
- The MIMII recordings (industrial fans and pumps) are mixtures of real sounds: the makers added recorded factory noise
  6 dB below the machine. They have 16 kHz sampling rate and last 10 s. The faults are not described, and in some of them
  nothing striking can be seen; the label then describes the sound, not the fault.
- Transformers, lamps and electrical cabinets stand in for mains hum. They are louder and purer than hum inside a PC.
- RealDESED was recorded by students with their phones and names additional sounds such as a laptop fan. Often the typing or
  a ringtone covers them.
