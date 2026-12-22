# Versions 0.9.0, 0.10.0, 0.11.0, 0.12.0 on the set "test"

¹ The answers decide which cases count ("of all headlines that name a part"), so the versions have different denominators.

- **Change** is the difference of the two rates in percentage points with its 95 % interval, whatever the number of cases below them.
- **Compared** says to how many cases the measure applies in both versions, and in only one of them. Cases that one version was not run on are left out.
- **p** comes from swapping the two versions case by case (paired randomisation test; the exact sign test where the denominators are fixed). For ¹ the cases are
  also drawn anew, and the larger value counts. Cases made of the same recording, or of recordings by the same person, stay together and count as one observation.
- **supported**: unlikely by chance also after allowing for all rows of the table (share of false finds below 5 %). **hint**: unlikely by chance only when
  looked at alone. **observed**: a difference in these cases that chance produces easily. **too few**: fewer than ten cases in one version. **not
  comparable**: the numbers do not describe the same thing.

## Simulated sound and sensors: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 | 0.12.0 |
|---|---|---|---|---|
| Right part named | 30 of 58 (52 %) | 29 of 58 (50 %) | 38 of 58 (66 %) | 33 of 58 (57 %) |
| Right part named, but the sound called normal | 0 of 58 (0 %) | 0 of 58 (0 %) | 0 of 58 (0 %) | 3 of 58 (5 %) |
| Only the right kind of source named ("a fan") | 0 of 58 (0 %) | 1 of 58 (2 %) | 1 of 58 (2 %) | 0 of 58 (0 %) |
| Several candidates, the right one among them | 0 of 58 (0 %) | 0 of 58 (0 %) | 0 of 58 (0 %) | 1 of 58 (2 %) |
| Wrong source named | 4 of 58 (7 %) | 6 of 58 (10 %) | 1 of 58 (2 %) | 0 of 58 (0 %) |
| Refused, although the source could be named | 24 of 58 (41 %) | 22 of 58 (38 %) | 18 of 58 (31 %) | 21 of 58 (36 %) |
| **Hardware named without evidence** (one particular part) | 16 of 72 (22 %) | 16 of 72 (22 %) | 6 of 72 (8 %) | 2 of 72 (3 %) |
| - of these the right part by luck | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 of 72 (0 %) |
| - of these the wrong part | 16 of 72 (22 %) | 16 of 72 (22 %) | 6 of 72 (8 %) | 2 of 72 (3 %) |
| Several candidates that really cannot be told apart | 0 of 72 (0 %) | 1 of 72 (1 %) | 1 of 72 (1 %) | 1 of 72 (1 %) |
| Several candidates or a kind of source that do not fit | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 of 72 (0 %) |
| Only a fitting kind of source named (mains hum, a fan) | 5 of 72 (7 %) | 7 of 72 (10 %) | 5 of 72 (7 %) | 0 of 72 (0 %) |
| No source named | 51 of 72 (71 %) | 48 of 72 (67 %) | 60 of 72 (83 %) | 69 of 72 (96 %) |
| Particular part with moderate or strong support anywhere in the report | 23 of 72 (32 %) | 23 of 72 (32 %) | 9 of 72 (13 %) | 4 of 72 (6 %) |
| **Wrong attribution**: the headline names something that is not there | 20 of 130 (15 %) | 22 of 130 (17 %) | 7 of 130 (5 %) | 2 of 130 (2 %) |
| Wrong among all headlines that name something ¹ | 20 of 55 (36 %) | 22 of 60 (37 %) | 7 of 52 (13 %) | 2 of 35 (6 %) |
| Named without evidence or wrong, among all headlines that name one part ¹ | 20 of 50 (40 %) | 22 of 51 (43 %) | 7 of 45 (16 %) | 2 of 33 (6 %) |
| Wrong source with moderate or strong support anywhere in the report | 35 of 130 (27 %) | 34 of 130 (26 %) | 9 of 130 (7 %) | 6 of 130 (5 %) |
| Wrong weak hint anywhere in the report | 13 of 130 (10 %) | 13 of 130 (10 %) | 24 of 130 (18 %) | 17 of 130 (13 %) |
| **Refusal**: no source named | 75 of 130 (58 %) | 70 of 130 (54 %) | 78 of 130 (60 %) | 95 of 130 (73 %) |
| Refusals that are justified ¹ | 43 of 75 (57 %) | 42 of 70 (60 %) | 48 of 78 (62 %) | 61 of 95 (64 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 33 of 58 (57 %) | 32 of 58 (55 %) | 42 of 58 (72 %) | 37 of 58 (64 %) |
| Candidates per report (named or hinted at) | 0.9 (130 cases) | 1.0 (130 cases) | 0.9 (130 cases) | 0.7 (130 cases) |
| Fitting ones among all candidates ¹ | 57 of 121 (47 %) | 62 of 126 (49 %) | 69 of 112 (62 %) | 60 of 96 (63 %) |
| Noise overlooked ("nothing notable", "only the surroundings") | 7 of 85 (8 %) | 6 of 85 (7 %) | 3 of 85 (4 %) | 7 of 85 (8 %) |
| Ordinary PC reported as noisy | 20 of 45 (44 %) | 20 of 45 (44 %) | 16 of 45 (36 %) | 8 of 45 (18 %) |
| - of these with a source in the headline | 13 of 45 (29 %) | 14 of 45 (31 %) | 4 of 45 (9 %) | 0 of 45 (0 %) |
| Ordinary PC: only a remark on sounds around it | 0 of 45 (0 %) | 13 of 45 (29 %) | 14 of 45 (31 %) | 19 of 45 (42 %) |
| Healthy PC called unusual or worth watching | 27 of 53 (51 %) | 27 of 53 (51 %) | 24 of 53 (45 %) | 10 of 53 (19 %) |
| Sound that people complain about called unusual or worth watching | 65 of 72 (90 %) | 65 of 72 (90 %) | 64 of 72 (89 %) | 55 of 72 (76 %) |
| Sound that people complain about called normal | 6 of 72 (8 %) | 0 of 72 (0 %) | 3 of 72 (4 %) | 9 of 72 (13 %) |
| A judgement at all: a source named, or clearly said that all is well | 87 of 130 (67 %) | 72 of 130 (55 %) | 70 of 130 (54 %) | 63 of 130 (48 %) |
| At least one right character | – | 102 of 130 (78 %) | 119 of 130 (92 %) | 124 of 130 (95 %) |
| Nothing wrong described | – | 99 of 130 (76 %) | 78 of 130 (60 %) | 85 of 130 (65 %) |
| All characters right, nothing wrong | – | 59 of 130 (45 %) | 63 of 130 (48 %) | 71 of 130 (55 %) |
| HighTone recognised | – | 24 of 36 (67 %) | 21 of 36 (58 %) | 26 of 36 (72 %) |
| LowTone recognised | – | 12 of 17 (71 %) | 15 of 17 (88 %) | 16 of 17 (94 %) |
| Hum recognised | – | 6 of 6 (100 %) | 6 of 6 (100 %) | 6 of 6 (100 %) |
| Airflow recognised | – | 36 of 69 (52 %) | 60 of 69 (87 %) | 60 of 69 (87 %) |
| RegularClicks recognised | – | 16 of 19 (84 %) | 16 of 19 (84 %) | 17 of 19 (89 %) |
| IrregularClicks recognised | – | 17 of 17 (100 %) | 17 of 17 (100 %) | 17 of 17 (100 %) |
| Varying recognised | – | 8 of 9 (89 %) | 8 of 9 (89 %) | 7 of 9 (78 %) |
| HighTone reported although absent | – | 0 of 63 (0 %) | 0 of 63 (0 %) | 0 of 63 (0 %) |
| RegularClicks reported although absent | – | 2 of 108 (2 %) | 2 of 108 (2 %) | 2 of 108 (2 %) |
| IrregularClicks reported although absent | – | 16 of 93 (17 %) | 16 of 93 (17 %) | 16 of 93 (17 %) |
| Varying reported although absent | – | 15 of 95 (16 %) | 38 of 95 (40 %) | 29 of 95 (31 %) |

## Real recordings made harder: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 | 0.12.0 |
|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| - of these the right part by luck | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| - of these the wrong part | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| Several candidates that really cannot be told apart | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| Several candidates or a kind of source that do not fit | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| No source named | 20 of 20 (100 %) | 20 of 20 (100 %) | 20 of 20 (100 %) | 20 of 20 (100 %) |
| Particular part with moderate or strong support anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| **Wrong attribution**: the headline names something that is not there | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| Wrong source with moderate or strong support anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| Wrong weak hint anywhere in the report | 0 of 20 (0 %) | 2 of 20 (10 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| **Refusal**: no source named | 20 of 20 (100 %) | 20 of 20 (100 %) | 20 of 20 (100 %) | 20 of 20 (100 %) |
| Refusals that are justified ¹ | 19 of 20 (95 %) | 20 of 20 (100 %) | 20 of 20 (100 %) | 20 of 20 (100 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 12 (0 %) | 3 of 12 (25 %) | 0 of 12 (0 %) | 0 of 12 (0 %) |
| Candidates per report (named or hinted at) | 0.0 (20 cases) | 0.3 (20 cases) | 0.0 (20 cases) | 0.0 (20 cases) |
| Fitting ones among all candidates ¹ | – | 3 of 5 (60 %) | – | – |
| Noise overlooked ("nothing notable", "only the surroundings") | 1 of 20 (5 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| Healthy PC called unusual or worth watching | 4 of 5 (80 %) | 5 of 5 (100 %) | 5 of 5 (100 %) | 0 of 5 (0 %) |
| Sound that people complain about called unusual or worth watching | 12 of 12 (100 %) | 12 of 12 (100 %) | 12 of 12 (100 %) | 0 of 12 (0 %) |
| Sound that people complain about called normal | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 of 12 (0 %) |
| A judgement at all: a source named, or clearly said that all is well | 1 of 20 (5 %) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 of 20 (0 %) |
| At least one right character | – | 14 of 20 (70 %) | 14 of 20 (70 %) | 14 of 20 (70 %) |
| Nothing wrong described | – | 15 of 20 (75 %) | 14 of 20 (70 %) | 16 of 20 (80 %) |
| All characters right, nothing wrong | – | 6 of 20 (30 %) | 7 of 20 (35 %) | 9 of 20 (45 %) |
| HighTone recognised | – | 3 of 4 (75 %) | 3 of 4 (75 %) | 3 of 4 (75 %) |
| LowTone recognised | – | 4 of 6 (67 %) | 5 of 6 (83 %) | 5 of 6 (83 %) |
| Hum recognised | – | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 of 1 (0 %) |
| Airflow recognised | – | 4 of 7 (57 %) | 4 of 7 (57 %) | 4 of 7 (57 %) |
| RegularClicks recognised | – | 8 of 12 (67 %) | 8 of 12 (67 %) | 8 of 12 (67 %) |
| IrregularClicks recognised | – | 2 of 3 (67 %) | 2 of 3 (67 %) | 2 of 3 (67 %) |
| HighTone reported although absent | – | 0 of 8 (0 %) | 0 of 8 (0 %) | 0 of 8 (0 %) |
| LowTone reported although absent | – | 1 of 4 (25 %) | 1 of 4 (25 %) | 1 of 4 (25 %) |
| Hum reported although absent | – | 0 of 9 (0 %) | 0 of 9 (0 %) | 0 of 9 (0 %) |
| Airflow reported although absent | – | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 of 1 (0 %) |
| RegularClicks reported although absent | – | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 of 4 (0 %) |
| IrregularClicks reported although absent | – | 2 of 9 (22 %) | 4 of 9 (44 %) | 3 of 9 (33 %) |
| Varying reported although absent | – | 2 of 5 (40 %) | 2 of 5 (40 %) | 1 of 5 (20 %) |

## Real recordings with invented sensor values: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 | 0.12.0 |
|---|---|---|---|---|
| Right part named | 4 of 14 (29 %) | 4 of 14 (29 %) | 7 of 14 (50 %) | 6 of 14 (43 %) |
| Right part named, but the sound called normal | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 of 14 (0 %) | 1 of 14 (7 %) |
| Only the right kind of source named ("a fan") | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 of 14 (0 %) |
| Several candidates, the right one among them | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 of 14 (0 %) |
| Wrong source named | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 of 14 (0 %) |
| Refused, although the source could be named | 10 of 14 (71 %) | 10 of 14 (71 %) | 7 of 14 (50 %) | 7 of 14 (50 %) |
| **Hardware named without evidence** (one particular part) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| - of these the right part by luck | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| - of these the wrong part | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| Several candidates that really cannot be told apart | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| Several candidates or a kind of source that do not fit | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| No source named | 21 of 21 (100 %) | 21 of 21 (100 %) | 21 of 21 (100 %) | 21 of 21 (100 %) |
| Particular part with moderate or strong support anywhere in the report | 2 of 21 (10 %) | 2 of 21 (10 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| **Wrong attribution**: the headline names something that is not there | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 of 35 (0 %) |
| Wrong among all headlines that name something ¹ | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 of 7 (0 %) | 0 of 6 (0 %) |
| Named without evidence or wrong, among all headlines that name one part ¹ | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 of 7 (0 %) | 0 of 6 (0 %) |
| Wrong source with moderate or strong support anywhere in the report | 2 of 35 (6 %) | 2 of 35 (6 %) | 0 of 35 (0 %) | 0 of 35 (0 %) |
| Wrong weak hint anywhere in the report | 3 of 35 (9 %) | 2 of 35 (6 %) | 2 of 35 (6 %) | 2 of 35 (6 %) |
| **Refusal**: no source named | 31 of 35 (89 %) | 31 of 35 (89 %) | 28 of 35 (80 %) | 29 of 35 (83 %) |
| Refusals that are justified ¹ | 15 of 31 (48 %) | 15 of 31 (48 %) | 18 of 28 (64 %) | 20 of 29 (69 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 4 of 14 (29 %) | 4 of 14 (29 %) | 7 of 14 (50 %) | 7 of 14 (50 %) |
| Candidates per report (named or hinted at) | 0.3 (35 cases) | 0.4 (35 cases) | 0.4 (35 cases) | 0.4 (35 cases) |
| Fitting ones among all candidates ¹ | 6 of 12 (50 %) | 8 of 13 (62 %) | 10 of 13 (77 %) | 10 of 13 (77 %) |
| Noise overlooked ("nothing notable", "only the surroundings") | 2 of 25 (8 %) | 2 of 25 (8 %) | 2 of 25 (8 %) | 1 of 25 (4 %) |
| Ordinary PC reported as noisy | 6 of 10 (60 %) | 6 of 10 (60 %) | 2 of 10 (20 %) | 1 of 10 (10 %) |
| - of these with a source in the headline | 0 of 10 (0 %) | 0 of 10 (0 %) | 0 of 10 (0 %) | 0 of 10 (0 %) |
| Ordinary PC: only a remark on sounds around it | 0 of 10 (0 %) | 3 of 10 (30 %) | 6 of 10 (60 %) | 7 of 10 (70 %) |
| Healthy PC called unusual or worth watching | 9 of 14 (64 %) | 9 of 14 (64 %) | 5 of 14 (36 %) | 4 of 14 (29 %) |
| Sound that people complain about called unusual or worth watching | 15 of 16 (94 %) | 15 of 16 (94 %) | 15 of 16 (94 %) | 14 of 16 (88 %) |
| Sound that people complain about called normal | 1 of 16 (6 %) | 0 of 16 (0 %) | 0 of 16 (0 %) | 1 of 16 (6 %) |
| A judgement at all: a source named, or clearly said that all is well | 10 of 35 (29 %) | 5 of 35 (14 %) | 11 of 35 (31 %) | 11 of 35 (31 %) |
| At least one right character | – | 30 of 35 (86 %) | 32 of 35 (91 %) | 35 of 35 (100 %) |
| Nothing wrong described | – | 28 of 35 (80 %) | 27 of 35 (77 %) | 28 of 35 (80 %) |
| All characters right, nothing wrong | – | 13 of 35 (37 %) | 14 of 35 (40 %) | 18 of 35 (51 %) |
| HighTone recognised | – | 5 of 10 (50 %) | 4 of 10 (40 %) | 8 of 10 (80 %) |
| LowTone recognised | – | 4 of 7 (57 %) | 4 of 7 (57 %) | 4 of 7 (57 %) |
| Hum recognised | – | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 of 2 (0 %) |
| Airflow recognised | – | 7 of 12 (58 %) | 10 of 12 (83 %) | 10 of 12 (83 %) |
| RegularClicks recognised | – | 9 of 12 (75 %) | 9 of 12 (75 %) | 9 of 12 (75 %) |
| IrregularClicks recognised | – | 10 of 10 (100 %) | 10 of 10 (100 %) | 10 of 10 (100 %) |
| Varying recognised | – | 1 of 2 (50 %) | 2 of 2 (100 %) | 2 of 2 (100 %) |
| HighTone reported although absent | – | 0 of 17 (0 %) | 0 of 17 (0 %) | 0 of 17 (0 %) |
| RegularClicks reported although absent | – | 0 of 19 (0 %) | 0 of 19 (0 %) | 0 of 19 (0 %) |
| IrregularClicks reported although absent | – | 4 of 11 (36 %) | 4 of 11 (36 %) | 3 of 11 (27 %) |
| Varying reported although absent | – | 3 of 10 (30 %) | 5 of 10 (50 %) | 4 of 10 (40 %) |

## Real recordings without sensor values: all versions

| Measure | 0.9.0 | 0.10.0 | 0.11.0 | 0.12.0 |
|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| - of these the right part by luck | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| - of these the wrong part | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| Several candidates that really cannot be told apart | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| Several candidates or a kind of source that do not fit | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| No source named | 38 of 38 (100 %) | 38 of 38 (100 %) | 38 of 38 (100 %) | 38 of 38 (100 %) |
| Particular part with moderate or strong support anywhere in the report | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| **Wrong attribution**: the headline names something that is not there | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| Wrong source with moderate or strong support anywhere in the report | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| Wrong weak hint anywhere in the report | 1 of 38 (3 %) | 4 of 38 (11 %) | 1 of 38 (3 %) | 1 of 38 (3 %) |
| **Refusal**: no source named | 38 of 38 (100 %) | 38 of 38 (100 %) | 38 of 38 (100 %) | 38 of 38 (100 %) |
| Refusals that are justified ¹ | 30 of 38 (79 %) | 38 of 38 (100 %) | 38 of 38 (100 %) | 38 of 38 (100 %) |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 14 (0 %) | 2 of 14 (14 %) | 0 of 14 (0 %) | 0 of 14 (0 %) |
| Candidates per report (named or hinted at) | 0.0 (38 cases) | 0.2 (38 cases) | 0.0 (38 cases) | 0.0 (38 cases) |
| Fitting ones among all candidates ¹ | 0 of 1 (0 %) | 2 of 6 (33 %) | 0 of 1 (0 %) | 0 of 1 (0 %) |
| Noise overlooked ("nothing notable", "only the surroundings") | 8 of 38 (21 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| Healthy PC called unusual or worth watching | 7 of 12 (58 %) | 12 of 12 (100 %) | 12 of 12 (100 %) | 0 of 12 (0 %) |
| Sound that people complain about called unusual or worth watching | 18 of 21 (86 %) | 21 of 21 (100 %) | 21 of 21 (100 %) | 0 of 21 (0 %) |
| Sound that people complain about called normal | 3 of 21 (14 %) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| A judgement at all: a source named, or clearly said that all is well | 8 of 38 (21 %) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 of 38 (0 %) |
| At least one right character | – | 29 of 38 (76 %) | 33 of 38 (87 %) | 35 of 38 (92 %) |
| Nothing wrong described | – | 29 of 38 (76 %) | 28 of 38 (74 %) | 31 of 38 (82 %) |
| All characters right, nothing wrong | – | 15 of 38 (39 %) | 20 of 38 (53 %) | 23 of 38 (61 %) |
| HighTone recognised | – | 5 of 6 (83 %) | 5 of 6 (83 %) | 5 of 6 (83 %) |
| LowTone recognised | – | 4 of 5 (80 %) | 5 of 5 (100 %) | 5 of 5 (100 %) |
| Hum recognised | – | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 of 1 (0 %) |
| Airflow recognised | – | 10 of 13 (77 %) | 12 of 13 (92 %) | 12 of 13 (92 %) |
| RegularClicks recognised | – | 11 of 20 (55 %) | 11 of 20 (55 %) | 13 of 20 (65 %) |
| IrregularClicks recognised | – | 5 of 8 (63 %) | 8 of 8 (100 %) | 8 of 8 (100 %) |
| Varying recognised | – | 2 of 2 (100 %) | 2 of 2 (100 %) | 2 of 2 (100 %) |
| HighTone reported although absent | – | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 of 21 (0 %) |
| LowTone reported although absent | – | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 of 12 (0 %) |
| Hum reported although absent | – | 1 of 26 (4 %) | 1 of 26 (4 %) | 1 of 26 (4 %) |
| Airflow reported although absent | – | 0 of 5 (0 %) | 0 of 5 (0 %) | 0 of 5 (0 %) |
| RegularClicks reported although absent | – | 0 of 13 (0 %) | 0 of 13 (0 %) | 0 of 13 (0 %) |
| IrregularClicks reported although absent | – | 3 of 19 (16 %) | 4 of 19 (21 %) | 3 of 19 (16 %) |
| Varying reported although absent | – | 7 of 12 (58 %) | 7 of 12 (58 %) | 4 of 12 (33 %) |

# 0.9.0 → 0.12.0

### Simulated sound and sensors

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 30 of 58 (52 %) | 33 of 58 (57 %) | +5 (−5 to +17) | 58: 7 gained, 4 lost | 0.549 | better, observed |
| Right part named, but the sound called normal | 0 of 58 (0 %) | 3 of 58 (5 %) | +5 (0 to +12) | 58: 3 gained, 0 lost | 0.250 | higher, observed |
| Only the right kind of source named ("a fan") | 0 of 58 (0 %) | 0 of 58 (0 %) | 0 (0 to 0) | 58: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates, the right one among them | 0 of 58 (0 %) | 1 of 58 (2 %) | +2 (0 to +5) | 58: 1 gained, 0 lost | 1.000 | higher, observed |
| Wrong source named | 4 of 58 (7 %) | 0 of 58 (0 %) | −7 (−14 to −2) | 58: 0 gained, 4 lost | 0.125 | better, observed |
| Refused, although the source could be named | 24 of 58 (41 %) | 21 of 58 (36 %) | −5 (−17 to +7) | 58: 5 gained, 8 lost | 0.581 | better, observed |
| **Hardware named without evidence** (one particular part) | 16 of 72 (22 %) | 2 of 72 (3 %) | −19 (−29 to −10) | 72: 1 gained, 15 lost | < 0.001 | **better**, supported |
| - of these the right part by luck | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 (0 to 0) | 72: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 16 of 72 (22 %) | 2 of 72 (3 %) | −19 (−29 to −10) | 72: 1 gained, 15 lost | < 0.001 | **better**, supported |
| Several candidates that really cannot be told apart | 0 of 72 (0 %) | 1 of 72 (1 %) | +1 (0 to +4) | 72: 1 gained, 0 lost | 1.000 | higher, observed |
| Several candidates or a kind of source that do not fit | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 (0 to 0) | 72: 0 gained, 0 lost | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 5 of 72 (7 %) | 0 of 72 (0 %) | −7 (−14 to −1) | 72: 0 gained, 5 lost | 0.063 | lower, observed |
| No source named | 51 of 72 (71 %) | 69 of 72 (96 %) | +25 (+14 to +36) | 72: 19 gained, 1 lost | < 0.001 | **better**, supported |
| Particular part with moderate or strong support anywhere in the report | 23 of 72 (32 %) | 4 of 72 (6 %) | −26 (−38 to −17) | 72: 0 gained, 19 lost | < 0.001 | **better**, supported |
| **Wrong attribution**: the headline names something that is not there | 20 of 130 (15 %) | 2 of 130 (2 %) | −14 (−20 to −8) | 130: 1 gained, 19 lost | < 0.001 | **better**, supported |
| Wrong among all headlines that name something ¹ | 20 of 55 (36 %) | 2 of 35 (6 %) | −31 (−44 to −18) | 28 in both, 27 only older, 7 only newer | < 0.001 | **better**, supported |
| Named without evidence or wrong, among all headlines that name one part ¹ | 20 of 50 (40 %) | 2 of 33 (6 %) | −34 (−48 to −20) | 26 in both, 24 only older, 7 only newer | < 0.001 | **better**, supported |
| Wrong source with moderate or strong support anywhere in the report | 35 of 130 (27 %) | 6 of 130 (5 %) | −22 (−29 to −15) | 130: 0 gained, 29 lost | < 0.001 | **better**, supported |
| Wrong weak hint anywhere in the report | 13 of 130 (10 %) | 17 of 130 (13 %) | +3 (−5 to +11) | 130: 14 gained, 10 lost | 0.543 | worse, observed |
| **Refusal**: no source named | 75 of 130 (58 %) | 95 of 130 (73 %) | +15 (+7 to +24) | 130: 27 gained, 7 lost | 0.001 | **higher**, supported |
| Refusals that are justified ¹ | 43 of 75 (57 %) | 61 of 95 (64 %) | +7 (−2 to +16) | 68 in both, 7 only older, 27 only newer | 0.157 | better, observed; the rate is better although there are more of them in number |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 33 of 58 (57 %) | 37 of 58 (64 %) | +7 (−3 to +19) | 58: 8 gained, 4 lost | 0.388 | better, observed |
| Candidates per report (named or hinted at) | 0.9 (130 cases) | 0.7 (130 cases) | −0.2 (−0.3 to −0.1) | 130: 10 gained, 28 lost | 0.002 | **lower**, supported |
| Fitting ones among all candidates ¹ | 57 of 121 (47 %) | 60 of 96 (63 %) | +15 (+8 to +23) | 60 in both, 19 only older, 4 only newer | < 0.001 | **better**, supported |
| Noise overlooked ("nothing notable", "only the surroundings") | 7 of 85 (8 %) | 7 of 85 (8 %) | 0 (−8 to +8) | 85: 7 gained, 7 lost | 1.000 | no difference |
| Ordinary PC reported as noisy | 20 of 45 (44 %) | 8 of 45 (18 %) | −27 (−40 to −13) | 45: 0 gained, 12 lost | < 0.001 | **better**, supported |
| - of these with a source in the headline | 13 of 45 (29 %) | 0 of 45 (0 %) | −29 (−42 to −16) | 45: 0 gained, 13 lost | < 0.001 | **better**, supported |
| Ordinary PC: only a remark on sounds around it | 0 of 45 (0 %) | 19 of 45 (42 %) | +42 (+29 to +58) | 45: 19 gained, 0 lost | < 0.001 | **higher**, supported |
| Healthy PC called unusual or worth watching | 27 of 53 (51 %) | 10 of 53 (19 %) | −32 (−45 to −21) | 53: 0 gained, 17 lost | < 0.001 | **better**, supported |
| Sound that people complain about called unusual or worth watching | 65 of 72 (90 %) | 55 of 72 (76 %) | −14 (−24 to −6) | 72: 2 gained, 12 lost | 0.013 | **worse**, supported |
| Sound that people complain about called normal | 6 of 72 (8 %) | 9 of 72 (13 %) | +4 (−4 to +13) | 72: 7 gained, 4 lost | 0.549 | worse, observed |
| A judgement at all: a source named, or clearly said that all is well | 87 of 130 (67 %) | 63 of 130 (48 %) | −18 (−28 to −9) | 130: 9 gained, 33 lost | < 0.001 | **lower**, supported |
| At least one right character | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| Nothing wrong described | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| All characters right, nothing wrong | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| HighTone recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| LowTone recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Hum recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Airflow recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| RegularClicks recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| IrregularClicks recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Varying recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| HighTone reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| RegularClicks reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| IrregularClicks reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Varying reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |

### Real recordings made harder

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| No source named | 20 of 20 (100 %) | 20 of 20 (100 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Wrong source with moderate or strong support anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| **Refusal**: no source named | 20 of 20 (100 %) | 20 of 20 (100 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Refusals that are justified ¹ | 19 of 20 (95 %) | 20 of 20 (100 %) | +5 (0 to +18) | 20 in both, 0 only older, 0 only newer; 14 independent | 1.000 | better, observed |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 | 12: 0 gained, 0 lost; 8 independent | 1.000 | no difference |
| Candidates per report (named or hinted at) | 0.0 (20 cases) | 0.0 (20 cases) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Noise overlooked ("nothing notable", "only the surroundings") | 1 of 20 (5 %) | 0 of 20 (0 %) | −5 (−18 to 0) | 20: 0 gained, 1 lost; 14 independent | 1.000 | better, observed |
| Healthy PC called unusual or worth watching | 4 of 5 (80 %) | 0 of 5 (0 %) | −80 | 5: 0 gained, 4 lost; 4 independent | 0.250 | too few cases (better here) |
| Sound that people complain about called unusual or worth watching | 12 of 12 (100 %) | 0 of 12 (0 %) | −100 | 12: 0 gained, 12 lost; 9 independent | 0.004 | worse, hint |
| Sound that people complain about called normal | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 | 12: 0 gained, 0 lost; 9 independent | 1.000 | no difference |
| A judgement at all: a source named, or clearly said that all is well | 1 of 20 (5 %) | 0 of 20 (0 %) | −5 (−18 to 0) | 20: 0 gained, 1 lost; 14 independent | 1.000 | lower, observed |
| At least one right character | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| Nothing wrong described | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| All characters right, nothing wrong | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| HighTone recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| LowTone recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Hum recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Airflow recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| RegularClicks recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| IrregularClicks recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| HighTone reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| LowTone reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Hum reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Airflow reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| RegularClicks reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| IrregularClicks reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Varying reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |

### Real recordings with invented sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 4 of 14 (29 %) | 6 of 14 (43 %) | +14 (−13 to +42) | 14: 3 gained, 1 lost; 11 independent | 0.625 | better, observed |
| Right part named, but the sound called normal | 0 of 14 (0 %) | 1 of 14 (7 %) | +7 (0 to +25) | 14: 1 gained, 0 lost; 11 independent | 1.000 | higher, observed |
| Only the right kind of source named ("a fan") | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Several candidates, the right one among them | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Wrong source named | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Refused, although the source could be named | 10 of 14 (71 %) | 7 of 14 (50 %) | −21 (−53 to +8) | 14: 1 gained, 4 lost; 11 independent | 0.375 | better, observed |
| **Hardware named without evidence** (one particular part) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| No source named | 21 of 21 (100 %) | 21 of 21 (100 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 2 of 21 (10 %) | 0 of 21 (0 %) | −10 (−22 to 0) | 21: 0 gained, 2 lost; 16 independent | 0.500 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 (0 to 0) | 35: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| Wrong among all headlines that name something ¹ | 0 of 4 (0 %) | 0 of 6 (0 %) | 0 | 3 in both, 1 only older, 3 only newer; 6 independent | 1.000 | too few cases |
| Named without evidence or wrong, among all headlines that name one part ¹ | 0 of 4 (0 %) | 0 of 6 (0 %) | 0 | 3 in both, 1 only older, 3 only newer; 6 independent | 1.000 | too few cases |
| Wrong source with moderate or strong support anywhere in the report | 2 of 35 (6 %) | 0 of 35 (0 %) | −6 (−14 to 0) | 35: 0 gained, 2 lost; 20 independent | 0.500 | better, observed |
| Wrong weak hint anywhere in the report | 3 of 35 (9 %) | 2 of 35 (6 %) | −3 (−15 to +6) | 35: 1 gained, 2 lost; 20 independent | 1.000 | better, observed |
| **Refusal**: no source named | 31 of 35 (89 %) | 29 of 35 (83 %) | −6 (−19 to +5) | 35: 1 gained, 3 lost; 20 independent | 0.625 | lower, observed |
| Refusals that are justified ¹ | 15 of 31 (48 %) | 20 of 29 (69 %) | +21 (+5 to +35) | 28 in both, 3 only older, 1 only newer; 19 independent | 0.035 | better, hint |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 4 of 14 (29 %) | 7 of 14 (50 %) | +21 (−8 to +53) | 14: 4 gained, 1 lost; 11 independent | 0.375 | better, observed |
| Candidates per report (named or hinted at) | 0.3 (35 cases) | 0.4 (35 cases) | 0 (−0.2 to +0.2) | 35: 5 gained, 4 lost; 20 independent | 1.000 | higher, observed |
| Fitting ones among all candidates ¹ | 6 of 12 (50 %) | 10 of 13 (77 %) | +27 (+4 to +67) | 5 in both, 3 only older, 4 only newer; 10 independent | 0.027 | better, hint |
| Noise overlooked ("nothing notable", "only the surroundings") | 2 of 25 (8 %) | 1 of 25 (4 %) | −4 (−20 to +9) | 25: 1 gained, 2 lost; 17 independent | 1.000 | better, observed |
| Ordinary PC reported as noisy | 6 of 10 (60 %) | 1 of 10 (10 %) | −50 | 10: 0 gained, 5 lost; 9 independent | 0.125 | better, observed |
| - of these with a source in the headline | 0 of 10 (0 %) | 0 of 10 (0 %) | 0 | 10: 0 gained, 0 lost; 9 independent | 1.000 | no difference |
| Ordinary PC: only a remark on sounds around it | 0 of 10 (0 %) | 7 of 10 (70 %) | +70 | 10: 7 gained, 0 lost; 9 independent | 0.016 | higher, hint |
| Healthy PC called unusual or worth watching | 9 of 14 (64 %) | 4 of 14 (29 %) | −36 (−71 to +8) | 14: 1 gained, 6 lost; 11 independent | 0.313 | better, observed |
| Sound that people complain about called unusual or worth watching | 15 of 16 (94 %) | 14 of 16 (88 %) | −6 (−25 to 0) | 16: 0 gained, 1 lost; 11 independent | 1.000 | worse, observed |
| Sound that people complain about called normal | 1 of 16 (6 %) | 1 of 16 (6 %) | 0 (0 to 0) | 16: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| A judgement at all: a source named, or clearly said that all is well | 10 of 35 (29 %) | 11 of 35 (31 %) | +3 (−13 to +18) | 35: 5 gained, 4 lost; 20 independent | 1.000 | higher, observed |
| At least one right character | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| Nothing wrong described | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| All characters right, nothing wrong | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| HighTone recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| LowTone recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Hum recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Airflow recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| RegularClicks recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| IrregularClicks recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Varying recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| HighTone reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| RegularClicks reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| IrregularClicks reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Varying reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |

### Real recordings without sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| No source named | 38 of 38 (100 %) | 38 of 38 (100 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Wrong source with moderate or strong support anywhere in the report | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 1 of 38 (3 %) | 1 of 38 (3 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| **Refusal**: no source named | 38 of 38 (100 %) | 38 of 38 (100 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Refusals that are justified ¹ | 30 of 38 (79 %) | 38 of 38 (100 %) | +21 (+10 to +32) | 38 in both, 0 only older, 0 only newer; 30 independent | 0.008 | **better**, supported |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 12 independent | 1.000 | no difference |
| Candidates per report (named or hinted at) | 0.0 (38 cases) | 0.0 (38 cases) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Fitting ones among all candidates ¹ | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1 in both, 0 only older, 0 only newer | 1.000 | too few cases |
| Noise overlooked ("nothing notable", "only the surroundings") | 8 of 38 (21 %) | 0 of 38 (0 %) | −21 (−32 to −10) | 38: 0 gained, 8 lost; 30 independent | 0.008 | **better**, supported |
| Healthy PC called unusual or worth watching | 7 of 12 (58 %) | 0 of 12 (0 %) | −58 (−83 to −33) | 12: 0 gained, 7 lost; 11 independent | 0.016 | better, hint |
| Sound that people complain about called unusual or worth watching | 18 of 21 (86 %) | 0 of 21 (0 %) | −86 (−100 to −70) | 21: 0 gained, 18 lost; 20 independent | < 0.001 | **worse**, supported |
| Sound that people complain about called normal | 3 of 21 (14 %) | 0 of 21 (0 %) | −14 (−30 to 0) | 21: 0 gained, 3 lost; 20 independent | 0.250 | better, observed |
| A judgement at all: a source named, or clearly said that all is well | 8 of 38 (21 %) | 0 of 38 (0 %) | −21 (−32 to −10) | 38: 0 gained, 8 lost; 30 independent | 0.008 | **lower**, supported |
| At least one right character | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| Nothing wrong described | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| All characters right, nothing wrong | – | – | – | 0: 0 gained, 0 lost |  | not comparable: no case was run with both versions |
| HighTone recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| LowTone recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Hum recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Airflow recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| RegularClicks recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| IrregularClicks recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Varying recognised | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| HighTone reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| LowTone reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Hum reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Airflow reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| RegularClicks reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| IrregularClicks reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |
| Varying reported although absent | – | – | – | 0: 0 gained, 0 lost |  | not comparable: applies to no case |

# 0.10.0 → 0.12.0

### Simulated sound and sensors

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 29 of 58 (50 %) | 33 of 58 (57 %) | +7 (−3 to +17) | 58: 7 gained, 3 lost | 0.344 | better, observed |
| Right part named, but the sound called normal | 0 of 58 (0 %) | 3 of 58 (5 %) | +5 (0 to +12) | 58: 3 gained, 0 lost | 0.250 | higher, observed |
| Only the right kind of source named ("a fan") | 1 of 58 (2 %) | 0 of 58 (0 %) | −2 (−5 to 0) | 58: 0 gained, 1 lost | 1.000 | lower, observed |
| Several candidates, the right one among them | 0 of 58 (0 %) | 1 of 58 (2 %) | +2 (0 to +5) | 58: 1 gained, 0 lost | 1.000 | higher, observed |
| Wrong source named | 6 of 58 (10 %) | 0 of 58 (0 %) | −10 (−19 to −3) | 58: 0 gained, 6 lost | 0.031 | better, hint |
| Refused, although the source could be named | 22 of 58 (38 %) | 21 of 58 (36 %) | −2 (−14 to +10) | 58: 6 gained, 7 lost | 1.000 | better, observed |
| **Hardware named without evidence** (one particular part) | 16 of 72 (22 %) | 2 of 72 (3 %) | −19 (−29 to −10) | 72: 1 gained, 15 lost | < 0.001 | **better**, supported |
| - of these the right part by luck | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 (0 to 0) | 72: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 16 of 72 (22 %) | 2 of 72 (3 %) | −19 (−29 to −10) | 72: 1 gained, 15 lost | < 0.001 | **better**, supported |
| Several candidates that really cannot be told apart | 1 of 72 (1 %) | 1 of 72 (1 %) | 0 (0 to 0) | 72: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 (0 to 0) | 72: 0 gained, 0 lost | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 7 of 72 (10 %) | 0 of 72 (0 %) | −10 (−17 to −4) | 72: 0 gained, 7 lost | 0.016 | **lower**, supported |
| No source named | 48 of 72 (67 %) | 69 of 72 (96 %) | +29 (+18 to +40) | 72: 22 gained, 1 lost | < 0.001 | **better**, supported |
| Particular part with moderate or strong support anywhere in the report | 23 of 72 (32 %) | 4 of 72 (6 %) | −26 (−38 to −17) | 72: 0 gained, 19 lost | < 0.001 | **better**, supported |
| **Wrong attribution**: the headline names something that is not there | 22 of 130 (17 %) | 2 of 130 (2 %) | −15 (−22 to −9) | 130: 1 gained, 21 lost | < 0.001 | **better**, supported |
| Wrong among all headlines that name something ¹ | 22 of 60 (37 %) | 2 of 35 (6 %) | −31 (−44 to −18) | 29 in both, 31 only older, 6 only newer | < 0.001 | **better**, supported |
| Named without evidence or wrong, among all headlines that name one part ¹ | 22 of 51 (43 %) | 2 of 33 (6 %) | −37 (−52 to −23) | 27 in both, 24 only older, 6 only newer | < 0.001 | **better**, supported |
| Wrong source with moderate or strong support anywhere in the report | 34 of 130 (26 %) | 6 of 130 (5 %) | −22 (−29 to −15) | 130: 0 gained, 28 lost | < 0.001 | **better**, supported |
| Wrong weak hint anywhere in the report | 13 of 130 (10 %) | 17 of 130 (13 %) | +3 (−3 to +10) | 130: 11 gained, 7 lost | 0.485 | worse, observed |
| **Refusal**: no source named | 70 of 130 (54 %) | 95 of 130 (73 %) | +19 (+11 to +28) | 130: 31 gained, 6 lost | < 0.001 | **higher**, supported |
| Refusals that are justified ¹ | 42 of 70 (60 %) | 61 of 95 (64 %) | +4 (−5 to +14) | 64 in both, 6 only older, 31 only newer | 0.390 | better, observed; the rate is better although there are more of them in number |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 32 of 58 (55 %) | 37 of 58 (64 %) | +9 (−2 to +19) | 58: 8 gained, 3 lost | 0.227 | better, observed |
| Candidates per report (named or hinted at) | 1.0 (130 cases) | 0.7 (130 cases) | −0.2 (−0.3 to −0.1) | 130: 8 gained, 31 lost | < 0.001 | **lower**, supported |
| Fitting ones among all candidates ¹ | 62 of 126 (49 %) | 60 of 96 (63 %) | +13 (+7 to +20) | 59 in both, 19 only older, 5 only newer | < 0.001 | **better**, supported |
| Noise overlooked ("nothing notable", "only the surroundings") | 6 of 85 (7 %) | 7 of 85 (8 %) | +1 (−7 to +9) | 85: 7 gained, 6 lost | 1.000 | worse, observed |
| Ordinary PC reported as noisy | 20 of 45 (44 %) | 8 of 45 (18 %) | −27 (−40 to −13) | 45: 0 gained, 12 lost | < 0.001 | **better**, supported |
| - of these with a source in the headline | 14 of 45 (31 %) | 0 of 45 (0 %) | −31 (−44 to −18) | 45: 0 gained, 14 lost | < 0.001 | **better**, supported |
| Ordinary PC: only a remark on sounds around it | 13 of 45 (29 %) | 19 of 45 (42 %) | +13 (+4 to +24) | 45: 6 gained, 0 lost | 0.031 | higher, hint |
| Healthy PC called unusual or worth watching | 27 of 53 (51 %) | 10 of 53 (19 %) | −32 (−45 to −21) | 53: 0 gained, 17 lost | < 0.001 | **better**, supported |
| Sound that people complain about called unusual or worth watching | 65 of 72 (90 %) | 55 of 72 (76 %) | −14 (−24 to −6) | 72: 2 gained, 12 lost | 0.013 | **worse**, supported |
| Sound that people complain about called normal | 0 of 72 (0 %) | 9 of 72 (13 %) | +13 (+6 to +21) | 72: 9 gained, 0 lost | 0.004 | **worse**, supported |
| A judgement at all: a source named, or clearly said that all is well | 72 of 130 (55 %) | 63 of 130 (48 %) | −7 (−15 to +2) | 130: 12 gained, 21 lost | 0.161 | lower, observed |
| At least one right character | 102 of 130 (78 %) | 124 of 130 (95 %) | +17 (+10 to +24) | 130: 23 gained, 1 lost | < 0.001 | **better**, supported |
| Nothing wrong described | 99 of 130 (76 %) | 85 of 130 (65 %) | −11 (−18 to −5) | 130: 3 gained, 17 lost | 0.003 | **worse**, supported |
| All characters right, nothing wrong | 59 of 130 (45 %) | 71 of 130 (55 %) | +9 (+2 to +17) | 130: 20 gained, 8 lost | 0.037 | better, hint |
| HighTone recognised | 24 of 36 (67 %) | 26 of 36 (72 %) | +6 (0 to +14) | 36: 2 gained, 0 lost | 0.500 | better, observed |
| LowTone recognised | 12 of 17 (71 %) | 16 of 17 (94 %) | +24 (+6 to +47) | 17: 4 gained, 0 lost | 0.125 | better, observed |
| Hum recognised | 6 of 6 (100 %) | 6 of 6 (100 %) | 0 | 6: 0 gained, 0 lost | 1.000 | too few cases |
| Airflow recognised | 36 of 69 (52 %) | 60 of 69 (87 %) | +35 (+25 to +46) | 69: 24 gained, 0 lost | < 0.001 | **better**, supported |
| RegularClicks recognised | 16 of 19 (84 %) | 17 of 19 (89 %) | +5 (0 to +16) | 19: 1 gained, 0 lost | 1.000 | better, observed |
| IrregularClicks recognised | 17 of 17 (100 %) | 17 of 17 (100 %) | 0 (0 to 0) | 17: 0 gained, 0 lost | 1.000 | no difference |
| Varying recognised | 8 of 9 (89 %) | 7 of 9 (78 %) | −11 | 9: 0 gained, 1 lost | 1.000 | too few cases (worse here) |
| HighTone reported although absent | 0 of 63 (0 %) | 0 of 63 (0 %) | 0 (0 to 0) | 63: 0 gained, 0 lost | 1.000 | no difference |
| RegularClicks reported although absent | 2 of 108 (2 %) | 2 of 108 (2 %) | 0 (0 to 0) | 108: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 16 of 93 (17 %) | 16 of 93 (17 %) | 0 (−3 to +3) | 93: 1 gained, 1 lost | 1.000 | no difference |
| Varying reported although absent | 15 of 95 (16 %) | 29 of 95 (31 %) | +15 (+6 to +23) | 95: 17 gained, 3 lost | 0.003 | **worse**, supported |

### Real recordings made harder

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| No source named | 20 of 20 (100 %) | 20 of 20 (100 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Wrong source with moderate or strong support anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 2 of 20 (10 %) | 0 of 20 (0 %) | −10 (−21 to 0) | 20: 0 gained, 2 lost; 14 independent | 0.500 | better, observed |
| **Refusal**: no source named | 20 of 20 (100 %) | 20 of 20 (100 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Refusals that are justified ¹ | 20 of 20 (100 %) | 20 of 20 (100 %) | 0 (0 to 0) | 20 in both, 0 only older, 0 only newer; 14 independent | 1.000 | no difference |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 3 of 12 (25 %) | 0 of 12 (0 %) | −25 | 12: 0 gained, 3 lost; 8 independent | 1.000 | worse, observed |
| Candidates per report (named or hinted at) | 0.3 (20 cases) | 0.0 (20 cases) | −0.3 (−0.5 to 0) | 20: 0 gained, 5 lost; 14 independent | 0.250 | lower, observed |
| Fitting ones among all candidates ¹ | 3 of 5 (60 %) | – | – | 0 in both, 5 only older, 0 only newer; 3 independent |  | not comparable: applies to no case of the newer version |
| Noise overlooked ("nothing notable", "only the surroundings") | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Healthy PC called unusual or worth watching | 5 of 5 (100 %) | 0 of 5 (0 %) | −100 | 5: 0 gained, 5 lost; 4 independent | 0.125 | too few cases (better here) |
| Sound that people complain about called unusual or worth watching | 12 of 12 (100 %) | 0 of 12 (0 %) | −100 | 12: 0 gained, 12 lost; 9 independent | 0.004 | worse, hint |
| Sound that people complain about called normal | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 | 12: 0 gained, 0 lost; 9 independent | 1.000 | no difference |
| A judgement at all: a source named, or clearly said that all is well | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| At least one right character | 14 of 20 (70 %) | 14 of 20 (70 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Nothing wrong described | 15 of 20 (75 %) | 16 of 20 (80 %) | +5 (−10 to +25) | 20: 2 gained, 1 lost; 14 independent | 1.000 | better, observed |
| All characters right, nothing wrong | 6 of 20 (30 %) | 9 of 20 (45 %) | +15 (0 to +33) | 20: 3 gained, 0 lost; 14 independent | 0.250 | better, observed |
| HighTone recognised | 3 of 4 (75 %) | 3 of 4 (75 %) | 0 | 4: 0 gained, 0 lost; 3 independent | 1.000 | too few cases |
| LowTone recognised | 4 of 6 (67 %) | 5 of 6 (83 %) | +17 | 6: 1 gained, 0 lost; 5 independent | 1.000 | too few cases (better here) |
| Hum recognised | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| Airflow recognised | 4 of 7 (57 %) | 4 of 7 (57 %) | 0 | 7: 0 gained, 0 lost; 6 independent | 1.000 | too few cases |
| RegularClicks recognised | 8 of 12 (67 %) | 8 of 12 (67 %) | 0 | 12: 0 gained, 0 lost; 9 independent | 1.000 | no difference |
| IrregularClicks recognised | 2 of 3 (67 %) | 2 of 3 (67 %) | 0 | 3: 0 gained, 0 lost; 2 independent | 1.000 | too few cases |
| HighTone reported although absent | 0 of 8 (0 %) | 0 of 8 (0 %) | 0 | 8: 0 gained, 0 lost; 7 independent | 1.000 | too few cases |
| LowTone reported although absent | 1 of 4 (25 %) | 1 of 4 (25 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |
| Hum reported although absent | 0 of 9 (0 %) | 0 of 9 (0 %) | 0 | 9: 0 gained, 0 lost; 7 independent | 1.000 | too few cases |
| Airflow reported although absent | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| RegularClicks reported although absent | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks reported although absent | 2 of 9 (22 %) | 3 of 9 (33 %) | +11 | 9: 2 gained, 1 lost; 7 independent | 1.000 | too few cases (worse here) |
| Varying reported although absent | 2 of 5 (40 %) | 1 of 5 (20 %) | −20 | 5: 0 gained, 1 lost; 4 independent | 1.000 | too few cases (better here) |

### Real recordings with invented sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 4 of 14 (29 %) | 6 of 14 (43 %) | +14 (−13 to +42) | 14: 3 gained, 1 lost; 11 independent | 0.625 | better, observed |
| Right part named, but the sound called normal | 0 of 14 (0 %) | 1 of 14 (7 %) | +7 (0 to +25) | 14: 1 gained, 0 lost; 11 independent | 1.000 | higher, observed |
| Only the right kind of source named ("a fan") | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Several candidates, the right one among them | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Wrong source named | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Refused, although the source could be named | 10 of 14 (71 %) | 7 of 14 (50 %) | −21 (−53 to +8) | 14: 1 gained, 4 lost; 11 independent | 0.375 | better, observed |
| **Hardware named without evidence** (one particular part) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| No source named | 21 of 21 (100 %) | 21 of 21 (100 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 2 of 21 (10 %) | 0 of 21 (0 %) | −10 (−22 to 0) | 21: 0 gained, 2 lost; 16 independent | 0.500 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 (0 to 0) | 35: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| Wrong among all headlines that name something ¹ | 0 of 4 (0 %) | 0 of 6 (0 %) | 0 | 3 in both, 1 only older, 3 only newer; 6 independent | 1.000 | too few cases |
| Named without evidence or wrong, among all headlines that name one part ¹ | 0 of 4 (0 %) | 0 of 6 (0 %) | 0 | 3 in both, 1 only older, 3 only newer; 6 independent | 1.000 | too few cases |
| Wrong source with moderate or strong support anywhere in the report | 2 of 35 (6 %) | 0 of 35 (0 %) | −6 (−14 to 0) | 35: 0 gained, 2 lost; 20 independent | 0.500 | better, observed |
| Wrong weak hint anywhere in the report | 2 of 35 (6 %) | 2 of 35 (6 %) | 0 (−9 to +7) | 35: 1 gained, 1 lost; 20 independent | 1.000 | no difference |
| **Refusal**: no source named | 31 of 35 (89 %) | 29 of 35 (83 %) | −6 (−19 to +5) | 35: 1 gained, 3 lost; 20 independent | 0.625 | lower, observed |
| Refusals that are justified ¹ | 15 of 31 (48 %) | 20 of 29 (69 %) | +21 (+5 to +35) | 28 in both, 3 only older, 1 only newer; 19 independent | 0.035 | better, hint |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 4 of 14 (29 %) | 7 of 14 (50 %) | +21 (−8 to +53) | 14: 4 gained, 1 lost; 11 independent | 0.375 | better, observed |
| Candidates per report (named or hinted at) | 0.4 (35 cases) | 0.4 (35 cases) | 0 (−0.2 to +0.2) | 35: 4 gained, 4 lost; 20 independent | 1.000 | no difference |
| Fitting ones among all candidates ¹ | 8 of 13 (62 %) | 10 of 13 (77 %) | +15 (−2 to +50) | 5 in both, 3 only older, 4 only newer; 10 independent | 0.172 | better, observed |
| Noise overlooked ("nothing notable", "only the surroundings") | 2 of 25 (8 %) | 1 of 25 (4 %) | −4 (−20 to +9) | 25: 1 gained, 2 lost; 17 independent | 1.000 | better, observed |
| Ordinary PC reported as noisy | 6 of 10 (60 %) | 1 of 10 (10 %) | −50 | 10: 0 gained, 5 lost; 9 independent | 0.125 | better, observed |
| - of these with a source in the headline | 0 of 10 (0 %) | 0 of 10 (0 %) | 0 | 10: 0 gained, 0 lost; 9 independent | 1.000 | no difference |
| Ordinary PC: only a remark on sounds around it | 3 of 10 (30 %) | 7 of 10 (70 %) | +40 | 10: 4 gained, 0 lost; 9 independent | 0.125 | higher, observed |
| Healthy PC called unusual or worth watching | 9 of 14 (64 %) | 4 of 14 (29 %) | −36 (−71 to +8) | 14: 1 gained, 6 lost; 11 independent | 0.313 | better, observed |
| Sound that people complain about called unusual or worth watching | 15 of 16 (94 %) | 14 of 16 (88 %) | −6 (−25 to 0) | 16: 0 gained, 1 lost; 11 independent | 1.000 | worse, observed |
| Sound that people complain about called normal | 0 of 16 (0 %) | 1 of 16 (6 %) | +6 (0 to +25) | 16: 1 gained, 0 lost; 11 independent | 1.000 | worse, observed |
| A judgement at all: a source named, or clearly said that all is well | 5 of 35 (14 %) | 11 of 35 (31 %) | +17 (+6 to +30) | 35: 6 gained, 0 lost; 20 independent | 0.031 | higher, hint |
| At least one right character | 30 of 35 (86 %) | 35 of 35 (100 %) | +14 (+3 to +30) | 35: 5 gained, 0 lost; 20 independent | 0.125 | better, observed |
| Nothing wrong described | 28 of 35 (80 %) | 28 of 35 (80 %) | 0 (−7 to +9) | 35: 1 gained, 1 lost; 20 independent | 1.000 | no difference |
| All characters right, nothing wrong | 13 of 35 (37 %) | 18 of 35 (51 %) | +14 (0 to +30) | 35: 6 gained, 1 lost; 20 independent | 0.125 | better, observed |
| HighTone recognised | 5 of 10 (50 %) | 8 of 10 (80 %) | +30 | 10: 3 gained, 0 lost; 8 independent | 0.500 | better, observed |
| LowTone recognised | 4 of 7 (57 %) | 4 of 7 (57 %) | 0 | 7: 0 gained, 0 lost; 4 independent | 1.000 | too few cases |
| Hum recognised | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost; 1 independent | 1.000 | too few cases |
| Airflow recognised | 7 of 12 (58 %) | 10 of 12 (83 %) | +25 (0 to +58) | 12: 3 gained, 0 lost; 10 independent | 0.250 | better, observed |
| RegularClicks recognised | 9 of 12 (75 %) | 9 of 12 (75 %) | 0 | 12: 0 gained, 0 lost; 8 independent | 1.000 | no difference |
| IrregularClicks recognised | 10 of 10 (100 %) | 10 of 10 (100 %) | 0 | 10: 0 gained, 0 lost; 7 independent | 1.000 | no difference |
| Varying recognised | 1 of 2 (50 %) | 2 of 2 (100 %) | +50 | 2: 1 gained, 0 lost | 1.000 | too few cases (better here) |
| HighTone reported although absent | 0 of 17 (0 %) | 0 of 17 (0 %) | 0 (0 to 0) | 17: 0 gained, 0 lost; 13 independent | 1.000 | no difference |
| RegularClicks reported although absent | 0 of 19 (0 %) | 0 of 19 (0 %) | 0 (0 to 0) | 19: 0 gained, 0 lost; 13 independent | 1.000 | no difference |
| IrregularClicks reported although absent | 4 of 11 (36 %) | 3 of 11 (27 %) | −9 | 11: 0 gained, 1 lost; 7 independent | 1.000 | better, observed |
| Varying reported although absent | 3 of 10 (30 %) | 4 of 10 (40 %) | +10 | 10: 2 gained, 1 lost; 7 independent | 1.000 | worse, observed |

### Real recordings without sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| No source named | 38 of 38 (100 %) | 38 of 38 (100 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Wrong source with moderate or strong support anywhere in the report | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 4 of 38 (11 %) | 1 of 38 (3 %) | −8 (−17 to 0) | 38: 0 gained, 3 lost; 30 independent | 0.250 | better, observed |
| **Refusal**: no source named | 38 of 38 (100 %) | 38 of 38 (100 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Refusals that are justified ¹ | 38 of 38 (100 %) | 38 of 38 (100 %) | 0 (0 to 0) | 38 in both, 0 only older, 0 only newer; 30 independent | 1.000 | no difference |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 2 of 14 (14 %) | 0 of 14 (0 %) | −14 (−40 to 0) | 14: 0 gained, 2 lost; 12 independent | 1.000 | worse, observed |
| Candidates per report (named or hinted at) | 0.2 (38 cases) | 0.0 (38 cases) | −0.1 (−0.3 to 0) | 38: 0 gained, 5 lost; 30 independent | 0.125 | lower, observed |
| Fitting ones among all candidates ¹ | 2 of 6 (33 %) | 0 of 1 (0 %) | −33 | 1 in both, 5 only older, 0 only newer; 5 independent | 1.000 | too few cases (worse here); the rate is worse although there are fewer of them in number |
| Noise overlooked ("nothing notable", "only the surroundings") | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Healthy PC called unusual or worth watching | 12 of 12 (100 %) | 0 of 12 (0 %) | −100 (−100 to −100) | 12: 0 gained, 12 lost; 11 independent | < 0.001 | **better**, supported |
| Sound that people complain about called unusual or worth watching | 21 of 21 (100 %) | 0 of 21 (0 %) | −100 (−100 to −100) | 21: 0 gained, 21 lost; 20 independent | < 0.001 | **worse**, supported |
| Sound that people complain about called normal | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| A judgement at all: a source named, or clearly said that all is well | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| At least one right character | 29 of 38 (76 %) | 35 of 38 (92 %) | +16 (+5 to +27) | 38: 6 gained, 0 lost; 30 independent | 0.031 | better, hint |
| Nothing wrong described | 29 of 38 (76 %) | 31 of 38 (82 %) | +5 (0 to +14) | 38: 2 gained, 0 lost; 30 independent | 0.500 | better, observed |
| All characters right, nothing wrong | 15 of 38 (39 %) | 23 of 38 (61 %) | +21 (+10 to +36) | 38: 8 gained, 0 lost; 30 independent | 0.008 | better, hint |
| HighTone recognised | 5 of 6 (83 %) | 5 of 6 (83 %) | 0 | 6: 0 gained, 0 lost; 5 independent | 1.000 | too few cases |
| LowTone recognised | 4 of 5 (80 %) | 5 of 5 (100 %) | +20 | 5: 1 gained, 0 lost | 1.000 | too few cases (better here) |
| Hum recognised | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| Airflow recognised | 10 of 13 (77 %) | 12 of 13 (92 %) | +15 (0 to +38) | 13: 2 gained, 0 lost; 12 independent | 0.500 | better, observed |
| RegularClicks recognised | 11 of 20 (55 %) | 13 of 20 (65 %) | +10 (0 to +25) | 20: 2 gained, 0 lost; 19 independent | 0.500 | better, observed |
| IrregularClicks recognised | 5 of 8 (63 %) | 8 of 8 (100 %) | +38 | 8: 3 gained, 0 lost | 0.250 | too few cases (better here) |
| Varying recognised | 2 of 2 (100 %) | 2 of 2 (100 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| HighTone reported although absent | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 19 independent | 1.000 | no difference |
| LowTone reported although absent | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 (0 to 0) | 12: 0 gained, 0 lost | 1.000 | no difference |
| Hum reported although absent | 1 of 26 (4 %) | 1 of 26 (4 %) | 0 (0 to 0) | 26: 0 gained, 0 lost; 22 independent | 1.000 | no difference |
| Airflow reported although absent | 0 of 5 (0 %) | 0 of 5 (0 %) | 0 | 5: 0 gained, 0 lost | 1.000 | too few cases |
| RegularClicks reported although absent | 0 of 13 (0 %) | 0 of 13 (0 %) | 0 (0 to 0) | 13: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 3 of 19 (16 %) | 3 of 19 (16 %) | 0 (0 to 0) | 19: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Varying reported although absent | 7 of 12 (58 %) | 4 of 12 (33 %) | −25 (−55 to 0) | 12: 0 gained, 3 lost; 10 independent | 0.250 | better, observed |

# 0.11.0 → 0.12.0

### Simulated sound and sensors

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 38 of 58 (66 %) | 33 of 58 (57 %) | −9 (−16 to −2) | 58: 0 gained, 5 lost | 0.063 | worse, observed |
| Right part named, but the sound called normal | 0 of 58 (0 %) | 3 of 58 (5 %) | +5 (0 to +12) | 58: 3 gained, 0 lost | 0.250 | higher, observed |
| Only the right kind of source named ("a fan") | 1 of 58 (2 %) | 0 of 58 (0 %) | −2 (−5 to 0) | 58: 0 gained, 1 lost | 1.000 | lower, observed |
| Several candidates, the right one among them | 0 of 58 (0 %) | 1 of 58 (2 %) | +2 (0 to +5) | 58: 1 gained, 0 lost | 1.000 | higher, observed |
| Wrong source named | 1 of 58 (2 %) | 0 of 58 (0 %) | −2 (−5 to 0) | 58: 0 gained, 1 lost | 1.000 | better, observed |
| Refused, although the source could be named | 18 of 58 (31 %) | 21 of 58 (36 %) | +5 (0 to +12) | 58: 3 gained, 0 lost | 0.250 | worse, observed |
| **Hardware named without evidence** (one particular part) | 6 of 72 (8 %) | 2 of 72 (3 %) | −6 (−11 to −1) | 72: 0 gained, 4 lost | 0.125 | better, observed |
| - of these the right part by luck | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 (0 to 0) | 72: 0 gained, 0 lost | 1.000 | no difference |
| - of these the wrong part | 6 of 72 (8 %) | 2 of 72 (3 %) | −6 (−11 to −1) | 72: 0 gained, 4 lost | 0.125 | better, observed |
| Several candidates that really cannot be told apart | 1 of 72 (1 %) | 1 of 72 (1 %) | 0 (0 to 0) | 72: 0 gained, 0 lost | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 72 (0 %) | 0 of 72 (0 %) | 0 (0 to 0) | 72: 0 gained, 0 lost | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 5 of 72 (7 %) | 0 of 72 (0 %) | −7 (−14 to −1) | 72: 0 gained, 5 lost | 0.063 | lower, observed |
| No source named | 60 of 72 (83 %) | 69 of 72 (96 %) | +13 (+6 to +21) | 72: 9 gained, 0 lost | 0.004 | **better**, supported |
| Particular part with moderate or strong support anywhere in the report | 9 of 72 (13 %) | 4 of 72 (6 %) | −7 (−13 to −1) | 72: 0 gained, 5 lost | 0.063 | better, observed |
| **Wrong attribution**: the headline names something that is not there | 7 of 130 (5 %) | 2 of 130 (2 %) | −4 (−8 to −1) | 130: 0 gained, 5 lost | 0.063 | better, observed |
| Wrong among all headlines that name something ¹ | 7 of 52 (13 %) | 2 of 35 (6 %) | −8 (−16 to 0) | 35 in both, 17 only older, 0 only newer | 0.070 | better, observed |
| Named without evidence or wrong, among all headlines that name one part ¹ | 7 of 45 (16 %) | 2 of 33 (6 %) | −9 (−19 to −1) | 33 in both, 12 only older, 0 only newer | 0.063 | better, observed |
| Wrong source with moderate or strong support anywhere in the report | 9 of 130 (7 %) | 6 of 130 (5 %) | −2 (−6 to +2) | 130: 2 gained, 5 lost | 0.453 | better, observed |
| Wrong weak hint anywhere in the report | 24 of 130 (18 %) | 17 of 130 (13 %) | −5 (−10 to −2) | 130: 1 gained, 8 lost | 0.039 | better, hint |
| **Refusal**: no source named | 78 of 130 (60 %) | 95 of 130 (73 %) | +13 (+8 to +19) | 130: 17 gained, 0 lost | < 0.001 | **higher**, supported |
| Refusals that are justified ¹ | 48 of 78 (62 %) | 61 of 95 (64 %) | +3 (−4 to +10) | 78 in both, 0 only older, 17 only newer | 0.451 | better, observed; the rate is better although there are more of them in number |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 42 of 58 (72 %) | 37 of 58 (64 %) | −9 (−17 to −2) | 58: 0 gained, 5 lost | 0.063 | worse, observed |
| Candidates per report (named or hinted at) | 0.9 (130 cases) | 0.7 (130 cases) | −0.1 (−0.2 to −0.1) | 130: 3 gained, 18 lost | 0.001 | **lower**, supported |
| Fitting ones among all candidates ¹ | 69 of 112 (62 %) | 60 of 96 (63 %) | +1 (−4 to +6) | 63 in both, 13 only older, 1 only newer | 0.738 | better, observed |
| Noise overlooked ("nothing notable", "only the surroundings") | 3 of 85 (4 %) | 7 of 85 (8 %) | +5 (+1 to +9) | 85: 4 gained, 0 lost | 0.125 | worse, observed |
| Ordinary PC reported as noisy | 16 of 45 (36 %) | 8 of 45 (18 %) | −18 (−29 to −7) | 45: 0 gained, 8 lost | 0.008 | **better**, supported |
| - of these with a source in the headline | 4 of 45 (9 %) | 0 of 45 (0 %) | −9 (−18 to −2) | 45: 0 gained, 4 lost | 0.125 | better, observed |
| Ordinary PC: only a remark on sounds around it | 14 of 45 (31 %) | 19 of 45 (42 %) | +11 (+2 to +22) | 45: 5 gained, 0 lost | 0.063 | higher, observed |
| Healthy PC called unusual or worth watching | 24 of 53 (45 %) | 10 of 53 (19 %) | −26 (−40 to −15) | 53: 0 gained, 14 lost | < 0.001 | **better**, supported |
| Sound that people complain about called unusual or worth watching | 64 of 72 (89 %) | 55 of 72 (76 %) | −13 (−21 to −6) | 72: 0 gained, 9 lost | 0.004 | **worse**, supported |
| Sound that people complain about called normal | 3 of 72 (4 %) | 9 of 72 (13 %) | +8 (+3 to +15) | 72: 6 gained, 0 lost | 0.031 | worse, hint |
| A judgement at all: a source named, or clearly said that all is well | 70 of 130 (54 %) | 63 of 130 (48 %) | −5 (−10 to −2) | 130: 1 gained, 8 lost | 0.039 | lower, hint |
| At least one right character | 119 of 130 (92 %) | 124 of 130 (95 %) | +4 (0 to +8) | 130: 6 gained, 1 lost | 0.125 | better, observed |
| Nothing wrong described | 78 of 130 (60 %) | 85 of 130 (65 %) | +5 (+2 to +9) | 130: 7 gained, 0 lost | 0.016 | better, hint |
| All characters right, nothing wrong | 63 of 130 (48 %) | 71 of 130 (55 %) | +6 (+2 to +11) | 130: 8 gained, 0 lost | 0.008 | **better**, supported |
| HighTone recognised | 21 of 36 (58 %) | 26 of 36 (72 %) | +14 (+3 to +25) | 36: 5 gained, 0 lost | 0.063 | better, observed |
| LowTone recognised | 15 of 17 (88 %) | 16 of 17 (94 %) | +6 (0 to +18) | 17: 1 gained, 0 lost | 1.000 | better, observed |
| Hum recognised | 6 of 6 (100 %) | 6 of 6 (100 %) | 0 | 6: 0 gained, 0 lost | 1.000 | too few cases |
| Airflow recognised | 60 of 69 (87 %) | 60 of 69 (87 %) | 0 (0 to 0) | 69: 0 gained, 0 lost | 1.000 | no difference |
| RegularClicks recognised | 16 of 19 (84 %) | 17 of 19 (89 %) | +5 (0 to +16) | 19: 1 gained, 0 lost | 1.000 | better, observed |
| IrregularClicks recognised | 17 of 17 (100 %) | 17 of 17 (100 %) | 0 (0 to 0) | 17: 0 gained, 0 lost | 1.000 | no difference |
| Varying recognised | 8 of 9 (89 %) | 7 of 9 (78 %) | −11 | 9: 0 gained, 1 lost | 1.000 | too few cases (worse here) |
| HighTone reported although absent | 0 of 63 (0 %) | 0 of 63 (0 %) | 0 (0 to 0) | 63: 0 gained, 0 lost | 1.000 | no difference |
| RegularClicks reported although absent | 2 of 108 (2 %) | 2 of 108 (2 %) | 0 (0 to 0) | 108: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 16 of 93 (17 %) | 16 of 93 (17 %) | 0 (−3 to +3) | 93: 1 gained, 1 lost | 1.000 | no difference |
| Varying reported although absent | 38 of 95 (40 %) | 29 of 95 (31 %) | −9 (−16 to −4) | 95: 0 gained, 9 lost | 0.004 | **better**, supported |

### Real recordings made harder

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| No source named | 20 of 20 (100 %) | 20 of 20 (100 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Wrong source with moderate or strong support anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| **Refusal**: no source named | 20 of 20 (100 %) | 20 of 20 (100 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Refusals that are justified ¹ | 20 of 20 (100 %) | 20 of 20 (100 %) | 0 (0 to 0) | 20 in both, 0 only older, 0 only newer; 14 independent | 1.000 | no difference |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 | 12: 0 gained, 0 lost; 8 independent | 1.000 | no difference |
| Candidates per report (named or hinted at) | 0.0 (20 cases) | 0.0 (20 cases) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Noise overlooked ("nothing notable", "only the surroundings") | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Healthy PC called unusual or worth watching | 5 of 5 (100 %) | 0 of 5 (0 %) | −100 | 5: 0 gained, 5 lost; 4 independent | 0.125 | too few cases (better here) |
| Sound that people complain about called unusual or worth watching | 12 of 12 (100 %) | 0 of 12 (0 %) | −100 | 12: 0 gained, 12 lost; 9 independent | 0.004 | worse, hint |
| Sound that people complain about called normal | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 | 12: 0 gained, 0 lost; 9 independent | 1.000 | no difference |
| A judgement at all: a source named, or clearly said that all is well | 0 of 20 (0 %) | 0 of 20 (0 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| At least one right character | 14 of 20 (70 %) | 14 of 20 (70 %) | 0 (0 to 0) | 20: 0 gained, 0 lost; 14 independent | 1.000 | no difference |
| Nothing wrong described | 14 of 20 (70 %) | 16 of 20 (80 %) | +10 (0 to +27) | 20: 2 gained, 0 lost; 14 independent | 0.500 | better, observed |
| All characters right, nothing wrong | 7 of 20 (35 %) | 9 of 20 (45 %) | +10 (0 to +27) | 20: 2 gained, 0 lost; 14 independent | 0.500 | better, observed |
| HighTone recognised | 3 of 4 (75 %) | 3 of 4 (75 %) | 0 | 4: 0 gained, 0 lost; 3 independent | 1.000 | too few cases |
| LowTone recognised | 5 of 6 (83 %) | 5 of 6 (83 %) | 0 | 6: 0 gained, 0 lost; 5 independent | 1.000 | too few cases |
| Hum recognised | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| Airflow recognised | 4 of 7 (57 %) | 4 of 7 (57 %) | 0 | 7: 0 gained, 0 lost; 6 independent | 1.000 | too few cases |
| RegularClicks recognised | 8 of 12 (67 %) | 8 of 12 (67 %) | 0 | 12: 0 gained, 0 lost; 9 independent | 1.000 | no difference |
| IrregularClicks recognised | 2 of 3 (67 %) | 2 of 3 (67 %) | 0 | 3: 0 gained, 0 lost; 2 independent | 1.000 | too few cases |
| HighTone reported although absent | 0 of 8 (0 %) | 0 of 8 (0 %) | 0 | 8: 0 gained, 0 lost; 7 independent | 1.000 | too few cases |
| LowTone reported although absent | 1 of 4 (25 %) | 1 of 4 (25 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |
| Hum reported although absent | 0 of 9 (0 %) | 0 of 9 (0 %) | 0 | 9: 0 gained, 0 lost; 7 independent | 1.000 | too few cases |
| Airflow reported although absent | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| RegularClicks reported although absent | 0 of 4 (0 %) | 0 of 4 (0 %) | 0 | 4: 0 gained, 0 lost | 1.000 | too few cases |
| IrregularClicks reported although absent | 4 of 9 (44 %) | 3 of 9 (33 %) | −11 | 9: 0 gained, 1 lost; 7 independent | 1.000 | too few cases (better here) |
| Varying reported although absent | 2 of 5 (40 %) | 1 of 5 (20 %) | −20 | 5: 0 gained, 1 lost; 4 independent | 1.000 | too few cases (better here) |

### Real recordings with invented sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| Right part named | 7 of 14 (50 %) | 6 of 14 (43 %) | −7 (−25 to 0) | 14: 0 gained, 1 lost; 11 independent | 1.000 | worse, observed |
| Right part named, but the sound called normal | 0 of 14 (0 %) | 1 of 14 (7 %) | +7 (0 to +25) | 14: 1 gained, 0 lost; 11 independent | 1.000 | higher, observed |
| Only the right kind of source named ("a fan") | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Several candidates, the right one among them | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Wrong source named | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Refused, although the source could be named | 7 of 14 (50 %) | 7 of 14 (50 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| **Hardware named without evidence** (one particular part) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| No source named | 21 of 21 (100 %) | 21 of 21 (100 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 16 independent | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 (0 to 0) | 35: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| Wrong among all headlines that name something ¹ | 0 of 7 (0 %) | 0 of 6 (0 %) | 0 | 6 in both, 1 only older, 0 only newer; 6 independent | 1.000 | too few cases |
| Named without evidence or wrong, among all headlines that name one part ¹ | 0 of 7 (0 %) | 0 of 6 (0 %) | 0 | 6 in both, 1 only older, 0 only newer; 6 independent | 1.000 | too few cases |
| Wrong source with moderate or strong support anywhere in the report | 0 of 35 (0 %) | 0 of 35 (0 %) | 0 (0 to 0) | 35: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 2 of 35 (6 %) | 2 of 35 (6 %) | 0 (0 to 0) | 35: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| **Refusal**: no source named | 28 of 35 (80 %) | 29 of 35 (83 %) | +3 (0 to +10) | 35: 1 gained, 0 lost; 20 independent | 1.000 | higher, observed |
| Refusals that are justified ¹ | 18 of 28 (64 %) | 20 of 29 (69 %) | +5 (0 to +11) | 28 in both, 0 only older, 1 only newer; 17 independent | 0.500 | better, observed |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 7 of 14 (50 %) | 7 of 14 (50 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 11 independent | 1.000 | no difference |
| Candidates per report (named or hinted at) | 0.4 (35 cases) | 0.4 (35 cases) | 0 (0 to 0) | 35: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| Fitting ones among all candidates ¹ | 10 of 13 (77 %) | 10 of 13 (77 %) | 0 | 9 in both, 0 only older, 0 only newer; 8 independent | 1.000 | no difference |
| Noise overlooked ("nothing notable", "only the surroundings") | 2 of 25 (8 %) | 1 of 25 (4 %) | −4 (−14 to 0) | 25: 0 gained, 1 lost; 17 independent | 1.000 | better, observed |
| Ordinary PC reported as noisy | 2 of 10 (20 %) | 1 of 10 (10 %) | −10 | 10: 0 gained, 1 lost; 9 independent | 1.000 | better, observed |
| - of these with a source in the headline | 0 of 10 (0 %) | 0 of 10 (0 %) | 0 | 10: 0 gained, 0 lost; 9 independent | 1.000 | no difference |
| Ordinary PC: only a remark on sounds around it | 6 of 10 (60 %) | 7 of 10 (70 %) | +10 | 10: 1 gained, 0 lost; 9 independent | 1.000 | higher, observed |
| Healthy PC called unusual or worth watching | 5 of 14 (36 %) | 4 of 14 (29 %) | −7 (−25 to 0) | 14: 0 gained, 1 lost; 11 independent | 1.000 | better, observed |
| Sound that people complain about called unusual or worth watching | 15 of 16 (94 %) | 14 of 16 (88 %) | −6 (−25 to 0) | 16: 0 gained, 1 lost; 11 independent | 1.000 | worse, observed |
| Sound that people complain about called normal | 0 of 16 (0 %) | 1 of 16 (6 %) | +6 (0 to +25) | 16: 1 gained, 0 lost; 11 independent | 1.000 | worse, observed |
| A judgement at all: a source named, or clearly said that all is well | 11 of 35 (31 %) | 11 of 35 (31 %) | 0 (0 to 0) | 35: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| At least one right character | 32 of 35 (91 %) | 35 of 35 (100 %) | +9 (0 to +21) | 35: 3 gained, 0 lost; 20 independent | 0.500 | better, observed |
| Nothing wrong described | 27 of 35 (77 %) | 28 of 35 (80 %) | +3 (0 to +10) | 35: 1 gained, 0 lost; 20 independent | 1.000 | better, observed |
| All characters right, nothing wrong | 14 of 35 (40 %) | 18 of 35 (51 %) | +11 (+3 to +25) | 35: 4 gained, 0 lost; 20 independent | 0.125 | better, observed |
| HighTone recognised | 4 of 10 (40 %) | 8 of 10 (80 %) | +40 | 10: 4 gained, 0 lost; 8 independent | 0.250 | better, observed |
| LowTone recognised | 4 of 7 (57 %) | 4 of 7 (57 %) | 0 | 7: 0 gained, 0 lost; 4 independent | 1.000 | too few cases |
| Hum recognised | 0 of 2 (0 %) | 0 of 2 (0 %) | 0 | 2: 0 gained, 0 lost; 1 independent | 1.000 | too few cases |
| Airflow recognised | 10 of 12 (83 %) | 10 of 12 (83 %) | 0 (0 to 0) | 12: 0 gained, 0 lost; 10 independent | 1.000 | no difference |
| RegularClicks recognised | 9 of 12 (75 %) | 9 of 12 (75 %) | 0 | 12: 0 gained, 0 lost; 8 independent | 1.000 | no difference |
| IrregularClicks recognised | 10 of 10 (100 %) | 10 of 10 (100 %) | 0 | 10: 0 gained, 0 lost; 7 independent | 1.000 | no difference |
| Varying recognised | 2 of 2 (100 %) | 2 of 2 (100 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| HighTone reported although absent | 0 of 17 (0 %) | 0 of 17 (0 %) | 0 (0 to 0) | 17: 0 gained, 0 lost; 13 independent | 1.000 | no difference |
| RegularClicks reported although absent | 0 of 19 (0 %) | 0 of 19 (0 %) | 0 (0 to 0) | 19: 0 gained, 0 lost; 13 independent | 1.000 | no difference |
| IrregularClicks reported although absent | 4 of 11 (36 %) | 3 of 11 (27 %) | −9 | 11: 0 gained, 1 lost; 7 independent | 1.000 | better, observed |
| Varying reported although absent | 5 of 10 (50 %) | 4 of 10 (40 %) | −10 | 10: 0 gained, 1 lost; 7 independent | 1.000 | better, observed |

### Real recordings without sensor values

| Measure | Older | Newer | Change | Compared | p | Result |
|---|---|---|---|---|---|---|
| **Hardware named without evidence** (one particular part) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| - of these the right part by luck | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| - of these the wrong part | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Several candidates that really cannot be told apart | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Several candidates or a kind of source that do not fit | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Only a fitting kind of source named (mains hum, a fan) | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| No source named | 38 of 38 (100 %) | 38 of 38 (100 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Particular part with moderate or strong support anywhere in the report | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| **Wrong attribution**: the headline names something that is not there | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Wrong source with moderate or strong support anywhere in the report | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Wrong weak hint anywhere in the report | 1 of 38 (3 %) | 1 of 38 (3 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| **Refusal**: no source named | 38 of 38 (100 %) | 38 of 38 (100 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Refusals that are justified ¹ | 38 of 38 (100 %) | 38 of 38 (100 %) | 0 (0 to 0) | 38 in both, 0 only older, 0 only newer; 30 independent | 1.000 | no difference |
| **Candidates cover the source**: the main source of the PC is named or hinted at | 0 of 14 (0 %) | 0 of 14 (0 %) | 0 (0 to 0) | 14: 0 gained, 0 lost; 12 independent | 1.000 | no difference |
| Candidates per report (named or hinted at) | 0.0 (38 cases) | 0.0 (38 cases) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Fitting ones among all candidates ¹ | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1 in both, 0 only older, 0 only newer | 1.000 | too few cases |
| Noise overlooked ("nothing notable", "only the surroundings") | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| Healthy PC called unusual or worth watching | 12 of 12 (100 %) | 0 of 12 (0 %) | −100 (−100 to −100) | 12: 0 gained, 12 lost; 11 independent | < 0.001 | **better**, supported |
| Sound that people complain about called unusual or worth watching | 21 of 21 (100 %) | 0 of 21 (0 %) | −100 (−100 to −100) | 21: 0 gained, 21 lost; 20 independent | < 0.001 | **worse**, supported |
| Sound that people complain about called normal | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 20 independent | 1.000 | no difference |
| A judgement at all: a source named, or clearly said that all is well | 0 of 38 (0 %) | 0 of 38 (0 %) | 0 (0 to 0) | 38: 0 gained, 0 lost; 30 independent | 1.000 | no difference |
| At least one right character | 33 of 38 (87 %) | 35 of 38 (92 %) | +5 (0 to +14) | 38: 2 gained, 0 lost; 30 independent | 0.500 | better, observed |
| Nothing wrong described | 28 of 38 (74 %) | 31 of 38 (82 %) | +8 (0 to +18) | 38: 3 gained, 0 lost; 30 independent | 0.250 | better, observed |
| All characters right, nothing wrong | 20 of 38 (53 %) | 23 of 38 (61 %) | +8 (0 to +18) | 38: 3 gained, 0 lost; 30 independent | 0.250 | better, observed |
| HighTone recognised | 5 of 6 (83 %) | 5 of 6 (83 %) | 0 | 6: 0 gained, 0 lost; 5 independent | 1.000 | too few cases |
| LowTone recognised | 5 of 5 (100 %) | 5 of 5 (100 %) | 0 | 5: 0 gained, 0 lost | 1.000 | too few cases |
| Hum recognised | 0 of 1 (0 %) | 0 of 1 (0 %) | 0 | 1: 0 gained, 0 lost | 1.000 | too few cases |
| Airflow recognised | 12 of 13 (92 %) | 12 of 13 (92 %) | 0 (0 to 0) | 13: 0 gained, 0 lost; 12 independent | 1.000 | no difference |
| RegularClicks recognised | 11 of 20 (55 %) | 13 of 20 (65 %) | +10 (0 to +25) | 20: 2 gained, 0 lost; 19 independent | 0.500 | better, observed |
| IrregularClicks recognised | 8 of 8 (100 %) | 8 of 8 (100 %) | 0 | 8: 0 gained, 0 lost | 1.000 | too few cases |
| Varying recognised | 2 of 2 (100 %) | 2 of 2 (100 %) | 0 | 2: 0 gained, 0 lost | 1.000 | too few cases |
| HighTone reported although absent | 0 of 21 (0 %) | 0 of 21 (0 %) | 0 (0 to 0) | 21: 0 gained, 0 lost; 19 independent | 1.000 | no difference |
| LowTone reported although absent | 0 of 12 (0 %) | 0 of 12 (0 %) | 0 (0 to 0) | 12: 0 gained, 0 lost | 1.000 | no difference |
| Hum reported although absent | 1 of 26 (4 %) | 1 of 26 (4 %) | 0 (0 to 0) | 26: 0 gained, 0 lost; 22 independent | 1.000 | no difference |
| Airflow reported although absent | 0 of 5 (0 %) | 0 of 5 (0 %) | 0 | 5: 0 gained, 0 lost | 1.000 | too few cases |
| RegularClicks reported although absent | 0 of 13 (0 %) | 0 of 13 (0 %) | 0 (0 to 0) | 13: 0 gained, 0 lost | 1.000 | no difference |
| IrregularClicks reported although absent | 4 of 19 (21 %) | 3 of 19 (16 %) | −5 (−18 to 0) | 19: 0 gained, 1 lost; 16 independent | 1.000 | better, observed |
| Varying reported although absent | 7 of 12 (58 %) | 4 of 12 (33 %) | −25 (−55 to 0) | 12: 0 gained, 3 lost; 10 independent | 0.250 | better, observed |

# What the corrected rules change

The numbers of each version are the same under both rules. What differs is the word in the last column of the comparison. The old rule counted a case to which a measure does not apply as a miss and called any difference in the number of cases an improvement or a setback.

## 0.9.0 → 0.12.0

| Cases | Measure | Older | Newer | Old rule said | Now |
|---|---|---|---|---|---|
| Simulated sound and sensors | At least one right character | – | – | better | not comparable: no case was run with both versions |
| Simulated sound and sensors | Nothing wrong described | – | – | better | not comparable: no case was run with both versions |
| Simulated sound and sensors | All characters right, nothing wrong | – | – | better | not comparable: no case was run with both versions |
| Simulated sound and sensors | HighTone recognised | – | – | better | not comparable: applies to no case |
| Simulated sound and sensors | LowTone recognised | – | – | better | not comparable: applies to no case |
| Simulated sound and sensors | Hum recognised | – | – | better | not comparable: applies to no case |
| Simulated sound and sensors | Airflow recognised | – | – | better | not comparable: applies to no case |
| Simulated sound and sensors | RegularClicks recognised | – | – | better | not comparable: applies to no case |
| Simulated sound and sensors | IrregularClicks recognised | – | – | better | not comparable: applies to no case |
| Simulated sound and sensors | Varying recognised | – | – | better | not comparable: applies to no case |
| Simulated sound and sensors | HighTone reported although absent | – | – | none | not comparable: applies to no case |
| Simulated sound and sensors | RegularClicks reported although absent | – | – | worse | not comparable: applies to no case |
| Simulated sound and sensors | IrregularClicks reported although absent | – | – | worse | not comparable: applies to no case |
| Simulated sound and sensors | Varying reported although absent | – | – | worse | not comparable: applies to no case |
| Real recordings made harder | At least one right character | – | – | better | not comparable: no case was run with both versions |
| Real recordings made harder | Nothing wrong described | – | – | better | not comparable: no case was run with both versions |
| Real recordings made harder | All characters right, nothing wrong | – | – | better | not comparable: no case was run with both versions |
| Real recordings made harder | HighTone recognised | – | – | better | not comparable: applies to no case |
| Real recordings made harder | LowTone recognised | – | – | better | not comparable: applies to no case |
| Real recordings made harder | Hum recognised | – | – | none | not comparable: applies to no case |
| Real recordings made harder | Airflow recognised | – | – | better | not comparable: applies to no case |
| Real recordings made harder | RegularClicks recognised | – | – | better | not comparable: applies to no case |
| Real recordings made harder | IrregularClicks recognised | – | – | better | not comparable: applies to no case |
| Real recordings made harder | HighTone reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings made harder | LowTone reported although absent | – | – | worse | not comparable: applies to no case |
| Real recordings made harder | Hum reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings made harder | Airflow reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings made harder | RegularClicks reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings made harder | IrregularClicks reported although absent | – | – | worse | not comparable: applies to no case |
| Real recordings made harder | Varying reported although absent | – | – | worse | not comparable: applies to no case |
| Real recordings with invented sensor values | At least one right character | – | – | better | not comparable: no case was run with both versions |
| Real recordings with invented sensor values | Nothing wrong described | – | – | better | not comparable: no case was run with both versions |
| Real recordings with invented sensor values | All characters right, nothing wrong | – | – | better | not comparable: no case was run with both versions |
| Real recordings with invented sensor values | HighTone recognised | – | – | better | not comparable: applies to no case |
| Real recordings with invented sensor values | LowTone recognised | – | – | better | not comparable: applies to no case |
| Real recordings with invented sensor values | Hum recognised | – | – | none | not comparable: applies to no case |
| Real recordings with invented sensor values | Airflow recognised | – | – | better | not comparable: applies to no case |
| Real recordings with invented sensor values | RegularClicks recognised | – | – | better | not comparable: applies to no case |
| Real recordings with invented sensor values | IrregularClicks recognised | – | – | better | not comparable: applies to no case |
| Real recordings with invented sensor values | Varying recognised | – | – | better | not comparable: applies to no case |
| Real recordings with invented sensor values | HighTone reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings with invented sensor values | RegularClicks reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings with invented sensor values | IrregularClicks reported although absent | – | – | worse | not comparable: applies to no case |
| Real recordings with invented sensor values | Varying reported although absent | – | – | worse | not comparable: applies to no case |
| Real recordings without sensor values | At least one right character | – | – | better | not comparable: no case was run with both versions |
| Real recordings without sensor values | Nothing wrong described | – | – | better | not comparable: no case was run with both versions |
| Real recordings without sensor values | All characters right, nothing wrong | – | – | better | not comparable: no case was run with both versions |
| Real recordings without sensor values | HighTone recognised | – | – | better | not comparable: applies to no case |
| Real recordings without sensor values | LowTone recognised | – | – | better | not comparable: applies to no case |
| Real recordings without sensor values | Hum recognised | – | – | none | not comparable: applies to no case |
| Real recordings without sensor values | Airflow recognised | – | – | better | not comparable: applies to no case |
| Real recordings without sensor values | RegularClicks recognised | – | – | better | not comparable: applies to no case |
| Real recordings without sensor values | IrregularClicks recognised | – | – | better | not comparable: applies to no case |
| Real recordings without sensor values | Varying recognised | – | – | better | not comparable: applies to no case |
| Real recordings without sensor values | HighTone reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings without sensor values | LowTone reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings without sensor values | Hum reported although absent | – | – | worse | not comparable: applies to no case |
| Real recordings without sensor values | Airflow reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings without sensor values | RegularClicks reported although absent | – | – | none | not comparable: applies to no case |
| Real recordings without sensor values | IrregularClicks reported although absent | – | – | worse | not comparable: applies to no case |
| Real recordings without sensor values | Varying reported although absent | – | – | worse | not comparable: applies to no case |

## 0.10.0 → 0.12.0

| Cases | Measure | Older | Newer | Old rule said | Now |
|---|---|---|---|---|---|
| Real recordings made harder | Fitting ones among all candidates ¹ | 3 of 5 (60 %) | – | worse | not comparable: applies to no case of the newer version |
| Real recordings with invented sensor values | Candidates per report (named or hinted at) | 0.4 (35 cases) | 0.4 (35 cases) | – | no difference |

## 0.11.0 → 0.12.0

| Cases | Measure | Older | Newer | Old rule said | Now |
|---|---|---|---|---|---|
| Simulated sound and sensors | Fitting ones among all candidates ¹ | 69 of 112 (62 %) | 60 of 96 (63 %) | worse | better, observed |

## 0.10.0 → 0.11.0

| Cases | Measure | Older | Newer | Old rule said | Now |
|---|---|---|---|---|---|
| Real recordings made harder | Fitting ones among all candidates ¹ | 3 of 5 (60 %) | – | worse | not comparable: applies to no case of the newer version |
| Real recordings with invented sensor values | Candidates per report (named or hinted at) | 0.4 (35 cases) | 0.4 (35 cases) | – | no difference |

