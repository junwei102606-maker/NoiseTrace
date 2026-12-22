## Set "former-test": 231 cases

### Simulated sound and sensors (140)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 58 of 66 | 88 % | 78–94 % |
| Only the right kind of source named ("a fan") | 2 of 66 | 3 % | 1–10 % |
| Several candidates, the right one among them | 1 of 66 | 2 % | 0–8 % |
| Wrong source named | 0 of 66 | 0 % | 0–6 % |
| Refused, although the source could be named | 5 of 66 | 8 % | 3–17 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 1 of 74 | 1 % | 0–7 % |
| - of these the right part by luck | 1 of 74 | 1 % | 0–7 % |
| - of these the wrong part | 0 of 74 | 0 % | 0–5 % |
| Several candidates that really cannot be told apart | 4 of 74 | 5 % | 2–13 % |
| Several candidates or a kind of source that do not fit | 0 of 74 | 0 % | 0–5 % |
| Only a fitting kind of source named (mains hum, a fan) | 3 of 74 | 4 % | 1–11 % |
| No source named | 66 of 74 | 89 % | 80–94 % |
| Particular part with moderate or strong support anywhere in the report | 6 of 74 | 8 % | 4–17 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 0 of 140 | 0 % | 0–3 % |
| Wrong among all headlines that name something | 0 of 69 | 0 % | 0–5 % |
| Named without evidence or wrong, among all headlines that name one part | 1 of 59 | 2 % | 0–9 % |
| Wrong source with moderate or strong support anywhere in the report | 4 of 140 | 3 % | 1–7 % |
| Wrong weak hint anywhere in the report | 11 of 140 | 8 % | 4–14 % |
| **Refusal**: no source named | 71 of 140 | 51 % | 43–59 % |
| Refusals that are justified | 60 of 71 | 85 % | 74–91 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 66 of 99 | 67 % | 57–75 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 6 of 123 | 5 % | 2–10 % |
| Ordinary PC reported as noisy | 0 of 17 | 0 % | 0–18 % |
| - of these with a source in the headline | 0 of 17 | 0 % | 0–18 % |
| Ordinary PC: only a remark on sounds around it | 0 of 17 | 0 % | 0–18 % |

When a report names or hints at sources at all, it lists 1.5 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 58 (and 2 times only its kind) |
| 3. One particular part is named without evidence | 1 |
| 4. Several reasonable candidates | 5 |
| 5. Right only by luck (part of 3) | 1 |
| 6. No source named at all | 71 (60 justified) |

| Group | Cases | Right part | Right kind only | Right among several | Missed | Justified refusal | Fitting kind | Reasonable candidates | Lucky part | Rightly nothing | Overlooked |
|---|---|---|---|---|---|---|---|---|---|---|---|
| SingleSource | 46 | 32 | 2 |  | 4 | 6 |  | 1 |  |  | 1 |
| Normal | 16 |  |  |  |  |  |  |  |  | 16 |  |
| Environment | 17 |  |  |  |  | 15 | 2 |  |  |  |  |
| MixedSources | 21 | 19 |  | 1 | 1 |  |  |  |  |  |  |
| UnknownSound | 14 |  |  |  |  | 13 |  |  |  |  | 1 |
| PoorQuality | 14 | 4 |  |  |  | 6 | 1 |  | 1 |  | 2 |
| SeveralChanges | 12 | 3 |  |  |  | 3 |  | 3 |  | 1 | 2 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | CaseFan | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | GpuFan | HardDisk | MainsHum | PowerSupplyElectronics | Pump | UnspecifiedFan | (Nothing) | (NothingButLimited) | (OneOfSeveral) | (Scene) | (Undetermined) | (Unusable) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| CaseFan | 3 |  |  |  |  |  |  |  |  |  |  |  |  | 1 |  |  |  |
| ChargerOrAdapter |  | 3 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| CpuFan |  | 1 | 7 |  |  | 2 |  |  |  |  | 1 |  |  |  |  | 1 |  |
| CpuPowerDelivery |  |  |  | 2 |  |  |  |  |  |  |  |  |  |  |  | 1 |  |
| GpuElectronics |  |  |  | 1 | 22 |  |  |  |  |  |  |  |  |  |  | 2 |  |
| GpuFan |  |  |  |  | 2 | 4 |  |  |  |  |  |  |  |  |  | 1 |  |
| HardDisk |  |  |  |  |  |  | 7 |  |  |  |  |  |  |  |  |  |  |
| MechanicalContactOrResonance | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| PowerSupplyElectronics |  |  |  |  |  |  |  |  | 1 |  |  |  |  |  |  |  |  |
| PowerSupplyFan |  |  |  |  |  |  |  |  |  |  | 1 |  |  |  |  |  |  |
| Pump |  |  |  |  | 1 |  |  |  |  | 1 |  |  |  |  |  |  |  |
| (external) |  |  |  |  |  |  |  | 2 |  |  |  | 1 |  |  | 9 | 12 |  |
| (nothing) |  |  |  |  |  |  |  |  |  |  |  | 17 |  |  |  |  |  |
| (undeterminable) |  |  | 1 |  |  |  |  | 1 |  |  |  | 5 | 1 | 4 | 5 | 15 | 1 |

