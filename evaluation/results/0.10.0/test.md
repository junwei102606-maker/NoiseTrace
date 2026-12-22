## Set "test": 231 cases, computed in 551 s

### Simulated sound and sensors (140)

| Measure | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right source, where the data allow one | 53 of 66 | 80 % | 69–88 % |
| Narrowed down to two or more parts including the right one | 0 of 66 | 0 % | 0–6 % |
| Miss: no source named although the data allow one | 12 of 66 | 18 % | 11–29 % |
| Wrong source, where the data allow one | 1 of 66 | 2 % | 0–8 % |
| False alarm: source named where none may be named | 0 of 74 | 0 % | 0–5 % |
| Named sources that are right | 57 of 58 | 98 % | 91–100 % |
| No source named (all cases) | 79 of 140 | 56 % | 48–64 % |
| Wrong source with moderate or strong support anywhere in the report | 7 of 140 | 5 % | 2–10 % |
| Wrong weak hint anywhere in the report | 17 of 140 | 12 % | 8–19 % |
| Noise overlooked ("nothing notable") | 4 of 123 | 3 % | 1–8 % |
| Ordinary PC reported as noisy | 5 of 17 | 29 % | 13–53 % |

| Group | Cases | Right source | Narrowed | Rightly none | Missed | Overlooked | Needless | **Wrong source** |
|---|---|---|---|---|---|---|---|---|
| SingleSource | 46 | 29 | 0 | 6 | 9 | 1 | 0 | 1 |
| Normal | 16 | 0 | 0 | 11 | 0 | 0 | 5 | 0 |
| Environment | 17 | 2 | 0 | 15 | 0 | 0 | 0 | 0 |
| MixedSources | 21 | 18 | 0 | 0 | 3 | 0 | 0 | 0 |
| UnknownSound | 14 | 0 | 0 | 13 | 0 | 1 | 0 | 0 |
| PoorQuality | 14 | 5 | 0 | 7 | 0 | 2 | 0 | 0 |
| SeveralChanges | 12 | 3 | 3 | 6 | 0 | 0 | 0 | 0 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | CaseFan | ChargerOrAdapter | CpuFan | CpuPowerDelivery | GpuElectronics | GpuFan | HardDisk | MainsHum | Pump | UnspecifiedFan | (IndependentOfLoad) | (Nothing) | (OneOfSeveral) | (Undetermined) | (Unusable) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| CaseFan | 3 |  |  |  |  | 1 |  |  |  |  |  |  |  |  |  |
| ChargerOrAdapter |  | 3 |  |  |  |  |  |  |  |  |  |  |  |  |  |
| CpuFan |  |  | 7 |  |  | 2 |  |  |  |  |  |  |  | 3 |  |
| CpuPowerDelivery |  |  |  | 1 |  |  |  |  |  |  |  |  |  | 2 |  |
| GpuElectronics |  |  |  | 1 | 19 |  |  |  |  |  |  |  |  | 5 |  |
| GpuFan |  |  |  |  | 2 | 4 |  |  |  |  |  |  |  | 1 |  |
| HardDisk |  |  |  |  |  |  | 7 |  |  |  |  |  |  |  |  |
| MechanicalContactOrResonance | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| PowerSupplyElectronics |  |  |  | 1 |  |  |  |  |  |  |  |  |  |  |  |
| PowerSupplyFan |  |  |  |  |  |  |  |  |  | 1 |  |  |  |  |  |
| Pump |  |  |  |  |  |  |  |  | 1 |  |  |  |  | 1 |  |
| (external) |  |  |  |  |  |  |  | 2 |  |  |  | 1 |  | 21 |  |
| (nothing) |  |  |  |  |  |  |  |  |  |  | 1 | 12 |  | 4 |  |
| (undeterminable) |  |  |  |  | 1 |  |  | 1 |  |  | 1 | 3 | 3 | 23 | 1 |

### Real recordings with invented sensor values (37)

