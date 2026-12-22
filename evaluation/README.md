# Evaluation

How often is the diagnosis right, how often does it claim too much, and how often does it stay silent although the data
would allow an answer? This folder measures that. Nothing here is part of the application.

| Set | What it is | May thresholds be tuned on it? |
|---|---|---|
| `regression` | The demonstration PCs of the app at four random seeds | They were. Good results prove nothing, bad ones show that something broke |
| `stress` | The same PCs with the responsible sensor missing, with late, noisy or foreign readings, or with a microphone that spoils the sound | Yes |
| `dev` | Independent cases from `NoiseTrace.Evaluation.Blind` and the `dev` part of `real-audio` | Yes |
| `former-test` | The locked set of 0.10.0. It was opened for 0.11.0 to find out why sources were missed | Yes, and it was. It proves nothing any more |
| `first` | The first locked set of 0.11.0: `NoiseTrace.Evaluation.Locked` and the `locked` part of `real-audio`. Opened for 0.12.0 | Yes, and it was |
| `everyday` | The second locked set of 0.11.0: `NoiseTrace.Evaluation.Everyday`. Opened for 0.12.0, because it holds the false alarms on ordinary PCs | Yes, and it was |
| `opened` | The 64 simulated cases with odd numbers of the locked set of 0.12.0, opened after its first run | Yes, and they were |
| `test` | The rest of that set: `NoiseTrace.Evaluation.Unseen` with even numbers, and everything made of the `locked12` part of `real-audio` | **No**, but its summary has been seen twice |

The real recordings are not in the repository. `real-audio\fetch.ps1` gets them; without them the sets are smaller.

```powershell
$run = '.\.tools\dotnet\dotnet.exe run --project evaluation\NoiseTrace.Evaluation -c Release'
# development: every answer in detail, and all cases again with worse readings
iex "$run -p:WithoutLocked=true -- former-test --details --cache .artifacts\eval-cache --per-case .artifacts\work"
iex "$run -p:WithoutLocked=true -- dev --readings late --cache .artifacts\eval-cache"    # or slow, noisy, few, twins
# a finished version; every look at the locked cases is written down
iex "$run -- test --unlock '0.12.0, only run' --log evaluation\results\locked-runs.md --out .artifacts\locked12\0.12.0 --per-case .artifacts\locked12\0.12.0"
.\build\evaluate-baseline.ps1 -Tag v0.11.0 -Set test -Out .artifacts\locked12\0.11.0 -PerCase .artifacts\locked12\0.11.0 -Unlock '0.11.0 for comparison' -Log evaluation\results\locked-runs.md
iex "$run -- compare .artifacts\locked12\0.11.0 .artifacts\locked12\0.12.0 test"
iex "$run -- history test comparison.md 0.11.0=.artifacts\locked12\0.11.0 0.12.0=.artifacts\locked12\0.12.0"
```

`evaluate-baseline.ps1` measures an older version on the same cases with the scoring of today. `compare` sets two versions side by side, `history` any number of them.

`results` holds the summaries. The answers to single locked cases are left out, so that nobody is tempted to work on them.
`results\0.12.0` compares the four versions, `results\locked-0.11` belongs to the locked cases of 0.11.0, `results\locked-runs.md` lists every run of locked cases; the `test.md` of the older versions belong to
the locked set of 0.10.0.

### How the locked cases of 0.11.0 were used

1. 323 cases were locked. The frozen diagnosis ran once, then 0.10.0 and 0.9.0 on the same cases (`first-set`).
2. The summary showed that half of the ordinary PCs were still reported and most hard disks missed. Those cases were opened (`opened`), the diagnosis was
   improved on them and frozen again. They prove nothing any more.
3. Somebody else wrote 94 new cases, everyday PCs, hard disks and moderate noises, without knowing the analysis or the earlier cases. The final diagnosis and both
   older versions ran on them (`everyday-set`), and once more on the rest of the first set to see that nothing else broke.
4. Afterwards one rule of the scoring was corrected for all versions alike: a mere remark on sounds around an ordinary PC had counted as right in the old wording
   and as a false alarm in the new one. Now it is counted apart. Hence the second run of the same versions in the log.

### How the locked cases of 0.12.0 were used

1. An author who had seen neither the analysis nor any earlier case wrote 185 cases and added 38 new recordings as they are: 223 together. The diagnosis was frozen.
2. The first attempt ended with an exception, before any result. It was repaired, and so was a weakness that the same check showed on development cases. No answer on a development case changed.
3. All four versions ran on all cases. 0.12.0 raised far fewer false alarms but also missed more. The author had numbered the cases in random order, so the simulated ones with odd numbers were opened;
   everything made of real recordings stayed locked, because the same recordings appear in several cases.
4. The reasons were repaired, the diagnosis was frozen again and ran once on the 159 cases that nobody had looked at.

