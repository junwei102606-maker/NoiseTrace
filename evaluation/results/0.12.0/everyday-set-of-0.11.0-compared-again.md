# Versions 0.9.0, 0.10.0, 0.11.0 on the set "test"

¹ The answers decide which cases count ("of all headlines that name a part"), so the versions have different denominators.

- **Change** is the difference of the two rates in percentage points with its 95 % interval, whatever the number of cases below them.
- **Compared** says to how many cases the measure applies in both versions, and in only one of them. Cases that one version was not run on are left out.
- **p** comes from swapping the two versions case by case (paired randomisation test; the exact sign test where the denominators are fixed). For ¹ the cases are
  also drawn anew, and the larger value counts. Cases made of the same recording, or of recordings by the same person, stay together and count as one observation.
- **supported**: unlikely by chance also after allowing for all rows of the table (share of false finds below 5 %). **hint**: unlikely by chance only when
  looked at alone. **observed**: a difference in these cases that chance produces easily. **too few**: fewer than ten cases in one version. **not
  comparable**: the numbers do not describe the same thing.

## Simulated sound and sensors: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 |
|---|---|---|---|
| Right part named | 22 of 39 (56 %) | 23 of 39 (59 %) | 37 of 39 (95 %) |
| Only the right kind of source named ("a fan") | 0 of 39 (0 %) | 0 of 39 (0 %) | 0 of 39 (0 %) |
| Several candidates, the right one among them | 0 of 39 (0 %) | 1 of 39 (3 %) | 0 of 39 (0 %) |
| Wrong source named | 0 of 39 (0 %) | 0 of 39 (0 %) | 0 of 39 (0 %) |
| Refused, although the source could be named | 17 of 39 (44 %) | 15 of 39 (38 %) | 2 of 39 (5 %) |
| **Hardware named without evidence** (one particular part) | 15 of 55 (27 %) | 9 of 55 (16 %) | 6 of 55 (11 %) |
| - of these the right part by luck | 3 of 55 (5 %) | 0 of 55 (0 %) | 1 of 55 (2 %) |
| - of these the wrong part | 12 of 55 (22 %) | 9 of 55 (16 %) | 5 of 55 (9 %) |
| Several candidates that really cannot be told apart | 0 of 55 (0 %) | 2 of 55 (4 %) | 2 of 55 (4 %) |
| Several candidates or a kind of source that do not fit | 0 of 55 (0 %) | 4 of 55 (7 %) | 4 of 55 (7 %) |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 55 (0 %) | 1 of 55 (2 %) | 1 of 55 (2 %) |
| No source named | 40 of 55 (73 %) | 39 of 55 (71 %) | 42 of 55 (76 %) |
| Particular part with moderate or strong support anywhere in the report | 15 of 55 (27 %) | 15 of 55 (27 %) | 11 of 55 (20 %) |
| **Wrong attribution**: the headline names something that is not there | 12 of 94 (13 %) | 13 of 94 (14 %) | 9 of 94 (10 %) |
| Wrong among all headlines that name something ¹ | 12 of 37 (32 %) | 13 of 40 (33 %) | 9 of 50 (18 %) |
| Named without evidence or wrong, among all headlines that name one part ¹ | 15 of 37 (41 %) | 9 of 32 (28 %) | 6 of 43 (14 %) |
| Wrong source with moderate or strong support anywhere in the report | 20 of 94 (21 %) | 22 of 94 (23 %) | 12 of 94 (13 %) |
| Wrong weak hint anywhere in the report | 3 of 94 (3 %) | 6 of 94 (6 %) | 3 of 94 (3 %) |
| **Refusal**: no source named | 57 of 94 (61 %) | 54 of 94 (57 %) | 44 of 94 (47 %) |
| Refusals that are justified ¹ | 31 of 57 (54 %) | 31 of 54 (57 %) | 41 of 44 (93 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 27 of 51 (53 %) | 28 of 51 (55 %) | 42 of 51 (82 %) |
| Noise overlooked ("nothing notable", "only the surroundings") | 16 of 54 (30 %) | 12 of 54 (22 %) | 0 of 54 (0 %) |
| Ordinary PC reported as noisy | 14 of 40 (35 %) | 17 of 40 (43 %) | 9 of 40 (23 %) |
| - of these with a source in the headline | 11 of 40 (28 %) | 13 of 40 (33 %) | 8 of 40 (20 %) |
| Ordinary PC: only a remark on sounds around it | 0 of 40 (0 %) | 8 of 40 (20 %) | 8 of 40 (20 %) |
| At least one right character | 0 of 54 (0 %) | 54 of 54 (100 %) | 53 of 54 (98 %) |
| Nothing wrong described | 54 of 54 (100 %) | 22 of 54 (41 %) | 19 of 54 (35 %) |
| All characters right, nothing wrong | 0 of 54 (0 %) | 18 of 54 (33 %) | 18 of 54 (33 %) |
| HighTone recognised | 0 of 10 (0 %) | 10 of 10 (100 %) | 10 of 10 (100 %) |
| LowTone recognised | 0 of 19 (0 %) | 14 of 19 (74 %) | 15 of 19 (79 %) |
| Hum recognised | 0 of 3 (0 %) | 2 of 3 (67 %) | 3 of 3 (100 %) |
| RegularClicks recognised | 0 of 1 (0 %) | 1 of 1 (100 %) | 1 of 1 (100 %) |
| IrregularClicks recognised | 0 of 28 (0 %) | 28 of 28 (100 %) | 28 of 28 (100 %) |
| Varying recognised | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 of 1 (0 %) |
| HighTone reported although absent | 0 of 44 (0 %) | 1 of 44 (2 %) | 1 of 44 (2 %) |
| LowTone reported although absent | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 of 35 (0 %) |
| Hum reported although absent | 0 of 47 (0 %) | 0 of 47 (0 %) | 0 of 47 (0 %) |
| RegularClicks reported although absent | 0 of 53 (0 %) | 0 of 53 (0 %) | 0 of 53 (0 %) |
| IrregularClicks reported although absent | 0 of 26 (0 %) | 2 of 26 (8 %) | 2 of 26 (8 %) |
| Varying reported although absent | 0 of 51 (0 %) | 29 of 51 (57 %) | 32 of 51 (63 %) |

# 0.9.0 → 0.11.0

### Simulated sound and sensors

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 22 of 39 (56 %) | 37 of 39 (95 %) | +38 (+23 to +54) | 39: 15 gained, 0 lost | < 0.001 | **better**, supported |
| Only the right kind of source named ("a fan") | 0 of 39 (0 %) | 0 of 39 (0 %) | 0 (0 to 0) | 39: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates, the right one among them | 0 of 39 (0 %) | 0 of 39 (0 %) | 0 (0 to 0) | 39: 0 gained, 0 lost | 1.000 | no difference |
| Wrong source named | 0 of 39 (0 %) | 0 of 39 (0 %) | 0 (0 to 0) | 39: 0 gained, 0 lost | 1.000 | no difference |
| Refused, although the source could be named | 17 of 39 (44 %) | 2 of 39 (5 %) | −38 (−54 to −23) | 39: 0 gained, 15 lost | < 0.001 | **better**, supported |
| **Hardware named without evidence** (one particular part) | 15 of 55 (27 %) | 6 of 55 (11 %) | −16 (−29 to −4) | 55: 3 gained, 12 lost | 0.036 | better, hint |
| - of these the right part by luck | 3 of 55 (5 %) | 1 of 55 (2 %) | −4 (−11 to +4) | 55: 1 gained, 3 lost | 0.625 | better, observed |
| - of these the wrong part | 12 of 55 (22 %) | 5 of 55 (9 %) | −13 (−25 to 0) | 55: 3 gained, 10 lost | 0.092 | better, observed |
| Several candidates that really cannot be told apart | 0 of 55 (0 %) | 2 of 55 (4 %) | +4 (0 to +9) | 55: 2 gained, 0 lost | 0.500 | higher, observed |
| Several candidates or a kind of source that do not fit | 0 of 55 (0 %) | 4 of 55 (7 %) | +7 (+2 to +15) | 55: 4 gained, 0 lost | 0.125 | worse, observed |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 55 (0 %) | 1 of 55 (2 %) | +2 (0 to +5) | 55: 1 gained, 0 lost | 1.000 | higher, observed |
| No source named | 40 of 55 (73 %) | 42 of 55 (76 %) | +4 (−7 to +15) | 55: 6 gained, 4 lost | 0.754 | better, observed |
| Particular part with moderate or strong support anywhere in the report | 15 of 55 (27 %) | 11 of 55 (20 %) | −7 (−18 to +4) | 55: 3 gained, 7 lost | 0.344 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 12 of 94 (13 %) | 9 of 94 (10 %) | −3 (−11 to +4) | 94: 4 gained, 7 lost | 0.549 | better, observed |
| Wrong among all headlines that name something ¹ | 12 of 37 (32 %) | 9 of 50 (18 %) | −14 (−27 to −1) | 31 in both, 6 only older, 19 only newer | 0.036 | better, hint |
| Named without evidence or wrong, among all headlines that name one part ¹ | 15 of 37 (41 %) | 6 of 43 (14 %) | −27 (−42 to −12) | 25 in both, 12 only older, 18 only newer | < 0.001 | **better**, supported |
| Wrong source with moderate or strong support anywhere in the report | 20 of 94 (21 %) | 12 of 94 (13 %) | −9 (−17 to 0) | 94: 5 gained, 13 lost | 0.097 | better, observed |
| Wrong weak hint anywhere in the report | 3 of 94 (3 %) | 3 of 94 (3 %) | 0 (−4 to +4) | 94: 2 gained, 2 lost | 1.000 | no difference |
| **Refusal**: no source named | 57 of 94 (61 %) | 44 of 94 (47 %) | −14 (−23 to −4) | 94: 6 gained, 19 lost | 0.016 | **lower**, supported |
| Refusals that are justified ¹ | 31 of 57 (54 %) | 41 of 44 (93 %) | +39 (+25 to +52) | 38 in both, 19 only older, 6 only newer | < 0.001 | **better**, supported |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 27 of 51 (53 %) | 42 of 51 (82 %) | +29 (+18 to +41) | 51: 15 gained, 0 lost | < 0.001 | **better**, supported |
| Noise overlooked ("nothing notable", "only the surroundings") | 16 of 54 (30 %) | 0 of 54 (0 %) | −30 (−43 to −19) | 54: 0 gained, 16 lost | < 0.001 | **better**, supported |
| Ordinary PC reported as noisy | 14 of 40 (35 %) | 9 of 40 (23 %) | −13 (−30 to +5) | 40: 4 gained, 9 lost | 0.267 | better, observed |
| - of these with a source in the headline | 11 of 40 (28 %) | 8 of 40 (20 %) | −8 (−23 to +5) | 40: 3 gained, 6 lost | 0.508 | better, observed |
| Ordinary PC: only a remark on sounds around it | 0 of 40 (0 %) | 8 of 40 (20 %) | +20 (+8 to +33) | 40: 8 gained, 0 lost | 0.008 | **higher**, supported |
| At least one right character | 0 of 54 (0 %) | 53 of 54 (98 %) | +98 (+94 to +100) | 54: 53 gained, 0 lost | < 0.001 | **better**, supported |
| Nothing wrong described | 54 of 54 (100 %) | 19 of 54 (35 %) | −65 (−78 to −52) | 54: 0 gained, 35 lost | < 0.001 | **worse**, supported |
| All characters right, nothing wrong | 0 of 54 (0 %) | 18 of 54 (33 %) | +33 (+20 to +46) | 54: 18 gained, 0 lost | < 0.001 | **better**, supported |
| HighTone recognised | 0 of 10 (0 %) | 10 of 10 (100 %) | +100 (+100 to +100) | 10: 10 gained, 0 lost | 0.002 | **better**, supported |
| LowTone recognised | 0 of 19 (0 %) | 15 of 19 (79 %) | +79 (+58 to +95) | 19: 15 gained, 0 lost | < 0.001 | **better**, supported |
| Hum recognised | 0 of 3 (0 %) | 3 of 3 (100 %) | +100 | 3: 3 gained, 0 lost | 0.250 | too few cases (better here) |
| RegularClicks recognised | 0 of 1 (0 %) | 1 of 1 (100 %) | +100 | 1: 1 gained, 0 lost | 1.000 | too few cases (better here) |
| IrregularClicks recognised | 0 of 28 (0 %) | 28 of 28 (100 %) | +100 (+100 to +100) | 28: 28 gained, 0 lost | < 0.001 | **better**, supported |
| Varying recognised | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| HighTone reported although absent | 0 of 44 (0 %) | 1 of 44 (2 %) | +2 (0 to +7) | 44: 1 gained, 0 lost | 1.000 | worse, observed |
| LowTone reported although absent | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 (0 to 0) | 35: 0 gained, 0 lost | 1.000 | no difference |
| Hum reported although absent | 0 of 47 (0 %) | 0 of 47 (0 %) | 0 (0 to 0) | 47: 0 gained, 0 lost | 1.000 | no difference |
| RegularClicks reported although absent | 0 of 53 (0 %) | 0 of 53 (0 %) | 0 (0 to 0) | 53: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 0 of 26 (0 %) | 2 of 26 (8 %) | +8 (0 to +19) | 26: 2 gained, 0 lost | 0.500 | worse, observed |
| Varying reported although absent | 0 of 51 (0 %) | 32 of 51 (63 %) | +63 (+49 to +75) | 51: 32 gained, 0 lost | < 0.001 | **worse**, supported |

# 0.10.0 → 0.11.0

### Simulated sound and sensors

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 23 of 39 (59 %) | 37 of 39 (95 %) | +36 (+21 to +51) | 39: 14 gained, 0 lost | < 0.001 | **better**, supported |
| Only the right kind of source named ("a fan") | 0 of 39 (0 %) | 0 of 39 (0 %) | 0 (0 to 0) | 39: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates, the right one among them | 1 of 39 (3 %) | 0 of 39 (0 %) | −3 (−8 to 0) | 39: 0 gained, 1 lost | 1.000 | lower, observed |
| Wrong source named | 0 of 39 (0 %) | 0 of 39 (0 %) | 0 (0 to 0) | 39: 0 gained, 0 lost | 1.000 | no difference |
| Refused, although the source could be named | 15 of 39 (38 %) | 2 of 39 (5 %) | −33 (−49 to −18) | 39: 0 gained, 13 lost | < 0.001 | **better**, supported |
| **Hardware named without evidence** (one particular part) | 9 of 55 (16 %) | 6 of 55 (11 %) | −5 (−16 to +5) | 55: 3 gained, 6 lost | 0.508 | better, observed |
| - of these the right part by luck | 0 of 55 (0 %) | 1 of 55 (2 %) | +2 (0 to +5) | 55: 1 gained, 0 lost | 1.000 | worse, observed |
| - of these the wrong part | 9 of 55 (16 %) | 5 of 55 (9 %) | −7 (−18 to +2) | 55: 2 gained, 6 lost | 0.289 | better, observed |
| Several candidates that really cannot be told apart | 2 of 55 (4 %) | 2 of 55 (4 %) | 0 (0 to 0) | 55: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 4 of 55 (7 %) | 4 of 55 (7 %) | 0 (−5 to +5) | 55: 1 gained, 1 lost | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 1 of 55 (2 %) | 1 of 55 (2 %) | 0 (0 to 0) | 55: 0 gained, 0 lost | 1.000 | no difference |
| No source named | 39 of 55 (71 %) | 42 of 55 (76 %) | +5 (−5 to +16) | 55: 6 gained, 3 lost | 0.508 | better, observed |
| Particular part with moderate or strong support anywhere in the report | 15 of 55 (27 %) | 11 of 55 (20 %) | −7 (−18 to +4) | 55: 3 gained, 7 lost | 0.344 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 13 of 94 (14 %) | 9 of 94 (10 %) | −4 (−11 to +1) | 94: 2 gained, 6 lost | 0.289 | better, observed |
| Wrong among all headlines that name something ¹ | 13 of 40 (33 %) | 9 of 50 (18 %) | −15 (−25 to −4) | 34 in both, 6 only older, 16 only newer | 0.005 | **better**, supported |
| Named without evidence or wrong, among all headlines that name one part ¹ | 9 of 32 (28 %) | 6 of 43 (14 %) | −14 (−29 to 0) | 26 in both, 6 only older, 17 only newer | 0.049 | better, hint |
| Wrong source with moderate or strong support anywhere in the report | 22 of 94 (23 %) | 12 of 94 (13 %) | −11 (−18 to −3) | 94: 2 gained, 12 lost | 0.013 | better, hint |
| Wrong weak hint anywhere in the report | 6 of 94 (6 %) | 3 of 94 (3 %) | −3 (−7 to 0) | 94: 0 gained, 3 lost | 0.250 | better, observed |
| **Refusal**: no source named | 54 of 94 (57 %) | 44 of 94 (47 %) | −11 (−20 to −1) | 94: 6 gained, 16 lost | 0.052 | lower, observed |
| Refusals that are justified ¹ | 31 of 54 (57 %) | 41 of 44 (93 %) | +36 (+23 to +49) | 38 in both, 16 only older, 6 only newer | < 0.001 | **better**, supported |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 28 of 51 (55 %) | 42 of 51 (82 %) | +27 (+16 to +39) | 51: 14 gained, 0 lost | < 0.001 | **better**, supported |
| Noise overlooked ("nothing notable", "only the surroundings") | 12 of 54 (22 %) | 0 of 54 (0 %) | −22 (−33 to −11) | 54: 0 gained, 12 lost | < 0.001 | **better**, supported |
| Ordinary PC reported as noisy | 17 of 40 (43 %) | 9 of 40 (23 %) | −20 (−35 to −8) | 40: 1 gained, 9 lost | 0.021 | better, hint |
| - of these with a source in the headline | 13 of 40 (33 %) | 8 of 40 (20 %) | −13 (−25 to 0) | 40: 1 gained, 6 lost | 0.125 | better, observed |
| Ordinary PC: only a remark on sounds around it | 8 of 40 (20 %) | 8 of 40 (20 %) | 0 (−8 to +8) | 40: 1 gained, 1 lost | 1.000 | no difference |
| At least one right character | 54 of 54 (100 %) | 53 of 54 (98 %) | −2 (−6 to 0) | 54: 0 gained, 1 lost | 1.000 | worse, observed |
| Nothing wrong described | 22 of 54 (41 %) | 19 of 54 (35 %) | −6 (−13 to 0) | 54: 0 gained, 3 lost | 0.250 | worse, observed |
| All characters right, nothing wrong | 18 of 54 (33 %) | 18 of 54 (33 %) | 0 (−9 to +9) | 54: 3 gained, 3 lost | 1.000 | no difference |
| HighTone recognised | 10 of 10 (100 %) | 10 of 10 (100 %) | 0 (0 to 0) | 10: 0 gained, 0 lost | 1.000 | no difference |
| LowTone recognised | 14 of 19 (74 %) | 15 of 19 (79 %) | +5 (−11 to +21) | 19: 2 gained, 1 lost | 1.000 | better, observed |
| Hum recognised | 2 of 3 (67 %) | 3 of 3 (100 %) | +33 | 3: 1 gained, 0 lost | 1.000 | too few cases (better here) |
| RegularClicks recognised | 1 of 1 (100 %) | 1 of 1 (100 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks recognised | 28 of 28 (100 %) | 28 of 28 (100 %) | 0 (0 to 0) | 28: 0 gained, 0 lost | 1.000 | no difference |
| Varying recognised | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| HighTone reported although absent | 1 of 44 (2 %) | 1 of 44 (2 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| LowTone reported although absent | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 (0 to 0) | 35: 0 gained, 0 lost | 1.000 | no difference |
| Hum reported although absent | 0 of 47 (0 %) | 0 of 47 (0 %) | 0 (0 to 0) | 47: 0 gained, 0 lost | 1.000 | no difference |
| RegularClicks reported although absent | 0 of 53 (0 %) | 0 of 53 (0 %) | 0 (0 to 0) | 53: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 2 of 26 (8 %) | 2 of 26 (8 %) | 0 (0 to 0) | 26: 0 gained, 0 lost | 1.000 | no difference |
| Varying reported although absent | 29 of 51 (57 %) | 32 of 51 (63 %) | +6 (0 to +14) | 51: 3 gained, 0 lost | 0.250 | worse, observed |

# What the corrected rules change

The numbers of each version are the same under both rules. What differs is the word in the last column of the comparison. The old rule counted a case to which a measure does not apply as a miss and called any difference in the number of cases an improvement or a setback.

## 0.9.0 → 0.10.0

| Cases | Measure | Older | Newer | Old rule said | Now |
|---|---|---|---|---|---|
| Simulated sound and sensors | Refusals that are justified ¹ | 31 of 57 (54 %) | 31 of 54 (57 %) | none | better, observed |