| Measure | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right source, where the data allow one | 8 of 16 | 50 % | 28–72 % |
| Narrowed down to two or more parts including the right one | 0 of 16 | 0 % | 0–19 % |
| Miss: no source named although the data allow one | 8 of 16 | 50 % | 28–72 % |
| Wrong source, where the data allow one | 0 of 16 | 0 % | 0–19 % |
| False alarm: source named where none may be named | 0 of 21 | 0 % | 0–15 % |
| Named sources that are right | 8 of 8 | 100 % | 68–100 % |
| No source named (all cases) | 28 of 37 | 76 % | 60–87 % |
| Wrong source with moderate or strong support anywhere in the report | 0 of 37 | 0 % | 0–9 % |
| Wrong weak hint anywhere in the report | 5 of 37 | 14 % | 6–28 % |
| Noise overlooked ("nothing notable") | 4 of 36 | 11 % | 4–25 % |
| Ordinary PC reported as noisy | 0 of 1 | 0 % | 0–79 % |

| Group | Cases | Right source | Narrowed | Rightly none | Missed | Overlooked | Needless | **Wrong source** |
|---|---|---|---|---|---|---|---|---|
| SingleSource | 12 | 5 | 0 | 0 | 7 | 0 | 0 | 0 |
| Normal | 1 | 0 | 0 | 1 | 0 | 0 | 0 | 0 |
| Environment | 5 | 0 | 0 | 5 | 0 | 0 | 0 | 0 |
| MixedSources | 3 | 2 | 0 | 0 | 1 | 0 | 0 | 0 |
| UnknownSound | 3 | 0 | 0 | 3 | 0 | 0 | 0 | 0 |
| PoorQuality | 1 | 0 | 0 | 1 | 0 | 0 | 0 | 0 |
| SeveralChanges | 12 | 1 | 1 | 6 | 0 | 4 | 0 | 0 |

Confusion matrix: rows are the truth, columns the answer.

| Truth | ChargerOrAdapter | GpuElectronics | GpuFan | UnspecifiedFan | (IndependentOfLoad) | (Nothing) | (OneOfSeveral) | (Undetermined) |
|---|---|---|---|---|---|---|---|---|
| ChargerOrAdapter | 2 |  |  |  |  |  |  | 1 |
| CpuFan |  |  |  |  |  |  |  | 1 |
| GpuElectronics |  | 2 |  | 1 |  |  |  | 1 |
| GpuFan |  | 1 | 2 |  |  |  |  |  |
| HardDisk |  |  |  |  |  |  |  | 4 |
| PowerSupplyElectronics |  |  |  |  |  |  |  | 1 |
| (external) |  |  |  |  |  |  |  | 7 |
| (nothing) |  |  |  |  |  | 1 |  |  |
| (undeterminable) |  |  |  |  | 2 | 4 | 1 | 6 |

### Real recordings without sensor values (54)

These show whether the *sound* is described correctly. They say nothing about hardware diagnosis.

A specific part of the PC was named in 0 of 54 recordings (right would be none).

| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall |
|---|---|---|---|---|---|---|
| HighTone | 10 | 9 | 1 | 1 | 90 % | 90 % |
| LowTone | 23 | 15 | 8 | 0 | 100 % | 65 % |
| Hum | 7 | 3 | 4 | 0 | 100 % | 43 % |
| Airflow | 22 | 18 | 4 | 1 | 95 % | 82 % |
| RegularClicks | 6 | 5 | 1 | 1 | 83 % | 83 % |
| IrregularClicks | 9 | 5 | 4 | 1 | 83 % | 56 % |
| Varying | 9 | 7 | 2 | 2 | 78 % | 78 % |

At least one right character: 49 of 54. Nothing wrong reported: 48 of 54. No character reported at all: 0.

- Label reliability "high": 44 recordings, at least one right character in 42.
- Label reliability "medium": 10 recordings, at least one right character in 7.

