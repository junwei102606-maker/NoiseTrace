## Set "dev": 165 cases

### Simulated sound and sensors (65)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 23 of 30 | 77 % | 59–88 % |
| Only the right kind of source named ("a fan") | 0 of 30 | 0 % | 0–11 % |
| Several candidates, the right one among them | 0 of 30 | 0 % | 0–11 % |
| Wrong source named | 1 of 30 | 3 % | 1–17 % |
| Refused, although the source could be named | 6 of 30 | 20 % | 10–37 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 3 of 35 | 9 % | 3–22 % |
| - of these the right part by luck | 2 of 35 | 6 % | 2–19 % |
| - of these the wrong part | 1 of 35 | 3 % | 1–15 % |
| Several candidates that really cannot be told apart | 0 of 35 | 0 % | 0–10 % |
| Several candidates or a kind of source that do not fit | 0 of 35 | 0 % | 0–10 % |
| Only a fitting kind of source named (mains hum, a fan) | 4 of 35 | 11 % | 5–26 % |
| No source named | 28 of 35 | 80 % | 64–90 % |
| Particular part with moderate or strong support anywhere in the report | 4 of 35 | 11 % | 5–26 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 2 of 65 | 3 % | 1–11 % |
| Wrong among all headlines that name something | 2 of 31 | 6 % | 2–21 % |
| Named without evidence or wrong, among all headlines that name one part | 4 of 27 | 15 % | 6–32 % |
| Wrong source with moderate or strong support anywhere in the report | 7 of 65 | 11 % | 5–21 % |
| Wrong weak hint anywhere in the report | 7 of 65 | 11 % | 5–21 % |
| **Refusal**: no source named | 34 of 65 | 52 % | 40–64 % |
| Refusals that are justified | 20 of 34 | 59 % | 42–74 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 32 of 47 | 68 % | 54–80 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 8 of 57 | 14 % | 7–25 % |
| Ordinary PC reported as noisy | 0 of 8 | 0 % | 0–32 % |
| - of these with a source in the headline | 0 of 8 | 0 % | 0–32 % |
| Ordinary PC: only a remark on sounds around it | 0 of 8 | 0 % | 0–32 % |

When a report names or hints at sources at all, it lists 1.6 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 23 (and 0 times only its kind) |
| 3. One particular part is named without evidence | 3 |
| 4. Several reasonable candidates | 0 |
| 5. Right only by luck (part of 3) | 2 |
| 6. No source named at all | 34 (20 justified) |

| Group | Cases | Right part | Wrong source | Missed | Justified refusal | Fitting kind | Lucky part | Unsupported wrong | Rightly nothing | Overlooked |
|---|---|---|---|---|---|---|---|---|---|---|
| SingleSource | 22 | 14 | 1 | 5 | 2 |  |  |  |  |  |
| Normal | 8 |  |  |  |  |  |  |  | 8 |  |
| Environment | 9 |  |  |  | 3 | 3 |  |  |  | 3 |
| MixedSources | 8 | 7 |  | 1 |  |  |  |  |  |  |
| UnknownSound | 4 |  |  |  | 2 |  |  |  |  | 2 |
| PoorQuality | 7 |  |  |  | 3 | 1 | 1 |  |  | 2 |
| SeveralChanges | 7 | 2 |  |  | 2 |  | 1 | 1 |  | 1 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | CaseFan | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | GpuFan | HardDisk | MainsHum | Pump | (IndependentOfLoad) | (Nothing) | (Undetermined) | (Unusable) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| CaseFan | 2 |  |  |  |  |  |  |  |  |  |  |  |  |
| ChargerOrAdapter |  | 2 |  |  |  |  |  |  |  |  |  |  |  |
| CpuFan |  |  | 3 |  |  |  |  |  |  |  |  | 1 |  |
| CpuPowerDelivery |  |  |  | 2 |  |  |  |  |  |  |  |  |  |
| GpuElectronics |  |  |  | 1 | 10 |  |  |  |  |  |  | 1 |  |
| GpuFan |  |  |  |  |  | 1 |  |  |  |  |  | 2 |  |
| HardDisk |  |  | 1 |  |  |  | 1 |  |  | 1 |  | 1 |  |
| Pump |  |  |  |  |  |  |  |  | 1 |  |  |  |  |
| (external) |  |  |  |  |  |  |  | 1 |  |  | 5 | 3 |  |
| (nothing) |  |  |  |  |  |  |  |  |  |  | 8 |  |  |
| (undeterminable) |  |  | 1 |  | 2 |  |  | 3 |  | 1 | 3 | 7 | 1 |

