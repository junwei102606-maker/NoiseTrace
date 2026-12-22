## Set "former-test": 231 cases

### Simulated sound and sensors (140)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 51 of 66 | 77 % | 66–86 % |
| Only the right kind of source named ("a fan") | 0 of 66 | 0 % | 0–6 % |
| Several candidates, the right one among them | 0 of 66 | 0 % | 0–6 % |
| Wrong source named | 1 of 66 | 2 % | 0–8 % |
| Refused, although the source could be named | 14 of 66 | 21 % | 13–33 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 8 of 74 | 11 % | 6–20 % |
| - of these the right part by luck | 1 of 74 | 1 % | 0–7 % |
| - of these the wrong part | 7 of 74 | 9 % | 5–18 % |
| Several candidates that really cannot be told apart | 0 of 74 | 0 % | 0–5 % |
| Several candidates or a kind of source that do not fit | 0 of 74 | 0 % | 0–5 % |
| Only a fitting kind of source named (mains hum, a fan) | 2 of 74 | 3 % | 1–9 % |
| No source named | 64 of 74 | 86 % | 77–92 % |
| Particular part with moderate or strong support anywhere in the report | 10 of 74 | 14 % | 8–23 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 8 of 140 | 6 % | 3–11 % |
| Wrong among all headlines that name something | 8 of 62 | 13 % | 7–23 % |
| Named without evidence or wrong, among all headlines that name one part | 9 of 60 | 15 % | 8–26 % |
| Wrong source with moderate or strong support anywhere in the report | 11 of 140 | 8 % | 4–14 % |
| Wrong weak hint anywhere in the report | 15 of 140 | 11 % | 7–17 % |
| **Refusal**: no source named | 78 of 140 | 56 % | 47–64 % |
| Refusals that are justified | 43 of 78 | 55 % | 44–66 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 56 of 99 | 57 % | 47–66 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 20 of 123 | 16 % | 11–24 % |
| Ordinary PC reported as noisy | 5 of 17 | 29 % | 13–53 % |
| - of these with a source in the headline | 0 of 17 | 0 % | 0–18 % |
| Ordinary PC: only a remark on sounds around it | 0 of 17 | 0 % | 0–18 % |

When a report names or hints at sources at all, it lists 1.5 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 51 (and 0 times only its kind) |
| 3. One particular part is named without evidence | 8 |
| 4. Several reasonable candidates | 0 |
| 5. Right only by luck (part of 3) | 1 |
| 6. No source named at all | 78 (43 justified) |

| Group | Cases | Right part | Wrong source | Missed | Justified refusal | Fitting kind | Lucky part | Unsupported wrong | Rightly nothing | Needless report | Overlooked |
|---|---|---|---|---|---|---|---|---|---|---|---|
| SingleSource | 46 | 27 | 1 | 6 | 4 |  |  | 2 |  |  | 6 |
| Normal | 16 |  |  |  |  |  |  |  | 11 | 5 |  |
| Environment | 17 |  |  |  | 9 | 1 |  | 2 |  |  | 5 |
| MixedSources | 21 | 17 |  | 4 |  |  |  |  |  |  |  |
| UnknownSound | 14 |  |  |  | 10 |  |  |  |  |  | 4 |
| PoorQuality | 14 | 4 |  |  | 5 | 1 |  |  |  |  | 4 |
| SeveralChanges | 12 | 3 |  |  | 3 |  | 1 | 3 | 1 |  | 1 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | CaseFan | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | GpuFan | HardDisk | MainsHum | PowerSupplyElectronics | Pump | (IndependentOfLoad) | (Nothing) | (Undetermined) | (Unusable) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| CaseFan | 3 |  |  |  |  | 1 |  |  |  |  |  |  |  |  |
| ChargerOrAdapter |  | 3 |  |  |  |  |  |  |  |  |  |  |  |  |
| CpuFan |  |  | 7 |  |  | 2 |  |  |  |  |  |  | 3 |  |
| CpuPowerDelivery |  |  |  | 2 |  |  |  |  |  |  |  | 1 |  |  |
| GpuElectronics |  |  |  | 1 | 19 |  |  |  |  |  |  | 3 | 2 |  |
| GpuFan |  |  |  |  | 2 | 3 |  |  |  |  |  |  | 2 |  |
| HardDisk |  |  |  |  |  |  | 6 |  |  |  |  |  | 1 |  |
| MechanicalContactOrResonance | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |
| PowerSupplyElectronics |  |  |  | 1 |  |  |  |  |  |  |  |  |  |  |
| PowerSupplyFan |  |  |  |  |  |  |  |  |  |  |  |  | 1 |  |
| Pump |  |  |  |  |  |  |  |  |  | 1 |  |  | 1 |  |
| (external) |  |  |  |  |  |  |  | 1 | 1 |  |  | 9 | 13 |  |
| (nothing) |  |  |  |  |  |  |  |  |  |  | 1 | 12 | 4 |  |
| (undeterminable) |  |  |  | 1 | 4 |  |  | 1 | 2 |  | 3 | 7 | 14 | 1 |

