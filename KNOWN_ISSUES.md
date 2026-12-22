# Known issues and unverified parts

## Not yet verified on real devices

Development happened on one desktop PC (Intel processor, NVIDIA graphics card, Windows 11) **without a connected
microphone and without a phone**. The following has only been tested with simulated input, recordings, or stand-ins. The page **Validation** and
[docs/REAL_DEVICE_TEST.md](docs/REAL_DEVICE_TEST.md) exist to close these gaps with little effort:

| Part | What has been tested instead |
|---|---|
| Capture from a physical microphone, including raw and exclusive mode | Real Windows audio driver through loopback; scripted fake devices for unplugging, format changes and access denial |
| Android app on a real phone | Emulators and an artificial signal, together with the real desktop application. Microphones, Wi-Fi, firewall, calls and battery are open |
| Validation centre: everything that involves a microphone, a phone or somebody who unplugs something | Simulated devices with every fault that could be thought of, and Demo Mode. In the real window on this PC only the quick validation without a microphone |
| Test sounds through real loudspeakers into a real microphone | Simulated rooms. On real loudspeakers one inaudible tone of 0.2 s at −60 dBFS |
| Phone page in the browser of a real phone | Real Edge and Chrome on the same PC; simulated clocks, delay and congestion |
| Laptop readings: battery, charger events, sleep | Synthetic values |
| AMD and Intel graphics cards, CPU temperature and motherboard fans through PawnIO | Mapping tests with synthetic sensor lists |
| Frame rate from RTSS | Fake shared memory |
| Whether people agree with "normal", "worth watching" and "possibly unusual" | Labels written with the cases, before the diagnosis ran |
| Diagnosis of real noises | Simulated PCs, and real recordings combined with invented sensor values. No recording with synchronised sensor values was available, so the rate in real rooms is unknown |

The checklist for real devices is in [docs/HARDWARE_CHECKLIST.md](docs/HARDWARE_CHECKLIST.md).

## Limitations

- **Ordinary PCs are still reported now and then:** 6 of 25 healthy PCs in new simulated cases, 1 of 10 with real recordings (0.11.0: 8 and 2).
- **The price: bothersome noises are more often called normal.** 27 of 34 were called worth watching or unusual, 30 with 0.11.0; 4 of 41 clear noises were overlooked instead of 2. Mostly soft hum of
  fans and transformers, soft crackling of disks, and single knocks.
- **A disk that clicks once per second between its usual seeks** is described as irregular clicking and called normal.
- **Too many candidates in short recordings.** Between one and two minutes, parts that worked at the same moments are never told apart. Wrong parts appear with moderate support somewhere in
  7 of 66 reports instead of 4, though not in the headline.
- **Real recordings of hard disks** are still rare: seven new ones, all of opened drives.
- **Regular clicks in real recordings** were recognised in 13 of 20 new ones (0.11.0: 11).
- **Soft, constant fan noise** counts as normal, also when it bothers somebody. Whether a sound is unusual is judged by how far it stands out from what healthy PCs do in the
  simulated cases, not by listening tests.
- **The limits of the validation centre are reasoned, not measured.** Which share of lost sound, which clock error, which delay is acceptable comes from the literature and
  simulation. Packages from real PCs are needed to correct them. A failed check is a reason to look closer, not a verdict on the PC.
- **The sound chain check tests loudspeaker, room and microphone together.** It is no calibration. Loud rooms, wireless loudspeakers and noise suppression can make it fail with
  equipment that is fine. Many laptops report headphones as loudspeakers; NoiseTrace therefore always asks to take them off.
- **A crash during the full validation** leaves its temporary recording in the library until the next start, which removes it.
- **Notes in a validation package:** names, addresses, paths and numbers are removed, but no program recognises a nickname. The preview shows exactly what is written.
- **Packages are not signed.** The fingerprint finds damage and repeated exports, not forgery.
- **The kind of a disk is unknown for many USB disks.** Windows does not say whether they have platters. NoiseTrace then names a hard disk with a
  note that it is only possible if there is one.
- **The sound of a game comes with the load.** Next to voices, music and loudspeakers the level alone names no source, and when Windows plays something at the same moments, the
  result says so. A steady tone in the music that starts with the load can still be mistaken for a whine: use headphones during a test.
- **Interference in the cable of a microphone** follows the load exactly like the whine of a coil. The recording cannot tell them apart; moving the
  microphone away can. Results that name electronic parts say so.
- **Pairing can be prevented** by somebody in the same network who holds all connections or sends broken requests while a code is shown. Nobody gets
  access that way.
- **A recording whose description file is missing or damaged** is not listed, and the app does not say so. Its data stay on the disk.
- **Hours of sleep during a recording with saved sound** are filled with silence, 0.35 GB per hour, up to the 4 GB a WAV file can hold.
- **Files:** the sound alone cannot show which part makes it. Lossy formats and phones remove quiet and high sounds. Not tried:
  MOV, 3GP, AMR, ALAC, AVI, copy-protected files, Windows editions without Media Foundation.
- **Unsigned builds.** SmartScreen warns; Smart App Control may block the app.
- **Short recordings limit the conclusions.** Below one minute nothing is compared with the readings, and below ten minutes with only a few load changes a connection found by chance is
  more likely. Something else that switches in exactly the same rhythm as the PC cannot be told from it. A guided test with more repetitions helps.
- **Exports hide what NoiseTrace can recognise.** Nicknames or names of other people in your own notes are not removed;
  choose "Notes" to leave them out. Sensor ids still show the brand of the graphics card.
- **Automatic gain and noise suppression are only partly detectable.** Smooth or AI-based suppression leaves no clear
  trace. NoiseTrace says so instead of reporting "OK".
- **Fast-moving tones are not tracked** (faster than about 50 Hz/s at 250 Hz or 400 Hz/s at 4 kHz).
- **Below 100 Hz** neighbouring bands overlap, so levels there are less precise.
- **GPU hot spot temperature** is not delivered for NVIDIA RTX 50 cards. **Disk temperature** is not read on purpose,
  because the query can wake a sleeping disk.
- **The phone's browser warns about the certificate.** The page comes from your own PC, so no public authority can vouch
  for it. The Android app has no such warning: it knows the key of your PC from the QR code and accepts no other.
- **The Android app is signed with a local development key** and has a provisional application id. Before it is published, both have to
  be replaced; an installed test version cannot be updated then and has to be removed first.
- **One phone, one PC.** The app remembers one PC and has to scan again when the address of the PC changes.
- **Acoustic maps are estimates from a few outside positions.** They cannot locate a part inside the case.
- **No check for new versions.** There is no public release page to ask yet.
- If an NVIDIA driver crashes while NoiseTrace runs, graphics readings may freeze at their last value.
