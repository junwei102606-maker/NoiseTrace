## Set "former-test": 231 cases

### Simulated sound and sensors (140)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 52 of 66 | 79 % | 67–87 % |
| Only the right kind of source named ("a fan") | 1 of 66 | 2 % | 0–8 % |
| Several candidates, the right one among them | 0 of 66 | 0 % | 0–6 % |
| Wrong source named | 1 of 66 | 2 % | 0–8 % |
| Refused, although the source could be named | 12 of 66 | 18 % | 11–29 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 1 of 74 | 1 % | 0–7 % |
| - of these the right part by luck | 0 of 74 | 0 % | 0–5 % |
| - of these the wrong part | 1 of 74 | 1 % | 0–7 % |
| Several candidates that really cannot be told apart | 2 of 74 | 3 % | 1–9 % |
| Several candidates or a kind of source that do not fit | 1 of 74 | 1 % | 0–7 % |
| Only a fitting kind of source named (mains hum, a fan) | 3 of 74 | 4 % | 1–11 % |
| No source named | 67 of 74 | 91 % | 82–95 % |
| Particular part with moderate or strong support anywhere in the report | 6 of 74 | 8 % | 4–17 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 3 of 140 | 2 % | 1–6 % |
| Wrong among all headlines that name something | 3 of 61 | 5 % | 2–13 % |
| Named without evidence or wrong, among all headlines that name one part | 2 of 54 | 4 % | 1–13 % |
| Wrong source with moderate or strong support anywhere in the report | 7 of 140 | 5 % | 2–10 % |
| Wrong weak hint anywhere in the report | 17 of 140 | 12 % | 8–19 % |
| **Refusal**: no source named | 79 of 140 | 56 % | 48–64 % |
| Refusals that are justified | 57 of 79 | 72 % | 61–81 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 57 of 99 | 58 % | 48–67 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 9 of 123 | 7 % | 4–13 % |
| Ordinary PC reported as noisy | 5 of 17 | 29 % | 13–53 % |
| - of these with a source in the headline | 0 of 17 | 0 % | 0–18 % |
| Ordinary PC: only a remark on sounds around it | 0 of 17 | 0 % | 0–18 % |

When a report names or hints at sources at all, it lists 1.5 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 52 (and 1 times only its kind) |
| 3. One particular part is named without evidence | 1 |
| 4. Several reasonable candidates | 2 |
| 5. Right only by luck (part of 3) | 0 |
| 6. No source named at all | 79 (57 justified) |

| Group | Cases | Right part | Right kind only | Wrong source | Missed | Justified refusal | Fitting kind | Reasonable candidates | Unsupported wrong | Rightly nothing | Needless report | Overlooked |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| SingleSource | 46 | 27 | 1 | 1 | 5 | 6 |  |  | 1 |  |  | 5 |
| Normal | 16 |  |  |  |  |  |  |  |  | 11 | 5 |  |
| Environment | 17 |  |  |  |  | 15 | 2 |  |  |  |  |  |
| MixedSources | 21 | 18 |  |  | 3 |  |  |  |  |  |  |  |
| UnknownSound | 14 |  |  |  |  | 13 |  |  |  |  |  | 1 |
| PoorQuality | 14 | 4 |  |  |  | 6 | 1 |  |  |  |  | 3 |
| SeveralChanges | 12 | 3 |  |  |  | 5 |  | 2 | 1 | 1 |  |  |

Confusion matrix: rows are the truth, columns the answer.

| Truth | CaseFan | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | GpuFan | HardDisk | MainsHum | Pump | UnspecifiedFan | (IndependentOfLoad) | (Nothing) | (NothingButLimited) | (OneOfSeveral) | (Surroundings) | (Undetermined) | (Unusable) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| CaseFan | 3 |  |  |  |  | 1 |  |  |  |  |  |  |  |  |  |  |  |
| ChargerOrAdapter |  | 3 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| CpuFan |  |  | 7 |  |  | 2 |  |  |  |  |  |  |  |  |  | 3 |  |
| CpuPowerDelivery |  |  |  | 1 |  |  |  |  |  |  |  |  |  |  | 1 | 1 |  |
| GpuElectronics |  |  |  | 1 | 19 |  |  |  |  |  |  |  |  |  | 3 | 2 |  |
| GpuFan |  |  |  |  | 2 | 4 |  |  |  |  |  |  |  |  |  | 1 |  |
| HardDisk |  |  |  |  |  |  | 7 |  |  |  |  |  |  |  |  |  |  |
| MechanicalContactOrResonance | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| PowerSupplyElectronics |  |  |  | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |
| PowerSupplyFan |  |  |  |  |  |  |  |  |  | 1 |  |  |  |  |  |  |  |
| Pump |  |  |  |  |  |  |  |  | 1 |  |  |  |  |  |  | 1 |  |
| (external) |  |  |  |  |  |  |  | 2 |  |  |  | 1 |  |  | 7 | 14 |  |
| (nothing) |  |  |  |  |  |  |  |  |  |  | 1 | 12 |  |  |  | 4 |  |
| (undeterminable) |  |  |  |  | 1 |  |  | 1 |  |  | 1 | 3 | 1 | 3 | 2 | 20 | 1 |

