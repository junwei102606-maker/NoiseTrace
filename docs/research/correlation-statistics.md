# Statistically honest association analysis: audio features vs. hardware telemetry

Research note for NoiseTrace, dated 2026-12-20. Scope: how to relate audio feature series (band level, tone level, tone frequency) to telemetry series (GPU power, CPU load, fan RPM, AC state) without overclaiming.

Evidence tags used throughout:
- `[verified: url]` = confirmed in content retrieved for this report. "(snippet)" means only an abstract or search extract was readable, not the full text.
- `[from memory - unverified]` = textbook knowledge or engineering judgement, not re-checked online.
- `[simulated]` = result of the Monte Carlo runs described in section 3.5 (pure Python standard library, run in-session, no files kept). These are small simulations, not published results; they must be reproduced as C# tests.
- `[proposed]` = a default chosen here; defensible but not derived from a standard.

> **This is the research from before the implementation.** Several of its recommendations did not hold up in simulation and
> were replaced, for example median detrending and the max-statistic correction. What the code does and how it was tested
> is described in [`src/NoiseTrace.Statistics/README.md`](../../src/NoiseTrace.Statistics/README.md).

## 1. Conclusions first

1. Naive p-values on these series are useless. With two independent AR(1) series (phi = 0.9, N = 600) the textbook Pearson test rejected at "p <= 0.05" in 53% of runs; for independent random walks, 92% `[simulated]`. The cause is autocorrelation: adjacent samples are not independent `[verified: https://www.biorxiv.org/content/10.1101/2020.11.29.402719v3]`.
2. No single correction is safe. The AR(1) effective-sample-size formula failed on independent linear trends (100% false positives) and on independent single steps (75%). Circular-shift and phase-randomised surrogates on raw series gave 26% and 18.5% on random walks and 100% on trends `[simulated]`, matching Harris's "up to 100%" warning `[verified: https://www.biorxiv.org/content/10.1101/2020.11.29.402719v3]`.
3. What worked in simulation: (a) remove slow drift first (moving-median/mean high-pass, about 120 s), (b) rank-based (Spearman) lag-scanned statistic, (c) two independent nulls that must both pass (non-overlapping circular shifts and an effective-sample-size test), (d) an effect-size floor, (e) repeat consistency across several state transitions. Together these held "moderate" false positives at or below about 4% and "strong" at or below about 1.4% in every null scenario tried `[simulated]`.
4. The best-calibrated single test was the event-locked before/after test (section 6.4): 4.6-6.2% false positives at nominal 5% across all nulls including random-walk drift `[simulated]`. It also maps directly onto what users understand ("in 8 of 9 load changes the 8-12 kHz band rose by about 6 dB").
5. Repetition beats duration. One coincident step cannot be distinguished from coincidence by any statistic; several reversals can. A guided test where the app randomises when a load is switched gives a p-value that is valid under arbitrary drift `[verified: https://www.biorxiv.org/content/10.1101/2020.11.29.402719v3.full]`.
6. When sensors move together (game start), report the group and say "cannot separate"; do not split the credit.
7. User-facing output is six qualitative levels with explicit thresholds (section 9). No fault probabilities are computed, because there are no calibrated base rates to support them.
8. Everything needed is implementable in roughly 1-1.5 kLOC of dependency-free C#. MathNet.Numerics is optional, not required (section 11).

## 2. Choice of correlation coefficient

Notation: x = telemetry, y = audio feature, both on a common 1 s grid, N paired samples.

| Coefficient | Definition | Good for | Fails when |
|---|---|---|---|
| Pearson r | sum((x-mx)(y-my)) / sqrt(sum((x-mx)^2) * sum((y-my)^2)) | Linear relations, e.g. dB vs log(RPM) | Outliers (unbounded influence function) `[verified: https://link.springer.com/article/10.1007/s10260-010-0142-z (snippet)]`; curvature; a single step dominates |
| Spearman rho_s | Pearson r on mid-ranks | Any monotone relation; robust to clicks and speech bursts | Non-monotone relations (resonance peak); heavy ties (binary or coarsely quantised sensors) |
| Kendall tau_b | (C - D) / sqrt((C+D+Tx)(C+D+Ty)), C/D = concordant/discordant pairs `[from memory - unverified]` | Small N, many ties; interpretable as pair agreement | Same non-monotone blind spot; O(N log N) needs a merge-sort implementation; values are numerically smaller than rho_s for the same data, which confuses thresholds |

- Spearman and Kendall have bounded influence functions and more than 70% efficiency at the normal model for all correlation values `[verified: https://link.springer.com/article/10.1007/s10260-010-0142-z (snippet)]`.
- Under bivariate normality rho_s = (6/pi) asin(r/2) and tau = (2/pi) asin(r) `[from memory - unverified]`. Do not compare tau against thresholds written for r.
- Robust alternatives: percentage-bend and skipped correlations (minimum covariance determinant) `[verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC3541537 (snippet)]`. A later commentary reports skipped correlations are prone to false positives (same search extract). They add code and tuning for little gain here.
- Non-monotone case (fan resonance: level peaks at one RPM, then falls): rho_s can be near 0 with a strong dependence. Use a binned profile: split the sensor range into 6-10 quantile bins, take the median level per bin, and report the correlation ratio eta^2 = SS_between / SS_total `[from memory - unverified]`, tested with the same circular-shift null.
- Binary sensors (AC state): do not correlate; use the two-state comparison (section 6).

**Decision:** Spearman is the default statistic; Pearson on (dB, transformed sensor) is reported only as a descriptive slope ("about +2.1 dB per 10 W"); Kendall is not needed; binned eta^2 profile is the non-monotone fallback for fan RPM. Measured benefit: with 5% of cells carrying +15 dB spikes, Spearman detected a true 2 dB effect in 99.3% of runs vs 97.3% for Pearson under the same test `[simulated]`. The gap is small, and it was measured with the earlier overlapping-window surrogate (section 3.4), so only the relative comparison is meaningful.

## 3. Autocorrelated series

### 3.1 Why naive p-values are invalid
The t-test for r (t = r sqrt((N-2)/(1-r^2)), df = N-2) and Fisher's z (SE = 1/sqrt(N-3)) assume N independent pairs. For two independent stationary series the variance of r is approximately (1/N) * sum over all lags k of rho_xx(k) rho_yy(k), not 1/N `[verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC6693558]`. Slow series make that sum large. Spurious regression between independent random walks is the classic extreme case `[verified: https://econpapers.repec.org/RePEc:eee:econom:v:2:y:1974:i:2:p:111-120 (snippet)]`.