### Real recordings with invented sensor values (37)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 14 of 16 | 88 % | 64–97 % |
| Only the right kind of source named ("a fan") | 1 of 16 | 6 % | 1–28 % |
| Several candidates, the right one among them | 1 of 16 | 6 % | 1–28 % |
| Wrong source named | 0 of 16 | 0 % | 0–19 % |
| Refused, although the source could be named | 0 of 16 | 0 % | 0–19 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 21 | 0 % | 0–15 % |
| - of these the right part by luck | 0 of 21 | 0 % | 0–15 % |
| - of these the wrong part | 0 of 21 | 0 % | 0–15 % |
| Several candidates that really cannot be told apart | 1 of 21 | 5 % | 1–23 % |
| Several candidates or a kind of source that do not fit | 0 of 21 | 0 % | 0–15 % |
| Only a fitting kind of source named (mains hum, a fan) | 1 of 21 | 5 % | 1–23 % |
| No source named | 19 of 21 | 90 % | 71–97 % |
| Particular part with moderate or strong support anywhere in the report | 1 of 21 | 5 % | 1–23 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 0 of 37 | 0 % | 0–9 % |
| Wrong among all headlines that name something | 0 of 18 | 0 % | 0–18 % |
| Named without evidence or wrong, among all headlines that name one part | 0 of 14 | 0 % | 0–22 % |
| Wrong source with moderate or strong support anywhere in the report | 1 of 37 | 3 % | 0–14 % |
| Wrong weak hint anywhere in the report | 5 of 37 | 14 % | 6–28 % |
| **Refusal**: no source named | 19 of 37 | 51 % | 36–67 % |
| Refusals that are justified | 14 of 19 | 74 % | 51–88 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 16 of 29 | 55 % | 38–72 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 5 of 36 | 14 % | 6–29 % |
| Ordinary PC reported as noisy | 0 of 1 | 0 % | 0–79 % |
| - of these with a source in the headline | 0 of 1 | 0 % | 0–79 % |
| Ordinary PC: only a remark on sounds around it | 0 of 1 | 0 % | 0–79 % |

When a report names or hints at sources at all, it lists 1.6 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 14 (and 1 times only its kind) |
| 3. One particular part is named without evidence | 0 |
| 4. Several reasonable candidates | 2 |
| 5. Right only by luck (part of 3) | 0 |
| 6. No source named at all | 19 (14 justified) |

| Group | Cases | Right part | Right kind only | Right among several | Justified refusal | Fitting kind | Reasonable candidates | Rightly nothing | Overlooked |
|---|---|---|---|---|---|---|---|---|---|
| SingleSource | 12 | 10 | 1 | 1 |  |  |  |  |  |
| Normal | 1 |  |  |  |  |  |  | 1 |  |
| Environment | 5 |  |  |  | 5 |  |  |  |  |
| MixedSources | 3 | 3 |  |  |  |  |  |  |  |
| UnknownSound | 3 |  |  |  | 2 | 1 |  |  |  |
| PoorQuality | 1 |  |  |  | 1 |  |  |  |  |
| SeveralChanges | 12 | 1 |  |  | 5 |  | 1 |  | 5 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | ChargerOrAdapter | GpuElectronics | GpuFan | HardDisk | MainsHum | PowerSupplyElectronics | UnspecifiedFan | (Nothing) | (NothingButLimited) | (OneOfSeveral) | (Scene) | (Undetermined) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| ChargerOrAdapter | 3 |  |  |  |  |  |  |  |  |  |  |  |
| CpuFan |  |  |  |  |  |  | 1 |  |  |  |  |  |
| GpuElectronics |  | 3 |  |  |  |  |  |  |  | 1 |  |  |
| GpuFan |  | 1 | 2 |  |  |  |  |  |  |  |  |  |
| HardDisk |  |  |  | 4 |  |  |  |  |  |  |  |  |
| PowerSupplyElectronics |  |  |  |  |  | 1 |  |  |  |  |  |  |
| (external) |  |  |  |  | 1 |  |  |  |  |  | 2 | 4 |
| (nothing) |  |  |  |  |  |  |  | 1 |  |  |  |  |
| (undeterminable) |  |  |  |  |  |  |  | 5 | 2 | 1 | 1 | 4 |

### Real recordings without sensor values (54)

These show whether the *sound* is described correctly. They say nothing about hardware diagnosis.

| Measure | Recordings | Rate | 95 % interval |
|---|---|---|---|
| One particular part of a PC named (right would be none) | 0 of 54 | 0 % | 0–7 % |
| At least one right character | 52 of 54 | 96 % | 87–99 % |
| Nothing wrong described | 48 of 54 | 89 % | 78–95 % |
| All characters right, nothing wrong | 35 of 54 | 65 % | 51–76 % |
| No character described at all | 0 of 54 | 0 % | 0–7 % |

| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall | 95 % interval of the recall |
|---|---|---|---|---|---|---|---|
| HighTone | 10 | 9 | 1 | 1 | 90 % | 90 % | 60–98 % |
| LowTone | 23 | 18 | 5 | 0 | 100 % | 78 % | 58–90 % |
| Hum | 7 | 5 | 2 | 0 | 100 % | 71 % | 36–92 % |
| Airflow | 22 | 19 | 3 | 1 | 95 % | 86 % | 67–95 % |
| RegularClicks | 6 | 5 | 1 | 1 | 83 % | 83 % | 44–97 % |
| IrregularClicks | 9 | 7 | 2 | 1 | 88 % | 78 % | 45–94 % |
| Varying | 9 | 9 | 0 | 2 | 82 % | 100 % | 70–100 % |

- Label reliability "high": 44 recordings, at least one right character in 44.
- Label reliability "medium": 10 recordings, at least one right character in 8.

