# NoiseTrace research: acoustic signatures of PC noises and the DSP to detect them

Status: research report, 2026-12-20. Scope: what PC noises look like in a spectrum, and which real-time, explainable DSP can detect and characterise them with an uncalibrated consumer microphone.

Evidence markers used throughout:

- `[verified: <url>]` - read in the primary/secondary source at that URL during this study (see Sources for "fetched" vs "search excerpt only").
- `[computed]` - reproduced numerically for this report with a throw-away stdlib script (window metrics, interpolator errors, ECMA formulas, false-alarm rates). These are exact maths, not web facts; each should become a unit test.
- `[inference]` - reasoning from verified mechanisms; no direct measurement source found.
- `[from memory - unverified]` - not checked against a source; treat as a hypothesis.

## 0. Conclusions in brief

1. Electronic noise (coil whine, singing capacitors, charger buzz) is almost never the converter's switching fundamental (hundreds of kHz). What is audible is a low-frequency envelope: pulse-skipping at light load, load transients, mains ripple at 2x line frequency. Its signature is **fixed or load-dependent frequency, level that follows power/load with no thermal lag, no relation to any RPM**.
2. Rotating noise (fans, pumps, HDDs) is a set of **order-related tones** (shaft rate, blade-pass frequency and harmonics) on top of broadband noise that scales about 50 log10(speed ratio). Its signature is **tone frequency proportional to RPM**.
3. One uncalibrated microphone supports three kinds of statement well: tone frequency (to ~0.05 Hz), within-critical-band ratios (ECMA-418-1 tone-to-noise ratio and prominence ratio, which need no calibration), and relative level change over time at one frequency. It does not support SPL, dB(A), audibility thresholds or cross-frequency level comparison.
4. Snapshot matching of a tone to `k x blades x RPM/60` is statistically weak (16-41 % coincidence rate with unknown blade count). Order analysis must be based on co-variation of tone frequency with RPM over time.
5. The biggest practical threat is the capture chain: Windows/driver/firmware effects (AGC, noise suppression, and an effect literally called "constant tone removal") delete the signals of interest. Raw capture plus an input-health monitor is mandatory.
6. Recommended core: Hann-windowed multi-resolution STFT at 48 kHz, median noise floor, peak interpolation, McAulay-Quatieri-style tracking, ECMA-418-1 TNR/PR, harmonic-comb scoring, envelope-spectrum periodicity, telemetry regression. All of it is a few hundred lines of deterministic maths; implement in-house on a small FFT.

## 1. Coil whine and other electronic noise

### 1.1 Physical mechanisms

