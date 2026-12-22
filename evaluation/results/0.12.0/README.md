# Comparison of 0.9.0, 0.10.0, 0.11.0 and 0.12.0

All four versions ran on the same 223 new cases with the same scoring. Nobody who worked on the diagnosis had seen the cases. How versions are compared is explained in
[evaluation/README.md](../../README.md). **These are simulated PCs and real recordings with invented readings; how often NoiseTrace is right on real PCs is still unknown.**

| File | Content |
|---|---|
| [locked-set-first-run.md](locked-set-first-run.md) | all 223 cases, first run of the frozen 0.12.0 |
| [locked-rest-final.md](locked-rest-final.md) | the 159 cases that stayed locked, first run and final version |
| [first-set-of-0.11.0-compared-again.md](first-set-of-0.11.0-compared-again.md), [everyday-set-of-0.11.0-compared-again.md](everyday-set-of-0.11.0-compared-again.md) | the published runs of 0.11.0 with the corrected comparison |
| `test-first-run.md`, `test-final.md`, `first.md`, `everyday.md`, `former-test.md`, `dev.md`, `opened.md` | 0.12.0 alone on every set. All but the first two are development data and prove nothing |

## 1. What was wrong with the comparison, and what it changes

The reviewer was right on all three points. `Comparison.cs` of 0.11.0 counted a case to which a measure does not apply as a miss and compared numbers of hits, also where the denominator moves with the answers.

| 0.10.0 → 0.11.0, first locked set | 0.10.0 | 0.11.0 | Old verdict | Correct verdict |
|---|---|---|---|---|
| Named without evidence or wrong, among headlines that name one part | 6 of 44 (14 %) | 7 of 60 (12 %) | worse | better, observed; one error more in number, because more is named |
| Refusals that are justified, hybrid cases | 24 of 45 (53 %) | 23 of 38 (61 %) | worse | better, observed |
| Wrong among headlines that name something | 7 of 56 (13 %) | 7 of 73 (10 %) | none | better, observed |

"Observed" means that chance produces such a difference easily (p = 0.33, 0.16 and 0.25). Eight more rows changed from "better" to "not comparable", because one version named nothing at all there.
The numbers of each version were right all along; only the words in the last column were wrong. The old files are unchanged.

## 2. New locked cases: simulated PCs

The first frozen version halved the false alarms but missed more. So the 64 simulated cases with odd numbers were opened, the reasons were repaired, and the final version ran on the 159 cases that
nobody had looked at. Both runs are shown.

| Measure | All 130 cases: 0.9.0 | 0.10.0 | 0.11.0 | 0.12.0 first run | Still locked, 66 cases: 0.11.0 | **0.12.0 final** |
|---|---|---|---|---|---|---|
| Right part named | 30 of 58 | 29 of 58 | 38 of 58 (66 %) | 33 of 58 (57 %) | 16 of 26 (62 %) | **19 of 26 (73 %)** |
| Refused although the source could be named | 24 of 58 | 22 of 58 | 18 of 58 (31 %) | 21 of 58 (36 %) | 9 of 26 (35 %) | **5 of 26 (19 %)** |
| Main source named or hinted at | 33 of 58 | 32 of 58 | 42 of 58 (72 %) | 37 of 58 (64 %) | 19 of 26 (73 %) | **22 of 26 (85 %)** |
| One part named without evidence | 16 of 72 | 16 of 72 | 6 of 72 (8 %) | 2 of 72 (3 %) | 2 of 40 (5 %) | **1 of 40 (3 %)** |
| Wrong attribution in the headline | 20 of 130 | 22 of 130 | 7 of 130 (5 %) | 2 of 130 (2 %) | 3 of 66 (5 %) | **2 of 66 (3 %)** |
| Ordinary PC reported as noisy | 20 of 45 | 20 of 45 | 16 of 45 (36 %) | 8 of 45 (18 %) | 8 of 25 (32 %) | **6 of 25 (24 %)** |
| Healthy PC called worth watching or unusual | 27 of 53 | 27 of 53 | 24 of 53 (45 %) | 10 of 53 (19 %) | 13 of 30 (43 %) | **8 of 30 (27 %)** |
| Noise that would bother somebody called worth watching or unusual | 65 of 72 | 65 of 72 | 64 of 72 (89 %) | 55 of 72 (76 %) | 30 of 34 (88 %) | 27 of 34 (79 %), **worse** |
| Clear noise overlooked | 7 of 85 | 6 of 85 | 3 of 85 (4 %) | 7 of 85 (8 %) | 2 of 41 (5 %) | 4 of 41 (10 %), **worse** |
| Wrong source with moderate support anywhere in the report | 35 of 130 | 34 of 130 | 9 of 130 (7 %) | 6 of 130 (5 %) | 4 of 66 (6 %) | 7 of 66 (11 %), **worse** |
| Refusal, all cases | 75 of 130 | 70 of 130 | 78 of 130 (60 %) | 95 of 130 (73 %) | 43 of 66 (65 %) | 44 of 66 (67 %) |
| Sound described completely right | – | 59 of 130 | 63 of 130 (48 %) | 71 of 130 (55 %) | 32 of 66 (48 %) | **39 of 66 (59 %)** |

