## Set "dev": 189 cases

### Simulated sound and sensors (65)

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 27 of 30 | 90 % | 74–97 % |
| Right part named, but the sound called normal | 0 of 30 | 0 % | 0–11 % |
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
| Candidates per report (named or hinted at) | 65 | 0.8 | |
| Fitting ones among all candidates | 46 of 53 | 87 % | 75–93 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 3 of 57 | 5 % | 2–14 % |
| Ordinary PC reported as noisy | 0 of 8 | 0 % | 0–32 % |
| - of these with a source in the headline | 0 of 8 | 0 % | 0–32 % |
| Ordinary PC: only a remark on sounds around it | 0 of 8 | 0 % | 0–32 % |
| Healthy PC called unusual or worth watching | 0 of 8 | 0 % | 0–32 % |
| Sound that people complain about called unusual or worth watching | 0 | – | – |
| Sound that people complain about called normal | 0 | – | – |
| A judgement at all: a source named, or clearly said that all is well | 47 of 65 | 72 % | 60–82 % |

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

| Truth | CaseFan | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | GpuFan | HardDisk | MainsHum | Pump | UnspecifiedFan | (Normal) | (Nothing) | (NothingButLimited) | (OneOfSeveral) | (Scene) | (Undetermined) | (Unusable) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| CaseFan | 2 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| ChargerOrAdapter |  | 2 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| CpuFan |  |  | 2 |  |  |  |  |  |  | 1 |  |  |  | 1 |  |  |  |
| CpuPowerDelivery |  |  |  | 2 |  |  |  |  |  |  |  |  |  |  |  |  |  |
| GpuElectronics |  |  |  |  | 11 |  |  |  |  |  |  |  |  |  |  | 1 |  |
| GpuFan |  |  |  |  |  | 3 |  |  |  |  |  |  |  |  |  |  |  |
| HardDisk |  |  |  |  |  |  | 4 |  |  |  |  |  |  |  |  |  |  |
| Pump |  |  |  |  |  |  |  |  | 1 |  |  |  |  |  |  |  |  |
| (external) |  |  |  |  |  |  |  | 1 |  |  |  |  |  |  | 7 | 1 |  |
| (nothing) |  |  |  |  |  |  |  |  |  |  |  | 8 |  |  |  |  |  |
| (undeterminable) |  |  | 1 |  |  |  |  | 3 |  |  | 1 | 2 | 2 | 2 | 3 | 3 | 1 |

### Real recordings with invented sensor values (15)

These cases come from 6 independent recordings or people. The intervals allow for that.

| The data are sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right part named | 7 of 7 | 100 % | 26–100 % |
| Right part named, but the sound called normal | 0 of 7 | 0 % | 0–74 % |
| Only the right kind of source named ("a fan") | 0 of 7 | 0 % | 0–74 % |
| Several candidates, the right one among them | 0 of 7 | 0 % | 0–74 % |
| Wrong source named | 0 of 7 | 0 % | 0–74 % |
| Refused, although the source could be named | 0 of 7 | 0 % | 0–74 % |

| The data are not sufficient | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 8 | 0 % | 0–55 % |
| - of these the right part by luck | 0 of 8 | 0 % | 0–55 % |
| - of these the wrong part | 0 of 8 | 0 % | 0–55 % |
| Several candidates that really cannot be told apart | 0 of 8 | 0 % | 0–55 % |
| Several candidates or a kind of source that do not fit | 0 of 8 | 0 % | 0–55 % |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 8 | 0 % | 0–55 % |
| No source named | 8 of 8 | 100 % | 45–100 % |
| Particular part with moderate or strong support anywhere in the report | 0 of 8 | 0 % | 0–55 % |

| All cases | Cases | Rate | 95 % interval |
|---|---|---|---|
| **Wrong attribution**: the headline names something that is not there | 0 of 15 | 0 % | 0–64 % |
| Wrong among all headlines that name something | 0 of 7 | 0 % | 0–74 % |
| Named without evidence or wrong, among all headlines that name one part | 0 of 7 | 0 % | 0–74 % |
| Wrong source with moderate or strong support anywhere in the report | 0 of 15 | 0 % | 0–64 % |
| Wrong weak hint anywhere in the report | 1 of 15 | 7 % | 1–39 % |
| **Refusal**: no source named | 8 of 15 | 53 % | 30–75 % |
| Refusals that are justified | 8 of 8 | 100 % | 45–100 % |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 7 of 11 | 64 % | 28–89 % |
| Candidates per report (named or hinted at) | 15 | 0.6 | |
| Fitting ones among all candidates | 7 of 9 | 78 % | 21–98 % |
| Noise overlooked ("nothing notable", "only the surroundings") | 0 of 15 | 0 % | 0–64 % |
| Ordinary PC reported as noisy | 0 | – | – |
| - of these with a source in the headline | 0 | – | – |
| Ordinary PC: only a remark on sounds around it | 0 | – | – |
| Healthy PC called unusual or worth watching | 0 | – | – |
| Sound that people complain about called unusual or worth watching | 0 | – | – |
| Sound that people complain about called normal | 0 | – | – |
| A judgement at all: a source named, or clearly said that all is well | 7 of 15 | 47 % | 25–70 % |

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

### Real recordings without sensor values (109)

These show whether the *sound* is described correctly. They say nothing about hardware diagnosis.

| Measure | Recordings | Rate | 95 % interval |
|---|---|---|---|
| One particular part of a PC named (right would be none) | 0 of 109 | 0 % | 0–3 % |
| At least one right character | 101 of 109 | 93 % | 86–96 % |
| Nothing wrong described | 98 of 109 | 90 % | 83–94 % |
| All characters right, nothing wrong | 79 of 109 | 72 % | 63–80 % |
| No character described at all | 1 of 109 | 1 % | 0–5 % |

| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall | 95 % interval of the recall |
|---|---|---|---|---|---|---|---|
| HighTone | 19 | 17 | 2 | 1 | 94 % | 89 % | 69–97 % |
| LowTone | 41 | 33 | 8 | 1 | 97 % | 80 % | 66–90 % |
| Hum | 14 | 11 | 3 | 1 | 92 % | 79 % | 52–92 % |
| Airflow | 39 | 33 | 6 | 3 | 92 % | 85 % | 70–93 % |
| RegularClicks | 14 | 12 | 2 | 2 | 86 % | 86 % | 60–96 % |
| IrregularClicks | 22 | 21 | 1 | 3 | 88 % | 95 % | 78–99 % |
| Varying | 15 | 11 | 4 | 2 | 85 % | 73 % | 48–89 % |

- Label reliability "high": 88 recordings, at least one right character in 81.
- Label reliability "low": 1 recordings, at least one right character in 0.
- Label reliability "medium": 20 recordings, at least one right character in 20.