### 3.2 Effective sample size formulas

| Name | Formula | Source tag |
|---|---|---|
| AR(1) form (Bartlett 1935; widely cited as Bretherton et al. 1999) | N_eff = N (1 - r1x r1y) / (1 + r1x r1y), r1 = lag-1 autocorrelation of each series | `[verified: https://xskillscore.readthedocs.io/en/stable/api/xskillscore.effective_sample_size.html]`, `[verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC6693558]` |
| Quenouille 1947 | N_eff = N / sum_{k=-inf..inf} rho_xx(k) rho_yy(k) | `[verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC6693558]` |
| Bayley-Hammersley / Clifford / Pyper-Peterman | N_eff = N / (1 + 2 sum_{k=1..K} ((N-k)/N) rho_xx(k) rho_yy(k)); equivalently 1/N* = 1/N + (2/N) sum ((N-k)/N) rho_xx(k) rho_yy(k) | `[verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC6693558]`; Pyper & Peterman's original text was not accessible, notation unverified |
| For a mean (used in section 6) | N_eff = N (1 - r1) / (1 + r1); general: N / (1 + 2 sum rho(k)) | `[from memory - unverified]` |

- Truncation of the lag sum: Pyper & Peterman found K = N/5 best; Anderson suggested N/4; Afyouni et al. truncate each ACF at the first lag where |rho(k)| < 1.96/sqrt(N) and use the larger of the two cut-offs `[verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC6693558]`.
- Worked numbers: r1x = r1y = 0.9 gives N_eff = 0.105 N (600 samples -> 63). r1 = 0.98 gives 0.0202 N (600 -> 12).
- Limits: all assume stationarity and zero true correlation. At true rho = 0.5 the Bayley-Hammersley and Quenouille forms overestimate the variance by more than 30%; Fisher's z is no longer variance-stabilised under autocorrelation `[verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC6693558]`. So N_eff is a screening test of "no relation", not a way to build tight confidence intervals.
- Measured failure `[simulated]`: on trends and steps the lag-1 coefficient understates the memory, so the AR(1) form is badly anti-conservative (100% and 75% false positives); the full-sum form with K = N/5 gave 14% on random walks and 99% on trends. After drift removal both behave (section 3.5).

### 3.3 Pre-whitening and first-differencing
- Pre-whitening: fit AR(p) to each series and correlate the residuals `[from memory - unverified]`; recommended workflow in Dean & Dunsmuir (stationarity check, pre-whitening, then CCF) `[verified: https://mijn.bsl.nl/article/10.3758/s13428-015-0611-2 (snippet)]`.
- First-differencing: dx_t = x_t - x_{t-1}.
- Both control type I error but reduce power when the real covariation is low-frequency; they can raise power when low-frequency processes explain only part of it `[verified: Pyper & Peterman 1998 abstract, DOI 10.1139/f98-104 (snippet via aggregator)]`.
- Measured `[simulated]`: differencing was the most robust null control (4-6% in every null scenario including trends, steps and random walks). But for a fan-like response (first-order lag 8 s plus 3 s delay) sample-level differencing cut power from 97% to 19% (relative comparison from the earlier overlapping-window surrogate variant; the corrected pipeline reproduced the 97% figure). Differencing white noise induces rho(1) = -0.5 in both series and inflated the naive test to 12.5%; an N_eff or surrogate test is still required after differencing.
- AR(1) pre-whitening left 41% false positives on independent trends `[simulated]`; it is not a drift remedy.

**Decision:** use a moving-window high-pass (subtract a centred 121 s moving median) instead of differencing. It kept 97% power for the lagged fan case and held nulls near nominal once combined with the tests in 3.4 `[simulated]`. Cost: relationships slower than about 2 minutes are not testable inside one recording and must be labelled as such.

### 3.4 Surrogate and resampling tests

| Method | What it preserves | Pitfalls |
|---|---|---|
| Circular shift: y'_t = y_{(t+s) mod N} | Both autocorrelation structures exactly | Wrap-around discontinuity; assumes cyclo-stationarity; "up to 100%" false positives with drift `[verified: https://www.biorxiv.org/content/10.1101/2020.11.29.402719v3.full]`. Number of informative shifts is only about N / decorrelation time |
| Linear shift (Harris): shift without wrap, truncate | Same, without the splice | Conservative: with n shifts reject at alpha only if count m <= alpha(n+1); valid if one series is stationary; roughly twofold power loss `[verified: same]` |
| Phase randomisation (Theiler 1992; Ebisuzaki 1997): FFT, random phases with Hermitian symmetry, inverse FFT | Power spectrum, hence autocorrelation `[verified: https://pyleoclim-util.readthedocs.io/en/v0.7.2/utils/correlation/corr_isospec.html (snippet)]` | Assumes stationary linear Gaussian process; end-point mismatch leaks high-frequency energy; over-assigns significance to strongly periodic series `[verified: https://arxiv.org/pdf/1504.01611 (snippet)]` |
| IAAFT (Schreiber & Schmitz) | Spectrum and amplitude distribution `[from memory - unverified]` | Iterative, more code; same stationarity assumption |
| Moving/circular block bootstrap (Kunsch 1989; Politis & Romano) | Short-range dependence inside blocks | Block length choice; optimal order N^(1/3) `[verified: search extract of block-bootstrap literature, e.g. https://arxiv.org/pdf/0804.4361 (snippet)]`; data-driven choice in Politis & White 2004 with the 2009 correction `[verified: https://public.econ.duke.edu/~ap172/Patton_Politis_White_2009.pdf (snippet)]` |
| Pseudosession / randomisation | Nothing assumed about the data | Requires that the app generated the schedule randomly `[verified: https://www.biorxiv.org/content/10.1101/2020.11.29.402719v3.full]` |

