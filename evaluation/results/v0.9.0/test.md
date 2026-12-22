## Set "test": 231 cases, computed in 529 s

### Simulated sound and sensors (140)

| Measure | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right source, where the data allow one | 51 of 66 | 77 % | 66–86 % |
| Narrowed down to two or more parts including the right one | 0 of 66 | 0 % | 0–6 % |
| Miss: no source named although the data allow one | 14 of 66 | 21 % | 13–33 % |
| Wrong source, where the data allow one | 1 of 66 | 2 % | 0–8 % |
| False alarm: source named where none may be named | 4 of 74 | 5 % | 2–13 % |
| Named sources that are right | 57 of 62 | 92 % | 82–97 % |
| No source named (all cases) | 78 of 140 | 56 % | 47–64 % |
| Wrong source with moderate or strong support anywhere in the report | 11 of 140 | 8 % | 4–14 % |
| Wrong weak hint anywhere in the report | 15 of 140 | 11 % | 7–17 % |
| Noise overlooked ("nothing notable") | 20 of 123 | 16 % | 11–24 % |
| Ordinary PC reported as noisy | 5 of 17 | 29 % | 13–53 % |

| Group | Cases | Right source | Narrowed | Rightly none | Missed | Overlooked | Needless | **Wrong source** |
|---|---|---|---|---|---|---|---|---|
| SingleSource | 46 | 28 | 0 | 4 | 10 | 2 | 0 | 2 |
| Normal | 16 | 0 | 0 | 11 | 0 | 0 | 5 | 0 |
| Environment | 17 | 1 | 0 | 9 | 0 | 5 | 0 | 2 |
| MixedSources | 21 | 17 | 0 | 0 | 4 | 0 | 0 | 0 |
| UnknownSound | 14 | 0 | 0 | 10 | 0 | 4 | 0 | 0 |
| PoorQuality | 14 | 5 | 0 | 5 | 0 | 4 | 0 | 0 |
| SeveralChanges | 12 | 6 | 0 | 4 | 0 | 1 | 0 | 1 |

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

| Measure | Cases | Rate | 95 % interval |
|---|---|---|---|
| Right source, where the data allow one | 10 of 16 | 63 % | 39–82 % |
| Narrowed down to two or more parts including the right one | 0 of 16 | 0 % | 0–19 % |
| Miss: no source named although the data allow one | 5 of 16 | 31 % | 14–56 % |
| Wrong source, where the data allow one | 1 of 16 | 6 % | 1–28 % |
| False alarm: source named where none may be named | 1 of 21 | 5 % | 1–23 % |
| Named sources that are right | 12 of 14 | 86 % | 60–96 % |
| No source named (all cases) | 23 of 37 | 62 % | 46–76 % |
| Wrong source with moderate or strong support anywhere in the report | 4 of 37 | 11 % | 4–25 % |
| Wrong weak hint anywhere in the report | 7 of 37 | 19 % | 9–34 % |
| Noise overlooked ("nothing notable") | 8 of 36 | 22 % | 12–38 % |
| Ordinary PC reported as noisy | 0 of 1 | 0 % | 0–79 % |

| Group | Cases | Right source | Narrowed | Rightly none | Missed | Overlooked | Needless | **Wrong source** |
|---|---|---|---|---|---|---|---|---|
| SingleSource | 12 | 6 | 0 | 0 | 5 | 0 | 0 | 1 |
| Normal | 1 | 0 | 0 | 1 | 0 | 0 | 0 | 0 |
| Environment | 5 | 0 | 0 | 4 | 0 | 1 | 0 | 0 |
| MixedSources | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 0 |
| UnknownSound | 3 | 1 | 0 | 2 | 0 | 0 | 0 | 0 |
| PoorQuality | 1 | 0 | 0 | 0 | 0 | 1 | 0 | 0 |
| SeveralChanges | 12 | 2 | 0 | 5 | 0 | 4 | 0 | 1 |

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

A specific part of the PC was named in 2 of 54 recordings (right would be none).

| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall |
|---|---|---|---|---|---|---|
| HighTone | 10 | 0 | 10 | 0 | – | 0 % |
| LowTone | 23 | 0 | 23 | 0 | – | 0 % |
| Hum | 7 | 0 | 7 | 0 | – | 0 % |
| Airflow | 22 | 0 | 22 | 0 | – | 0 % |
| RegularClicks | 6 | 0 | 6 | 0 | – | 0 % |
| IrregularClicks | 9 | 0 | 9 | 0 | – | 0 % |
| Varying | 9 | 0 | 9 | 0 | – | 0 % |

At least one right character: 0 of 54. Nothing wrong reported: 54 of 54. No character reported at all: 54.

- Label reliability "high": 44 recordings, at least one right character in 0.
- Label reliability "medium": 10 recordings, at least one right character in 0.

