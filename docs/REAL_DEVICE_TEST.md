# Testing on real devices: one click is enough to start

NoiseTrace was developed without a connected microphone and without a real phone; those parts were only tested with simulated devices. The page **Validation** checks them
on your PC. It only reads. It changes no fans, voltages, drivers, volume or other settings and sends nothing.

| Step | Needs | Time | What you do |
|---|---|---|---|
| 1. Quick validation | a PC, preferably with a microphone | about 1 minute | click once |
| 2. Microphone check with test sounds | loudspeakers and a microphone | about 1 minute | take off headphones, agree to the volume of the sample |
| 3. Real noise | a PC that makes a noise | about 5 minutes | start and close a game or another program when asked, then say whether the result is right |
| 4. Phone validation | an Android phone in the same Wi-Fi | about 5 minutes | scan the code, compare four digits |
| 5. Full validation | a PC and a microphone | about 15 minutes | mostly nothing; steps such as unplugging the microphone can be skipped |

**With little time, steps 1 and 3 help most.**

## Before you start

1. Connect a microphone and place it 10 to 20 cm from the case. Headsets filter steady noise; another microphone or a phone is better.
2. Open NoiseTrace and choose **Validation** on the left (or press Ctrl+0).

## 1. Quick validation

Click **Quick validation** and wait about a minute. The microphone is opened briefly and no sound is kept. The result lists problems, likely causes and what to do.

"Not supported", "Not connected" and "Not run" never count as passed. They do not mean that the PC is broken either.

## 2. Microphone check with test sounds

1. **Take off your headphones.** Place the microphone about half a metre in front of the loudspeakers.
2. Choose **Microphone check with test sounds** and click **Start**. A soft sample comes first; you decide whether it should be changed.
3. **Stop at once** ends the sound at any time. NoiseTrace never changes the volume of Windows.

Loudspeakers, microphone and room all affect the result. This checks the whole chain; it is not a professional calibration.

## 3. Real noise

1. Choose **Real noise** and the closest description. The choice is only compared at the end; the analysis does not get it.
2. Follow the steps: the room, the PC at rest, the PC while it makes the noise, rest again. Click **I hear it now** whenever you hear the noise.
3. When the analysis is finished, say whether it is right and **how you know**. A guess is fine, choose "My guess": it is never treated as the right answer.

Is the PC healthy? Choose "Normal sound, nothing bothers me". That is just as useful, because it shows whether NoiseTrace raises false alarms.

## 4. Phone validation

1. Build the [Android client](../android/README.md) from source; this beta does not publish an APK. Connect the phone and PC to the same Wi-Fi.
2. Choose **Phone validation** on the page and scan the code with the app. When Windows asks about network access, allow private networks only.
3. Check that both show the same four digits, then follow the steps on the phone.

![Steps on the phone (emulator, artificial test signal)](images/phone-validation.png)

## 5. Full validation

Choose **Full validation** and click **Start**. It contains the quick validation and a long recording. You can use the PC meanwhile. Steps that need you are explained; click **Skip this step** if one
does not suit you.

## Handing the result to the developers

1. Click **Export** on the result page. The page lists everything the file will contain.
2. By default there are **no** recordings, user names, PC names, network addresses, serial numbers or paths in it. Device names and sound are added only if you switch them on.
3. Click **Save package**. The `.ntverify` file stays on your PC; whether you send it, and to whom, is up to you.

Whoever receives several packages can summarise them with the tool in `NoiseTrace-VerifyTool-win-x64.zip`.

## What the checks cannot see

A person still has to look at these. The complete list is in [HARDWARE_CHECKLIST.md](HARDWARE_CHECKLIST.md).

- Compare power, temperature and fan speed with the software of the graphics card maker
- The window on Windows 10, on several monitors and at different scaling
- Screen readers and high contrast
- Install, upgrade and remove NoiseTrace once by hand, and note what SmartScreen says