How many surrogates:
- p = (b + 1) / (M + 1), b = surrogates at least as extreme as observed; never report 0 `[verified: https://arxiv.org/abs/1603.05766]` (formula form confirmed in search extracts of the paper and its citing literature).
- Rank-order minimum for alpha = 0.05: 19 surrogates one-sided, 39 two-sided `[verified: https://www.pks.mpg.de/tisean/Tisean_3.0.1/docs/surropaper/node8.html]`.
- Monte Carlo error of p is sqrt(p(1-p)/M): at p = 0.01, M = 999 gives +-0.003; M = 199 gives +-0.007. Use M = 999 for random surrogates `[proposed]`.
- Circular shifts are different: there are only about (N - 2 s_min) / (2L + 1) non-overlapping lag windows. N = 600, L = 10 gives 23, so the smallest reachable p is 1/24 = 0.042. Reaching p <= 0.01 needs about 100 windows, i.e. N >= about 2100 s for L = 10. Drawing 999 random shifts from 480 positions adds no information.

Implementation trap found while simulating: if the statistic is "max |r| over lags -L..+L" and surrogates are taken at every shift, neighbouring shifts share the same maximum. The observed window then ties for first place far too often: p <= 0.01 occurred in 5-9% of null runs `[simulated]`. Surrogate shifts must be spaced at least 2L + 1 apart.

### 3.5 Monte Carlo evidence produced for this report `[simulated]`
N = 600 (10 min at 1 Hz). Lag-0 tests, false-positive rate at nominal 5%, 1000 runs per null row (95% Monte Carlo error about +-1.4 points), 500 per power row:

| Scenario | Naive | N_eff AR(1) | N_eff sum (K=N/5) | Diff + N_eff | Circ. shift raw | Circ. shift, linear detrend | Circ. shift, differenced |
|---|---|---|---|---|---|---|---|
| White / white | 6.6 | 6.6 | 6.4 | 4.3 | 6.1 | 6.1 | 6.0 |
| AR(0.9) / AR(0.9) | 53.1 | 4.9 | 5.8 | 4.3 | 7.0 | 8.1 | 4.6 |
| AR(0.98) / AR(0.98) | 77.2 | 4.5 | 5.8 | 4.1 | 9.1 | 11.2 | 4.0 |
| Random walk / random walk | 91.7 | 4.3 | 14.2 | 4.1 | 26.5 | 15.7 | 4.1 |
| Independent linear trends | 100 | 100 | 99.4 | 4.4 | 100 | 4.9 | 4.5 |
| Independent single steps | 95.8 | 74.5 | 19.5 | 5.7 | 29.7 | 14.3 | 4.8 |
| Coincident single step (confound) | 100 | 100 | 77.6 | 5.6 | 67.2 | 49.2 | 4.4 |
| Power: 4-cycle square wave, 1 dB step, AR(0.8) noise sd 1 dB | 100 | 98.2 | 96.2 | 99.4 | 80.6 | 87.8 | 99.2 |

A 20000-run check of the naive test on white noise gave 4.73%, so the 6.6% in row 1 is sampling noise from one random stream.

Candidate pipeline (121 s high-pass, Spearman, lag scan +-10 s, non-overlapping circular windows, N_eff test with adaptive truncation and a (2L+1) Bonferroni factor), 600 runs per row:

| Scenario | Circ. p<=.05 | N_eff p<=.05 | Both | "Moderate" rule | "Strong" rule |
|---|---|---|---|---|---|
| Nulls (white, AR 0.9, AR 0.98, random walk, trends, single steps, independent on/off signals) | 3.3-7.5 | 2.2-6.8 | 2.0-4.2 | 0-4.2 | 0-0.2 |
| Coincident single step | 9.5 | 5.7 | 4.2 | 1.3 | 0 |
| True 1 dB step, about 9 transitions | 84.5 | 86.3 | 80.2 | 78.8 | 11.2 |
| True 2 dB step | 100 | 100 | 100 | 100 | 80.0 |
| Lagged fan-like response, 2 dB | 97.0 | 99.5 | 97.0 | 97.0 | 37.2 |

Rules tested: moderate = both p <= 0.05, |rho_s| >= 0.3, N_eff >= 15; strong = circular p <= 0.05, N_eff p <= 0.001, |rho_s| >= 0.5, N_eff >= 30, margin z >= 4 over the surrogate distribution. At N = 1800 (150 runs) nulls stayed at 0.7-2.0% moderate, 0% strong.

Phase-randomised surrogates (N = 512, M = 99, 200 runs, +-3 points): raw series gave 18.5% on random walks, 100% on trends, 23.5% on single steps; after the 121 s high-pass 4.0-9.5% at p <= 0.05 and 0.5-3.5% at p <= 0.01. Usable only after drift removal and still mildly anti-conservative.

