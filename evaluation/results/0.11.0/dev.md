## Set "dev": 165 cases

### Simulated sound and sensors (65)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 27 of 30 | 90 % | 74–97 % |
| Only the right kind of source named ("a fan") | 1 of 30 | 3 % | 1–17 % |
| Several candidates, the right one among them | 1 of 30 | 3 % | 1–17 % |
| Wrong source named | 0 of 30 | 0 % | 0–11 % |
| Refused, although the source could be named | 1 of 30 | 3 % | 1–17 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 1 of 35 | 3 % | 1–15 % |
| - of these the right part by luck | 1 of 35 | 3 % | 1–15 % |
| - of these the wrong part | 0 of 35 | 0 % | 0–10 % |
| Several candidates that really cannot be told apart | 2 of 35 | 6 % | 2–19 % |
| Several candidates or a kind of source that do not fit | 0 of 35 | 0 % | 0–10 % |
| Only a fitting kind of source named (mains hum, a fan) | 4 of 35 | 11 % | 5–26 % |
| No source named | 28 of 35 | 80 % | 64–90 % |
| Particular part with moderate or strong support anywhere in the report | 3 of 35 | 9 % | 3–22 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 0 of 65 | 0 % | 0–6 % |
| Wrong among all headlines that name something | 0 of 36 | 0 % | 0–10 % |
| Named without evidence or wrong, among all headlines that name one part | 1 of 28 | 4 % | 1–18 % |
| Wrong source with moderate or strong support anywhere in the report | 4 of 65 | 6 % | 2–15 % |
| Wrong weak hint anywhere in the report | 2 of 65 | 3 % | 1–11 % |
| **Refusal**: no source named | 29 of 65 | 45 % | 33–57 % |
| Refusals that are justified | 25 of 29 | 86 % | 69–95 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 32 of 47 | 68 % | 54–80 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 3 of 57 | 5 % | 2–14 % |
| Ordinary PC reported as noisy | 0 of 8 | 0 % | 0–32 % |
| - of these with a source in the headline | 0 of 8 | 0 % | 0–32 % |
| Ordinary PC: only a remark on sounds around it | 0 of 8 | 0 % | 0–32 % |

When a report names or hints at sources at all, it lists 1.4 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 27 (and 1 times only its kind) |
| 3. One particular part is named without evidence | 1 |
| 4. Several reasonable candidates | 3 |
| 5. Right only by luck (part of 3) | 1 |
| 6. No source named at all | 29 (25 justified) |

| Group | Cases | Right part | Right kind only | Right among several | Missed | Justified refusal | Fitting kind | Reasonable candidates | Lucky part | Rightly nothing | Overlooked |
|---|---|---|---|---|---|---|---|---|---|---|---|
| SingleSource | 22 | 17 | 1 | 1 | 1 | 1 |  |  |  |  | 1 |
| Normal | 8 |  |  |  |  |  |  |  |  | 8 |  |
| Environment | 9 |  |  |  |  | 6 | 3 |  |  |  |  |
| MixedSources | 8 | 8 |  |  |  |  |  |  |  |  |  |
| UnknownSound | 4 |  |  |  |  | 4 |  |  |  |  |  |
| PoorQuality | 7 |  |  |  |  | 5 | 1 |  | 1 |  |  |
| SeveralChanges | 7 | 2 |  |  |  | 1 |  | 2 |  |  | 2 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | CaseFan | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | GpuFan | HardDisk | MainsHum | Pump | UnspecifiedFan | (Nothing) | (NothingButLimited) | (OneOfSeveral) | (Scene) | (Undetermined) | (Unusable) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| CaseFan | 2 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| ChargerOrAdapter |  | 2 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| CpuFan |  |  | 2 |  |  |  |  |  |  | 1 |  |  | 1 |  |  |  |
| CpuPowerDelivery |  |  |  | 2 |  |  |  |  |  |  |  |  |  |  |  |  |
| GpuElectronics |  |  |  |  | 11 |  |  |  |  |  |  |  |  |  | 1 |  |
| GpuFan |  |  |  |  |  | 3 |  |  |  |  |  |  |  |  |  |  |
| HardDisk |  |  |  |  |  |  | 4 |  |  |  |  |  |  |  |  |  |
| Pump |  |  |  |  |  |  |  |  | 1 |  |  |  |  |  |  |  |
| (external) |  |  |  |  |  |  |  | 1 |  |  |  |  |  | 7 | 1 |  |
| (nothing) |  |  |  |  |  |  |  |  |  |  | 8 |  |  |  |  |  |
| (undeterminable) |  |  | 1 |  |  |  |  | 3 |  |  | 3 | 2 | 2 | 3 | 3 | 1 |