### Real recordings with invented sensor values (37)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 7 of 16 | 44 % | 23–67 % |
| Only the right kind of source named ("a fan") | 1 of 16 | 6 % | 1–28 % |
| Several candidates, the right one among them | 0 of 16 | 0 % | 0–19 % |
| Wrong source named | 0 of 16 | 0 % | 0–19 % |
| Refused, although the source could be named | 8 of 16 | 50 % | 28–72 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 21 | 0 % | 0–15 % |
| - of these the right part by luck | 0 of 21 | 0 % | 0–15 % |
| - of these the wrong part | 0 of 21 | 0 % | 0–15 % |
| Several candidates that really cannot be told apart | 1 of 21 | 5 % | 1–23 % |
| Several candidates or a kind of source that do not fit | 0 of 21 | 0 % | 0–15 % |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 21 | 0 % | 0–15 % |
| No source named | 20 of 21 | 95 % | 77–99 % |
| Particular part with moderate or strong support anywhere in the report | 1 of 21 | 5 % | 1–23 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 0 of 37 | 0 % | 0–9 % |
| Wrong among all headlines that name something | 0 of 9 | 0 % | 0–30 % |
| Named without evidence or wrong, among all headlines that name one part | 0 of 7 | 0 % | 0–35 % |
| Wrong source with moderate or strong support anywhere in the report | 0 of 37 | 0 % | 0–9 % |
| Wrong weak hint anywhere in the report | 5 of 37 | 14 % | 6–28 % |
| **Refusal**: no source named | 28 of 37 | 76 % | 60–87 % |
| Refusals that are justified | 16 of 28 | 57 % | 39–73 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 12 of 29 | 41 % | 26–59 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 5 of 36 | 14 % | 6–29 % |
| Ordinary PC reported as noisy | 0 of 1 | 0 % | 0–79 % |
| - of these with a source in the headline | 0 of 1 | 0 % | 0–79 % |
| Ordinary PC: only a remark on sounds around it | 0 of 1 | 0 % | 0–79 % |

When a report names or hints at sources at all, it lists 1.6 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 7 (and 1 times only its kind) |
| 3. One particular part is named without evidence | 0 |
| 4. Several reasonable candidates | 1 |
| 5. Right only by luck (part of 3) | 0 |
| 6. No source named at all | 28 (16 justified) |

| Group | Cases | Right part | Right kind only | Missed | Justified refusal | Reasonable candidates | Rightly nothing | Overlooked |
|---|---|---|---|---|---|---|---|---|
| SingleSource | 12 | 4 | 1 | 6 |  |  |  | 1 |
| Normal | 1 |  |  |  |  |  | 1 |  |
| Environment | 5 |  |  |  | 5 |  |  |  |
| MixedSources | 3 | 2 |  | 1 |  |  |  |  |
| UnknownSound | 3 |  |  |  | 3 |  |  |  |
| PoorQuality | 1 |  |  |  | 1 |  |  |  |
| SeveralChanges | 12 | 1 |  |  | 6 | 1 |  | 4 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | ChargerOrAdapter | GpuElectronics | GpuFan | UnspecifiedFan | (IndependentOfLoad) | (Nothing) | (NothingButLimited) | (OneOfSeveral) | (Surroundings) | (Undetermined) |
|---|---|---|---|---|---|---|---|---|---|---|
| ChargerOrAdapter | 2 |  |  |  |  |  |  |  |  | 1 |
| CpuFan |  |  |  |  |  |  |  |  |  | 1 |
| GpuElectronics |  | 2 |  | 1 |  |  |  |  | 1 |  |
| GpuFan |  | 1 | 2 |  |  |  |  |  |  |  |
| HardDisk |  |  |  |  |  |  |  |  |  | 4 |
| PowerSupplyElectronics |  |  |  |  |  |  |  |  |  | 1 |
| (external) |  |  |  |  |  |  |  |  | 1 | 6 |
| (nothing) |  |  |  |  |  | 1 |  |  |  |  |
| (undeterminable) |  |  |  |  | 2 | 4 | 1 | 1 |  | 5 |

### Real recordings without sensor values (54)

These show whether the *sound* is described correctly. They say nothing about hardware diagnosis.

| Measure | Recordings | Rate | 95 % interval |
|---|---|---|---|
| One particular part of a PC named (right would be none) | 0 of 54 | 0 % | 0–7 % |
| At least one right character | 49 of 54 | 91 % | 80–96 % |
| Nothing wrong described | 48 of 54 | 89 % | 78–95 % |
| All characters right, nothing wrong | 28 of 54 | 52 % | 39–65 % |
| No character described at all | 0 of 54 | 0 % | 0–7 % |

| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall | 95 % interval of the recall |
|---|---|---|---|---|---|---|---|
| HighTone | 10 | 9 | 1 | 1 | 90 % | 90 % | 60–98 % |
| LowTone | 23 | 15 | 8 | 0 | 100 % | 65 % | 45–81 % |
| Hum | 7 | 3 | 4 | 0 | 100 % | 43 % | 16–75 % |
| Airflow | 22 | 18 | 4 | 1 | 95 % | 82 % | 61–93 % |
| RegularClicks | 6 | 5 | 1 | 1 | 83 % | 83 % | 44–97 % |
| IrregularClicks | 9 | 5 | 4 | 1 | 83 % | 56 % | 27–81 % |
| Varying | 9 | 7 | 2 | 2 | 78 % | 78 % | 45–94 % |

- Label reliability "high": 44 recordings, at least one right character in 42.
- Label reliability "medium": 10 recordings, at least one right character in 7.