The next change of the diagnosis needs new locked cases.

## How versions are compared

Changed in 0.12.0. The comparison of 0.11.0 counted a case to which a measure **does not apply** as a miss, and it compared numbers of hits where the versions had
different denominators. So 14 % → 12 % and 53 % → 61 % could be called "worse". What holds now:

- **Four states** per case and measure: hit, miss, does not apply, no data. "Does not apply" is never turned into a miss, and a case that one version was not run on is left out.
- **Two kinds of measures.** With a fixed denominator the case decides whether the measure applies ("right part, where the data allow one"). With a moving one the
  *answer* decides ("wrong, among all headlines that name something"); these are marked ¹.
- **Every row says** hits, denominator, rate, difference in percentage points with a 95 % interval, and to how many cases the measure applies in both versions or in one only.
- **Fixed denominators** use the exact sign test on the cases that changed. **Moving ones** swap the two answers of a case at random (paired randomisation test of the difference of
  the rates) and also draw the cases anew (bootstrap); the more careful of the two results counts, because one case more or less can move such a rate a lot.
- **Cases that share a recording, an uploader or a seed are one observation.** They are swapped and drawn together.
- **Many rows, many chances.** "Supported" means that the difference holds after allowing for all rows of a table (Benjamini–Hochberg, 5 %). "Hint" holds only when looked at alone,
  "observed" is a difference that chance produces easily.
- **Not comparable** is an answer, too: no case in one version, no case in common, or fewer than ten cases.
- A rate can improve while the number of errors rises, because more is named. Both are said.

The last part of every `history` report lists the rows on which the old and the new rules disagree. Reports of earlier versions are kept as they were.

## Rules that keep the numbers honest

- **No answer may leak.** The analysis does not reference the simulator or the cases, and gets no case names. Tests check
  this, and also that names, order and loudness do not matter and that the readings of another recording explain nothing.
- **The independent cases know nothing of the analysis.** None of `NoiseTrace.Evaluation.Blind`, `.Locked`, `.Everyday` and `.Unseen` may
  reference `NoiseTrace.Simulation`, `NoiseTrace.Dsp` or `NoiseTrace.Analysis`. They were written without reading them, by different
  authors, each with a synthesis of its own.
- **Locked cases stay locked.** The program refuses to run them without a reason, and never shows their details. When a version was
  changed after its results had been seen, the results must say so, and the cases that were looked at move to the development sets.
- **Recordings are split by origin.** A data set, an uploader, a device or a place is either in development or locked, never in both.
- **Four kinds of data are never added up:** simulated sound and sensors; real recordings with invented sensor values;
  real recordings without any; real recordings made harder on purpose.
- **A real recording without sensor values proves nothing about hardware diagnosis.** For those only the description of the
  sound is judged (tone, hum, air, ticking ...), and whether the app refrains from naming a part.

## How an answer is judged

The headline of the report counts, because that is what a user takes away. The first question is always whether the data could show the
source at all. **A part that is named without evidence is an error even when it happens to be the right one.**

| The data are sufficient | Meaning |
|---|---|
| Right part | Names the part, and it is right |
| Right kind only | Names only the kind of source ("a fan") |
| Right among several | "A or B, cannot be told apart", and the right one is among them |
| Wrong source | Names something else |
| Missed | Names nothing |

| The data are not sufficient | Meaning |
|---|---|
| Justified refusal | Names nothing |
| Fitting kind | Names only a kind of source that can be heard, such as mains hum. No part of the PC is blamed |
| Reasonable candidates | Several parts that really cannot be told apart |
| Lucky part | One particular part, right by luck |
| Unsupported and wrong | One particular part, or several, and it does not fit |

| Either way | Meaning |
|---|---|
| Overlooked | "Nothing notable", or an all-clear for the PC, although there is a clear noise |
| Rightly nothing, needless report | The two answers to an ordinary PC |
| Only surroundings | Says of an ordinary PC only that there are sounds around it. Neither of the two |

What the data allow is decided when a case is written, by what a careful expert could conclude from exactly this recording:
if the responsible part has no sensor, or two parts always worked together, the right answer is "cannot be determined",
although the author of the case knows better.

### What was wrong with the scoring of 0.10.0

It counted a name as right whenever the case listed it as acceptable, also where the data could not show the source, and it did not
count sets of candidates at all. So the published "0 of 74 false alarms" hid one particular part named without evidence, one set of candidates
that did not fit, two that did, and three times "mains hum"; "a fan" counted as right for a whining graphics card; and "the PC itself is
not conspicuous" passed for a justified refusal although the PC made the noise. The files `test.md` in `results\0.10.0` and `results\v0.9.0` are the original results. The files `former-test.md`
next to them are the same versions on the same cases with the scoring described here.