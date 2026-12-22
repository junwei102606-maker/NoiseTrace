# Hardware verification checklist

Nothing on this list has been done yet. Most of the sections on microphone, sensors and phone are now covered by **Validation** in the app: start with
[REAL_DEVICE_TEST.md](REAL_DEVICE_TEST.md), which needs one click for the first step, and attach the exported package to your report. This page lists everything, also what no program can
judge by itself.

## Microphone

Run the probe tool first (from the repository, no sound is saved):

```powershell
.\.tools\dotnet\dotnet.exe run --project tools\NoiseTrace.MicProbe -- capture --seconds 5
```

- [ ] State `Running`, 0 glitches, jitter below 1 ms
- [ ] USB microphone, analogue microphone, laptop array, webcam, Bluetooth headset
- [ ] Live monitor shows a whistle at the right frequency (compare with a tone generator app)
- [ ] Unplug during listening: message appears; plug back in: continues by itself
- [ ] Change the Windows default microphone while listening to "System default"
- [ ] Windows privacy switch for microphones off: clear message and working button
- [ ] Sleep and wake while recording: gap is marked, recording stays usable
- [ ] "Audio may be processed" appears for a microphone with enhancements switched on

## Sensors

- [ ] Compare GPU power, temperature and fan speed with the vendor's tool (NVIDIA, AMD, Intel)
- [ ] PC with a hard disk and a solid-state drive: the analysis never names the solid-state drive
- [ ] Laptop: unplug and plug the charger; events appear on the timeline within a second
- [ ] With PawnIO installed and administrator rights: CPU temperature and motherboard fans appear
- [ ] With RTSS running before NoiseTrace: frame rate appears during a game

## Phone with the Android app

The app has only run on emulators (Android 17 and 8.0) with an artificial signal. Every point here needs a real phone.

- [ ] Install the APK on phones of different makers, including one with Android 8 to 10
- [ ] Scan the code from the monitor: dark theme, high scaling, glare
- [ ] First connection with the question of the Windows firewall: allow it; then decline it and read the help in the app
- [ ] Android 17: refuse "nearby devices", then allow it in the settings
- [ ] Info page: which microphone path and which processing the phone reports; a steady tone stays steady for a minute
- [ ] Send for 30 minutes with the screen off, also with battery saver: gaps, drift, battery, heat
- [ ] Leave and re-enter the Wi-Fi range for less than 10 seconds and for more than a minute
- [ ] Incoming call, another recorder, microphone switch: a gap appears, not silence
- [ ] Headset, Bluetooth, USB microphone: which one is used
- [ ] Restart PC and phone, connect without a new code; forget the phone on the PC
- [ ] Measure several positions of the acoustic map from the phone
- [ ] Record for an hour, send it to the PC, share it, save it to a folder
- [ ] TalkBack, largest font, landscape, tablet

## Phone in the browser

- [ ] First start: Windows asks about network access; allow it
- [ ] Scan the code in Chrome, Firefox and Samsung Internet; warning page can be passed
- [ ] Wrong phone rejected; right phone confirmed by its four digits
- [ ] Walk around for ten minutes: no interruptions on good Wi-Fi; recovery after leaving the range
- [ ] Lock the screen, take a call, switch apps: the PC shows what happened

## Files

- [ ] Drag a recording and a video from a real phone into the window with the mouse
- [ ] MOV from an iPhone, AMR or 3GP from an old phone, a voice message from a chat app
- [ ] Windows edition N without the media pack: clear message

## Diagnosis

- [ ] Graphics card test on a PC with audible coil whine
- [ ] Charger test on a laptop with a buzzing charger
- [ ] Fan test while the fans speed up; compare the reported blade count with the real fan
- [ ] Hard disk that chatters while files are copied: it is named, also when the solid-state drive is disk 0
- [ ] Any test in a quiet PC, and one with fans that speed up normally: reports nothing notable
- [ ] Acoustic map: loudest position matches what you hear

## Other

- [ ] 100 %, 125 %, 150 %, 175 % and 200 % scaling; two monitors with different scaling
- [ ] A screen reader (Narrator or NVDA) and the high-contrast mode of Windows
- [ ] Windows 10
- [ ] Two hours next to a game: frame rate with and without NoiseTrace, memory stays stable
- [ ] Install, upgrade over an older version, uninstall with and without keeping data
