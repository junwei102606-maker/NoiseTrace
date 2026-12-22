# NoiseTrace user guide

English | [简体中文](USER_GUIDE.zh-CN.md)

## Five minutes to a first result

1. Start `NoiseTrace.exe`. **Where to start?** on the first page lists the usual cases: the noise can be heard now, you
   already recorded it with a phone, you want to know whether everything works on this PC, or you only want to have a look.
2. No microphone? Choose **Have a look first** to get to know the app with a simulated PC. The violet bar at the top marks
   simulated data. **Leave demo** returns to the real PC. `NoiseTrace.exe --demo` starts directly in the demo.
3. With a microphone: place it 10 to 20 cm from the noise and choose **Start listening**.
4. Open **Diagnostics**, pick the description that fits best, and follow the steps.
5. Read the result. Every finding can be opened to see the measurements behind it.

## Validation: does NoiseTrace work on this PC?

Open **Validation** when you start using NoiseTrace, or when readings, the microphone or the phone behave strangely.

| Validation | Time | What it checks |
|---|---|---|
| Quick validation | about 1 minute | PC, sensors, microphone, calculations and storage, without questions |
| Full validation | about 15 minutes, adjustable | also a long recording: interruptions, timing, memory, exports, unplugging the microphone. Steps that need you can be skipped |
| Real noise | about 5 minutes | records your noise in steps, draws a conclusion, and only then asks you whether it is right |
| Microphone check with test sounds | about 1 minute | the whole chain from loudspeaker to microphone, with soft sounds. Take off headphones first |
| Phone validation | about 5 minutes | microphone, delay, lost packets, reconnection and the switched-off screen of the phone |
| Your own selection | | the checks you choose |

- **Pause** or **Cancel** at any time. Cancelling stops the recording, closes connections and deletes temporary files.
- "Not supported", "Not connected" and "Not run" never count as passed. They do not mean that the PC is broken either.
- What you choose and answer in the noise test does not influence the conclusion. Choose "My guess" when it is one; it is never treated as the right answer.
- Test sounds do not change the volume of Windows, and **Stop at once** ends them. This checks a chain; it is no professional calibration.
- **Export** saves the result as a `.ntverify` file for the developers. Everything in it is listed before. By default it contains no sound, names, network addresses, serial
  numbers or paths. NoiseTrace sends nothing.

[REAL_DEVICE_TEST.md](REAL_DEVICE_TEST.md) lists the steps in short.

## Choosing a sound source

| Source | Notes |
|---|---|
| Microphone | A separate microphone works best. Headsets and conference microphones often filter out steady noise |
| Phone | Switch it on under **Devices → Phone as microphone**, see below |
| Sound or video file | **Analyse a file**, see below |
| WAV file, live | **Open sound file** in the live monitor runs it through the live charts at normal speed, without playing it aloud |

If the live monitor says "Audio may be processed" or "Check the microphone", switch off noise suppression and audio
enhancements in the Windows sound settings first.

## Live monitor

From top to bottom: the waveform, the spectrum (how strong each frequency is now), the waterfall (the last 60 seconds,
brighter is louder) and the timeline (level, power, fan speed). Waterfall and timeline are aligned, so you can see
directly whether the sound follows the hardware.

- Turn the wheel to zoom, drag to move, double-click to reset.
- **Freeze** holds the picture. Listening continues.
- Not sure how to read a chart? The question mark explains each of them in a few sentences.
- On the right are the tones that stand out now and the main hardware readings. Tick the readings you want to see here on
  the **Devices** page. A dash means there is no reading at the moment.
- The camera button saves the charts as a PNG; right-click a chart to save only that one. The picture notes when it was
  made and whether the data is simulated.

The **Spectrum** page shows a larger spectrum and the level of each frequency band. FFT size, window, smoothing, axis, colours
and the time the waterfall shows are under **More options**; normally there is no need to change them.

## Recording

Choose **Record** at the top while listening. This records measurements and hardware readings. The sound itself is saved
only if **Save sound with new recordings** is on in the settings. Use **Mark** to note events such as "game started", or type
your own.

After a recording, **Show result** analyses it and opens the report. All recordings are under **History**:

- **Charts:** timeline and spectrogram zoom together. Drag to select a stretch and see its average level and
  readings, click to move the playback position.
- **Analysis:** looks for tones, ticking and level changes, and checks whether they go together with hardware readings.
  Record for at least two minutes and let the load change a few times, or there is little to compare.
- Recordings can be renamed, exported, imported and deleted.
- If a recording is cut off by a crash or power failure, what was written is completed at the next start.

## Analysing a file

Drop sound or video files anywhere on the window, or open **Analyse a file** and choose them. WAV, MP3, FLAC, M4A, MP4, WMA,
MKV, WebM, Ogg and Opus work on current Windows versions. Other formats are tried and refused with an explanation if they fail. `NoiseTrace.exe "C:\path\noise.m4a"` does the same.

The result opens under History:

- **Analysis** describes what stands out, **Frequencies** lists the tones and shows the average spectrum. A stretch selected
  in the charts limits both to that time.
- **Compare parts** compares two stretches of the same recording, for example before and after the noise starts. Drag them out
  on the level curve or type the times. The comparison becomes part of exported reports. It works for your own recordings, too.

A file contains no hardware readings, so NoiseTrace can describe the sound but not say which part of a PC makes it. Phone
recordings and compressed files have further limits: quiet and very high sounds can be missing, and phones change the volume
by themselves. The result says so where it applies.

NoiseTrace keeps the measurements, not the sound. Tick **Keep a copy of the sound for playback** if you want to listen to it
later.

