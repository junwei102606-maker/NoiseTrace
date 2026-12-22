# NoiseTrace.Statistics

Decides how well a recording supports "this sound changes together with this sensor". No dependencies, not even Core:
plain arrays in, graded records with every intermediate number out. Specification: `docs/research/correlation-statistics.md`;
where the code differs, the reason is listed below. No p-value here is a fault probability; never show one as such.

## All sounds against all sensors

```csharp
var result = FamilyAnalysis.Run(
    [new FeatureSeries("band:8000-16000", frameTimes, bandDb),                       // NaN = not measurable
     new FeatureSeries("tonefreq:1200", frameTimes, toneHz, FeatureKind.FrequencyHz)],
    [new SensorSeries("gpu.power", pollTimes, watts, SensorQuantity.Power) { AveragingSeconds = 1 },
     SensorSeries.FromEvents("charger", [(80, false), (170, true)], start, end)],    // changes instead of readings
    new FamilyOptions { Start = start, End = end, Seed = 1 });                       // Guided = ... for a guided test

PairResult p = result["band:8000-16000", "gpu.power"];
// p.Level, p.Reason, p.Basis (which test carries it), p.Direction, p.Events.NetDelta, p.Correlation.PeakSpearman ...
foreach (SensorGroup g in result.Groups) { }   // g.FeatureId, g.SensorIds, g.Level
```

- **`Level` is what may be said about that sensor alone.** Sensors that moved together are `Inconclusive` with reason
  `CannotSeparate`; the level then belongs to the group (`result.Groups`, `p.GroupSensorIds`). A sensor that adds nothing
  once another is known is `Inconclusive`/`ExplainedByOtherSensor` (`p.ExplainedBySensorId`). `OwnLevel` is the level before this step.
- `NotAssessable` (the data cannot answer) differs from `None` (a moderate relationship would have shown). `Reason` says why.
- All times are seconds on one monotonic clock, ascending. Everything is put on 1 s cells: median per cell for sounds, mean,
  interpolation or hold for sensors, nothing across gaps. Lags are in cells, positive = the sound follows.
- Pass at most about 8 features and 8 sensors, features chosen without looking at the sensors. The correction covers every
  assessable pair (`result.Comparisons`; show it). Expect about 1 in 13 unrelated pairs to reach `Weak`: word it as a hint.
- Report a lag only if `Correlation.LagResolved`. Several recordings: `CombinedEvidence.Of(results)`.

| Level | Events: change of sound at sensor changes | Correlation (drift removed, best lag) | Guided test |
|---|---|---|---|
| Strong | ≥ 6 dB, interval ≥ 3 dB, ≥ 5 changes, ≤ 1 in 10 against, `EventHolmP` ≤ 0.01 | \|ρ\| ≥ 0.7, interval ≥ 0.5, Holm p ≤ 0.001, above all ≥ 19 surrogates by ≥ 4 sd, N_eff ≥ 15, repeated ≥ 5 times | ≥ 6 dB, interval ≥ 3 dB, p ≤ 0.01 |
| Moderate | ≥ 3 dB, interval ≥ 1 dB, ≥ 3 changes, ≤ 1 in 5 against, `EventFamilyP` ≤ 0.05 | \|ρ\| ≥ 0.5, interval ≥ 0.3, FDR ≤ 0.05, shift p ≤ 0.05, N_eff ≥ 8, repeated ≥ 3 times | ≥ 3 dB, interval ≥ 1 dB, p ≤ 0.05 |
| Weak | ≥ 1 dB, p ≤ 0.05 (0.02 with 1 or 2 changes, reason `SeenTooFewTimes`) | \|ρ\| ≥ 0.3, both p ≤ 0.05 | ≥ 1 dB, p ≤ 0.05 |
| None | ≥ 5 changes with the interval inside ±1 dB, and | interval inside ±0.3, N_eff ≥ 30 | |

Frequencies use 1.5, 4.5 and 9 % of the median instead of 1, 3 and 6 dB. "Repeated" = at sensor changes, or in every fifth
of the recording for a sensor that never settles. Fans also get a binned profile (`p.Profile`) that finds a resonance at
one speed; alone it is at most weak. Gates: 60 s (120 s for the correlation), 70 % coverage, sound range ≥ 1 dB, and sensor range (P95 - P5) at least:

| Quantity | Range | Lag scan | Settling time |
|---|---|---|---|
| Load, Power, Clock | 20 points; 10 W and 15 %; 200 MHz and 10 % | ±5 s | 2 s |
| FanSpeed, FanDuty | 150 RPM and 10 %; 10 points | ±15 s | 8 s |
| Temperature | 5 °C | ±30 s | 20 s |
| State, Other | both states held ≥ 10 s; 10 % | ±5 s | 2 s |

Short recordings shorten the lag scan so that 19 surrogates fit (±12 s at 10 min, ±5 s at 5 min).