**What is supported by statistics**, 0.11.0 against the first run on all cases: fewer ordinary PCs reported (p = 0.008), fewer healthy PCs called unusual (p < 0.001), better descriptions (p = 0.008), and
**more bothersome noises not called so (p = 0.004)**. On the 66 remaining cases every difference is only observed: they are too few. Earlier versions are clearly worse than 0.12.0 in wrong attributions.

The two sides of the trade: of 53 healthy PCs 14 fewer were alarmed, of 72 bothersome noises 9 fewer were recognised as such in the first run. The final version kept the first and got back part of the second.

## 3. New locked cases: real recordings

| Measure | 0.9.0 | 0.10.0 | 0.11.0 | 0.12.0 first run | **0.12.0 final** |
|---|---|---|---|---|---|
| With invented readings (35 cases, 20 independent): right part named | 4 of 14 | 4 of 14 | 7 of 14 (50 %) | 6 of 14 (43 %) | **11 of 14 (79 %)** |
| – wrong attribution | 0 of 35 | 0 of 35 | 0 of 35 | 0 of 35 | 1 of 35, **worse** |
| – ordinary PC reported as noisy | 6 of 10 | 6 of 10 | 2 of 10 | 1 of 10 | 1 of 10 |
| Without readings (38): one part named, which would be an error | 0 | 0 | 0 | 0 | 0 |
| – sound described completely right | – | 15 of 38 | 20 of 38 (53 %) | 23 of 38 (61 %) | **23 of 38 (61 %)** |
| – regular clicks recognised | – | 11 of 20 | 11 of 20 (55 %) | 13 of 20 (65 %) | **13 of 20 (65 %)** |
| Made harder on purpose (20): described completely right | – | 6 of 20 | 7 of 20 (35 %) | 9 of 20 (45 %) | 9 of 20 (45 %) |

Without readings 0.12.0 no longer calls any sound normal or unusual, because nobody knows what the device was doing. Earlier versions called all of them worth watching. Both rows "called unusual" in the
detailed tables therefore fall from 100 % to 0 %: the one is no improvement, the other no setback.

## 4. What was repaired between the two runs

1. **An exception.** With two fans of the same kind and the second one ticking, the analysis stopped with an error. The very first attempt on the locked cases ended there, before any result.
2. **The device that works is compared, not the first in the list.** On PCs with processor graphics and a graphics card, or with several case fans, earlier versions often looked at the idle one. With a second idle device of
   every kind the right answers on the development cases fell from 266 to 138; now they stay at 266.
3. **Recordings of one to two minutes were never compared with the readings**, although the app only asked for one minute. The room recording that a guided test may begin with (new in 0.12.0) pushed more of
   them below that limit. They are compared now by their changes, with a rate of coincidences checked by simulation (0 to 3 % of recordings with 24 unrelated pairs).
4. **Evenly spaced repeats** could not pass the test for coincidences, however clear they were.
5. Hum that follows the load is no longer called normal.

## 5. What to keep in mind

- One author wrote all new cases and labels, and nobody listened to them. The authors of cases and diagnosis are AI agents that were kept apart but may think alike.
- After the opening, the summary of the still locked cases was known as a part of the whole. No single answer of them was looked at.
- 26 cases with a nameable source are few: the 95 % interval of "73 %" reaches from 54 to 86 %.
- "Bothersome" and "healthy" are labels of the author, not judgements of listeners.