### 3.6 Computational cost
- One correlation is O(N). Ranking is O(N log N).
- Circular cross-correlation for all N shifts: O(N^2) directly (N = 3600: 1.3e7 multiply-adds per pair) or O(N log N) by FFT.
- Phase randomisation needs one inverse FFT per surrogate if the statistic is computed as IFFT(conj(X') * Y), which yields all lags at once `[simulated: used this form]`.
- Measured pure-Python reference: full test for one pair took about 7 ms at N = 600 and 53 ms at N = 1800. Compiled C# should be 50-100x faster `[from memory - unverified estimate]`; 64 pairs at N = 3600 should finish well under 1 s without FFT.
- Paired block bootstrap for a Spearman CI: 1000 resamples x re-ranking; run it only for pairs that reach "weak" or better.

## 4. Lagged cross-correlation, alignment and gaps

Convention: r_xy(k) = corr(x_t, y_{t+k}); k > 0 means the sound follows the sensor.

**Common grid.** Use the telemetry period (1 s) as the grid and bring audio down to it. Do not upsample telemetry to 20-50 Hz: it multiplies N without adding information, and interpolation biases ACF/CCF and strongly overestimates persistence `[verified: https://npg.copernicus.org/articles/18/389/2011/]`.

**Audio aggregation per 1 s cell** `[proposed]`:
- Band level and tone level: median of the per-frame dB values (L50). The energy mean 10 log10(mean(10^(L/10))) is dominated by clicks and speech; compute it as a secondary value and flag "transients present" when the two differ by more than 3 dB.
- Tone frequency: median over frames where the tone was detected; also store the detected fraction.
- A cell with fewer than 50% valid frames is missing.

**Telemetry to grid** `[from memory - unverified]`:

| Method | Use for | Side effects |
|---|---|---|
| Zero-order hold (last value) | States and step-like values: AC state, power plan, fan duty steps | Causal; adds an average delay of half a sampling period; never invents intermediate values |
| Linear interpolation | Continuous sensors (power, temperature, RPM) when neighbours are <= 2.5 s apart | Uses the future sample (acausal); low-pass effect reduces variance and can inflate correlation of smooth signals |
| Mean of samples in cell | Telemetry polled faster than 1 Hz | Matches the audio aggregation window |

Timestamps for both streams must come from one monotonic clock; wall-clock time can jump.

**Gaps.** Mark missing cells as NaN; never interpolate across more than 3 s (states: hold up to 5 s) `[proposed]`. Compute each lagged correlation on pairwise-valid cells and skip any lag or shift with less than 70% valid pairs. Below 70% overall coverage or fewer than 120 valid pairs: not assessable. If a gap exceeds 30 s, treat the pieces as separate blocks and shift within blocks only.

**Maximum lag.** Choose by physics, not by scanning widely `[proposed; needs device verification]`: +-5 s for electrical quantities (power, load, clock), +-15 s for fan RPM, +-30 s for temperatures. Hard limits: L <= N/10 and at least 20 non-overlapping surrogate windows, i.e. N >= 20 (2L + 1). Every extra lag is an extra comparison; the surrogate statistic must take the maximum over the same lag window.

**Interpreting the peak lag.**
- Resolution is one grid cell at best. Treat |k*| <= 2 s as "simultaneous within resolution".
- Observed lag = physical lag + audio aggregation delay - sensor reporting latency. Fan tachometer and driver power values may already be averaged or delayed by an unknown amount `[from memory - unverified]`, so a small negative lag (sound appears to lead) is not evidence of anything.
- Autocorrelated series give broad, flat CCF peaks. Report a lag only if its block-bootstrap 95% interval is narrower than 5 s and the peak is not at the edge of the lag window; otherwise say "timing unresolved".
- Never infer the direction of causation from the sign of the lag. A genuine CCF still does not establish causality `[verified: https://mijn.bsl.nl/article/10.3758/s13428-015-0611-2 (snippet)]`.

## 5. Several hardware variables changing together

- Partial correlation: r_xy.z = (r_xy - r_xz r_yz) / sqrt((1 - r_xz^2)(1 - r_yz^2)); in general from P = R^-1: r_ij.rest = -P_ij / sqrt(P_ii P_jj); degrees of freedom N_eff - 2 - (number of controls) `[from memory - unverified]`.
- Multiple regression of the audio feature on standardised sensors, with autocorrelation-robust (Newey-West) standard errors or the circular-shift null applied to the R^2 gain `[from memory - unverified]`.
- VIF_j = 1 / (1 - R_j^2), R_j^2 from regressing sensor j on the others. Rules of thumb 4, 5 or 10 are common, and O'Brien warns against applying them mechanically `[verified: https://link.springer.com/content/pdf/10.1007/s11135-006-9018-6.pdf (snippet)]`. Two sensors with |r| = 0.9 have VIF = 5.3.
- Relative importance (LMG / Shapley): average each sensor's sequential R^2 gain over all orderings `[verified: https://prof.bht-berlin.de/groemping/relaimpo (snippet)]`. With up to 6 sensors that is 64 subset regressions. LMG splits shared variance evenly; it does not resolve who is responsible, so it must not be shown as "GPU 40%, fan 35%".
- Preferred display is a unique/shared split: unique_j = R^2_full - R^2_without_j; shared = R^2_full - sum(unique_j) `[from memory - unverified]`.

**Policy** `[proposed]`:
1. Cluster sensors whose high-passed series have |rho_s| >= 0.8, or whose state transitions coincide within the guard time in at least 80% of events.
2. Grade the cluster as one unit (first principal component or the member with the largest effect).
3. Inside a cluster, name a single member only if its unique R^2 >= 0.05 with a surrogate p <= 0.05 and its VIF < 5. Otherwise output "cannot separate" with the members listed.
4. Suggest the experiment that would separate them: hold the fan at a fixed speed while load changes; cap FPS; run a CPU-only load; unplug the charger at idle.
5. Physical discriminators can be shown as hints, clearly labelled as heuristics `[from memory - unverified]`: tone frequency proportional to RPM points to a fan; sound stopping within a second of the load ending points away from fans (which coast down).

**Minimum variation** `[proposed; needs device verification]`. A sensor is assessable only if its robust range (P95 - P5) reaches: load >= 20 percentage points; power >= max(10 W, 15% of observed maximum); fan >= max(150 RPM, 10% of median); temperature >= 5 C; binary state: each state held for >= 10 s at least once. Also at least 8 distinct values (unless binary). The audio feature must vary by >= 1 dB (P95 - P5). A sensor that fails is "not assessable", which is different from "no relationship": absence of variation says nothing about the relationship.

## 6. Before/after state comparison

### 6.1 Tests
- Welch: t = (m1 - m2) / sqrt(s1^2/n1 + s2^2/n2), df = (s1^2/n1 + s2^2/n2)^2 / ((s1^2/n1)^2/(n1-1) + (s2^2/n2)^2/(n2-1)) `[from memory - unverified]`. Preferred over Student's t by default: better type I control with unequal variances, little loss otherwise `[verified: https://doaj.org/article/0281c8775a014ae2a55e7f89b78969af (snippet)]`.
- Mann-Whitney tests P(X < Y) + 0.5 P(X = Y) = 0.5, not equality of medians, and is sensitive to shape and spread `[verified: https://econpapers.repec.org/RePEc:taf:amstat:v:72:y:2018:i:3:p:278-286 (snippet)]`. Brunner-Munzel is the heteroscedastic version `[verified: https://en.wikipedia.org/wiki/Brunner_Munzel_Test (snippet)]`.
- Both assume independent observations. Feeding them 1 Hz samples from two segments overstates n by the same mechanism as section 3. Neither is used on raw samples.

### 6.2 Effect sizes
- Primary: level difference in dB, delta_L = L50(B) - L50(A), with a 95% interval. Anchors: about 1 dB is the just-noticeable difference under good conditions, 3 dB is a doubling of power, 10 dB is roughly a doubling of loudness `[verified: https://hyperphysics.gsu.edu/hbase/Sound/loud.html (snippet)]`.
- Cliff's delta = (#(b > a) - #(b < a)) / (n_a n_b) = 2A - 1, A = Vargha-Delaney `[from memory - unverified]`. Labels 0.147 / 0.33 / 0.474 come from Romano et al. 2006, an unpublished conference paper cited through software documentation `[verified: https://search.r-project.org/CRAN/refmans/effsize/html/cliff.delta.html]`.
- Cohen's d = (M1 - M2) / SD_pooled; Hedges' g = d (1 - 3 / (4(n1 + n2) - 9)); the 0.2 / 0.5 / 0.8 benchmarks are arbitrary and should not be read rigidly `[verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC3840331]`. Steady machine noise has a tiny within-state SD, so a 0.5 dB change can give d = 5. Do not show d to users; grade on dB.

### 6.3 Within-segment autocorrelation and repeated trials
- Unit of analysis is the segment or the transition, not the sample. One summary (median dB) per segment.
- With K transitions, use the K signed changes: t-interval with K - 1 df for K >= 3, exact sign-flip permutation p (minimum 2^(1-K) two-sided) `[from memory - unverified]`.
- With one A/B pair, a moving-block bootstrap inside each segment (block = clamp(2 tau_int, 5 s, n/5), 2000 resamples) gives an interval for "this one comparison" only. It measures noise within the segments, not whether the change would recur.
- Why repetition matters more than duration: within one transition, anything else that changed at that moment (heating, a fridge compressor, the user moving) is perfectly confounded. Longer segments only shrink within-segment noise. If drift is equally likely to go either way, K consistent changes happen by chance with probability 2^(1-K): 0.25 for K = 3, 0.0625 for K = 5, 0.031 for K = 6.
- Single-case design standards point the same way: at least 3 demonstrations of the effect at different times; 5 or more data points per phase (3-4 with reservations) `[verified: https://ies.ed.gov/ncee/WWC/Docs/ReferenceResources/wwc_scd.pdf (snippet)]`. Randomised AB designs have adequate power only for large effects; ABAB is recommended otherwise `[verified: https://pubmed.ncbi.nlm.nih.gov/30022457 (snippet)]`.
- Guided randomised test: the app draws the on/off order at random and either applies a synthetic load itself or prompts the user. The p-value is the rank of the observed statistic among statistics from re-drawn schedules; valid under any drift or autocorrelation, and the only design here that supports a causal statement `[verified: https://www.biorxiv.org/content/10.1101/2020.11.29.402719v3.full]`. Reachable p: 6 blocks (3 on, 3 off) give C(6,3) = 20 orders, minimum p = 0.05; 8 blocks give 70, p = 0.014; 10 blocks give 252, p = 0.004.

### 6.4 Event-locked test (recommended default for state changes)
1. Transitions t_k with direction d_k = +1 (off to on) or -1.
2. delta_k = d_k (median(y over [t_k + G, t_k + G + W]) - median(y over [t_k - G - W, t_k - G])).
3. T = mean(delta_k); consistency = share of delta_k with the majority sign.
4. Null: circularly shift the whole event train by every offset outside +-s_min (keeps the spacing between events) and recompute T; p = (1 + #{|T_s| >= |T|}) / (1 + number of shifts).

`[simulated]` with W = 20 s, G = 2 s, s_min = 40 s, N = 600, 500 runs per row: false positives at p <= 0.05 were 4.6-6.2% for white, AR(0.9), AR(0.98), random-walk, own-on/off-pattern and trend nulls; 0.2-1.8% at p <= 0.01. The rule "p <= 0.05, K >= 3, >= 80% consistent, |T| >= 1 dB" fired in 0-2.8% of null runs; "p <= 0.01, K >= 5, >= 80% consistent, |T| >= 1 dB" in 0-1.4%. Power for a 2 dB step with about 9 transitions: 100% and 98%; with added random-walk drift 96% and 89%; with only about 4 transitions 76% and 29%. A fan-like lagged response with a 2 s guard dropped to 70%, so the guard must be set per sensor class.

## 7. Change-point detection

| Method | Mode | Notes |
|---|---|---|
| CUSUM (Page 1954) | Online | S_hi(i) = max(0, S_hi(i-1) + x_i - mu0 - k); S_lo(i) = max(0, S_lo(i-1) + mu0 - k - x_i); alarm above h. k = half the shift to detect, h about 4-5 sigma `[verified: https://www.itl.nist.gov/div898/handbook/pmc/section3/pmc323.htm]` |
| Page-Hinkley | Online | CUSUM variant with running mean and forgetting factor; river defaults min_instances 30, delta 0.005, threshold 50, alpha 0.9999 `[verified: https://riverml.xyz/latest/api/drift/PageHinkley/]`. Defaults are for unit-scale streams; retune for dB |
| Bayesian online CPD (Adams & MacKay 2007) | Online | Posterior over run length by message passing `[verified: https://arxiv.org/abs/0710.3742]`; needs a hazard rate and conjugate model; cost grows with run length unless pruned `[from memory - unverified]`. Over-engineered here |
| Binary segmentation | Offline | Greedy split, about O(C n log n); penalty example log(n) * dim * sigma^2 `[verified: https://centre-borelli.github.io/ruptures-docs/user-guide/detection/binseg/]` |
| PELT (Killick et al. 2012) | Offline | Exact minimiser of penalised cost; linear cost under mild conditions; more accurate than binary segmentation `[verified: https://arxiv.org/abs/1101.1438]`; parameters min_size, jump, pen `[verified: https://centre-borelli.github.io/ruptures-docs/user-guide/detection/pelt/]` |

**Recommendation** `[proposed]`:
- Telemetry states: no change-point algorithm. Threshold at the midpoint of P10 and P90, hysteresis +-10% of that range, minimum dwell 10 s. Binary sensors are used as-is.
- Audio features, offline (for the report): binary segmentation with L2 cost on the 1 s dB series after a 5 s median filter; sigma = 1.4826 * MAD(first differences) / sqrt(2); penalty 3 sigma^2 ln(N); minimum segment 10 s; at most 20 change-points; merge neighbours that differ by less than 1 dB. Positive autocorrelation produces extra change-points; multiply the penalty by (1 + r1) / (1 - r1) of the filtered residual `[from memory - unverified]`. PELT with the same cost is a drop-in upgrade if segmentation quality proves insufficient.
- Audio features, live UI: two-sided CUSUM on (x - running median) / (1.4826 MAD), k = 0.5, h = 5, re-baseline from the next 10 s after each alarm.
- Change-points only define candidate events. Their evidential weight comes from the tests in sections 3 and 6, not from the detector.

## 8. Multiple comparisons

- Bonferroni: p <= alpha / m.
- Holm step-down: sorted p_(k) <= alpha / (m + 1 - k); controls family-wise error without dependence assumptions; never less powerful than Bonferroni `[verified: https://en.wikipedia.org/wiki/Holm%E2%80%93Bonferroni_method]`.
- Benjamini-Hochberg: largest k with p_(k) <= (k/m) alpha; valid under independence and positive dependence. Benjamini-Yekutieli divides alpha by c(m) = sum_{i=1..m} 1/i for arbitrary dependence `[verified: https://en.wikipedia.org/wiki/False_discovery_rate]`.
- Max-statistic permutation: apply the same shift to all sensors at once, keep the maximum standardised statistic over all pairs and lags, and compare each observed pair against that distribution `[verified citation only: https://pubmed.ncbi.nlm.nih.gov/11747097/; method description from memory - unverified]`.

**Policy** `[proposed]`:
1. Keep the family small by construction. Audio analysis first picks at most 8 noise components (tones or bands that stand out) without looking at telemetry. Only sensors that pass the variation gate, at most 8 clusters, are tested. m <= 64. Testing 31 third-octave bands against 40 sensors (1240 tests) is not allowed.
2. Lags are handled inside each test by the max-over-lags statistic, not by counting them in m.
3. "Strong" and "moderate" require family-adjusted p-values (exact criteria in section 9). "Weak" may use unadjusted p <= 0.05 and must be worded as a hint.
4. Surrogate resolution interacts with correction: with M surrogates the smallest p is 1/(M+1), so Holm over m = 64 at 0.05 would need M >= 1279, more shifts than a 10-minute recording has. Therefore: max-statistic adjustment for every surrogate-based p (circular-shift, event-train, guided randomisation); Holm (strong) and BH (moderate) for the analytic N_eff p-values, which have no resolution limit.
5. Show the number of comparisons in the UI ("checked 6 noise components against 5 sensors").

## 9. Evidence levels shown to users

All criteria in a row must hold. Effect size uses the event analysis when transitions exist, otherwise the continuous analysis. `[proposed]`, calibrated against section 3.5 and 6.4.

| Level | Effect size | Significance | Sample | Repeat consistency | Confounding |
|---|---|---|---|---|---|
| Strong | \|delta_L\| >= 6 dB with 95% CI lower bound >= 3 dB, or \|rho_s\| >= 0.7 with CI lower bound >= 0.5 | Event path: family-adjusted (max-statistic) p <= 0.01. Continuous path: Holm-adjusted N_eff p <= 0.001, observed statistic above every surrogate (M >= 19) and margin z >= 4 | N_eff >= 30 | K >= 5 transitions, at most floor(K/10) against the majority sign; or guided randomised test p <= 0.01 | Named sensor separable (unique R^2 >= 0.05, VIF < 5); otherwise the level applies to the group |
| Moderate | \|delta_L\| >= 3 dB (CI lower >= 1 dB), or \|rho_s\| >= 0.5 (CI lower >= 0.3) | Event path: family-adjusted p <= 0.05. Continuous path: BH q <= 0.05 on N_eff p and circular-shift p <= 0.05 | N_eff >= 15 | K >= 3, at most floor(K/5) inconsistent | Same |
| Weak | \|delta_L\| >= 1 dB or \|rho_s\| >= 0.3 | Unadjusted p <= 0.05 in at least one test | N_eff >= 10 | K >= 1; K < 3 is labelled "seen once/twice" | Not required |
| Inconclusive | Passed the gates, none of the above | | | | Includes "cannot separate" members |
| No relationship detected | 95% CI of \|rho_s\| entirely below 0.3 and CI of delta_L inside +-1 dB | Not applicable | N_eff >= 30 | K >= 5 when judged by events | |
| Not assessable | Variation, coverage or duration gate failed | | | | |

Rationale for the numbers:
- dB steps follow the perceptual anchors in 6.2 (1 dB just noticeable, 3 dB double power, 6 dB four times power).
- rho_s = 0.3 / 0.5 / 0.7 correspond to about 9% / 25% / 49% shared rank variance. The 95th percentile of the lag-scanned null statistic was 0.30-0.40 for strongly autocorrelated nulls `[simulated]`, so 0.3 alone can only ever be "weak".
- Stable correlation estimates need roughly 250 independent samples in typical scenarios `[verified: https://epub.ub.uni-muenchen.de/17968/ (snippet)]`; N_eff of 15-30 is far below that, which is why intervals and lower bounds, not point estimates, drive the levels.
- Caps: a single coincident step can never exceed "weak"; a relationship visible only in the slow (>120 s) component can never exceed "weak" within one recording; conflicting direction across recordings caps at "inconclusive"; agreement across 2 or more recordings is stated in the text but does not by itself raise the level.

Wording rules:
- Say "changed together with", "rose when", "followed within about 3 s". Do not say "caused by", "is faulty", "is the source", or any percentage chance of a fault.
- Always state what else changed at the same time and how many times the pattern was seen.
- State the comparison count and the recording length.
- Every level below "strong" ends with the one experiment most likely to raise or kill it.

Templates:
- Strong: "The 8-12 kHz whine rose by about 7 dB (5-9 dB) each of the 6 times GPU power went above 150 W, and dropped each time it fell. This pattern is very unlikely to be coincidence in this recording. It shows the noise goes with GPU load; it does not by itself prove which component produces the sound."
- Moderate: "The 1.2 kHz hum was about 4 dB louder at higher fan speeds in 3 of 3 changes."
- Weak, seen once: "The buzz appeared when the charger was plugged in, but this was observed only once. Plug and unplug it three more times, 20 s apart, to check."
- Cannot separate: "GPU power, GPU fan speed and CPU load all changed together in this recording. The noise follows this group; NoiseTrace cannot tell which of them is responsible. Try: fix the fan speed, then repeat."
- No relationship detected: "Fan speed varied from 900 to 2100 RPM and the 8-12 kHz band stayed within 1 dB. A link of moderate size would have been visible."
- Not assessable: "CPU fan stayed between 1180 and 1210 RPM, so its influence could not be tested."

## 10. Recommended procedure (defaults)

1. **Grid.** 1 s cells from one monotonic clock. Audio: per-cell median dB (and median tone frequency). Telemetry: hold for states, mean or linear interpolation for continuous sensors, as in section 4.
2. **Gates.** >= 120 valid paired cells (300 recommended), coverage >= 70%, sensor variation thresholds from section 5, audio feature range >= 1 dB. Fail -> "not assessable", stop.
3. **Family.** At most 8 audio components x at most 8 sensor clusters (|rho_s| >= 0.8 clustering).
4. **Drift removal.** Subtract a centred moving median, window min(121 s, N/4), from both series. Keep the raw correlation for description only.
5. **Continuous test.** Spearman; T = max |rho_s(k)| over |k| <= L (5 / 15 / 30 s by sensor class); record k*.
   - Null A: circular shifts at s_min + j(2L + 1), s_min = max(3L, 60 s, 3 tau_int); p = (1 + count) / (M + 1); needs M >= 19.
   - Null B: N_eff from the truncated sum formula (truncate at first |rho(k)| < 1.96/sqrt(N), cap N/5, clamp to [2, N]); z = atanh(T) sqrt(N_eff - 3); p = min(1, (2L + 1) erfc(z / sqrt 2)).
   - Optional null C when an FFT is available and N < 2100: 999 phase-randomised surrogates of the high-passed series.
   - Interval: paired moving-block bootstrap at k*, block clamp(2 tau_int, 5, N/10), 1000 resamples, percentile limits.
6. **Event test.** States by threshold + hysteresis + 10 s dwell. Guard G = 2 / 8 / 20 s by class, window W = min(20 s, dwell - G) >= 5 s. Compute delta_k, T, consistency, circular event-train p (section 6.4), t-interval on delta_k when K >= 3.
7. **Guided test (optional).** 10 blocks of 20-40 s in random order (5 on, 5 off), 5 s guard; exact randomisation p, minimum 1/252 = 0.004. With 8 blocks the minimum is 0.014, which caps the result at "moderate".
8. **Confounding.** Unique/shared R^2 and VIF inside each cluster; "cannot separate" rule from section 5.
9. **Multiplicity.** Max-statistic adjustment for all surrogate-based p (circular, event-train, guided); Holm (strong) and BH (moderate) for N_eff p.
10. **Grade and word** using section 9. Store every intermediate number with the result so that the level can be audited.
11. **Determinism.** Fixed seed per analysis, own PRNG implementation, so that the same recording always gives the same level.

## 11. C# implementation notes

- Target .NET 10 (LTS, released 2025-11-11, supported to 2028-11-14; .NET 11 STS released 2026-11-10) `[verified: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core]`.
- No statistics dependency is required. Needed primitives: mid-ranks, Pearson, autocorrelation, moving median, circular cross-correlation, block bootstrap, erfc / normal CDF, Student t CDF (regularised incomplete beta), Holm, BH, OLS for <= 8 predictors (Cholesky), CUSUM, binary segmentation.
- `System.Numerics.Tensors` (MIT; newest 11.0.1 dated 2026-12-08, listed as compatible with net10.0; use the 10.0.x line with the .NET 10 runtime) provides `TensorPrimitives` span operations for dot products `[verified: https://www.nuget.org/packages/System.Numerics.Tensors]`.
- `MathNet.Numerics` 5.0.0 (MIT, 2022-04-03; 6.0.0-beta2 dated 2025-03-02; last repository commits 2025-03-02; 289 open issues) `[verified: https://www.nuget.org/packages/MathNet.Numerics]`, `[verified: https://github.com/mathnet/mathnet-numerics/commits/master]`. Works as a netstandard2.0/net6.0 library but is slow-moving. Use it at most as a test oracle or for an arbitrary-length FFT; do not build the analysis core on it.
- `FftSharp` 2.2.0 (MIT, 2024-11-16) `[verified: https://www.nuget.org/packages/FftSharp]`; whether it accepts non-power-of-two lengths was not confirmed. Phase randomisation needs a length-N transform; either truncate to a supported length or implement Bluestein.
- Reference values for unit tests should be generated once at development time with SciPy/R and stored as constants; the shipped app stays offline.

## 12. Adversarial test cases the implementation must pass

Run each generator with at least 1000 seeds at N = 600 and N = 3600 unless stated.

| # | Case | Required outcome |
|---|---|---|
| 1 | Two independent random walks | "Moderate" or better in <= 5% of seeds, "strong" in <= 1% |
| 2 | Independent linear trends (same or opposite sign) plus noise | Never above "inconclusive"; raw correlation shown only as description |
| 3 | Shared slow drift (common ramp or random walk added to both) plus independent noise | Never above "weak"; text says the similarity is only in slow drift |
| 4 | One coincident step in both series | At most "weak, seen once"; suggests repeating |
| 5 | Independent single steps at different times | "Inconclusive" in >= 95% |
| 6 | Constant sensor; sensor flickering by one quantisation step; all-NaN sensor | "Not assessable"; no exception, no NaN in output |
| 7 | 30% random missing cells; one 60 s gap; 10% of telemetry samples dropped with +-200 ms jitter | Same level as complete data in >= 90% of seeds; nothing interpolated across the gap; coverage < 70% -> "not assessable" |
| 8 | True 2 dB step, 9 transitions, AR(0.8) noise sd 1 dB | "Moderate" or better in >= 95% |
| 9 | True 1 dB step, same noise | Mostly "weak"/"moderate"; "strong" in <= 15% |
| 10 | Lagged response (first-order 8 s, delay 3 s) | Detected in >= 90%; reported lag within +-3 s of truth or "timing unresolved" |
| 11 | Three sensors sharing one on/off pattern, audio follows it | Group-level result; each member "cannot separate" |
| 12 | Same as 11 but one sensor held constant in half the recording while the others vary | The responsible sensor is named |
| 13 | Non-monotone: level peaks at mid-range RPM | Spearman near 0; binned profile reports dependence with the peak location |
| 14 | 5% of audio cells +15 dB spikes | Null stays null; true 2 dB effect still detected |
| 15 | 8 components x 8 sensors, all independent AR(0.95) | Any "moderate" or better in <= 10% of recordings; any "strong" in <= 1% |
| 16 | Two independent periodic signals with similar periods (40 s and 45 s) | "Inconclusive" |
| 17 | White noise both sides | <= 5% "weak" per pair; differencing variant, if kept, not inflated |
| 18 | N < 120 | "Not assessable" |
| 19 | Any surrogate test | p is never 0; minimum is 1/(M+1); lag-scan surrogates spaced >= 2L + 1 |
| 20 | Same input twice | Identical output; 64 pairs at N = 3600 within 1 s |

## 13. Open points

- Sensor latency and internal averaging of fan RPM, GPU power and temperature readings are unknown; lag windows and guard times in sections 4 and 6 are placeholders until measured on real machines.
- Variation thresholds in section 5 are judgement calls; they need tuning against recordings from laptops and desktops.
- The simulations used Gaussian AR noise and idealised on/off patterns. Real room noise (speech, HVAC cycles, keyboard) is burstier; cases 14 and 16 only partly cover this.
- The linear-shift (non-wrapping) surrogate and IAAFT were not simulated here.
- Pyper & Peterman 1998 and Bretherton et al. 1999 could not be read in full (publisher block / unreadable PDF); their formulas are confirmed through Afyouni et al. 2019 and the xskillscore documentation.

## Sources

Fetched and read:
- https://pmc.ncbi.nlm.nih.gov/articles/PMC6693558 (Afyouni, Smith, Nichols 2019, effective degrees of freedom under autocorrelation)
- https://xskillscore.readthedocs.io/en/stable/api/xskillscore.effective_sample_size.html
- https://www.biorxiv.org/content/10.1101/2020.11.29.402719v3 and https://www.biorxiv.org/content/10.1101/2020.11.29.402719v3.full (Harris, Nonsense correlations in neuroscience)
- https://thetransmitter.org/behavioral-neuroscience/nonsense-correlations-and-how-to-avoid-them
- https://arxiv.org/abs/1603.05766 (Phipson & Smyth, permutation p-values)
- https://www.pks.mpg.de/tisean/Tisean_3.0.1/docs/surropaper/node8.html and node5.html (Schreiber & Schmitz, Surrogate time series)
- https://arxiv.org/html/2401.02387v1 (effective sample size review of Quenouille/Bartlett forms)
- https://arxiv.org/abs/2604.14414 (dependence-aware inference; abstract)
- https://arxiv.org/abs/1408.6265 (cross-correlation significance in red-noise series; abstract)
- https://npg.copernicus.org/articles/18/389/2011/ (Rehfeld et al. 2011, irregular sampling)
- https://arxiv.org/abs/1101.1438 (PELT), https://arxiv.org/abs/1801.00718 (Truong et al. review), https://arxiv.org/abs/0710.3742 (Bayesian online CPD)
- https://centre-borelli.github.io/ruptures-docs/user-guide/detection/pelt/ and https://centre-borelli.github.io/ruptures-docs/user-guide/detection/binseg/
- https://riverml.xyz/latest/api/drift/PageHinkley/
- https://www.itl.nist.gov/div898/handbook/pmc/section3/pmc323.htm (NIST CUSUM)
- https://pmc.ncbi.nlm.nih.gov/articles/PMC3840331 (Lakens 2013, effect sizes)
- https://search.r-project.org/CRAN/refmans/effsize/html/cliff.delta.html
- https://en.wikipedia.org/wiki/False_discovery_rate and https://en.wikipedia.org/wiki/Holm%E2%80%93Bonferroni_method
- https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- https://www.nuget.org/packages/MathNet.Numerics, https://github.com/mathnet/mathnet-numerics, https://github.com/mathnet/mathnet-numerics/commits/master
- https://www.nuget.org/packages/System.Numerics.Tensors, https://www.nuget.org/packages/FftSharp

Confirmed through search extracts only (abstract or snippet level):
- https://atmos.uw.edu/wallace/PDFs/1999%20-%20The%20effective%20number%20of%20spatial%20degrees%20of%20freedom%20of%20a%20time-varying%20field.pdf (Bretherton et al. 1999; PDF not machine-readable)
- Pyper & Peterman 1998, DOI 10.1139/f98-104 (publisher page blocked; abstract via aggregator)
- https://pyleoclim-util.readthedocs.io/en/v0.7.2/utils/correlation/corr_isospec.html and https://ftp.cpc.ncep.noaa.gov/wd51we/random_phase/Readme (Ebisuzaki 1997 method), https://arxiv.org/pdf/1504.01611
- https://public.lanl.gov/jt/Papers/SurrogateDataTheilerEtAl.pdf (Theiler et al. 1992), https://eprints.lancs.ac.uk/id/eprint/125806 (Lancaster et al. 2018)
- https://mijn.bsl.nl/article/10.3758/s13428-015-0611-2 (Dean & Dunsmuir 2016)
- https://econpapers.repec.org/RePEc:taf:emetrv:v:23:y:2004:i:1:p:53-70 and https://public.econ.duke.edu/~ap172/Patton_Politis_White_2009.pdf (block length), https://arxiv.org/pdf/0804.4361
- https://econpapers.repec.org/RePEc:eee:econom:v:2:y:1974:i:2:p:111-120 (Granger & Newbold 1974)
- https://link.springer.com/article/10.1007/s10260-010-0142-z (Croux & Dehon 2010), https://pmc.ncbi.nlm.nih.gov/articles/PMC3541537 (Pernet et al. 2013)
- https://epub.ub.uni-muenchen.de/17968/ (Schonbrodt & Perugini 2013)
- https://link.springer.com/content/pdf/10.1007/s11135-006-9018-6.pdf (O'Brien 2007, VIF), https://prof.bht-berlin.de/groemping/relaimpo (Gromping, LMG)
- https://doaj.org/article/0281c8775a014ae2a55e7f89b78969af (Delacre et al. 2017), https://econpapers.repec.org/RePEc:taf:amstat:v:72:y:2018:i:3:p:278-286 (Divine et al. 2018), https://en.wikipedia.org/wiki/Brunner_Munzel_Test
- https://ies.ed.gov/ncee/WWC/Docs/ReferenceResources/wwc_scd.pdf (WWC single-case design standards), https://pubmed.ncbi.nlm.nih.gov/30022457 (Michiels & Onghena 2019)
- https://projecteuclid.org/journals/annals-of-statistics/volume-29/issue-4/The-control-of-the-false-discovery-rate-in-multiple-testing/10.1214/aos/1013699998.pdf (Benjamini & Yekutieli 2001), https://pubmed.ncbi.nlm.nih.gov/11747097/ (Nichols & Holmes 2002)
- https://hyperphysics.gsu.edu/hbase/Sound/loud.html (level perception anchors)