**Between one and two minutes** only changes of the sensor count, compared over 10 s on either side instead of 20. Sensors that moved together are never taken apart there: all of them stay
candidates. **Evenly spaced repeats** (idle, busy, idle, busy) fit again when the pattern is moved by one round, so the shift test cannot succeed. Below five minutes it is enough there
that the sound changed by at least 3 dB at every one of at least four changes, in the same direction, with p ≤ 0.01 from the scatter. Simulated with 24 unrelated pairs per recording, one of
them reaches moderate in 0 to 3 % of recordings of 60 to 240 s, and strong in at most 0.4 %; a true change of 6 dB is found in 96 % at 100 s.

## Other entry points

- `ConditionTest.Compare(a, b)`: level in two conditions, one array of 1 s medians per segment, recorded A B A B. Gives delta
  (B - A), interval, consistency and level. A linear drift over the run order is estimated and removed from three segments
  on. One segment each is never above weak, two each never above moderate.
- `RandomisationTest.ProposeOrder(10, seed)` draws the on/off order of a guided test; pass the blocks as it ran to
  `FamilyOptions.Guided` or `RandomisationTest.Run`. Smallest p: 0.1, 0.029, 0.0079 for 6, 8, 10 blocks (two-sided, twice the
  one-sided figures in the research note), so strong needs 10 blocks.
- `ChangePoints.Detect(levels)`: lasting level steps ≥ 1 dB as candidate markers, not as evidence.
- `AssociationTest`, `EventTest` + `StateSegmentation`, `ProfileTest`, `GridAligner`: the single steps, on grid series.
- Primitives: `Correlation`, `Autocorrelation`, `Robust`, `TheilSen`, `Regression`, `EffectSize`, `MultipleTesting`,
  `Distributions`, `SeededRandom`.

Everything is static, stateless and thread-safe, and runs on the calling thread. Same data and seed give the same result on
every machine (own generator, rank sums in exact integers). 64 pairs take about 0.1 s for 10 min, 0.7 s for 1 h, 5 s for 4 h.

## How often it is wrong (simulation, 1 pair per 10 min recording, 4000 recordings per row)

| Unrelated data | Weak or above | Moderate or above | Strong |
|---|---|---|---|
| White noise; linear trends | 0 % | 0 % | 0 % |
| AR(0.9); AR(0.98) | 2.4 %; 7.7 % | 0 %; 0.3 % | 0 % |
| Random walks | 5.2 % | 0.1 % | 0 % |
| One step each, at different times | 4.6 % | 0 % | 0 % |
| On/off patterns on both sides | 8.0 % | 2.2 % | 0.1 % |
| **64 pairs at once**, AR(0.95); on/off (1000 recordings) | about 5 pairs each | 0.4 %; 6.9 % of recordings | 0 % |

Found: 2 dB change at 9 load changes (noise 1 dB) moderate or above in 98.8 %; 6 dB strong in 86 %; 8 dB among 64 pairs strong
in all 1000. `ConditionTest` without a difference (1000 runs per setting): moderate in ≤ 0.8 %, strong never. Its interval misses
the truth in 0 to 5 % of cases with noise like AR(0.8), but in 7 to 19 % with two repeats that scatter by 1 dB, and in 14 to 57 %
with one segment each in that situation, because it then only covers the noise within the segments.

## Where the code departs from the research note, and why (all shown by simulation)

- **Drift removal by moving mean, not median.** The median follows on/off states longer than a minute and deletes them.
- **N_eff sums the whole drift window, uses a t-test, and counts independent lags.** The recommended truncation rejected 4.9 %
  of unrelated on/off pairs at p ≤ 0.01; now 0.8 %. N_eff comes out at about half, so its floors were halved (30/15/10 to 15/8/5).
- **Family correction on p-values with unlimited resolution, plus the shift test**, instead of max-statistic. See
  `FamilyAnalysis.AdjustForFamily`. Events need no N_eff: their unit is the change, not the second.
- **Event interval accounts for shared stretches** of neighbouring changes; the plain t interval missed up to 15 %.
- **States split at the middle of P5..P95** (not P10..P90), so load bursts shorter than 10 % of the time are not lost in idle noise.
  A change counts only if the sensor really differs before and after. With 1 or 2 changes, windows are 10 s.
- **Change points** use the long-run variance; the first-difference estimate gave false alarms in 100 % of AR(0.8) recordings.
- No phase-randomised surrogates (optional in the note): no grade would use them.

## Limits

- A common cause at the same speed (a fan and a fridge switching together) is indistinguishable from a relationship.
- Relationships slower than about 2 minutes are only flagged (`SlowDriftOnly`), never confirmed.
- Exactly regular switching (say every 30 or 60 s) matches itself when shifted, so even a 6 dB change usually stops at
  moderate (at weak in a 5 min recording). A few seconds of irregularity, or a guided test, makes strong possible.
- In 5 min recordings with many pairs and only 4 or 5 switches, a false moderate appeared in 26 % of recordings with 64
  unrelated on/off pairs. Record 10 min or longer, or test fewer pairs.
- Between sensors that are similar but not identical, the less noisy one may be preferred.
- Settling times, lag ranges and sensor ranges are judgement, not measured on many machines.