### Real recordings with invented sensor values (37)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 9 of 16 | 56 % | 33–77 % |
| Only the right kind of source named ("a fan") | 1 of 16 | 6 % | 1–28 % |
| Several candidates, the right one among them | 0 of 16 | 0 % | 0–19 % |
| Wrong source named | 1 of 16 | 6 % | 1–28 % |
| Refused, although the source could be named | 5 of 16 | 31 % | 14–56 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 2 of 21 | 10 % | 3–29 % |
| - of these the right part by luck | 1 of 21 | 5 % | 1–23 % |
| - of these the wrong part | 1 of 21 | 5 % | 1–23 % |
| Several candidates that really cannot be told apart | 0 of 21 | 0 % | 0–15 % |
| Several candidates or a kind of source that do not fit | 0 of 21 | 0 % | 0–15 % |
| Only a fitting kind of source named (mains hum, a fan) | 1 of 21 | 5 % | 1–23 % |
| No source named | 18 of 21 | 86 % | 65–95 % |
| Particular part with moderate or strong support anywhere in the report | 2 of 21 | 10 % | 3–29 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 2 of 37 | 5 % | 1–18 % |
| Wrong among all headlines that name something | 2 of 14 | 14 % | 4–40 % |
| Named without evidence or wrong, among all headlines that name one part | 3 of 12 | 25 % | 9–53 % |
| Wrong source with moderate or strong support anywhere in the report | 4 of 37 | 11 % | 4–25 % |
| Wrong weak hint anywhere in the report | 7 of 37 | 19 % | 9–34 % |
| **Refusal**: no source named | 23 of 37 | 62 % | 46–76 % |
| Refusals that are justified | 12 of 23 | 52 % | 33–71 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 12 of 29 | 41 % | 26–59 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 8 of 36 | 22 % | 12–38 % |
| Ordinary PC reported as noisy | 0 of 1 | 0 % | 0–79 % |
| - of these with a source in the headline | 0 of 1 | 0 % | 0–79 % |
| Ordinary PC: only a remark on sounds around it | 0 of 1 | 0 % | 0–79 % |

When a report names or hints at sources at all, it lists 1.7 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 9 (and 1 times only its kind) |
| 3. One particular part is named without evidence | 2 |
| 4. Several reasonable candidates | 0 |
| 5. Right only by luck (part of 3) | 1 |
| 6. No source named at all | 23 (12 justified) |

| Group | Cases | Right part | Right kind only | Wrong source | Missed | Justified refusal | Fitting kind | Lucky part | Unsupported wrong | Rightly nothing | Overlooked |
|---|---|---|---|---|---|---|---|---|---|---|---|
| SingleSource | 12 | 5 | 1 | 1 | 3 |  |  |  |  |  | 2 |
| Normal | 1 |  |  |  |  |  |  |  |  | 1 |  |
| Environment | 5 |  |  |  |  | 4 |  |  |  |  | 1 |
| MixedSources | 3 | 3 |  |  |  |  |  |  |  |  |  |
| UnknownSound | 3 |  |  |  |  | 2 | 1 |  |  |  |  |
| PoorQuality | 1 |  |  |  |  |  |  |  |  |  | 1 |
| SeveralChanges | 12 | 1 |  |  |  | 5 |  | 1 | 1 |  | 4 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | ChargerOrAdapter | GpuElectronics | GpuFan | HardDisk | MainsHum | PowerSupplyElectronics | UnspecifiedFan | (IndependentOfLoad) | (Nothing) | (Undetermined) |
|---|---|---|---|---|---|---|---|---|---|---|
| ChargerOrAdapter | 2 |  |  |  |  | 1 |  |  |  |  |
| CpuFan |  |  |  |  |  |  |  |  |  | 1 |
| GpuElectronics |  | 2 |  |  |  |  |  |  | 2 |  |
| GpuFan |  | 1 | 1 |  |  |  | 1 |  |  |  |
| HardDisk |  |  |  | 3 |  |  |  |  |  | 1 |
| PowerSupplyElectronics |  |  |  |  |  |  |  |  |  | 1 |
| (external) |  |  |  |  | 1 |  |  |  | 1 | 5 |
| (nothing) |  |  |  |  |  |  |  |  | 1 |  |
| (undeterminable) |  | 1 |  |  |  | 1 |  | 1 | 5 | 5 |

### Real recordings without sensor values (54)

These show whether the *sound* is described correctly. They say nothing about hardware diagnosis.

| Measure | Recordings | Rate | 95 % interval |
|---|---|---|---|
| One particular part of a PC named (right would be none) | 2 of 54 | 4 % | 1–13 % |
| At least one right character | 0 of 54 | 0 % | 0–7 % |
| Nothing wrong described | 54 of 54 | 100 % | 93–100 % |
| All characters right, nothing wrong | 0 of 54 | 0 % | 0–7 % |
| No character described at all | 54 of 54 | 100 % | 93–100 % |

| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall | 95 % interval of the recall |
|---|---|---|---|---|---|---|---|
| HighTone | 10 | 0 | 10 | 0 | – | 0 % | 0–28 % |
| LowTone | 23 | 0 | 23 | 0 | – | 0 % | 0–14 % |
| Hum | 7 | 0 | 7 | 0 | – | 0 % | 0–35 % |
| Airflow | 22 | 0 | 22 | 0 | – | 0 % | 0–15 % |
| RegularClicks | 6 | 0 | 6 | 0 | – | 0 % | 0–39 % |
| IrregularClicks | 9 | 0 | 9 | 0 | – | 0 % | 0–30 % |
| Varying | 9 | 0 | 9 | 0 | – | 0 % | 0–30 % |

- Label reliability "high": 44 recordings, at least one right character in 0.
- Label reliability "medium": 10 recordings, at least one right character in 0.