### Real recordings with invented sensor values (15)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 7 of 7 | 100 % | 65–100 % |
| Only the right kind of source named ("a fan") | 0 of 7 | 0 % | 0–35 % |
| Several candidates, the right one among them | 0 of 7 | 0 % | 0–35 % |
| Wrong source named | 0 of 7 | 0 % | 0–35 % |
| Refused, although the source could be named | 0 of 7 | 0 % | 0–35 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 8 | 0 % | 0–32 % |
| - of these the right part by luck | 0 of 8 | 0 % | 0–32 % |
| - of these the wrong part | 0 of 8 | 0 % | 0–32 % |
| Several candidates that really cannot be told apart | 0 of 8 | 0 % | 0–32 % |
| Several candidates or a kind of source that do not fit | 0 of 8 | 0 % | 0–32 % |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 8 | 0 % | 0–32 % |
| No source named | 8 of 8 | 100 % | 68–100 % |
| Particular part with moderate or strong support anywhere in the report | 0 of 8 | 0 % | 0–32 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 0 of 15 | 0 % | 0–20 % |
| Wrong among all headlines that name something | 0 of 7 | 0 % | 0–35 % |
| Named without evidence or wrong, among all headlines that name one part | 0 of 7 | 0 % | 0–35 % |
| Wrong source with moderate or strong support anywhere in the report | 0 of 15 | 0 % | 0–20 % |
| Wrong weak hint anywhere in the report | 1 of 15 | 7 % | 1–30 % |
| **Refusal**: no source named | 8 of 15 | 53 % | 30–75 % |
| Refusals that are justified | 8 of 8 | 100 % | 68–100 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 7 of 11 | 64 % | 35–85 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 0 of 15 | 0 % | 0–20 % |
| Ordinary PC reported as noisy | 0 | – | – |
| - of these with a source in the headline | 0 | – | – |
| Ordinary PC: only a remark on sounds around it | 0 | – | – |

When a report names or hints at sources at all, it lists 1.3 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 7 (and 0 times only its kind) |
| 3. One particular part is named without evidence | 0 |
| 4. Several reasonable candidates | 0 |
| 5. Right only by luck (part of 3) | 0 |
| 6. No source named at all | 8 (8 justified) |

| Group | Cases | Right part | Justified refusal |
|---|---|---|---|
| SingleSource | 7 | 6 | 1 |
| Environment | 3 |  | 3 |
| MixedSources | 1 | 1 |  |
| UnknownSound | 2 |  | 2 |
| SeveralChanges | 2 |  | 2 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | HardDisk | (Scene) | (Undetermined) |
|---|---|---|---|---|---|---|---|
| ChargerOrAdapter | 2 |  |  |  |  |  |  |
| CpuFan |  | 1 |  |  |  |  |  |
| CpuPowerDelivery |  |  | 1 |  |  |  |  |
| GpuElectronics |  |  |  | 2 |  |  |  |
| HardDisk |  |  |  |  | 1 |  |  |
| (external) |  |  |  |  |  | 1 | 2 |
| (undeterminable) |  |  |  |  |  | 1 | 4 |

### Real recordings without sensor values (85)

These show whether the *sound* is described correctly. They say nothing about hardware diagnosis.

| Measure | Recordings | Rate | 95 % interval |
|---|---|---|---|
| One particular part of a PC named (right would be none) | 0 of 85 | 0 % | 0–4 % |
| At least one right character | 79 of 85 | 93 % | 85–97 % |
| Nothing wrong described | 77 of 85 | 91 % | 83–95 % |
| All characters right, nothing wrong | 62 of 85 | 73 % | 63–81 % |
| No character described at all | 1 of 85 | 1 % | 0–6 % |

| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall | 95 % interval of the recall |
|---|---|---|---|---|---|---|---|
| HighTone | 16 | 14 | 2 | 1 | 93 % | 88 % | 64–97 % |
| LowTone | 37 | 30 | 7 | 1 | 97 % | 81 % | 66–91 % |
| Hum | 13 | 10 | 3 | 1 | 91 % | 77 % | 50–92 % |
| Airflow | 33 | 29 | 4 | 2 | 94 % | 88 % | 73–95 % |
| RegularClicks | 2 | 2 | 0 | 2 | 50 % | 100 % | 34–100 % |
| IrregularClicks | 17 | 16 | 1 | 2 | 89 % | 94 % | 73–99 % |
| Varying | 15 | 12 | 3 | 0 | 100 % | 80 % | 55–93 % |

- Label reliability "high": 66 recordings, at least one right character in 60.
- Label reliability "low": 1 recordings, at least one right character in 1.
- Label reliability "medium": 18 recordings, at least one right character in 18.

