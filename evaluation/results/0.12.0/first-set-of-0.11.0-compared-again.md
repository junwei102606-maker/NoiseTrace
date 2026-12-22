# Versions 0.9.0, 0.10.0, 0.11.0 (first run) on the set "test"

¹ The answers decide which cases count ("of all headlines that name a part"), so the versions have different denominators.

- **Change** is the difference of the two rates in percentage points with its 95 % interval, whatever the number of cases below them.
- **Compared** says to how many cases the measure applies in both versions, and in only one of them. Cases that one version was not run on are left out.
- **p** comes from swapping the two versions case by case (paired randomisation test; the exact sign test where the denominators are fixed). For ¹ the cases are
  also drawn anew, and the larger value counts. Cases made of the same recording, or of recordings by the same person, stay together and count as one observation.
- **supported**: unlikely by chance also after allowing for all rows of the table (share of false finds below 5 %). **hint**: unlikely by chance only when
  looked at alone. **observed**: a difference in these cases that chance produces easily. **too few**: fewer than ten cases in one version. **not
  comparable**: the numbers do not describe the same thing.

## Simulated sound and sensors: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 (first run) |
|---|---|---|---|
| Right part named | 37 of 71 (52 %) | 38 of 71 (54 %) | 53 of 71 (75 %) |
| Only the right kind of source named ("a fan") | 1 of 71 (1 %) | 1 of 71 (1 %) | 2 of 71 (3 %) |
| Several candidates, the right one among them | 0 of 71 (0 %) | 0 of 71 (0 %) | 1 of 71 (1 %) |
| Wrong source named | 4 of 71 (6 %) | 0 of 71 (0 %) | 0 of 71 (0 %) |
| Refused, although the source could be named | 29 of 71 (41 %) | 32 of 71 (45 %) | 15 of 71 (21 %) |
| **Hardware named without evidence** (one particular part) | 18 of 82 (22 %) | 6 of 82 (7 %) | 7 of 82 (9 %) |
| - of these the right part by luck | 6 of 82 (7 %) | 0 of 82 (0 %) | 0 of 82 (0 %) |
| - of these the wrong part | 12 of 82 (15 %) | 6 of 82 (7 %) | 7 of 82 (9 %) |
| Several candidates that really cannot be told apart | 0 of 82 (0 %) | 6 of 82 (7 %) | 6 of 82 (7 %) |
| Several candidates or a kind of source that do not fit | 1 of 82 (1 %) | 1 of 82 (1 %) | 0 of 82 (0 %) |
| Only a fitting kind of source named (mains hum, a fan) | 2 of 82 (2 %) | 4 of 82 (5 %) | 4 of 82 (5 %) |
| No source named | 61 of 82 (74 %) | 65 of 82 (79 %) | 65 of 82 (79 %) |
| Particular part with moderate or strong support anywhere in the report | 22 of 82 (27 %) | 16 of 82 (20 %) | 14 of 82 (17 %) |
| **Wrong attribution**: the headline names something that is not there | 17 of 153 (11 %) | 7 of 153 (5 %) | 7 of 153 (5 %) |
| Wrong among all headlines that name something ¹ | 17 of 63 (27 %) | 7 of 56 (13 %) | 7 of 73 (10 %) |
| Named without evidence or wrong, among all headlines that name one part ¹ | 21 of 58 (36 %) | 6 of 44 (14 %) | 7 of 60 (12 %) |
| Wrong source with moderate or strong support anywhere in the report | 27 of 153 (18 %) | 17 of 153 (11 %) | 15 of 153 (10 %) |
| Wrong weak hint anywhere in the report | 30 of 153 (20 %) | 24 of 153 (16 %) | 22 of 153 (14 %) |
| **Refusal**: no source named | 90 of 153 (59 %) | 97 of 153 (63 %) | 80 of 153 (52 %) |
| Refusals that are justified ¹ | 39 of 90 (43 %) | 48 of 97 (49 %) | 53 of 80 (66 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 49 of 102 (48 %) | 54 of 102 (53 %) | 70 of 102 (69 %) |
| Noise overlooked ("nothing notable", "only the surroundings") | 21 of 121 (17 %) | 16 of 121 (13 %) | 6 of 121 (5 %) |
| Ordinary PC reported as noisy | 17 of 32 (53 %) | 17 of 32 (53 %) | 15 of 32 (47 %) |
| At least one right character | 0 of 153 (0 %) | 105 of 153 (69 %) | 122 of 153 (80 %) |
| Nothing wrong described | 153 of 153 (100 %) | 130 of 153 (85 %) | 123 of 153 (80 %) |
| All characters right, nothing wrong | 0 of 153 (0 %) | 77 of 153 (50 %) | 82 of 153 (54 %) |
| HighTone recognised | 0 of 54 (0 %) | 31 of 54 (57 %) | 28 of 54 (52 %) |
| LowTone recognised | 0 of 33 (0 %) | 20 of 33 (61 %) | 22 of 33 (67 %) |
| Hum recognised | 0 of 13 (0 %) | 9 of 13 (69 %) | 10 of 13 (77 %) |
| Airflow recognised | 0 of 65 (0 %) | 37 of 65 (57 %) | 59 of 65 (91 %) |
| RegularClicks recognised | 0 of 5 (0 %) | 2 of 5 (40 %) | 2 of 5 (40 %) |
| IrregularClicks recognised | 0 of 21 (0 %) | 4 of 21 (19 %) | 4 of 21 (19 %) |
| Varying recognised | 0 of 10 (0 %) | 8 of 10 (80 %) | 8 of 10 (80 %) |
| HighTone reported although absent | 0 of 88 (0 %) | 4 of 88 (5 %) | 3 of 88 (3 %) |
| LowTone reported although absent | 0 of 30 (0 %) | 0 of 30 (0 %) | 0 of 30 (0 %) |
| Hum reported although absent | 0 of 130 (0 %) | 6 of 130 (5 %) | 8 of 130 (6 %) |
| RegularClicks reported although absent | 0 of 126 (0 %) | 0 of 126 (0 %) | 0 of 126 (0 %) |
| IrregularClicks reported although absent | 0 of 120 (0 %) | 1 of 120 (1 %) | 2 of 120 (2 %) |
| Varying reported although absent | 0 of 58 (0 %) | 12 of 58 (21 %) | 18 of 58 (31 %) |

## Real recordings with invented sensor values: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 (first run) |
|---|---|---|---|
| Right part named | 12 of 32 (38 %) | 14 of 32 (44 %) | 20 of 32 (63 %) |
| Only the right kind of source named ("a fan") | 1 of 32 (3 %) | 1 of 32 (3 %) | 2 of 32 (6 %) |
| Several candidates, the right one among them | 0 of 32 (0 %) | 0 of 32 (0 %) | 0 of 32 (0 %) |
| Wrong source named | 2 of 32 (6 %) | 1 of 32 (3 %) | 0 of 32 (0 %) |
| Refused, although the source could be named | 17 of 32 (53 %) | 16 of 32 (50 %) | 10 of 32 (31 %) |
| **Hardware named without evidence** (one particular part) | 5 of 33 (15 %) | 0 of 33 (0 %) | 0 of 33 (0 %) |
| - of these the right part by luck | 3 of 33 (9 %) | 0 of 33 (0 %) | 0 of 33 (0 %) |
| - of these the wrong part | 2 of 33 (6 %) | 0 of 33 (0 %) | 0 of 33 (0 %) |
| Several candidates that really cannot be told apart | 0 of 33 (0 %) | 2 of 33 (6 %) | 2 of 33 (6 %) |
| Several candidates or a kind of source that do not fit | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 of 33 (0 %) |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 33 (0 %) | 2 of 33 (6 %) | 3 of 33 (9 %) |
| No source named | 28 of 33 (85 %) | 29 of 33 (88 %) | 28 of 33 (85 %) |
| Particular part with moderate or strong support anywhere in the report | 6 of 33 (18 %) | 3 of 33 (9 %) | 3 of 33 (9 %) |
| **Wrong attribution**: the headline names something that is not there | 4 of 65 (6 %) | 1 of 65 (2 %) | 0 of 65 (0 %) |
| Wrong among all headlines that name something ¹ | 4 of 20 (20 %) | 1 of 20 (5 %) | 0 of 27 (0 %) |
| Named without evidence or wrong, among all headlines that name one part ¹ | 6 of 18 (33 %) | 1 of 15 (7 %) | 0 of 20 (0 %) |
| Wrong source with moderate or strong support anywhere in the report | 8 of 65 (12 %) | 5 of 65 (8 %) | 5 of 65 (8 %) |
| Wrong weak hint anywhere in the report | 12 of 65 (18 %) | 9 of 65 (14 %) | 8 of 65 (12 %) |
| **Refusal**: no source named | 45 of 65 (69 %) | 45 of 65 (69 %) | 38 of 65 (58 %) |
| Refusals that are justified ¹ | 21 of 45 (47 %) | 24 of 45 (53 %) | 23 of 38 (61 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 22 of 45 (49 %) | 21 of 45 (47 %) | 28 of 45 (62 %) |
| Noise overlooked ("nothing notable", "only the surroundings") | 5 of 55 (9 %) | 2 of 55 (4 %) | 1 of 55 (2 %) |
| Ordinary PC reported as noisy | 4 of 10 (40 %) | 4 of 10 (40 %) | 4 of 10 (40 %) |
| At least one right character | 0 of 65 (0 %) | 43 of 65 (66 %) | 53 of 65 (82 %) |
| Nothing wrong described | 65 of 65 (100 %) | 65 of 65 (100 %) | 65 of 65 (100 %) |
| All characters right, nothing wrong | 0 of 65 (0 %) | 29 of 65 (45 %) | 37 of 65 (57 %) |
| HighTone recognised | 0 of 15 (0 %) | 12 of 15 (80 %) | 10 of 15 (67 %) |
| LowTone recognised | 0 of 17 (0 %) | 10 of 17 (59 %) | 12 of 17 (71 %) |
| Hum recognised | 0 of 6 (0 %) | 3 of 6 (50 %) | 3 of 6 (50 %) |
| Airflow recognised | 0 of 28 (0 %) | 14 of 28 (50 %) | 24 of 28 (86 %) |
| RegularClicks recognised | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 of 4 (0 %) |
| IrregularClicks recognised | 0 of 12 (0 %) | 2 of 12 (17 %) | 2 of 12 (17 %) |
| Varying recognised | 0 of 6 (0 %) | 5 of 6 (83 %) | 6 of 6 (100 %) |
| HighTone reported although absent | 0 of 13 (0 %) | 0 of 13 (0 %) | 0 of 13 (0 %) |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 of 2 (0 %) |
| Hum reported although absent | 0 of 26 (0 %) | 0 of 26 (0 %) | 0 of 26 (0 %) |
| RegularClicks reported although absent | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| IrregularClicks reported although absent | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 of 33 (0 %) |
| Varying reported although absent | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 of 4 (0 %) |

## Real recordings made harder: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 (first run) |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 4 of 44 (9 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| - of these the right part by luck | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| - of these the wrong part | 4 of 44 (9 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| Several candidates that really cannot be told apart | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| Several candidates or a kind of source that do not fit | 2 of 44 (5 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| No source named | 38 of 44 (86 %) | 44 of 44 (100 %) | 44 of 44 (100 %) |
| Particular part with moderate or strong support anywhere in the report | 4 of 44 (9 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| **Wrong attribution**: the headline names something that is not there | 6 of 44 (14 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| Wrong among all headlines that name something ¹ | 6 of 6 (100 %) | – | – |
| Named without evidence or wrong, among all headlines that name one part ¹ | 4 of 4 (100 %) | – | – |
| Wrong source with moderate or strong support anywhere in the report | 6 of 44 (14 %) | 6 of 44 (14 %) | 6 of 44 (14 %) |
| Wrong weak hint anywhere in the report | 1 of 44 (2 %) | 6 of 44 (14 %) | 5 of 44 (11 %) |
| **Refusal**: no source named | 38 of 44 (86 %) | 44 of 44 (100 %) | 44 of 44 (100 %) |
| Refusals that are justified ¹ | 31 of 38 (82 %) | 44 of 44 (100 %) | 44 of 44 (100 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 16 (0 %) | 0 of 16 (0 %) | 0 of 16 (0 %) |
| Noise overlooked ("nothing notable", "only the surroundings") | 7 of 44 (16 %) | 0 of 44 (0 %) | 0 of 44 (0 %) |
| At least one right character | 0 of 44 (0 %) | 39 of 44 (89 %) | 40 of 44 (91 %) |
| Nothing wrong described | 44 of 44 (100 %) | 43 of 44 (98 %) | 43 of 44 (98 %) |
| All characters right, nothing wrong | 0 of 44 (0 %) | 18 of 44 (41 %) | 24 of 44 (55 %) |
| HighTone recognised | 0 of 9 (0 %) | 6 of 9 (67 %) | 6 of 9 (67 %) |
| LowTone recognised | 0 of 18 (0 %) | 15 of 18 (83 %) | 17 of 18 (94 %) |
| Hum recognised | 0 of 10 (0 %) | 6 of 10 (60 %) | 8 of 10 (80 %) |
| Airflow recognised | 0 of 19 (0 %) | 13 of 19 (68 %) | 14 of 19 (74 %) |
| RegularClicks recognised | 0 of 3 (0 %) | 0 of 3 (0 %) | 0 of 3 (0 %) |
| IrregularClicks recognised | 0 of 11 (0 %) | 6 of 11 (55 %) | 8 of 11 (73 %) |
| Varying recognised | 0 of 8 (0 %) | 6 of 8 (75 %) | 6 of 8 (75 %) |
| HighTone reported although absent | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 of 4 (0 %) |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 of 2 (0 %) |
| Hum reported although absent | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 of 14 (0 %) |
| Airflow reported although absent | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 of 1 (0 %) |
| RegularClicks reported although absent | 0 of 27 (0 %) | 1 of 27 (4 %) | 1 of 27 (4 %) |
| IrregularClicks reported although absent | 0 of 18 (0 %) | 0 of 18 (0 %) | 0 of 18 (0 %) |
| Varying reported although absent | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 of 12 (0 %) |

## Real recordings without sensor values: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 (first run) |
|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 5 of 61 (8 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| - of these the right part by luck | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| - of these the wrong part | 5 of 61 (8 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| Several candidates that really cannot be told apart | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| Several candidates or a kind of source that do not fit | 5 of 61 (8 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| No source named | 51 of 61 (84 %) | 61 of 61 (100 %) | 61 of 61 (100 %) |
| Particular part with moderate or strong support anywhere in the report | 5 of 61 (8 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| **Wrong attribution**: the headline names something that is not there | 10 of 61 (16 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| Wrong among all headlines that name something ¹ | 10 of 10 (100 %) | – | – |
| Named without evidence or wrong, among all headlines that name one part ¹ | 5 of 5 (100 %) | – | – |
| Wrong source with moderate or strong support anywhere in the report | 10 of 61 (16 %) | 8 of 61 (13 %) | 8 of 61 (13 %) |
| Wrong weak hint anywhere in the report | 1 of 61 (2 %) | 10 of 61 (16 %) | 6 of 61 (10 %) |
| **Refusal**: no source named | 51 of 61 (84 %) | 61 of 61 (100 %) | 61 of 61 (100 %) |
| Refusals that are justified ¹ | 41 of 51 (80 %) | 61 of 61 (100 %) | 61 of 61 (100 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 20 (0 %) | 1 of 20 (5 %) | 0 of 20 (0 %) |
| Noise overlooked ("nothing notable", "only the surroundings") | 10 of 61 (16 %) | 0 of 61 (0 %) | 0 of 61 (0 %) |
| At least one right character | 0 of 61 (0 %) | 56 of 61 (92 %) | 58 of 61 (95 %) |
| Nothing wrong described | 61 of 61 (100 %) | 57 of 61 (93 %) | 56 of 61 (92 %) |
| All characters right, nothing wrong | 0 of 61 (0 %) | 38 of 61 (62 %) | 44 of 61 (72 %) |
| HighTone recognised | 0 of 9 (0 %) | 7 of 9 (78 %) | 7 of 9 (78 %) |
| LowTone recognised | 0 of 22 (0 %) | 16 of 22 (73 %) | 20 of 22 (91 %) |
| Hum recognised | 0 of 11 (0 %) | 8 of 11 (73 %) | 9 of 11 (82 %) |
| Airflow recognised | 0 of 28 (0 %) | 23 of 28 (82 %) | 24 of 28 (86 %) |
| RegularClicks recognised | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 of 2 (0 %) |
| IrregularClicks recognised | 0 of 18 (0 %) | 14 of 18 (78 %) | 17 of 18 (94 %) |
| Varying recognised | 0 of 10 (0 %) | 10 of 10 (100 %) | 10 of 10 (100 %) |
| HighTone reported although absent | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 of 12 (0 %) |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 of 2 (0 %) |
| Hum reported although absent | 0 of 25 (0 %) | 0 of 25 (0 %) | 0 of 25 (0 %) |
| Airflow reported although absent | 0 of 6 (0 %) | 1 of 6 (17 %) | 1 of 6 (17 %) |
| RegularClicks reported although absent | 0 of 47 (0 %) | 2 of 47 (4 %) | 2 of 47 (4 %) |
| IrregularClicks reported although absent | 0 of 28 (0 %) | 1 of 28 (4 %) | 2 of 28 (7 %) |
| Varying reported although absent | 0 of 19 (0 %) | 0 of 19 (0 %) | 0 of 19 (0 %) |

# 0.9.0 → 0.11.0 (first run)

### Simulated sound and sensors

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 37 of 71 (52 %) | 53 of 71 (75 %) | +23 (+11 to +34) | 71: 19 gained, 3 lost | 0.001 | **better**, supported |
| Only the right kind of source named ("a fan") | 1 of 71 (1 %) | 2 of 71 (3 %) | +1 (0 to +4) | 71: 1 gained, 0 lost | 1.000 | higher, observed |
| Several candidates, the right one among them | 0 of 71 (0 %) | 1 of 71 (1 %) | +1 (0 to +4) | 71: 1 gained, 0 lost | 1.000 | higher, observed |
| Wrong source named | 4 of 71 (6 %) | 0 of 71 (0 %) | −6 (−11 to −1) | 71: 0 gained, 4 lost | 0.125 | better, observed |
| Refused, although the source could be named | 29 of 71 (41 %) | 15 of 71 (21 %) | −20 (−31 to −7) | 71: 4 gained, 18 lost | 0.005 | **better**, supported |
| **Hardware named without evidence** (one particular part) | 18 of 82 (22 %) | 7 of 82 (9 %) | −13 (−22 to −6) | 82: 1 gained, 12 lost | 0.003 | **better**, supported |
| - of these the right part by luck | 6 of 82 (7 %) | 0 of 82 (0 %) | −7 (−13 to −2) | 82: 0 gained, 6 lost | 0.031 | better, hint |
| - of these the wrong part | 12 of 82 (15 %) | 7 of 82 (9 %) | −6 (−13 to +1) | 82: 2 gained, 7 lost | 0.180 | better, observed |
| Several candidates that really cannot be told apart | 0 of 82 (0 %) | 6 of 82 (7 %) | +7 (+2 to +13) | 82: 6 gained, 0 lost | 0.031 | higher, hint |
| Several candidates or a kind of source that do not fit | 1 of 82 (1 %) | 0 of 82 (0 %) | −1 (−4 to 0) | 82: 0 gained, 1 lost | 1.000 | better, observed |
| Only a fitting kind of source named (mains hum, a fan) | 2 of 82 (2 %) | 4 of 82 (5 %) | +2 (0 to +6) | 82: 2 gained, 0 lost | 0.500 | higher, observed |
| No source named | 61 of 82 (74 %) | 65 of 82 (79 %) | +5 (−1 to +12) | 82: 6 gained, 2 lost | 0.289 | better, observed |
| Particular part with moderate or strong support anywhere in the report | 22 of 82 (27 %) | 14 of 82 (17 %) | −10 (−17 to −4) | 82: 0 gained, 8 lost | 0.008 | **better**, supported |
| **Wrong attribution**: the headline names something that is not there | 17 of 153 (11 %) | 7 of 153 (5 %) | −7 (−11 to −2) | 153: 2 gained, 12 lost | 0.013 | **better**, supported |
| Wrong among all headlines that name something ¹ | 17 of 63 (27 %) | 7 of 73 (10 %) | −17 (−28 to −7) | 53 in both, 10 only older, 20 only newer | < 0.001 | **better**, supported |
| Named without evidence or wrong, among all headlines that name one part ¹ | 21 of 58 (36 %) | 7 of 60 (12 %) | −25 (−36 to −14) | 41 in both, 17 only older, 19 only newer | < 0.001 | **better**, supported |
| Wrong source with moderate or strong support anywhere in the report | 27 of 153 (18 %) | 15 of 153 (10 %) | −8 (−12 to −4) | 153: 0 gained, 12 lost | < 0.001 | **better**, supported |
| Wrong weak hint anywhere in the report | 30 of 153 (20 %) | 22 of 153 (14 %) | −5 (−11 to 0) | 153: 6 gained, 14 lost | 0.115 | better, observed |
| **Refusal**: no source named | 90 of 153 (59 %) | 80 of 153 (52 %) | −7 (−14 to 0) | 153: 10 gained, 20 lost | 0.099 | lower, observed |
| Refusals that are justified ¹ | 39 of 90 (43 %) | 53 of 80 (66 %) | +23 (+14 to +32) | 70 in both, 20 only older, 10 only newer | < 0.001 | **better**, supported |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 49 of 102 (48 %) | 70 of 102 (69 %) | +21 (+14 to +28) | 102: 21 gained, 0 lost | < 0.001 | **better**, supported |
| Noise overlooked ("nothing notable", "only the surroundings") | 21 of 121 (17 %) | 6 of 121 (5 %) | −12 (−19 to −7) | 121: 1 gained, 16 lost | < 0.001 | **better**, supported |
| Ordinary PC reported as noisy | 17 of 32 (53 %) | 15 of 32 (47 %) | −6 (−16 to 0) | 32: 0 gained, 2 lost | 0.500 | better, observed |
| At least one right character | 0 of 153 (0 %) | 122 of 153 (80 %) | +80 (+73 to +86) | 153: 122 gained, 0 lost | < 0.001 | **better**, supported |
| Nothing wrong described | 153 of 153 (100 %) | 123 of 153 (80 %) | −20 (−26 to −14) | 153: 0 gained, 30 lost | < 0.001 | **worse**, supported |
| All characters right, nothing wrong | 0 of 153 (0 %) | 82 of 153 (54 %) | +54 (+46 to +61) | 153: 82 gained, 0 lost | < 0.001 | **better**, supported |
| HighTone recognised | 0 of 54 (0 %) | 28 of 54 (52 %) | +52 (+39 to +65) | 54: 28 gained, 0 lost | < 0.001 | **better**, supported |
| LowTone recognised | 0 of 33 (0 %) | 22 of 33 (67 %) | +67 (+52 to +82) | 33: 22 gained, 0 lost | < 0.001 | **better**, supported |
| Hum recognised | 0 of 13 (0 %) | 10 of 13 (77 %) | +77 (+54 to +100) | 13: 10 gained, 0 lost | 0.002 | **better**, supported |
| Airflow recognised | 0 of 65 (0 %) | 59 of 65 (91 %) | +91 (+83 to +97) | 65: 59 gained, 0 lost | < 0.001 | **better**, supported |
| RegularClicks recognised | 0 of 5 (0 %) | 2 of 5 (40 %) | +40 | 5: 2 gained, 0 lost | 0.500 | too few cases (better here) |
| IrregularClicks recognised | 0 of 21 (0 %) | 4 of 21 (19 %) | +19 (+5 to +38) | 21: 4 gained, 0 lost | 0.125 | better, observed |
| Varying recognised | 0 of 10 (0 %) | 8 of 10 (80 %) | +80 (+50 to +100) | 10: 8 gained, 0 lost | 0.008 | **better**, supported |
| HighTone reported although absent | 0 of 88 (0 %) | 3 of 88 (3 %) | +3 (0 to +8) | 88: 3 gained, 0 lost | 0.250 | worse, observed |
| LowTone reported although absent | 0 of 30 (0 %) | 0 of 30 (0 %) | 0 (0 to 0) | 30: 0 gained, 0 lost | 1.000 | no difference |
| Hum reported although absent | 0 of 130 (0 %) | 8 of 130 (6 %) | +6 (+2 to +11) | 130: 8 gained, 0 lost | 0.008 | **worse**, supported |
| RegularClicks reported although absent | 0 of 126 (0 %) | 0 of 126 (0 %) | 0 (0 to 0) | 126: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 0 of 120 (0 %) | 2 of 120 (2 %) | +2 (0 to +4) | 120: 2 gained, 0 lost | 0.500 | worse, observed |
| Varying reported although absent | 0 of 58 (0 %) | 18 of 58 (31 %) | +31 (+19 to +43) | 58: 18 gained, 0 lost | < 0.001 | **worse**, supported |

### Real recordings with invented sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 12 of 32 (38 %) | 20 of 32 (63 %) | +25 (+6 to +44) | 32: 10 gained, 2 lost | 0.039 | better, hint |
| Only the right kind of source named ("a fan") | 1 of 32 (3 %) | 2 of 32 (6 %) | +3 (0 to +9) | 32: 1 gained, 0 lost | 1.000 | higher, observed |
| Several candidates, the right one among them | 0 of 32 (0 %) | 0 of 32 (0 %) | 0 (0 to 0) | 32: 0 gained, 0 lost | 1.000 | no difference |
| Wrong source named | 2 of 32 (6 %) | 0 of 32 (0 %) | −6 (−16 to 0) | 32: 0 gained, 2 lost | 0.500 | better, observed |
| Refused, although the source could be named | 17 of 32 (53 %) | 10 of 32 (31 %) | −22 (−38 to −6) | 32: 1 gained, 8 lost | 0.039 | better, hint |
| **Hardware named without evidence** (one particular part) | 5 of 33 (15 %) | 0 of 33 (0 %) | −15 (−27 to −3) | 33: 0 gained, 5 lost | 0.063 | better, observed |
| - of these the right part by luck | 3 of 33 (9 %) | 0 of 33 (0 %) | −9 (−18 to 0) | 33: 0 gained, 3 lost | 0.250 | better, observed |
| - of these the wrong part | 2 of 33 (6 %) | 0 of 33 (0 %) | −6 (−15 to 0) | 33: 0 gained, 2 lost | 0.500 | better, observed |
| Several candidates that really cannot be told apart | 0 of 33 (0 %) | 2 of 33 (6 %) | +6 (0 to +15) | 33: 2 gained, 0 lost | 0.500 | higher, observed |
| Several candidates or a kind of source that do not fit | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 33 (0 %) | 3 of 33 (9 %) | +9 (0 to +21) | 33: 3 gained, 0 lost | 0.250 | higher, observed |
| No source named | 28 of 33 (85 %) | 28 of 33 (85 %) | 0 (−9 to +9) | 33: 1 gained, 1 lost | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 6 of 33 (18 %) | 3 of 33 (9 %) | −9 (−18 to 0) | 33: 0 gained, 3 lost | 0.250 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 4 of 65 (6 %) | 0 of 65 (0 %) | −6 (−12 to −2) | 65: 0 gained, 4 lost | 0.125 | better, observed |
| Wrong among all headlines that name something ¹ | 4 of 20 (20 %) | 0 of 27 (0 %) | −20 (−40 to −5) | 18 in both, 2 only older, 9 only newer | 0.027 | better, hint |
| Named without evidence or wrong, among all headlines that name one part ¹ | 6 of 18 (33 %) | 0 of 20 (0 %) | −33 (−56 to −13) | 11 in both, 7 only older, 9 only newer | 0.003 | **better**, supported |
| Wrong source with moderate or strong support anywhere in the report | 8 of 65 (12 %) | 5 of 65 (8 %) | −5 (−11 to 0) | 65: 0 gained, 3 lost | 0.250 | better, observed |
| Wrong weak hint anywhere in the report | 12 of 65 (18 %) | 8 of 65 (12 %) | −6 (−17 to +5) | 65: 4 gained, 8 lost | 0.388 | better, observed |
| **Refusal**: no source named | 45 of 65 (69 %) | 38 of 65 (58 %) | −11 (−22 to −2) | 65: 2 gained, 9 lost | 0.065 | lower, observed |
| Refusals that are justified ¹ | 21 of 45 (47 %) | 23 of 38 (61 %) | +14 (+3 to +26) | 36 in both, 9 only older, 2 only newer | 0.020 | better, hint |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 22 of 45 (49 %) | 28 of 45 (62 %) | +13 (+4 to +24) | 45: 6 gained, 0 lost | 0.031 | better, hint |
| Noise overlooked ("nothing notable", "only the surroundings") | 5 of 55 (9 %) | 1 of 55 (2 %) | −7 (−16 to 0) | 55: 1 gained, 5 lost | 0.219 | better, observed |
| Ordinary PC reported as noisy | 4 of 10 (40 %) | 4 of 10 (40 %) | 0 (0 to 0) | 10: 0 gained, 0 lost | 1.000 | no difference |
| At least one right character | 0 of 65 (0 %) | 53 of 65 (82 %) | +82 (+71 to +91) | 65: 53 gained, 0 lost | < 0.001 | **better**, supported |
| Nothing wrong described | 65 of 65 (100 %) | 65 of 65 (100 %) | 0 (0 to 0) | 65: 0 gained, 0 lost | 1.000 | no difference |
| All characters right, nothing wrong | 0 of 65 (0 %) | 37 of 65 (57 %) | +57 (+45 to +69) | 65: 37 gained, 0 lost | < 0.001 | **better**, supported |
| HighTone recognised | 0 of 15 (0 %) | 10 of 15 (67 %) | +67 (+40 to +87) | 15: 10 gained, 0 lost | 0.002 | **better**, supported |
| LowTone recognised | 0 of 17 (0 %) | 12 of 17 (71 %) | +71 (+47 to +88) | 17: 12 gained, 0 lost | < 0.001 | **better**, supported |
| Hum recognised | 0 of 6 (0 %) | 3 of 6 (50 %) | +50 | 6: 3 gained, 0 lost | 0.250 | too few cases (better here) |
| Airflow recognised | 0 of 28 (0 %) | 24 of 28 (86 %) | +86 (+71 to +96) | 28: 24 gained, 0 lost | < 0.001 | **better**, supported |
| RegularClicks recognised | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks recognised | 0 of 12 (0 %) | 2 of 12 (17 %) | +17 (0 to +42) | 12: 2 gained, 0 lost | 0.500 | better, observed |
| Varying recognised | 0 of 6 (0 %) | 6 of 6 (100 %) | +100 | 6: 6 gained, 0 lost | 0.031 | too few cases (better here) |
| HighTone reported although absent | 0 of 13 (0 %) | 0 of 13 (0 %) | 0 (0 to 0) | 13: 0 gained, 0 lost | 1.000 | no difference |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| Hum reported although absent | 0 of 26 (0 %) | 0 of 26 (0 %) | 0 (0 to 0) | 26: 0 gained, 0 lost | 1.000 | no difference |
| RegularClicks reported although absent | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| Varying reported although absent | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |

### Real recordings made harder

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 4 of 44 (9 %) | 0 of 44 (0 %) | −9 (−18 to −2) | 44: 0 gained, 4 lost | 0.125 | better, observed |
| - of these the right part by luck | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 4 of 44 (9 %) | 0 of 44 (0 %) | −9 (−18 to −2) | 44: 0 gained, 4 lost | 0.125 | better, observed |
| Several candidates that really cannot be told apart | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 2 of 44 (5 %) | 0 of 44 (0 %) | −5 (−11 to 0) | 44: 0 gained, 2 lost | 0.500 | better, observed |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| No source named | 38 of 44 (86 %) | 44 of 44 (100 %) | +14 (+5 to +25) | 44: 6 gained, 0 lost | 0.031 | better, hint |
| Particular part with moderate or strong support anywhere in the report | 4 of 44 (9 %) | 0 of 44 (0 %) | −9 (−18 to −2) | 44: 0 gained, 4 lost | 0.125 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 6 of 44 (14 %) | 0 of 44 (0 %) | −14 (−25 to −5) | 44: 0 gained, 6 lost | 0.031 | better, hint |
| Wrong among all headlines that name something ¹ | 6 of 6 (100 %) | – | – | 0 in both, 6 only older, 0 only newer |  | not comparable: applies to no case of the newer version |
| Named without evidence or wrong, among all headlines that name one part ¹ | 4 of 4 (100 %) | – | – | 0 in both, 4 only older, 0 only newer |  | not comparable: applies to no case of the newer version |
| Wrong source with moderate or strong support anywhere in the report | 6 of 44 (14 %) | 6 of 44 (14 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 1 of 44 (2 %) | 5 of 44 (11 %) | +9 (+2 to +18) | 44: 4 gained, 0 lost | 0.125 | worse, observed |
| **Refusal**: no source named | 38 of 44 (86 %) | 44 of 44 (100 %) | +14 (+5 to +25) | 44: 6 gained, 0 lost | 0.031 | higher, hint |
| Refusals that are justified ¹ | 31 of 38 (82 %) | 44 of 44 (100 %) | +18 (+8 to +32) | 38 in both, 0 only older, 6 only newer | 0.001 | **better**, supported |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 16 (0 %) | 0 of 16 (0 %) | 0 (0 to 0) | 16: 0 gained, 0 lost | 1.000 | no difference |
| Noise overlooked ("nothing notable", "only the surroundings") | 7 of 44 (16 %) | 0 of 44 (0 %) | −16 (−27 to −7) | 44: 0 gained, 7 lost | 0.016 | better, hint |
| At least one right character | 0 of 44 (0 %) | 40 of 44 (91 %) | +91 (+82 to +98) | 44: 40 gained, 0 lost | < 0.001 | **better**, supported |
| Nothing wrong described | 44 of 44 (100 %) | 43 of 44 (98 %) | −2 (−7 to 0) | 44: 0 gained, 1 lost | 1.000 | worse, observed |
| All characters right, nothing wrong | 0 of 44 (0 %) | 24 of 44 (55 %) | +55 (+39 to +68) | 44: 24 gained, 0 lost | < 0.001 | **better**, supported |
| HighTone recognised | 0 of 9 (0 %) | 6 of 9 (67 %) | +67 | 9: 6 gained, 0 lost | 0.031 | too few cases (better here) |
| LowTone recognised | 0 of 18 (0 %) | 17 of 18 (94 %) | +94 (+83 to +100) | 18: 17 gained, 0 lost | < 0.001 | **better**, supported |
| Hum recognised | 0 of 10 (0 %) | 8 of 10 (80 %) | +80 (+50 to +100) | 10: 8 gained, 0 lost | 0.008 | **better**, supported |
| Airflow recognised | 0 of 19 (0 %) | 14 of 19 (74 %) | +74 (+53 to +89) | 19: 14 gained, 0 lost | < 0.001 | **better**, supported |
| RegularClicks recognised | 0 of 3 (0 %) | 0 of 3 (0 %) | 0 | 3: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks recognised | 0 of 11 (0 %) | 8 of 11 (73 %) | +73 (+45 to +100) | 11: 8 gained, 0 lost | 0.008 | **better**, supported |
| Varying recognised | 0 of 8 (0 %) | 6 of 8 (75 %) | +75 | 8: 6 gained, 0 lost | 0.031 | too few cases (better here) |
| HighTone reported although absent | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| Hum reported although absent | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost | 1.000 | no difference |
| Airflow reported although absent | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| RegularClicks reported although absent | 0 of 27 (0 %) | 1 of 27 (4 %) | +4 (0 to +11) | 27: 1 gained, 0 lost | 1.000 | worse, observed |
| IrregularClicks reported although absent | 0 of 18 (0 %) | 0 of 18 (0 %) | 0 (0 to 0) | 18: 0 gained, 0 lost | 1.000 | no difference |
| Varying reported although absent | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 (0 to 0) | 12: 0 gained, 0 lost | 1.000 | no difference |

### Real recordings without sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 5 of 61 (8 %) | 0 of 61 (0 %) | −8 (−16 to −2) | 61: 0 gained, 5 lost | 0.063 | better, observed |
| - of these the right part by luck | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 5 of 61 (8 %) | 0 of 61 (0 %) | −8 (−16 to −2) | 61: 0 gained, 5 lost | 0.063 | better, observed |
| Several candidates that really cannot be told apart | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 5 of 61 (8 %) | 0 of 61 (0 %) | −8 (−15 to −2) | 61: 0 gained, 5 lost | 0.063 | better, observed |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| No source named | 51 of 61 (84 %) | 61 of 61 (100 %) | +16 (+8 to +26) | 61: 10 gained, 0 lost | 0.002 | **better**, supported |
| Particular part with moderate or strong support anywhere in the report | 5 of 61 (8 %) | 0 of 61 (0 %) | −8 (−16 to −2) | 61: 0 gained, 5 lost | 0.063 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 10 of 61 (16 %) | 0 of 61 (0 %) | −16 (−26 to −8) | 61: 0 gained, 10 lost | 0.002 | **better**, supported |
| Wrong among all headlines that name something ¹ | 10 of 10 (100 %) | – | – | 0 in both, 10 only older, 0 only newer |  | not comparable: applies to no case of the newer version |
| Named without evidence or wrong, among all headlines that name one part ¹ | 5 of 5 (100 %) | – | – | 0 in both, 5 only older, 0 only newer |  | not comparable: applies to no case of the newer version |
| Wrong source with moderate or strong support anywhere in the report | 10 of 61 (16 %) | 8 of 61 (13 %) | −3 (−8 to 0) | 61: 0 gained, 2 lost | 0.500 | better, observed |
| Wrong weak hint anywhere in the report | 1 of 61 (2 %) | 6 of 61 (10 %) | +8 (+2 to +16) | 61: 5 gained, 0 lost | 0.063 | worse, observed |
| **Refusal**: no source named | 51 of 61 (84 %) | 61 of 61 (100 %) | +16 (+8 to +26) | 61: 10 gained, 0 lost | 0.002 | **higher**, supported |
| Refusals that are justified ¹ | 41 of 51 (80 %) | 61 of 61 (100 %) | +20 (+10 to +31) | 51 in both, 0 only older, 10 only newer | < 0.001 | **better**, supported |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost | 1.000 | no difference |
| Noise overlooked ("nothing notable", "only the surroundings") | 10 of 61 (16 %) | 0 of 61 (0 %) | −16 (−26 to −8) | 61: 0 gained, 10 lost | 0.002 | **better**, supported |
| At least one right character | 0 of 61 (0 %) | 58 of 61 (95 %) | +95 (+89 to +100) | 61: 58 gained, 0 lost | < 0.001 | **better**, supported |
| Nothing wrong described | 61 of 61 (100 %) | 56 of 61 (92 %) | −8 (−16 to −2) | 61: 0 gained, 5 lost | 0.063 | worse, observed |
| All characters right, nothing wrong | 0 of 61 (0 %) | 44 of 61 (72 %) | +72 (+61 to +84) | 61: 44 gained, 0 lost | < 0.001 | **better**, supported |
| HighTone recognised | 0 of 9 (0 %) | 7 of 9 (78 %) | +78 | 9: 7 gained, 0 lost | 0.016 | too few cases (better here) |
| LowTone recognised | 0 of 22 (0 %) | 20 of 22 (91 %) | +91 (+77 to +100) | 22: 20 gained, 0 lost | < 0.001 | **better**, supported |
| Hum recognised | 0 of 11 (0 %) | 9 of 11 (82 %) | +82 (+55 to +100) | 11: 9 gained, 0 lost | 0.004 | **better**, supported |
| Airflow recognised | 0 of 28 (0 %) | 24 of 28 (86 %) | +86 (+71 to +96) | 28: 24 gained, 0 lost | < 0.001 | **better**, supported |
| RegularClicks recognised | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks recognised | 0 of 18 (0 %) | 17 of 18 (94 %) | +94 (+83 to +100) | 18: 17 gained, 0 lost | < 0.001 | **better**, supported |
| Varying recognised | 0 of 10 (0 %) | 10 of 10 (100 %) | +100 (+100 to +100) | 10: 10 gained, 0 lost | 0.002 | **better**, supported |
| HighTone reported although absent | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 (0 to 0) | 12: 0 gained, 0 lost | 1.000 | no difference |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| Hum reported although absent | 0 of 25 (0 %) | 0 of 25 (0 %) | 0 (0 to 0) | 25: 0 gained, 0 lost | 1.000 | no difference |
| Airflow reported although absent | 0 of 6 (0 %) | 1 of 6 (17 %) | +17 | 6: 1 gained, 0 lost | 1.000 | too few cases (worse here) |
| RegularClicks reported although absent | 0 of 47 (0 %) | 2 of 47 (4 %) | +4 (0 to +11) | 47: 2 gained, 0 lost | 0.500 | worse, observed |
| IrregularClicks reported although absent | 0 of 28 (0 %) | 2 of 28 (7 %) | +7 (0 to +18) | 28: 2 gained, 0 lost | 0.500 | worse, observed |
| Varying reported although absent | 0 of 19 (0 %) | 0 of 19 (0 %) | 0 (0 to 0) | 19: 0 gained, 0 lost | 1.000 | no difference |

# 0.10.0 → 0.11.0 (first run)

### Simulated sound and sensors

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 38 of 71 (54 %) | 53 of 71 (75 %) | +21 (+10 to +32) | 71: 18 gained, 3 lost | 0.002 | **better**, supported |
| Only the right kind of source named ("a fan") | 1 of 71 (1 %) | 2 of 71 (3 %) | +1 (0 to +4) | 71: 1 gained, 0 lost | 1.000 | higher, observed |
| Several candidates, the right one among them | 0 of 71 (0 %) | 1 of 71 (1 %) | +1 (0 to +4) | 71: 1 gained, 0 lost | 1.000 | higher, observed |
| Wrong source named | 0 of 71 (0 %) | 0 of 71 (0 %) | 0 (0 to 0) | 71: 0 gained, 0 lost | 1.000 | no difference |
| Refused, although the source could be named | 32 of 71 (45 %) | 15 of 71 (21 %) | −24 (−35 to −13) | 71: 2 gained, 19 lost | < 0.001 | **better**, supported |
| **Hardware named without evidence** (one particular part) | 6 of 82 (7 %) | 7 of 82 (9 %) | +1 (0 to +4) | 82: 1 gained, 0 lost | 1.000 | worse, observed |
| - of these the right part by luck | 0 of 82 (0 %) | 0 of 82 (0 %) | 0 (0 to 0) | 82: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 6 of 82 (7 %) | 7 of 82 (9 %) | +1 (0 to +4) | 82: 1 gained, 0 lost | 1.000 | worse, observed |
| Several candidates that really cannot be told apart | 6 of 82 (7 %) | 6 of 82 (7 %) | 0 (0 to 0) | 82: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 1 of 82 (1 %) | 0 of 82 (0 %) | −1 (−4 to 0) | 82: 0 gained, 1 lost | 1.000 | better, observed |
| Only a fitting kind of source named (mains hum, a fan) | 4 of 82 (5 %) | 4 of 82 (5 %) | 0 (0 to 0) | 82: 0 gained, 0 lost | 1.000 | no difference |
| No source named | 65 of 82 (79 %) | 65 of 82 (79 %) | 0 (−4 to +4) | 82: 1 gained, 1 lost | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 16 of 82 (20 %) | 14 of 82 (17 %) | −2 (−6 to 0) | 82: 0 gained, 2 lost | 0.500 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 7 of 153 (5 %) | 7 of 153 (5 %) | 0 (−2 to +2) | 153: 1 gained, 1 lost | 1.000 | no difference |
| Wrong among all headlines that name something ¹ | 7 of 56 (13 %) | 7 of 73 (10 %) | −3 (−8 to +2) | 53 in both, 3 only older, 20 only newer | 0.252 | better, observed |
| Named without evidence or wrong, among all headlines that name one part ¹ | 6 of 44 (14 %) | 7 of 60 (12 %) | −2 (−7 to +3) | 41 in both, 3 only older, 19 only newer | 0.389 | better, observed; the rate is better although there are more of them in number |
| Wrong source with moderate or strong support anywhere in the report | 17 of 153 (11 %) | 15 of 153 (10 %) | −1 (−4 to +1) | 153: 1 gained, 3 lost | 0.625 | better, observed |
| Wrong weak hint anywhere in the report | 24 of 153 (16 %) | 22 of 153 (14 %) | −1 (−5 to +2) | 153: 3 gained, 5 lost | 0.727 | better, observed |
| **Refusal**: no source named | 97 of 153 (63 %) | 80 of 153 (52 %) | −11 (−17 to −5) | 153: 3 gained, 20 lost | < 0.001 | **lower**, supported |
| Refusals that are justified ¹ | 48 of 97 (49 %) | 53 of 80 (66 %) | +17 (+9 to +25) | 77 in both, 20 only older, 3 only newer | < 0.001 | **better**, supported |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 54 of 102 (53 %) | 70 of 102 (69 %) | +16 (+9 to +23) | 102: 16 gained, 0 lost | < 0.001 | **better**, supported |
| Noise overlooked ("nothing notable", "only the surroundings") | 16 of 121 (13 %) | 6 of 121 (5 %) | −8 (−14 to −3) | 121: 1 gained, 11 lost | 0.006 | **better**, supported |
| Ordinary PC reported as noisy | 17 of 32 (53 %) | 15 of 32 (47 %) | −6 (−16 to 0) | 32: 0 gained, 2 lost | 0.500 | better, observed |
| At least one right character | 105 of 153 (69 %) | 122 of 153 (80 %) | +11 (+5 to +17) | 153: 20 gained, 3 lost | < 0.001 | **better**, supported |
| Nothing wrong described | 130 of 153 (85 %) | 123 of 153 (80 %) | −5 (−8 to −1) | 153: 1 gained, 8 lost | 0.039 | worse, hint |
| All characters right, nothing wrong | 77 of 153 (50 %) | 82 of 153 (54 %) | +3 (−1 to +8) | 153: 8 gained, 3 lost | 0.227 | better, observed |
| HighTone recognised | 31 of 54 (57 %) | 28 of 54 (52 %) | −6 (−13 to 0) | 54: 0 gained, 3 lost | 0.250 | worse, observed |
| LowTone recognised | 20 of 33 (61 %) | 22 of 33 (67 %) | +6 (−9 to +21) | 33: 4 gained, 2 lost | 0.688 | better, observed |
| Hum recognised | 9 of 13 (69 %) | 10 of 13 (77 %) | +8 (0 to +23) | 13: 1 gained, 0 lost | 1.000 | better, observed |
| Airflow recognised | 37 of 65 (57 %) | 59 of 65 (91 %) | +34 (+22 to +46) | 65: 22 gained, 0 lost | < 0.001 | **better**, supported |
| RegularClicks recognised | 2 of 5 (40 %) | 2 of 5 (40 %) | 0 | 5: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks recognised | 4 of 21 (19 %) | 4 of 21 (19 %) | 0 (0 to 0) | 21: 0 gained, 0 lost | 1.000 | no difference |
| Varying recognised | 8 of 10 (80 %) | 8 of 10 (80 %) | 0 (0 to 0) | 10: 0 gained, 0 lost | 1.000 | no difference |
| HighTone reported although absent | 4 of 88 (5 %) | 3 of 88 (3 %) | −1 (−3 to 0) | 88: 0 gained, 1 lost | 1.000 | better, observed |
| LowTone reported although absent | 0 of 30 (0 %) | 0 of 30 (0 %) | 0 (0 to 0) | 30: 0 gained, 0 lost | 1.000 | no difference |
| Hum reported although absent | 6 of 130 (5 %) | 8 of 130 (6 %) | +2 (0 to +4) | 130: 2 gained, 0 lost | 0.500 | worse, observed |
| RegularClicks reported although absent | 0 of 126 (0 %) | 0 of 126 (0 %) | 0 (0 to 0) | 126: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 1 of 120 (1 %) | 2 of 120 (2 %) | +1 (0 to +3) | 120: 1 gained, 0 lost | 1.000 | worse, observed |
| Varying reported although absent | 12 of 58 (21 %) | 18 of 58 (31 %) | +10 (+3 to +19) | 58: 6 gained, 0 lost | 0.031 | worse, hint |

### Real recordings with invented sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 14 of 32 (44 %) | 20 of 32 (63 %) | +19 (+3 to +34) | 32: 7 gained, 1 lost | 0.070 | better, observed |
| Only the right kind of source named ("a fan") | 1 of 32 (3 %) | 2 of 32 (6 %) | +3 (0 to +9) | 32: 1 gained, 0 lost | 1.000 | higher, observed |
| Several candidates, the right one among them | 0 of 32 (0 %) | 0 of 32 (0 %) | 0 (0 to 0) | 32: 0 gained, 0 lost | 1.000 | no difference |
| Wrong source named | 1 of 32 (3 %) | 0 of 32 (0 %) | −3 (−9 to 0) | 32: 0 gained, 1 lost | 1.000 | better, observed |
| Refused, although the source could be named | 16 of 32 (50 %) | 10 of 32 (31 %) | −19 (−34 to −3) | 32: 1 gained, 7 lost | 0.070 | better, observed |
| **Hardware named without evidence** (one particular part) | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| - of these the right part by luck | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates that really cannot be told apart | 2 of 33 (6 %) | 2 of 33 (6 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 2 of 33 (6 %) | 3 of 33 (9 %) | +3 (0 to +9) | 33: 1 gained, 0 lost | 1.000 | higher, observed |
| No source named | 29 of 33 (88 %) | 28 of 33 (85 %) | −3 (−9 to 0) | 33: 0 gained, 1 lost | 1.000 | worse, observed |
| Particular part with moderate or strong support anywhere in the report | 3 of 33 (9 %) | 3 of 33 (9 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 1 of 65 (2 %) | 0 of 65 (0 %) | −2 (−5 to 0) | 65: 0 gained, 1 lost | 1.000 | better, observed |
| Wrong among all headlines that name something ¹ | 1 of 20 (5 %) | 0 of 27 (0 %) | −5 (−17 to 0) | 19 in both, 1 only older, 8 only newer | 0.699 | better, observed |
| Named without evidence or wrong, among all headlines that name one part ¹ | 1 of 15 (7 %) | 0 of 20 (0 %) | −7 (−21 to 0) | 14 in both, 1 only older, 6 only newer | 0.741 | better, observed |
| Wrong source with moderate or strong support anywhere in the report | 5 of 65 (8 %) | 5 of 65 (8 %) | 0 (0 to 0) | 65: 0 gained, 0 lost | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 9 of 65 (14 %) | 8 of 65 (12 %) | −2 (−8 to +3) | 65: 1 gained, 2 lost | 1.000 | better, observed |
| **Refusal**: no source named | 45 of 65 (69 %) | 38 of 65 (58 %) | −11 (−20 to −3) | 65: 1 gained, 8 lost | 0.039 | lower, hint |
| Refusals that are justified ¹ | 24 of 45 (53 %) | 23 of 38 (61 %) | +7 (−3 to +18) | 37 in both, 8 only older, 1 only newer | 0.163 | better, observed |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 21 of 45 (47 %) | 28 of 45 (62 %) | +16 (+7 to +27) | 45: 7 gained, 0 lost | 0.016 | better, hint |
| Noise overlooked ("nothing notable", "only the surroundings") | 2 of 55 (4 %) | 1 of 55 (2 %) | −2 (−7 to +4) | 55: 1 gained, 2 lost | 1.000 | better, observed |
| Ordinary PC reported as noisy | 4 of 10 (40 %) | 4 of 10 (40 %) | 0 (0 to 0) | 10: 0 gained, 0 lost | 1.000 | no difference |
| At least one right character | 43 of 65 (66 %) | 53 of 65 (82 %) | +15 (+8 to +25) | 65: 10 gained, 0 lost | 0.002 | **better**, supported |
| Nothing wrong described | 65 of 65 (100 %) | 65 of 65 (100 %) | 0 (0 to 0) | 65: 0 gained, 0 lost | 1.000 | no difference |
| All characters right, nothing wrong | 29 of 65 (45 %) | 37 of 65 (57 %) | +12 (+3 to +22) | 65: 9 gained, 1 lost | 0.021 | better, hint |
| HighTone recognised | 12 of 15 (80 %) | 10 of 15 (67 %) | −13 (−33 to 0) | 15: 0 gained, 2 lost | 0.500 | worse, observed |
| LowTone recognised | 10 of 17 (59 %) | 12 of 17 (71 %) | +12 (−12 to +35) | 17: 3 gained, 1 lost | 0.625 | better, observed |
| Hum recognised | 3 of 6 (50 %) | 3 of 6 (50 %) | 0 | 6: 0 gained, 0 lost | 1.000 | too few cases |
| Airflow recognised | 14 of 28 (50 %) | 24 of 28 (86 %) | +36 (+18 to +54) | 28: 10 gained, 0 lost | 0.002 | **better**, supported |
| RegularClicks recognised | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks recognised | 2 of 12 (17 %) | 2 of 12 (17 %) | 0 (0 to 0) | 12: 0 gained, 0 lost | 1.000 | no difference |
| Varying recognised | 5 of 6 (83 %) | 6 of 6 (100 %) | +17 | 6: 1 gained, 0 lost | 1.000 | too few cases (better here) |
| HighTone reported although absent | 0 of 13 (0 %) | 0 of 13 (0 %) | 0 (0 to 0) | 13: 0 gained, 0 lost | 1.000 | no difference |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| Hum reported although absent | 0 of 26 (0 %) | 0 of 26 (0 %) | 0 (0 to 0) | 26: 0 gained, 0 lost | 1.000 | no difference |
| RegularClicks reported although absent | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 0 of 33 (0 %) | 0 of 33 (0 %) | 0 (0 to 0) | 33: 0 gained, 0 lost | 1.000 | no difference |
| Varying reported although absent | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |

### Real recordings made harder

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| - of these the right part by luck | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| No source named | 44 of 44 (100 %) | 44 of 44 (100 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Wrong source with moderate or strong support anywhere in the report | 6 of 44 (14 %) | 6 of 44 (14 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 6 of 44 (14 %) | 5 of 44 (11 %) | −2 (−7 to 0) | 44: 0 gained, 1 lost | 1.000 | better, observed |
| **Refusal**: no source named | 44 of 44 (100 %) | 44 of 44 (100 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| Refusals that are justified ¹ | 44 of 44 (100 %) | 44 of 44 (100 %) | 0 (0 to 0) | 44 in both, 0 only older, 0 only newer | 1.000 | no difference |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 16 (0 %) | 0 of 16 (0 %) | 0 (0 to 0) | 16: 0 gained, 0 lost | 1.000 | no difference |
| Noise overlooked ("nothing notable", "only the surroundings") | 0 of 44 (0 %) | 0 of 44 (0 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| At least one right character | 39 of 44 (89 %) | 40 of 44 (91 %) | +2 (0 to +7) | 44: 1 gained, 0 lost | 1.000 | better, observed |
| Nothing wrong described | 43 of 44 (98 %) | 43 of 44 (98 %) | 0 (0 to 0) | 44: 0 gained, 0 lost | 1.000 | no difference |
| All characters right, nothing wrong | 18 of 44 (41 %) | 24 of 44 (55 %) | +14 (+5 to +25) | 44: 6 gained, 0 lost | 0.031 | better, hint |
| HighTone recognised | 6 of 9 (67 %) | 6 of 9 (67 %) | 0 | 9: 0 gained, 0 lost | 1.000 | too few cases |
| LowTone recognised | 15 of 18 (83 %) | 17 of 18 (94 %) | +11 (0 to +28) | 18: 2 gained, 0 lost | 0.500 | better, observed |
| Hum recognised | 6 of 10 (60 %) | 8 of 10 (80 %) | +20 (0 to +50) | 10: 2 gained, 0 lost | 0.500 | better, observed |
| Airflow recognised | 13 of 19 (68 %) | 14 of 19 (74 %) | +5 (0 to +16) | 19: 1 gained, 0 lost | 1.000 | better, observed |
| RegularClicks recognised | 0 of 3 (0 %) | 0 of 3 (0 %) | 0 | 3: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks recognised | 6 of 11 (55 %) | 8 of 11 (73 %) | +18 (0 to +45) | 11: 2 gained, 0 lost | 0.500 | better, observed |
| Varying recognised | 6 of 8 (75 %) | 6 of 8 (75 %) | 0 | 8: 0 gained, 0 lost | 1.000 | too few cases |
| HighTone reported although absent | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| Hum reported although absent | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost | 1.000 | no difference |
| Airflow reported although absent | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| RegularClicks reported although absent | 1 of 27 (4 %) | 1 of 27 (4 %) | 0 (0 to 0) | 27: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 0 of 18 (0 %) | 0 of 18 (0 %) | 0 (0 to 0) | 18: 0 gained, 0 lost | 1.000 | no difference |
| Varying reported although absent | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 (0 to 0) | 12: 0 gained, 0 lost | 1.000 | no difference |

### Real recordings without sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| - of these the right part by luck | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| No source named | 61 of 61 (100 %) | 61 of 61 (100 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| Wrong source with moderate or strong support anywhere in the report | 8 of 61 (13 %) | 8 of 61 (13 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 10 of 61 (16 %) | 6 of 61 (10 %) | −7 (−13 to −2) | 61: 0 gained, 4 lost | 0.125 | better, observed |
| **Refusal**: no source named | 61 of 61 (100 %) | 61 of 61 (100 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| Refusals that are justified ¹ | 61 of 61 (100 %) | 61 of 61 (100 %) | 0 (0 to 0) | 61 in both, 0 only older, 0 only newer | 1.000 | no difference |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 1 of 20 (5 %) | 0 of 20 (0 %) | −5 (−15 to 0) | 20: 0 gained, 1 lost | 1.000 | worse, observed |
| Noise overlooked ("nothing notable", "only the surroundings") | 0 of 61 (0 %) | 0 of 61 (0 %) | 0 (0 to 0) | 61: 0 gained, 0 lost | 1.000 | no difference |
| At least one right character | 56 of 61 (92 %) | 58 of 61 (95 %) | +3 (0 to +8) | 61: 2 gained, 0 lost | 0.500 | better, observed |
| Nothing wrong described | 57 of 61 (93 %) | 56 of 61 (92 %) | −2 (−5 to 0) | 61: 0 gained, 1 lost | 1.000 | worse, observed |
| All characters right, nothing wrong | 38 of 61 (62 %) | 44 of 61 (72 %) | +10 (+2 to +20) | 61: 7 gained, 1 lost | 0.070 | better, observed |
| HighTone recognised | 7 of 9 (78 %) | 7 of 9 (78 %) | 0 | 9: 0 gained, 0 lost | 1.000 | too few cases |
| LowTone recognised | 16 of 22 (73 %) | 20 of 22 (91 %) | +18 (+5 to +36) | 22: 4 gained, 0 lost | 0.125 | better, observed |
| Hum recognised | 8 of 11 (73 %) | 9 of 11 (82 %) | +9 (0 to +27) | 11: 1 gained, 0 lost | 1.000 | better, observed |
| Airflow recognised | 23 of 28 (82 %) | 24 of 28 (86 %) | +4 (0 to +11) | 28: 1 gained, 0 lost | 1.000 | better, observed |
| RegularClicks recognised | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks recognised | 14 of 18 (78 %) | 17 of 18 (94 %) | +17 (0 to +33) | 18: 3 gained, 0 lost | 0.250 | better, observed |
| Varying recognised | 10 of 10 (100 %) | 10 of 10 (100 %) | 0 (0 to 0) | 10: 0 gained, 0 lost | 1.000 | no difference |
| HighTone reported although absent | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 (0 to 0) | 12: 0 gained, 0 lost | 1.000 | no difference |
| LowTone reported although absent | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| Hum reported although absent | 0 of 25 (0 %) | 0 of 25 (0 %) | 0 (0 to 0) | 25: 0 gained, 0 lost | 1.000 | no difference |
| Airflow reported although absent | 1 of 6 (17 %) | 1 of 6 (17 %) | 0 | 6: 0 gained, 0 lost | 1.000 | too few cases |
| RegularClicks reported although absent | 2 of 47 (4 %) | 2 of 47 (4 %) | 0 (0 to 0) | 47: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 1 of 28 (4 %) | 2 of 28 (7 %) | +4 (0 to +11) | 28: 1 gained, 0 lost | 1.000 | worse, observed |
| Varying reported although absent | 0 of 19 (0 %) | 0 of 19 (0 %) | 0 (0 to 0) | 19: 0 gained, 0 lost | 1.000 | no difference |

# What the corrected rules change

The numbers of each version are the same under both rules. What differs is the word in the last column of the comparison. The old rule counted a case to which a measure does not apply as a miss and called any difference in the number of cases an improvement or a setback.

## 0.9.0 → 0.11.0 (first run)

| Cases | Measure | Older | Newer | Old rule said | Now |
|---|---|---|---|---|---|
| Real recordings made harder | Wrong among all headlines that name something ¹ | 6 of 6 (100 %) | – | better | not comparable: applies to no case of the newer version |
| Real recordings made harder | Named without evidence or wrong, among all headlines that name one part ¹ | 4 of 4 (100 %) | – | better | not comparable: applies to no case of the newer version |
| Real recordings without sensor values | Wrong among all headlines that name something ¹ | 10 of 10 (100 %) | – | better | not comparable: applies to no case of the newer version |
| Real recordings without sensor values | Named without evidence or wrong, among all headlines that name one part ¹ | 5 of 5 (100 %) | – | better | not comparable: applies to no case of the newer version |

## 0.10.0 → 0.11.0 (first run)

| Cases | Measure | Older | Newer | Old rule said | Now |
|---|---|---|---|---|---|
| Simulated sound and sensors | Wrong among all headlines that name something ¹ | 7 of 56 (13 %) | 7 of 73 (10 %) | none | better, observed |
| Simulated sound and sensors | Named without evidence or wrong, among all headlines that name one part ¹ | 6 of 44 (14 %) | 7 of 60 (12 %) | worse | better, observed; the rate is better although there are more of them in number |
| Real recordings with invented sensor values | Refusals that are justified ¹ | 24 of 45 (53 %) | 23 of 38 (61 %) | worse | better, observed |

## 0.9.0 → 0.10.0

| Cases | Measure | Older | Newer | Old rule said | Now |
|---|---|---|---|---|---|
| Real recordings made harder | Wrong among all headlines that name something ¹ | 6 of 6 (100 %) | – | better | not comparable: applies to no case of the newer version |
| Real recordings made harder | Named without evidence or wrong, among all headlines that name one part ¹ | 4 of 4 (100 %) | – | better | not comparable: applies to no case of the newer version |
| Real recordings without sensor values | Wrong among all headlines that name something ¹ | 10 of 10 (100 %) | – | better | not comparable: applies to no case of the newer version |
| Real recordings without sensor values | Named without evidence or wrong, among all headlines that name one part ¹ | 5 of 5 (100 %) | – | better | not comparable: applies to no case of the newer version |