## Guided tests

| Test | Use it when |
|---|---|
| Electrical whine or buzz | A whistle or buzz seems to change with how busy the PC is |
| Graphics card whine | You hear a high tone in games. Also checks whether a frame limit helps |
| Laptop charger noise | The sound is there only with the charger connected (needs a battery) |
| Fan noise | Humming, or a tone that follows the fan speed |
| Ticking, clicking or knocking | A sound that repeats regularly |
| Noise while gaming | You just play; the comparison runs in the background |
| Your own comparison | Any two situations, such as case open and closed |

NoiseTrace has no stress test. Start a game or another program yourself when load is needed. More repetitions make a
coincidence less likely.

## Reading the result

- The top of a result says **why**, what to **keep in mind** and **what to do next**. That is all most people need; the rest is there for
  a closer look.
- The label next to a result says whether a sound is **unusual**. That is a different question from where it comes from:
  - **Normal operating sound:** healthy PCs have it, too, such as fans under load or the seeks of a hard disk.
  - **Sound recognised:** it can be described, but nothing says whether it is unusual.
  - **Worth watching:** it stands out a little, or only at times.
  - **Possibly unusual:** clearly different from a healthy PC. Even that is no proof of a defect.
  - **Not enough evidence:** the recording is too short, too quiet or too disturbed.
- **Possible sources** are ordered by how well the data support them. "Strong" means the sound changed together with a
  reading many times. It does not mean the part has been identified.
- "A or B, this recording cannot tell which" means both parts were always busy together. Test again in a way in which only one
  of them works.
- "Does not depend on the load of the PC" does not mean that it comes from outside: pumps and hard disks behave like that, too.
  Shut the PC down and listen; that settles it.
- "Changing sounds that do not follow the PC" means voices, traffic, typing and the like. Record again when it is quiet. The sound of a game gets
  into the recording as well: switch the loudspeakers off or use headphones during a test. NoiseTrace reads how loud the PC is playing (the level only, never what is
  played) and tells you when both change together.
- When electronic parts are named, move the microphone well away and record again. A real sound gets softer, interference in the
  cable of the microphone does not.
- **Not ruled out** lists what else remains possible.
- Every healthy PC makes some noise: fans rush, hum softly and get a little louder under load. NoiseTrace calls that a
  "Normal operating sound", not a noise problem. If exactly that sound bothers you, run the guided test "Fan noise".
- "Nothing notable" can also mean that the noise was absent or too quiet for the microphone. If a recording is too weak or has
  no high frequencies, NoiseTrace says that it cannot rule anything out.

## Phone as microphone

Connect phone and PC to the same Wi-Fi, not a guest network. Under **Devices → Phone as microphone** choose **Switch on phone
connection** and allow network access if Windows asks. Then there are two ways; both use the same QR code.

**With the Android app (recommended)**

1. Copy `NoiseTrace-Android.apk` to the phone and install it. It does not come from a store, so Android asks for your permission.
2. Tap **Scan code** in the app and point the phone at the screen.
3. Compare the four digits on both and confirm on the PC. Later connections need no code.
4. Tap **Start microphone**, then **Listen to this phone** on the PC. The screen may go off, and short interruptions are bridged.

The app accepts only the PC that the code belongs to, so there is no certificate warning. It can also

- record and show the spectrum without a PC, then share a recording or **Send to PC**, which analyses it and deletes the sound
  afterwards, unless you chose to keep copies under **Analyse a file**;
- say where the phone is and start a measurement for the acoustic map (with **Acoustic map** open on the PC).

**Forget** on the same page removes a phone.

**With the browser**

1. Scan the QR code and open it in the phone's browser.
2. The browser warns about the certificate. Check that the address matches the one shown on the PC before you continue.
   The page explains why this happens.
3. Compare the four digits on the phone and confirm on the PC.
4. Tap **Start** on the phone, allow the microphone, and keep the page open with the screen on.

Use this only on networks you trust. **Switch off** closes the network port again.

## Acoustic map

Choose the device type and measure one position after the other, about 10 seconds each. Keep the distance, direction
and load of the PC the same. Then choose whether to compare the overall level or one tone. **Save map** stores the result
under History.

The map shows where the sound is loudest from outside. It cannot identify a part inside the case. Never reach into a
running PC with a microphone or phone.

## Comparing two recordings

Pick two recordings on the **Compare** page to see the difference in level, by frequency, and tone by tone. The
microphone should have been in the same place, or the difference may only come from that.

## Readings that are missing

| Reading | Reason and remedy |
|---|---|
| CPU temperature, motherboard fans | Install the PawnIO driver yourself and start NoiseTrace as administrator |
| Frame rate | Start RTSS (RivaTuner Statistics Server) before NoiseTrace |
| Laptop fan speed | Most laptops do not provide it |
| Disk temperature | Not read on purpose, because the query can wake a sleeping disk |

## Privacy and data

- Everything stays on your PC: in `%LOCALAPPDATA%\NoiseTrace` for the installed version, in the `Data` folder next to the
  program for the portable version.
- Saved sound can contain conversations. Listen to it before you share it.
- Exports can hide user names, the PC model, hardware names and microphone names.

## Keyboard

| Key | Action |
|---|---|
| `F5` | Start or stop listening |
| `F6` | Freeze the charts |
| `F8` | While recording: mark that the noise has started |
| `F9` | Start or finish a recording |
| `Ctrl+1` to `Ctrl+9` | Switch pages |
| `Ctrl+0` | Open the validation |
| `Ctrl+O` | Analyse a sound or video file |
| `Ctrl+,` | Open the settings |
| `F1` | List the shortcuts |