### Real recordings with invented sensor values (15)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 6 of 7 | 86 % | 49–97 % |
| Only the right kind of source named ("a fan") | 0 of 7 | 0 % | 0–35 % |
| Several candidates, the right one among them | 0 of 7 | 0 % | 0–35 % |
| Wrong source named | 0 of 7 | 0 % | 0–35 % |
| Refused, although the source could be named | 1 of 7 | 14 % | 3–51 % |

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
| Wrong among all headlines that name something | 0 of 6 | 0 % | 0–39 % |
| Named without evidence or wrong, among all headlines that name one part | 0 of 6 | 0 % | 0–39 % |
| Wrong source with moderate or strong support anywhere in the report | 0 of 15 | 0 % | 0–20 % |
| Wrong weak hint anywhere in the report | 3 of 15 | 20 % | 7–45 % |
| **Refusal**: no source named | 9 of 15 | 60 % | 36–80 % |
| Refusals that are justified | 7 of 9 | 78 % | 45–94 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 7 of 11 | 64 % | 35–85 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 1 of 15 | 7 % | 1–30 % |
| Ordinary PC reported as noisy | 0 | – | – |
| - of these with a source in the headline | 0 | – | – |
| Ordinary PC: only a remark on sounds around it | 0 | – | – |

When a report names or hints at sources at all, it lists 1.3 on average.

The six answers that must not be mixed up:

| Answer | Cases |
|---|---|
| 1. The sound is described rightly (whatever is said about its source) | not labelled |
| 2. The source is named rightly, with evidence | 6 (and 0 times only its kind) |
| 3. One particular part is named without evidence | 0 |
| 4. Several reasonable candidates | 0 |
| 5. Right only by luck (part of 3) | 0 |
| 6. No source named at all | 9 (7 justified) |

| Group | Cases | Right part | Missed | Justified refusal | Overlooked |
|---|---|---|---|---|---|
| SingleSource | 7 | 5 | 1 | 1 |  |
| Environment | 3 |  |  | 2 | 1 |
| MixedSources | 1 | 1 |  |  |  |
| UnknownSound | 2 |  |  | 2 |  |
| SeveralChanges | 2 |  |  | 2 |  |

Confusion matrix: rows are the truth, columns the answer.

| Truth | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | (Nothing) | (Undetermined) |
|---|---|---|---|---|---|---|
| ChargerOrAdapter | 2 |  |  |  |  |  |
| CpuFan |  | 1 |  |  |  |  |
| CpuPowerDelivery |  |  | 1 |  |  |  |
| GpuElectronics |  |  |  | 2 |  |  |
| HardDisk |  |  |  |  |  | 1 |
| (external) |  |  |  |  | 1 | 2 |
| (undeterminable) |  |  |  |  |  | 5 |

### Real recordings without sensor values (85)

These show whether the *sound* is described correctly. They say nothing about hardware diagnosis.

| Measure | Recordings | Rate | 95 % interval |
|---|---|---|---|
| One particular part of a PC named (right would be none) | 3 of 85 | 4 % | 1–10 % |
| At least one right character | 0 of 85 | 0 % | 0–4 % |
| Nothing wrong described | 85 of 85 | 100 % | 96–100 % |
| All characters right, nothing wrong | 0 of 85 | 0 % | 0–4 % |
| No character described at all | 85 of 85 | 100 % | 96–100 % |

| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall | 95 % interval of the recall |
|---|---|---|---|---|---|---|---|
| HighTone | 16 | 0 | 16 | 0 | – | 0 % | 0–19 % |
| LowTone | 37 | 0 | 37 | 0 | – | 0 % | 0–9 % |
| Hum | 13 | 0 | 13 | 0 | – | 0 % | 0–23 % |
| Airflow | 33 | 0 | 33 | 0 | – | 0 % | 0–10 % |
| RegularClicks | 2 | 0 | 2 | 0 | – | 0 % | 0–66 % |
| IrregularClicks | 17 | 0 | 17 | 0 | – | 0 % | 0–18 % |
| Varying | 15 | 0 | 15 | 0 | – | 0 % | 0–20 % |

- Label reliability "high": 66 recordings, at least one right character in 0.
- Label reliability "low": 1 recordings, at least one right character in 0.
- Label reliability "medium": 18 recordings, at least one right character in 0.