| Mechanism | Where | Key property | Evidence |
|---|---|---|---|
| Magnetostriction | ferrite/iron cores (inductors, transformers) | acts inside the core material; force follows flux magnitude, so vibration is at **2x the electrical frequency** | [verified: https://en.wikipedia.org/wiki/Electromagnetically_induced_acoustic_noise] [verified: https://en.wikipedia.org/wiki/Mains_hum] |
| Maxwell (reluctance) force | air gaps of inductors | concentrated where reluctance changes; "large Maxwell forces" in the gap where energy is stored | [verified: https://en.wikipedia.org/wiki/Electromagnetically_induced_acoustic_noise] |
| Lorentz / Laplace force | windings in a magnetic field | conductors vibrate | same source |
| Piezoelectric + electrostrictive MLCC ("singing capacitor") | BaTiO3 ceramic capacitors | capacitor deforms, solder joints couple it to the PCB, **the board is the radiator**. Displacement only ~1 pm - 1 nm, audible when the excitation is 20 Hz - 20 kHz. With DC bias, electrostriction adds a 2nd-harmonic term. Vibration grows with capacitance/layer count and voltage swing. | [verified: https://www.ti.com/lit/pdf/slua946] [verified: https://pmc.ncbi.nlm.nih.gov/articles/PMC9147252/] |

TI states that with modern shielded inductors the MLCC path is the more common audible source in buck converters [verified: https://www.ti.com/lit/pdf/slua946]. For the user the distinction is irrelevant; for NoiseTrace it means "coil whine" should be reported as "electronic / power-delivery noise".

### 1.2 Why a 300-1000 kHz converter is audible

The switching fundamental is ultrasonic (TI evaluation board: 600 kHz nominal). Audible energy appears through low-frequency envelopes:

- **Pulse skipping / PFM / Eco-mode at light load.** The ripple frequency falls with load. Measured on TPS566235 EVM (12 V to 3.3 V): 0 A -> 29.9 Hz, 5 mA -> 2.9 kHz, 10 mA -> 5.7 kHz, 20 mA -> 11.2 kHz, 30 mA -> 16.6 kHz, 40 mA -> 22.2 kHz (out of band). "Out-of-Audio" mode clamps the minimum frequency with a 29 us timer to about 34 kHz [verified: https://www.ti.com/lit/pdf/slua946]. So a rail can whine at idle and go quiet under load, with pitch roughly proportional to load current (~0.57 kHz/mA in that example [computed from the same data]).
- **Load-transient modulation.** "The voltage regulator changes its behavior to maintain a stable voltage to the CPU despite the changes in power draw", producing vibration of "capacitors and coils"; the useful acoustic content on the laptops studied was "mostly above 10 kHz" and reached a phone microphone at 30 cm [verified: https://cs-people.bu.edu/tromer/acoustic/].
- **Mechanical resonance** of inductor, PCB area or shield acts as a band-pass amplifier, so the audible pitch is often a fixed resonance (typically somewhere in 1-16 kHz) whose level, not frequency, follows the excitation [from memory - unverified; consistent with "the board is the acoustic noise resonator" in https://pmc.ncbi.nlm.nih.gov/articles/PMC9147252/].
- Phase shedding and beat frequencies between phases or converters [from memory - unverified].

### 1.3 Why GPU whine tracks frame rate and power draw

No measurement-based primary source for frame-rate combs was found (only vendor blogs and forums); the following is [inference] from the verified mechanisms, supported by the finding that 3D rendering workload leaves detectable signals in a PC's audio feed [verified: https://www.usenix.org/conference/usenixsecurity22/presentation/genkin].

- When the GPU is not saturated (frame cap, V-Sync, light scene), each frame is a burst of work followed by idle. VRM load current is then a pulse train at the frame rate `f_fps`, exciting the board at `f_fps` and harmonics `k * f_fps`. Forces that go with current squared add even-order terms.
- Uncapped menus at 1000-5000 FPS put the fundamental at 1-5 kHz, the most sensitive hearing region: the classic "menu whine". A 60 FPS cap moves the fundamental to 60 Hz with a harmonic comb (buzz rather than whine) and lowers both the number of transients per second and mean power, hence the common "cap the FPS" advice. V-Sync changes rate and duty cycle together, so pitch and level both change. Variable refresh (VRR) jitters the frame time, broadening the lines.
- When the GPU is pegged at 100 % there is no idle gap; modulation depth drops and the noise follows total power and regulator operating mode instead.
- A frame-rate cap reduces GPU load and PSU load together, so a cap test cannot separate GPU from PSU [inference].

Detector consequences: (a) harmonic comb whose fundamental equals FPS when FPS is available (FPS is not in LibreHardwareMonitor; an ETW/PresentMon-style source would be needed - not verified here); (b) otherwise: tone or narrow band whose **level** correlates with GPU power/utilisation at lag < 1 s and whose frequency does not follow any RPM; (c) "jittery" frequency/level statistics.

### 1.4 Charger/adapter buzz and mains hum

- Acoustic transformer hum has its fundamental at **twice the mains frequency (100 Hz on 50 Hz grids, 120 Hz on 60 Hz)** with further harmonics from magnetic non-linearity [verified: https://en.wikipedia.org/wiki/Mains_hum].
- Electrical hum in the audio path (induction into high-gain inputs, ground loops) is at 50/60 Hz and harmonics; shared-impedance hum from rectified supply currents is "usually at the second harmonic" [verified: https://en.wikipedia.org/wiki/Mains_hum]. Therefore **100/120 Hz alone does not prove an acoustic source** (see 5.4).
- Flyback adapters enter burst mode at light load; patent texts describe burst repetition rates inside the audio band (e.g. 1-20 kHz, or 100 Hz-20 kHz) and louder noise with higher peak current [search excerpts of USPTO patent texts only - weak]. Expect adapter noise to change with battery state (charging vs full) and to vanish when AC is unplugged [inference].
- Mains lines are extremely stable in frequency and sit at exact multiples; grid deviation is normally well below 0.5 % [from memory - unverified]. Stability plus exact 50/60 Hz family membership is a strong classifier feature.

### 1.5 PWM-related tones

| Source | Frequency | Capturable? | Evidence |
|---|---|---|---|
| 4-pin fan PWM | target 25 kHz, acceptable 21-28 kHz; tach = 2 pulses/rev | No at 44.1 kHz; marginal at 48 kHz (Nyquist 24 kHz) and beyond most microphones | [verified: https://www.mikrocontroller.net/attachment/414199/4-Wire_PWM_Controlled_Fans_Specification.pdf] (third-party copy of the Intel spec) |
| Low-frequency PWM on 3-wire fans | "usually in the range of about 30 Hz"; sharp edges make the fan structure audible; 4-wire drive is >20 kHz to leave the audible range | Yes: fixed-frequency buzz that does **not** scale with RPM | [verified via search excerpts of Analog Devices articles only; analog.com timed out on direct fetch. The ">20 kHz" statement is from https://www.analog.com/en/resources/analog-dialogue/articles/how-to-control-fan-speed.html; the "about 30 Hz" statement is from another ADI technical article that could not be pinned] |
| DC (voltage) control of 3-pin fans | no PWM tone | - | [from memory - unverified] |
| Display backlight PWM dimming | measured values span 90 Hz, 200 Hz, 240 Hz, 362 Hz, 990 Hz, 14.9 kHz, 117 kHz depending on panel; often only below a brightness threshold | Yes when it excites MLCCs/inductors: fixed tone + harmonics that changes level (not frequency) with brightness [inference] | [verified via search excerpt: https://www.notebookcheck.net/Why-Pulse-Width-Modulation-PWM-is-such-a-headache.270240.0.html] |

### 1.6 PSU

PSU noise = its own fan (order-related, usually without RPM telemetry) + PFC choke/transformer buzz at 2x mains and harmonics + light-load burst-mode whine + load-dependent whine shared with the GPU load path [from memory - unverified]. Without a PSU sensor the only discriminators are AC-related frequency families and location (phone probe).

## 2. Fan and mechanical noise

### 2.1 Order-related tones

- Blade-pass frequency: `BPF = blades x RPM / 60` Hz, a pure tone generated when blades pass a stationary object (struts, vanes) [verified: https://www.amca.org/assets/resources/public/assets/uploads/FINAL-_AMCA_Fan_Noise_RG.pdf] [verified: https://www.engineeringtoolbox.com/fan-blade-pass-frequency-d_1137.html]. Non-uniform inlet flow is "one of the major noise sources of electronic cooling fans" and produces BPF and harmonics [verified: https://en.wikibooks.org/wiki/Engineering_Acoustics/Noise_from_cooling_fans].
- Shaft-rate tone `f_s = RPM/60` and its harmonics come from rotor asymmetry/imbalance [verified: same Wikibooks page]. For 500-3000 RPM this is 8-50 Hz: mostly structure-borne, below the reliable band of small microphones. It often shows up instead as sidebands `BPF +/- f_s` [from memory - unverified].
- Rotating stall cells turn at roughly 30-50 % of shaft frequency (non-integer order, low-frequency rumble) [verified: same Wikibooks page].
- Motor commutation: PC fans report 2 tach pulses per revolution [verified: Intel spec copy above], consistent with 4-pole motors; torque ripple then appears at 4x shaft rate and multiples [from memory - unverified]. Orders 4, 8, 12 must therefore not be read as blade counts.

BPF fundamentals [computed]:

| RPM | shaft Hz | 5 blades | 7 | 9 | 11 | 13 |
|---|---|---|---|---|---|---|
| 600 | 10.0 | 50 | 70 | 90 | 110 | 130 |
| 900 | 15.0 | 75 | 105 | 135 | 165 | 195 |
| 1200 | 20.0 | 100 | 140 | 180 | 220 | 260 |
| 1500 | 25.0 | 125 | 175 | 225 | 275 | 325 |
| 2000 | 33.3 | 167 | 233 | 300 | 367 | 433 |
| 3000 | 50.0 | 250 | 350 | 450 | 550 | 650 |
| 4500 | 75.0 | 375 | 525 | 675 | 825 | 975 |

Blade counts: Noctua NF-A12x25 has 9 [verified via search excerpt: https://www.noctua.at/en/expertise/tech/nf-a12x25-interview-with-lars-stromback-noctua-cto]; Arctic P12 has 5, Arctic P12 Pro 7 [verified via search excerpt: https://www.hwcooling.net/en/arctic-p12-pwm-pst-the-most-famous-rumbling-fan-review/]; a 7-blade axial example is used by AMCA. Typical case/CPU fans are 7 or 9, GPU axial fans 9-13, laptop blowers use tens of thin blades (BPF in the kHz range, sometimes unevenly spaced to smear the tone) [from memory - unverified]. Default hypothesis set for axial fans: {5, 7, 9, 11, 13}; for laptops treat the count as unknown.

### 2.2 Broadband aerodynamic noise and resonance

- Fan law for sound: `Lw2 = Lw1 + 50 log10(RPM2/RPM1)` (+ 70 log10 of diameter ratio); rule of thumb "10 % speed change equals 2 dB" [verified: AMCA guide above]. Ideal dipole sources scale with the sixth power of speed (60 log10) [verified via search excerpt of Soderman & Mort, IOA]. Doubling RPM is therefore +15 to +18 dB. Use the fitted slope (dB per decade of RPM, expected 50-60) as a sanity check: a much smaller slope means the band is not fan-dominated or an AGC is active [inference].
- Resonance: when `f_s`, BPF or a harmonic crosses a structural or cavity mode (side panel, drive cage, heatsink fins, duct), the tone level peaks in a narrow RPM band; AMCA describes exactly this for BPF matching a duct natural frequency [verified: AMCA guide above]. Detection heuristic: tone level exceeds the 50-log trend by > 6 dB within an RPM band narrower than ~10 % [from memory - unverified threshold].

### 2.3 Bearings, pumps, drives, ticking

- **Bearings.** Rolling-element defects produce periodic impacts that modulate high-frequency resonances (BPFO, BPFI, BSF, FTF); the standard method is band-pass around the band of highest kurtosis followed by envelope-spectrum analysis [verified via search excerpt: https://www.mathworks.com/help/predmaint/ug/Rolling-Element-Bearing-Fault-Diagnosis.html; Randall & Antoni, MSSP 25 (2011) 485-520]. Kinematic formulas, e.g. `BPFO = (n/2) f_s (1 - (d/D) cos(phi))`, need bearing geometry that NoiseTrace will not have [from memory - unverified]. Usable generic signs: tones at non-integer orders, impulsive envelope with a repetition rate locked to RPM, raised 2-8 kHz broadband. Worn sleeve/FDB bearings give low-frequency rumble and once-per-rev rubbing [from memory - unverified].
- **AIO pumps.** Measured pump speeds on one Asetek-based family: about 2250 / 2450 / 2650 RPM by profile, 2900 RPM on a later model [verified via search excerpt: https://bit-tech.net/reviews/tech/cooling/corsair-icue-h150i-elite-capellix-review/3/], i.e. shaft tones of 37.5-48 Hz. Across products expect roughly 25-80 Hz (1500-4800 RPM) plus harmonics and an impeller vane-pass tone of a few hundred Hz [from memory - unverified]. Pump speed is usually constant or stepped, so the signature is a very stable low-frequency harmonic series uncorrelated with fan RPM; trapped air adds irregular broadband gurgle.
- **HDD.** Spindle 5400 RPM = 90 Hz, 7200 RPM = 120 Hz, 10 000 RPM = 166.7 Hz [computed]; very stable frequency; seek noise is short broadband clicks in bursts that follow disk activity [from memory - unverified]. Collision warning: 120 Hz is simultaneously a 7200 RPM spindle, 2x 60 Hz mains, and a 9-blade fan at 800 RPM [computed].
- **Ticking / rubbing.** A cable touched by every blade gives impulses at BPF (rich, slowly decaying harmonics); a once-per-rev rub gives impulses at `f_s` (5-75 Hz). Both are invisible as "tones" at low rates and must be found via envelope periodicity (3.9).

## 3. Detection and characterisation algorithms

### 3.1 STFT parameters

Bin spacing `df = fs/N`; a Hann window needs a 2-bin separation to resolve two tones at -6 dB [computed]:

| fs | N | df (Hz) | window (ms) | Hann ENBW (Hz) |
|---|---|---|---|---|
| 44 100 | 4096 / 16384 / 32768 | 10.77 / 2.69 / 1.35 | 93 / 372 / 743 | 16.1 / 4.04 / 2.02 |
| 48 000 | 2048 / 4096 / 16384 / 32768 | 23.44 / 11.72 / 2.93 / 1.46 | 43 / 85 / 341 / 683 | 35.2 / 17.6 / 4.39 / 2.20 |
| 96 000 | 4096 / 32768 | 23.44 / 2.93 | 43 / 341 | 35.2 / 4.39 |

ECMA-418-1 requires a Hann window, linear (RMS) averaging, no frequency weighting and FFT resolution below 1 % of the tone frequency, recommending 0.25 % for the tone-to-noise method [verified: https://ecma-international.org/wp-content/uploads/ECMA-418-1_3rd_edition_december_2024.pdf]. MATLAB's implementation defaults to a periodic Hann window of `2^nextpow2(0.2*fs)` samples (16384 at 48 kHz), 50 % overlap, range 89.1-11 200 Hz, and asks for fs >= 32 kHz [verified: https://www.mathworks.com/help/audio/ref/acousticprominenceratio.html]. At 48 kHz, N = 16384 meets the 1 % rule above 293 Hz and 0.25 % above 1172 Hz; a decimate-by-8 zoom (6 kHz, N = 8192, df = 0.73 Hz, 1.37 s) meets 1 % above 73 Hz [computed]. 96 kHz brings nothing unless the microphone has real ultrasonic response.

Window trade-offs (periodic windows, N = 2048) [computed]; side-lobe levels in the last column are [from memory - unverified]:

| Window | Coherent gain S1/N | NENBW (bins) | Scalloping loss (dB) | -6 dB width (bins) | Peak side lobe |
|---|---|---|---|---|---|
| Rectangular | 1.000 | 1.000 | 3.92 | 1.21 | -13 dB |
| Hann | 0.500 | 1.500 | 1.42 | 2.00 | -31.5 dB, 18 dB/oct roll-off |
| Hamming | 0.540 | 1.363 | 1.75 | 1.82 | -43 dB, 6 dB/oct |
| Blackman | 0.420 | 1.727 | 1.10 | 2.30 | -58 dB |
| Blackman-Harris 4-term | 0.359 | 2.004 | 0.83 | 2.67 | -92 dB |
| Flat-top (MATLAB/SciPy 5-term) | 0.216 | 3.770 | 0.01 | 4.58 | about -93 dB |
| HFT95 | - | 3.811 | 0.004 | 4.62 | -95 dB |

Cross-checks: MathWorks gives Hamming ENBW 1.3638 bins, Hann 1.5118 (N = 128), flat-top 3.77 bins [verified: https://www.mathworks.com/help/signal/ref/enbw.html]; Hann roll-off 18 dB/octave and flat-top coefficients [verified: https://en.wikipedia.org/wiki/Window_function]; flat-top purpose "minimal scalloping error" [verified: https://docs.scipy.org/doc/scipy/reference/generated/scipy.signal.windows.flattop.html].

Decision: **Hann everywhere.** It is what the standard prescribes, has the best ENBW/leakage compromise for a 60-70 dB microphone dynamic range, and admits an exact interpolator (3.2) that removes the scalloping error, which makes a flat-top window unnecessary. Keep Blackman-Harris only as a test option.

dBFS-accurate scaling (`S1 = sum w`, `S2 = sum w^2`, one-sided spectrum):

- `NENBW = N*S2/S1^2` bins, `ENBW = fs*S2/S1^2` Hz [verified: https://www.mathworks.com/help/signal/ref/enbw.html].
- Tone peak amplitude `A = 2|X[k]|/S1` -> `20 log10(A)` dBFS with a full-scale sine = 0 dBFS; power spectrum `PS[k] = 2|X[k]|^2/S1^2`; PSD `2|X[k]|^2/(fs*S2)` per Hz; band power = `sum PS[k] / NENBW` = `sum 2|X[k]|^2/(N*S2)` [from memory - unverified wording, after Heinzel, Ruediger, Schilling 2002, which could not be fetched; the algebra follows from the verified ENBW definition].
- Tone smeared over several bins (drift): sum `PS` over the main lobe and divide by NENBW.

Overlap: Hann frame correlation is 0.167 at 50 % and 0.659 at 75 % overlap; 75 % yields only ~10 % more statistical averaging than 50 % (2.08 vs 1.90 equivalent independent averages per window length) [computed]. Use 75 % for time resolution of tracking, not for variance.

### 3.2 Peak interpolation

Worst-case errors for a noiseless sinusoid over all sub-bin offsets [computed]:

| Method (Hann) | Frequency error (bins) | Amplitude error (dB) |
|---|---|---|
| none | 0.50 | 1.42 |
| parabolic on linear magnitude | 0.053 | 0.60 |
| parabolic on dB magnitude | 0.016 | 0.32 |
| Jacobsen with Q = 0.55 | 0.050 | - |
| Grandke two-bin ratio (Hann-specific) | < 0.0001 | < 0.001 |

- Parabolic: `p = 0.5(a-c)/(a-2b+c)`, `y(p) = b - 0.25(a-c)p`, exact for a Gaussian window on a dB scale [verified: https://ccrma.stanford.edu/~jos/sasp/Quadratic_Interpolation_Spectral_Peaks.html]. With Blackman-Harris the dB-parabola error drops to 0.003 bin / 0.03 dB [computed].
- Quinn's first/second estimators use complex bin ratios; the second "has the least RMS error" of the listed methods (rectangular window) [verified: https://dspguru.com/dsp/howtos/how-to-interpolate-fft-peak/]. Jacobsen: `d = Re[(X[k-1]-X[k+1])/(2X[k]-X[k-1]-X[k+1])]`; the windowed variant with constant Q is [from memory - unverified] and is biased by 0.05 bin for Hann [computed].
- Grandke (1983) for Hann: with `r = |X[k+s]|/|X[k]|` for the larger neighbour `s = +/-1`: `d = s(2r-1)/(r+1)`, amplitude `A = (2|X[k]|/S1) * pi*d*(1-d^2)/sin(pi*d)` [formula computed/validated here; citation from memory].

Decision: Grandke on single-frame magnitudes for tracked tones; parabolic-dB on averaged power spectra (complex-bin estimators cannot be applied to averaged spectra). At df = 2.93 Hz, 0.016 bin = 0.05 Hz; in practice noise, not bias, limits accuracy.

### 3.3 Noise floor

- Across frequency: running median (or 30-40th percentile) of the dB spectrum over a window about one critical band wide. Robust while tones occupy < 50 % of the window. The median of a K-average periodogram sits below the mean by 1.59 dB (K = 1), 0.37 dB (K = 4), 0.18 dB (K = 8), 0.09 dB (K = 16) [computed]; add this back.
- Across time: minimum statistics tracks spectral minima of an optimally smoothed PSD and compensates the bias, with no activity detector [verified via search excerpt: Martin, IEEE Trans. SAP 9(5):504-512, 2001; https://www.iks.rwth-aachen.de/publikationen/publications-detail//martin01c/]. In NoiseTrace the stationary noise is the target, so use the idea differently: an explicit baseline capture plus a running 10th percentile per third-octave band over 60 s as "ambient".
- False alarms: for a single frame a noise bin exceeds the mean by 10 dB with p = 4.5e-5 (about 0.4 false peaks per frame with 8192 bins). With K = 8 independent averages a 6 dB threshold gives p = 1.2e-7 per bin [computed]. Detect on averaged spectra.
- A 6 dB-over-floor bin at df = 2.93 Hz corresponds to a tone-to-noise ratio near -11 dB at 1 kHz [computed], i.e. below the ~-4 dB detectability threshold. The analyser therefore sees tones a person cannot hear: keep them for order analysis, but gate user-facing findings by TNR.

### 3.4 Tonal prominence from standards

ECMA-418-1 (3rd edition, December 2024, current; Part 2 on the Sottek hearing model is at 4th edition, June 2025) [verified: https://ecma-international.org/publications-and-standards/standards/ecma-418/]. Its content derives from ECMA-74 17th edition Annex D. All items below [verified: https://ecma-international.org/wp-content/uploads/ECMA-418-1_3rd_edition_december_2024.pdf] unless marked.

- Range of interest 89.1-11 200 Hz. "Absolute calibration ... is unnecessary" for both ratios - the key reason they suit an uncalibrated microphone.
- Critical bandwidth `dfc = 25 + 75*[1 + 1.4*(f0/1000)^2]^0.69` Hz (162.2 Hz at 1 kHz, 117.3 Hz at 500 Hz).
- Band edges: `f0 <= 500 Hz`: `f1 = f0 - dfc/2`, `f2 = f0 + dfc/2`. Above: `f1 = -dfc/2 + sqrt(dfc^2 + 4 f0^2)/2`, `f2 = f1 + dfc` (922.2-1084.4 Hz at 1 kHz).
- **Tone-to-noise ratio.** Tone band = bins between the local minima either side of the peak, limited to 15 % of `dfc` (wider means a modulated/drifting tone: also use PR). `Lt = 10 lg[10^(0.1 Lt') - (10^(0.1 L1) + 10^(0.1 L2)) * N/2]` (band total minus the trapezoid under the line joining the two edge points, N = points in the tone band). Masking noise `Ln = 10 lg(10^(0.1 Ltot) - 10^(0.1 Lt)) + 10 lg(dfc/dftot)`. `TNR = Lt - Ln`. Prominent if `TNR >= 8.0 + 8.33 lg(1000/ft)` for 89.1 <= ft < 1000 Hz, `>= 8.0` at or above 1 kHz.
- Several tones in one band: secondary tone is always removed from the noise; it is added to the tone only if closer than `dfprox = 21 * 10^(1.2*|lg(fp/212)|^1.8)` Hz (23 Hz at 150 Hz, 63.8 Hz at 850 Hz; always proximate at >= 1 kHz).
- **Prominence ratio.** `PR = 10 lg(10^(0.1 LM)) - 10 lg[(10^(0.1 LL) + 10^(0.1 LU)) * 0.5]` with M = critical band centred on the tone and L/U the contiguous bands. Outer edges by fitted polynomials `C0 + C1 ft + C2 ft^2`: lower edge `f1,L` = 20 Hz for ft <= 171.4; (-149.5, 1.001, -6.90e-5) up to 1600 Hz; (6.8, 0.806, -8.20e-6) above. Upper edge `f2,U` = (149.5, 1.035, 7.70e-5) up to 1600 Hz; (3.3, 1.215, 2.16e-5) above. [mantissas verified; the powers of ten were lost in text extraction and were reconstructed, then checked against the bandwidth formula: computed]. For ft <= 171.4 Hz the truncated lower band is scaled by `100/dfL`. Prominent if `PR >= 9.0 + 10 lg(1000/ft)` below 1 kHz, `>= 9.0` at or above.
- Thresholds [computed]: TNR/PR criteria are 16.3/19.0 dB at 100 Hz, 13.0/15.0 at 250 Hz, 10.5/12.0 at 500 Hz, 8.0/9.0 from 1 kHz.
- A tone is just audible about 4 dB (2-6 dB) below the masking noise in its critical band; the criteria sit 10-14 dB above that. Each harmonic is evaluated independently; a "total tone-to-noise ratio" for small fans with many harmonics is still under development (ECMA TR/108).
- Not usable by NoiseTrace: the audibility screening against the hearing threshold (needs calibrated SPL).

Other standards: ISO/TS 20065:2022 (replaced ISO/PAS 20065:2016; engineering method for audibility of tones in noise, from 50 Hz) [verified via search excerpt: https://www.iso.org/standard/81518.html]. ISO 1996-2:2017 Annex K (informative) one-third-octave survey method: a band is tonal when it exceeds both neighbours by 15 dB (25-125 Hz), 8 dB (160-400 Hz), 5 dB (500-10 000 Hz) [verified: https://strutt.arup.com/help/Environmental_Noise/TonalityISO1996.htm]. DIN 45681:2005-03 computes tone audibility from an FFT spectrum against critical-band masking noise and maps it to a tone adjustment K_T [existence and principle verified via search excerpt: https://www.din.de/en/wdc-beuth:din21:76463232; K_T range 0-6 dB from memory - unverified].

Decision: ECMA-418-1 TNR and PR as primary metrics, reported as "indicative, non-conformant measurement position"; extrapolate the formulas below 89 Hz and above 11.2 kHz but label those results non-standard; Annex K check as a cheap cross-check on the band display.

### 3.5 Broadband descriptors, onsets, band levels

- Spectral flatness = geometric mean / arithmetic mean of the power spectrum (0 tonal, 1 white); centroid `sum(f P)/sum(P)`; roll-off = frequency below which 85 % of energy lies [from memory - unverified; librosa pages returned 404]. Compute per region (50-500 Hz, 0.5-2 k, 2-8 k, 8-16 k), not globally.
- Spectral flux: sum over bins of the half-wave-rectified frame-to-frame magnitude increase, `H(x) = (x+|x|)/2` (Dixon 2006; Bello et al. 2005 tutorial) [verified via search excerpts: https://dafx.de/paper-archive/details/_kscRgr98aSFW4l-j1YJuA, https://en.wikipedia.org/wiki/Spectral_flux]. Peak-pick against a sliding median threshold [from memory - unverified]. Run on the fast STFT and separately on >= 2 kHz for clicks.
- Third-octave bands by FFT-bin summation, base-10 per IEC 61260-1:2014: `fm = 1000 * 10^(x/10)`, edges `fm * 10^(+/-1/20)`, nominal 16 Hz ... 20 kHz [verified: https://en.wikipedia.org/wiki/Octave_band]. This is not a class-compliant filter bank; say so. At df = 2.93 Hz the 25 Hz band holds 2 bins and the 100 Hz band 8 [computed], so take bands below 200 Hz from the zoom spectrum.

### 3.6 Peak tracking

McAulay-Quatieri: match each peak to the nearest-frequency peak in the next frame, unmatched peaks start ("birth") or end ("death") tracks [verified via search excerpt: https://archive.ll.mit.edu/publications/journal/pdf/vol01_no2/1.2.3.speechprocessing.pdf; IEEE TASSP 34(4), 1986]. NoiseTrace settings in section 6. Per-track features: median frequency, drift rate (Hz/s), relative frequency spread, level mean/spread, duty, median TNR/PR. Stability classes: locked (spread < 0.05 %: mains, HDD, PWM), drifting (fans), jittery (load-driven electronics, spread > 0.5 % or level spread > 6 dB) [thresholds from memory - unverified, to be tuned].

### 3.7 Harmonic series

- Harmonic product spectrum (product of the spectrum compressed by 1..H): simple, but one missing harmonic zeroes the product and octave errors are common [from memory - unverified].
- **Harmonic sieve / comb score (recommended):** for a candidate `f0` (every tracked tone and its sub-multiples f/2..f/5, plus telemetry candidates), score = sum over h of min(prominence of the peak within +/- max(1 bin, 0.3 %) of `h*f0`, cap), minus a penalty for absent low harmonics. Output is self-explaining ("harmonics 1, 2, 3, 5 of 120.0 Hz").
- Cepstrum (inverse FFT of log power spectrum; peak at quefrency 1/f0) as confirmation for dense combs with 20-500 Hz spacing (mains buzz, frame-rate buzz, sidebands) [from memory - unverified].
- Fixed comb tests: 50 Hz and 60 Hz families (choose the grid by which family holds more comb energy), `k*RPM/60`, `k*B*RPM/60`, `k*FPS`.

### 3.8 Periodic impulsive noise

Band-pass (default 2-8 kHz, or the band of maximum kurtosis) -> envelope (Hilbert magnitude, or rectify + low-pass 400 Hz) -> decimate to 1 kHz -> (a) envelope spectrum over 8 s (df = 0.125 Hz) for repetition rates 0.5-200 Hz, (b) normalised autocorrelation for lags 5 ms-2 s. Generalise to a modulation spectrum per third-octave band to catch beating of two fans (`|BPF1 - BPF2|`, typically 0.2-5 Hz). Impulsiveness gate: kurtosis of the band-passed signal in 1 s blocks (Gaussian = 3; > 5 suggests impulses) and crest factor [thresholds from memory - unverified]. Compare the repetition rate with `RPM/60`, `B*RPM/60` and disk activity.

### 3.9 Event classes

| Class | Rule (defaults) |
|---|---|
| Steady tone | track >= 2 s, duty >= 80 %, level spread < 3 dB |
| Drifting tone | steady, plus monotonic or telemetry-correlated frequency change |
| Intermittent tone | duty 10-80 % |
| Transient burst | flux onset, duration < 200 ms, high in-band flatness |
| Periodic impulsive | envelope periodicity found, kurtosis gate passed |
| Broadband change | >= 3 dB change in >= 1/3 of third-octave bands for >= 2 s with no new track |

## 4. Order analysis

Model: `f_tone(t) = m * RPM(t)/60` with order `m = k*B` (blade-pass harmonics), `m = k` (shaft), or 4/8/12 (commutation).

- **Snapshot matching is weak.** Probability that an unrelated tone in 50-2000 Hz falls within tolerance of some hypothesis (5 blade counts x 3 harmonics) [computed]:

| Tolerance | one fan, blade count known (3 lines) | one fan, unknown count | three fans, unknown count |
|---|---|---|---|
| +/-1 % | 1.6 % | 8 % | 22 % |
| +/-2 % | 3.3 % | 16 % | 41 % |
| +/-5 % | 8 % | 36 % | 74 % |

- **Co-variation test (required for "confirmed").** Collect (RPM/60, f_tone) pairs while RPM changes by >= 5 % (100 RPM moves a 7/9/11-blade BPF by 11.7/15.0/18.3 Hz, several bins [computed]). Regress through the origin: slope = order `m`. Accept if R^2 >= 0.9, `|m - round(m)| <= 0.15`, >= 10 points. Without RPM variation report only "consistent with fan X (unconfirmed)" and suggest a guided experiment (change the fan curve or load).
- **Blade count when unknown:** `B = m` if m is in the plausible set; if m is even or large (14, 18, 22), look for a track at m/2 or m/3 and take the smallest order that carries a tone; reject 4/8/12 as probable commutation unless a matching blade count is known. Let the user confirm/enter the count once and store it per fan.
- **Tolerance budget:** telemetry is polled at about 1 Hz and lags during ramps; tach-derived RPM is quantised [from memory - unverified]. Steady state: `max(2 bins, 2 %)`; ramps (> 1 %/s): 5 % and no confirmations.
- **Electronics vs fans by timing:** electrical noise responds to load within a fraction of a second; fans follow temperature with seconds of lag and slew limits [inference]. Use lagged cross-correlation (+/-30 s) between tone level and power/load, and between tone frequency and RPM.

False-positive risks: (1) coincidence, quantified above; (2) common cause - GPU load raises fan RPM and coil whine together, so everything correlates with everything; (3) order ambiguity (2x BPF of 7 blades = order 14; commutation orders); (4) frequency collisions (120 Hz: mains, 7200 RPM HDD, 9 blades at 800 RPM); (5) fans sharing a header/RPM are indistinguishable; (6) sources without telemetry (PSU fan, pump on fixed power, fan hubs); (7) room modes make tone level vs RPM non-monotonic for purely acoustic reasons; (8) AGC makes loud broadband noise appear to suppress tones (spurious negative correlation); (9) external sources (refrigerator, HVAC, monitor); (10) multiple testing across tracks x sensors x lags - require the effect in at least two separate episodes.

## 5. What a cheap microphone can and cannot tell us

1. **Processing in the capture path.** Windows signal-processing modes are chosen by stream category; effects available to drivers include AEC, noise suppression, deep noise suppression (Windows 11 24H2), AGC, beamforming and "constant tone removal ... such as tape hiss, electric fans or hums". A **raw** stream must contain no time-varying or adaptive processing (only linear EQ), is requested via `AUDCLNT_STREAMOPTIONS_RAW`, is available only when `System.Devices.AudioDevice.RawProcessingSupported` is true, and still passes through "endpoint specific, always-on processing in the APO, driver, and hardware" [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes] [verified via search excerpt: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/ne-audioclient-audclnt_streamoptions]. NAudio exposes `AudioClientStreamOptions.Raw` in NAudio.Wasapi [verified: https://raw.githubusercontent.com/naudio/NAudio/master/NAudio.Wasapi/CoreAudioApi/AudioClientStreamOptions.cs]; how to pass it through `WasapiCapture` was not checked here. Firmware DSP in webcams, headsets and laptop arrays cannot be bypassed, so an input-health monitor is needed: gain pumping after level steps, noise floor that decays over the first seconds, spectral gating holes, non-stationary third-octave levels in a steady machine state.
2. **Bandwidth.** Bluetooth hands-free microphones are limited to 8 kHz sampling (4 kHz audio bandwidth) or 16 kHz (8 kHz) [verified via search excerpt: https://lists.apple.com/archives/bluetooth-dev/2018/Nov/msg00002.html]. MEMS microphones roll off at low frequency (vent/leak dependent) and have a high-frequency Helmholtz resonance set by port and gasket that moves lower once mounted in a product [verified via search excerpts: Infineon AN557, Knowles AN, InvenSense AN-1003]. Typical usable band about 100 Hz-10 kHz with a resonance peak between 10 and 25 kHz, plus product high-pass filters at 80-200 Hz [from memory - unverified]. Consequences: measure the effective bandwidth (highest frequency with real signal) and disable/grey-out detectors outside it; never report "no coil whine" from a band-limited input; treat everything under ~100 Hz (shaft orders, pump, 50/60 Hz) as "may be under-reported".
3. **Level.** Unknown sensitivity and response: dBFS and relative dB only. Valid: frequency, TNR/PR, change over time at one frequency. Invalid: SPL, dB(A), cross-frequency comparison, hearing-threshold checks. Offer an optional user calibration offset but never assume one. Detect clipping and too-low level.
4. **Electrical versus acoustic pickup.** Mains hum enters audio electronics by induction and ground loops [verified: https://en.wikipedia.org/wiki/Mains_hum], and built-in PC microphones "inadvertently capture electromagnetic side-channel leakage" from computation [verified: https://www.usenix.org/conference/usenixsecurity22/presentation/genkin]. A line at 50/60/100/120 Hz, or a load-dependent whine, may therefore be in the wire and not in the air. Tests: (a) second, electrically independent microphone - the planned phone probe on battery; (b) occlude the microphone port: acoustic high-frequency content drops, electrical pickup does not; (c) laptop on battery vs AC; (d) moving the microphone changes acoustic level but not electrical pickup.
5. **Room.** Reflections and standing waves make a pure tone's level depend strongly on microphone position and on frequency (changes of 10 dB or more) [from memory - unverified]. Tone frequency is strong evidence; tone level is weak evidence. Near-field probing (5-20 cm) with the phone is the practical localisation method.
6. **Self-noise.** A quiet PC at 0.5 m can sit below the microphone/preamp noise floor [from memory - unverified]; always show margin above the baseline.

## 6. Recommended pipeline and defaults

1. **Capture**: WASAPI shared mode, event-driven, raw if supported, device mix format (prefer 48 kHz), one channel (never sum array channels), float32.
2. **Conditioning**: DC blocker (10 Hz high-pass), clip detector, input-health monitor, effective-bandwidth estimate.
3. **Three spectra**: fine STFT (tones, TNR/PR, orders), fast STFT (transients, envelopes), low-frequency zoom (hum, pump, HDD, beats).
4. **Noise floor** (median over frequency, bias-corrected) and **baseline** (captured snapshot + running 10th percentile per band).
5. **Peaks** on the averaged fine spectrum, interpolation, TNR and PR per peak.
6. **Tracker** -> track features and stability class.
7. **Harmonic grouping** (comb score, mains-family test, cepstrum confirmation).
8. **Transient and periodic-impulse detectors.**
9. **Telemetry association** (order regression, lagged level correlation, guided experiments).
10. **Evidence-carrying findings**: every label lists frequency, stability, matched harmonics, telemetry channel, slope/R^2, lag, TNR/PR against criterion, and input-health caveats. Persist features (tracks, band levels, descriptors) at 1 Hz, not audio.

| Parameter | Default |
|---|---|
| Sample rate | device mix format; 48 kHz preferred; 44.1 kHz accepted |
| Fine STFT | N = 16384, hop 4096 (75 %), periodic Hann; df 2.93 Hz; 11.7 frames/s |
| Fine averaging | linear power average of 16 frames (1.6 s, about 8 independent averages) |
| Fast STFT | N = 2048, hop 512; df 23.4 Hz; 10.7 ms step |
| LF zoom | decimate by 8 to 6 kHz, N = 8192, hop 2048; df 0.73 Hz; 10-2500 Hz |
| Noise-floor window | running median, width = clamp(dfc(f)/df, 31, 201) bins; + median bias correction |
| Candidate peak | local maximum >= 6 dB above floor, tone band <= 15 % of dfc |
| Interpolation | Grandke (single frame) / parabolic-dB (averaged) |
| User-facing tone gate | TNR >= -4 dB ("possibly audible"); "prominent" per ECMA criteria |
| Tracker matching | max(1.5 bins, 0.5 % of f) per hop; gap tolerance 3 frames; report after 8 frames |
| Harmonic tolerance | max(1 bin, 0.3 % of h*f0); H <= 10 |
| Onset | half-wave-rectified flux on log magnitude; threshold = 1.5 x median over 1 s + offset |
| Envelope analysis | band 2-8 kHz, envelope low-pass 400 Hz, 8 s frames, autocorrelation peak >= 0.4 |
| Order tolerance | max(2 bins, 2 %) steady; 5 % during ramps |
| Order confirmation | RPM span >= 5 %, >= 10 points, R^2 >= 0.9, abs(m - round(m)) <= 0.15 |
| Blade hypotheses | {5, 7, 9, 11, 13}; user-editable per fan |
| Band levels | base-10 third-octave, 25 Hz-20 kHz, 1 s equivalent level |
| Broadband change | >= 3 dB in >= 1/3 of bands for >= 2 s |

Thresholds without a standard behind them (tracker, onset, envelope, stability classes) are starting points to be tuned on recordings.

Libraries (versions and licences read from the NuGet nuspec files; maintenance activity not checked): NAudio 3.4.0, MIT, targets net9.0 [verified: https://api.nuget.org/v3-flatcontainer/naudio/3.4.0/naudio.nuspec]; FftSharp 2.2.0, MIT, net8.0/netstandard2.0 [verified: https://api.nuget.org/v3-flatcontainer/fftsharp/2.2.0/fftsharp.nuspec]; MathNet.Numerics 5.0.0, MIT (6.0.0-beta2 exists) [verified: https://api.nuget.org/v3-flatcontainer/mathnet.numerics/5.0.0/mathnet.numerics.nuspec]; NWaves 0.9.6, MIT, net5.0/netstandard2.0 [verified: https://api.nuget.org/v3-flatcontainer/nwaves/0.9.6/nwaves.nuspec]. Recommendation: own the DSP code (scaling conventions and standard formulas must be exact and testable) and depend at most on an FFT.

## 7. Synthetic test signals

| # | Signal | Validates | Pass criterion |
|---|---|---|---|
| 1 | 1 kHz sine, -20 dBFS, stepped in 0.05-bin offsets | scaling, interpolation, scalloping | level within 0.05 dB (Grandke) / 0.35 dB (parabolic); frequency within 0.02 bin |
| 2 | -6 dBFS tone at 1 kHz + -70 dBFS tone at 1.2 kHz | leakage / dynamic range | both detected |
| 3 | sine + white noise at set TNR (0, 4, 8, 12 dB) at 250 Hz, 1 kHz, 4 kHz | TNR | within 1 dB; "prominent" flips at 13.0 / 8.0 / 8.0 dB |
| 4 | same as 3 | PR | at 1 kHz, TNR 8 dB must give PR about 8.7 dB (white noise) [computed] |
| 5 | two tones 150 Hz + 165 Hz, then 150 + 185 Hz | proximity rule (23 Hz) | combined vs separate |
| 6 | 10 min white, then pink noise, no tone | false alarms | <= 1 reported track per 10 min |
| 7 | 120 Hz comb, 10 harmonics at 1/h, in pink noise; repeat at 100 Hz; 60 Hz with odd harmonics | comb score, mains family, grid choice | f0 and family correct |
| 8 | fan: RPM ramp 800 -> 1600 over 30 s, 9 blades, tones at orders 1, 9, 18, 27, broadband following 50 log10; telemetry at 1 Hz with 1 s delay and 1 % noise | order regression, blade estimate, fan law | m = 9 +/- 0.15, R^2 > 0.9, slope 50 +/- 10 dB/decade |
| 9 | fan at constant RPM + unrelated tone inside the 2 % tolerance | snapshot humility | "consistent, unconfirmed" only |
| 10 | fixed 900 Hz tone while RPM ramps | decoy rejection | no association |
| 11 | two 9-blade fans at 1200 and 1215 RPM | beating, LF zoom | 180.0 and 182.25 Hz resolved, 2.25 Hz modulation found |
| 12 | coil whine: 6-9 kHz resonant noise gated by a pulse train at 60 / 144 / 237 Hz (30-70 % duty) plus comb, with step-wise synthetic GPU power | modulation spectrum, load correlation | repetition rate found; level-power lag < 0.5 s |
| 13 | PFM sweep: tone at 0.57 kHz per mA of a stepped load (3-16 kHz) | fast tracking, "jittery" class | track follows steps |
| 14 | 2 ms decaying noise bursts at Poisson times | onset detector | count within 1; not periodic |
| 15 | bursts at exactly 20 Hz with 1 % jitter + RPM 1200 | envelope periodicity, shaft match | 20 Hz and harmonics, matched to RPM/60 |
| 16 | pink noise with a +6 dB step | broadband change | event, no tone |
| 17 | signals 8 and 16 through a compressor (50 ms attack, 1 s release) and through spectral gating | input-health monitor | AGC / suppression flagged |
| 18 | brick-wall low-pass at 4 kHz and 8 kHz | bandwidth estimate | reports limit, HF detectors disabled |
| 19 | logarithmic sweep 20 Hz-20 kHz | frequency axis, tracker slope limit | monotonic track |
| 20 | pink noise; 1 kHz sine; 1122 Hz sine | third-octave bands | flat within 0.5 dB; correct band; split at the edge |
| 21 | exact 120.000 Hz comb vs 9-blade fan at 800 RPM with 0.5 % wander | stability classes | locked vs drifting |
| 22 | two-channel: tone in "acoustic" channel only vs identical in both | electrical/acoustic logic for the phone probe | correct attribution |

## 8. Open points for real hardware

- Frame-rate combs and level-vs-GPU-power behaviour of coil whine on real cards, including VRR (no measurement-based source found).
- How often raw capture is available on laptops/webcams/headsets and how much always-on processing remains.
- Telemetry latency, update rate and RPM quantisation per sensor class; achievable order tolerance.
- Real microphone bandwidth and low-frequency sensitivity (40-120 Hz region) on common devices.
- Electrical pickup prevalence on built-in microphones, and whether the occlusion test is reliable.
- Tuning of all heuristic thresholds listed in section 6.

## Sources

Fetched and read:

- https://ecma-international.org/publications-and-standards/standards/ecma-418/
- https://ecma-international.org/wp-content/uploads/ECMA-418-1_3rd_edition_december_2024.pdf
- https://www.ti.com/lit/pdf/slua946
- https://pmc.ncbi.nlm.nih.gov/articles/PMC9147252/
- https://en.wikipedia.org/wiki/Electromagnetically_induced_acoustic_noise
- https://en.wikipedia.org/wiki/Mains_hum
- https://cs-people.bu.edu/tromer/acoustic/
- https://www.usenix.org/conference/usenixsecurity22/presentation/genkin
- https://www.mikrocontroller.net/attachment/414199/4-Wire_PWM_Controlled_Fans_Specification.pdf
- https://www.amca.org/assets/resources/public/assets/uploads/FINAL-_AMCA_Fan_Noise_RG.pdf
- https://www.engineeringtoolbox.com/fan-blade-pass-frequency-d_1137.html
- https://www.engineeringtoolbox.com/fan-noise-d_61.html
- https://en.wikibooks.org/wiki/Engineering_Acoustics/Noise_from_cooling_fans
- https://www.mathworks.com/help/audio/ref/acousticprominenceratio.html
- https://www.mathworks.com/help/audio/ref/acoustictonetonoiseratio.html
- https://www.mathworks.com/help/signal/ref/enbw.html
- https://community.sw.siemens.com/articles/en_US/Knowledge/tone-to-noise-ratio-and-prominence-ratio
- https://ccrma.stanford.edu/~jos/sasp/Quadratic_Interpolation_Spectral_Peaks.html
- https://dspguru.com/dsp/howtos/how-to-interpolate-fft-peak/
- https://en.wikipedia.org/wiki/Window_function
- https://docs.scipy.org/doc/scipy/reference/generated/scipy.signal.windows.flattop.html
- https://en.wikipedia.org/wiki/Octave_band
- https://strutt.arup.com/help/Environmental_Noise/TonalityISO1996.htm
- https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes
- https://raw.githubusercontent.com/naudio/NAudio/master/NAudio.Wasapi/CoreAudioApi/AudioClientStreamOptions.cs
- https://api.nuget.org/v3-flatcontainer/naudio/3.4.0/naudio.nuspec
- https://api.nuget.org/v3-flatcontainer/fftsharp/2.2.0/fftsharp.nuspec
- https://api.nuget.org/v3-flatcontainer/mathnet.numerics/5.0.0/mathnet.numerics.nuspec
- https://api.nuget.org/v3-flatcontainer/nwaves/0.9.6/nwaves.nuspec

Seen through search-engine excerpts only (page not read in full):

- https://www.analog.com/en/resources/analog-dialogue/articles/how-to-control-fan-speed.html
- https://www.analog.com/en/resources/technical-articles/automatic-fan-control-techniques-trends-in-cooling-highspeed-chips.html (candidate origin of the "about 30 Hz" excerpt; not confirmed)
- https://www.notebookcheck.net/Why-Pulse-Width-Modulation-PWM-is-such-a-headache.270240.0.html
- https://www.noctua.at/en/expertise/tech/nf-a12x25-interview-with-lars-stromback-noctua-cto
- https://www.hwcooling.net/en/arctic-p12-pwm-pst-the-most-famous-rumbling-fan-review/
- https://www.hwcooling.net/en/arctic-p12-pro-key-to-noiselessness-is-in-7-blades-review/
- https://bit-tech.net/reviews/tech/cooling/corsair-icue-h150i-elite-capellix-review/3/
- https://www.ioa.org.uk/system/files/publications/PT%20SODERMAN%20KW%20MORT%20AEROACOUSTIC%20CHARACTERISTICS%20OF%20A%20LARGE%20VARIABLE-PITCH%20VARIABLE-SPEED%20FAN%20SYSTEM.pdf
- https://www.iso.org/standard/81518.html
- https://www.din.de/en/wdc-beuth:din21:76463232
- https://www.ioa.org.uk/system/files/proceedings/t_beckenbauer_i_stemplinger_a_selter_basics_and_use_of_din_45681_detection_of_tonal_components_and_determi.pdf
- https://www.iks.rwth-aachen.de/publikationen/publications-detail//martin01c/
- https://www.mathworks.com/help/predmaint/ug/Rolling-Element-Bearing-Fault-Diagnosis.html
- https://dafx.de/paper-archive/details/_kscRgr98aSFW4l-j1YJuA
- https://en.wikipedia.org/wiki/Spectral_flux
- https://archive.ll.mit.edu/publications/journal/pdf/vol01_no2/1.2.3.speechprocessing.pdf
- https://learn.microsoft.com/en-us/windows/win32/api/audioclient/ne-audioclient-audclnt_streamoptions
- https://lists.apple.com/archives/bluetooth-dev/2018/Nov/msg00002.html
- https://www.mouser.com/pdfDocs/Infineon-AN557_MEMS_microphone_mechanical_and_acoustical_implementation-AN-v01_01-EN.pdf
- https://nzxt.com/blogs/news/gpu-coil-whine-explained (vendor blog; used only to confirm that no measurements are given)
- USPTO patent texts on flyback burst-mode audible noise (search excerpts; individual patents not pinned)

Wanted but not retrievable during this study (claims depending on them are marked unverified): Heinzel, Ruediger, Schilling, "Spectrum and spectral density estimation by the DFT" (2002); the Noctua PWM white paper; the Igor's Lab VRM article; InvenSense AN-1112; librosa feature documentation.
