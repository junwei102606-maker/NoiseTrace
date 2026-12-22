namespace NoiseTrace.Probe;

/// <summary>
/// NTP-style estimate of the offset between the phone's monotonic clock and the PC clock.
/// <para>
/// One exchange gives four times: t1 (PC sends ping), t2 (phone receives), t3 (phone sends pong), t4 (PC receives).
/// offset = ((t2 - t1) + (t3 - t4)) / 2 is "phone minus PC" with an error of at most delay / 2, where
/// delay = (t4 - t1) - (t3 - t2). The estimator keeps the last <see cref="WindowSize"/> exchanges and trusts the
/// one with the smallest delay. A slow relative skew of the two clocks is estimated from a longer history of
/// low-delay exchanges and used to extrapolate from the trusted exchange to "now".
/// </para>
/// Not thread-safe; the owner serialises access.
/// </summary>
internal sealed class ClockOffsetEstimator
{
    public const int WindowSize = 16;
    private const int HistoryCapacity = 64;
    private const int HistoryDecimation = 8;
    private const double MaxRoundTripSeconds = 5.0;
    private const double StepToleranceSeconds = 0.005;
    private const double AgingPerSecond = 1e-5;
    private const double MinSkewSpanSeconds = 45.0;
    private const int MinSkewPoints = 4;
    private const double MaxSkew = 1e-3;

    private readonly double[] _time = new double[WindowSize];
    private readonly double[] _offset = new double[WindowSize];
    private readonly double[] _delay = new double[WindowSize];
    private int _next;
    private int _count;

    private readonly double[] _historyTime = new double[HistoryCapacity];
    private readonly double[] _historyOffset = new double[HistoryCapacity];
    private readonly double[] _historyDelay = new double[HistoryCapacity];
    private int _historyNext;
    private int _historyCount;
    private int _sinceDecimation;
    private double _groupDelay = double.PositiveInfinity;
    private double _groupTime;
    private double _groupOffset;

    private double _bestTime;
    private double _bestOffset;
    private double _bestDelay = double.NaN;
    private double _skew;
    private int _stepStrikes;

    /// <summary>True once at least one exchange (or a provisional seed) is available.</summary>
    public bool HasEstimate { get; private set; }

    /// <summary>True while the only information is <see cref="SeedFromArrival"/> (no exchange yet).</summary>
    public bool IsProvisional { get; private set; }

    /// <summary>Delay of the most recent accepted exchange in seconds; NaN before the first.</summary>
    public double LastDelay { get; private set; } = double.NaN;

    /// <summary>Delay of the exchange the estimate is based on; half of it bounds the offset error. NaN when unknown.</summary>
    public double BestDelay => _bestDelay;

    /// <summary>True when the relative skew of the two clocks has been estimated.</summary>
    public bool HasSkew { get; private set; }

    /// <summary>Phone clock rate relative to the PC clock minus one, in parts per million (0 until estimated).</summary>
    public double SkewPpm => _skew * 1e6;

    /// <summary>Number of exchanges accepted since the last reset.</summary>
    public int SampleCount { get; private set; }

    public void Reset()
    {
        _next = _count = 0;
        _historyNext = _historyCount = _sinceDecimation = 0;
        _groupDelay = double.PositiveInfinity;
        _bestDelay = double.NaN;
        _skew = 0;
        _stepStrikes = 0;
        HasEstimate = IsProvisional = HasSkew = false;
        LastDelay = double.NaN;
        SampleCount = 0;
    }

    /// <summary>
    /// Bootstrap for the (unusual) case that audio arrives before the first exchange completed: assumes zero network
    /// delay. Replaced by the first real exchange.
    /// </summary>
    public void SeedFromArrival(double phoneTime, double pcArrival)
    {
        if (HasEstimate) return;
        _bestTime = pcArrival;
        _bestOffset = phoneTime - pcArrival;
        _bestDelay = double.NaN;
        HasEstimate = true;
        IsProvisional = true;
    }

    /// <summary>Adds one exchange (all values in seconds on their own clock). Returns false when it was unusable.</summary>
    public bool AddSample(double t1Pc, double t2Phone, double t3Phone, double t4Pc)
    {
        if (!double.IsFinite(t1Pc) || !double.IsFinite(t2Phone) || !double.IsFinite(t3Phone) || !double.IsFinite(t4Pc))
            return false;
        var roundTrip = t4Pc - t1Pc;
        var processing = t3Phone - t2Phone;
        if (roundTrip < 0 || roundTrip > MaxRoundTripSeconds || processing < -0.002 || processing > roundTrip + 0.002)
            return false;

        // Coarse browser timers (up to 1 ms) can make the processing time look slightly longer than the round trip.
        var delay = Math.Max(0, roundTrip - processing);
        var offset = ((t2Phone - t1Pc) + (t3Phone - t4Pc)) / 2;
        var mid = (t1Pc + t4Pc) / 2;

        if (HasEstimate && !IsProvisional)
        {
            // By construction an exchange is within delay / 2 of the truth, so two exchanges that disagree by more
            // than their combined bounds mean a clock stepped (the phone slept). Two in a row: start over.
            var tolerance = delay / 2 + _bestDelay / 2 + StepToleranceSeconds + Math.Abs(mid - _bestTime) * 2e-4;
            if (Math.Abs(offset - OffsetAt(mid)) > tolerance)
            {
                if (++_stepStrikes < 2) return false;
                var count = SampleCount;
                Reset();
                SampleCount = count;
            }
            else
            {
                _stepStrikes = 0;
            }
        }

        _time[_next] = mid;
        _offset[_next] = offset;
        _delay[_next] = delay;
        _next = (_next + 1) % WindowSize;
        if (_count < WindowSize) _count++;
        LastDelay = delay;
        SampleCount++;

        // Long-term history: the best exchange of every group feeds the skew fit.
        if (delay < _groupDelay)
        {
            _groupDelay = delay;
            _groupTime = mid;
            _groupOffset = offset;
        }
        if (++_sinceDecimation >= HistoryDecimation)
        {
            _historyTime[_historyNext] = _groupTime;
            _historyOffset[_historyNext] = _groupOffset;
            _historyDelay[_historyNext] = _groupDelay;
            _historyNext = (_historyNext + 1) % HistoryCapacity;
            if (_historyCount < HistoryCapacity) _historyCount++;
            _sinceDecimation = 0;
            _groupDelay = double.PositiveInfinity;
            FitSkew();
        }

        // Trust the exchange with the smallest delay; a small ageing term prefers recent ones on ties.
        var best = -1;
        var bestCost = double.PositiveInfinity;
        for (var i = 0; i < _count; i++)
        {
            var cost = _delay[i] / 2 + (mid - _time[i]) * AgingPerSecond;
            if (cost < bestCost)
            {
                bestCost = cost;
                best = i;
            }
        }
        _bestTime = _time[best];
        _bestOffset = _offset[best];
        _bestDelay = _delay[best];
        HasEstimate = true;
        IsProvisional = false;
        return true;
    }

    /// <summary>Estimated (phone clock - PC clock) at PC time <paramref name="pcTime"/>, in seconds.</summary>
    public double OffsetAt(double pcTime) => _bestOffset + _skew * (pcTime - _bestTime);

    /// <summary>Converts a phone clock reading (seconds) to PC clock seconds.</summary>
    public double PhoneToPc(double phoneTime) => (phoneTime - _bestOffset + _skew * _bestTime) / (1 + _skew);

    /// <summary>Converts PC clock seconds to the phone clock (seconds).</summary>
    public double PcToPhone(double pcTime) => pcTime + OffsetAt(pcTime);

    private void FitSkew()
    {
        if (_historyCount < MinSkewPoints)
        {
            return;
        }
        double minTime = double.PositiveInfinity, maxTime = double.NegativeInfinity;
        double sumW = 0, sumT = 0, sumO = 0;
        for (var i = 0; i < _historyCount; i++)
        {
            var w = Weight(_historyDelay[i]);
            sumW += w;
            sumT += w * _historyTime[i];
            sumO += w * _historyOffset[i];
            minTime = Math.Min(minTime, _historyTime[i]);
            maxTime = Math.Max(maxTime, _historyTime[i]);
        }
        if (maxTime - minTime < MinSkewSpanSeconds) return;

        var meanT = sumT / sumW;
        var meanO = sumO / sumW;
        double sxx = 0, sxy = 0;
        for (var i = 0; i < _historyCount; i++)
        {
            var w = Weight(_historyDelay[i]);
            var dt = _historyTime[i] - meanT;
            sxx += w * dt * dt;
            sxy += w * dt * (_historyOffset[i] - meanO);
        }
        if (sxx <= 0) return;
        var skew = sxy / sxx;
        if (Math.Abs(skew) > MaxSkew)
        {
            // Not a crystal any more: do not extrapolate with it.
            _skew = 0;
            HasSkew = false;
            return;
        }
        _skew = skew;
        HasSkew = true;

        static double Weight(double delay)
        {
            var sigma = delay / 2 + 0.0005;
            return 1.0 / (sigma * sigma);
        }
    }
}

/// <summary>
/// Model of the phone's audio sample clock against the phone's monotonic clock.
/// <para>
/// Every chunk gives a pair (frame index after its last frame, phone time when the chunk became available).
/// Delivery delays only ever add, so the true relation is the lower envelope of time versus frame index. The model
/// keeps the minimum residual per <see cref="BucketSeconds"/> of audio over a sliding <see cref="WindowSeconds"/>
/// window, fits a line through those minima by least squares and lowers it until no minimum lies below. The slope
/// is the rate error of the sample clock; the line gives the time of any frame.
/// </para>
/// <para>
/// A stall of the capture (AudioContext suspended) shows up as residuals that jump up and stay up; the model then
/// starts a new line and reports a break. A late burst (delivery delay without loss) shows up as residuals that
/// jump up and fall back by one chunk per chunk, and is ignored.
/// </para>
/// Not thread-safe; the owner serialises access.
/// </summary>
internal sealed class SampleClockModel
{
    public const double WindowSeconds = 60.0;
    public const double BucketSeconds = 1.0;
    public const double MinSlopeSpanSeconds = 10.0;
    public const double MinDriftSpanSeconds = 20.0;
    public const double BreakThresholdSeconds = 0.25;
    private const double BreakPersistSeconds = 0.5;
    private const double BreakRecoverySlackSeconds = 0.1;
    private const double MaxRateError = 2e-3;
    private const int Capacity = (int)(WindowSeconds / BucketSeconds);

    private readonly long[] _bucket = new long[Capacity];
    private readonly double[] _x = new double[Capacity];
    private readonly double[] _r = new double[Capacity];
    private int _start;
    private int _count;

    private int _rate = 48000;
    private double _invRate = 1.0 / 48000;
    private bool _hasOrigin;
    private long _originFrame;
    private double _originTime;
    private double _a;
    private double _b;

    private bool _inRun;
    private long _runStartFrame;
    private double _runStartExcess;
    private long _runMinFrame;
    private double _runMinTime;
    private double _runMinResidual;

    /// <summary>True once at least one point was added.</summary>
    public bool HasEstimate => _hasOrigin;

    /// <summary>Audio covered by the points the fit currently uses, in seconds.</summary>
    public double SpanSeconds => _count < 2 ? 0 : (_x[Index(_count - 1)] - _x[Index(0)]) * _invRate;

    /// <summary>
    /// Rate error of the sample clock against the phone clock in ppm (positive = more samples per second than
    /// nominal). NaN until <see cref="MinDriftSpanSeconds"/> of audio are in the window.
    /// </summary>
    public double DriftPpm
    {
        get
        {
            if (SpanSeconds < MinDriftSpanSeconds) return double.NaN;
            var slope = _b * _rate;
            return -slope / (1 + slope) * 1e6;
        }
    }

    /// <summary>Forgets everything and sets the nominal sample rate.</summary>
    public void Reset(int sampleRate)
    {
        _rate = sampleRate;
        _invRate = 1.0 / sampleRate;
        _hasOrigin = false;
        _start = _count = 0;
        _a = _b = 0;
        _inRun = false;
    }

    /// <summary>
    /// Adds the arrival of a chunk. Returns true when the timeline broke before this chunk (capture stalled or the
    /// clocks jumped) and the model started over; the caller should flag a discontinuity.
    /// </summary>
    /// <param name="endFrame">Frame index just after the last frame of the chunk.</param>
    /// <param name="phoneTime">Phone clock in seconds when the chunk became available.</param>
    /// <param name="breakHint">The sender says that capture was interrupted before this chunk.</param>
    public bool Add(long endFrame, double phoneTime, bool breakHint = false)
    {
        if (!_hasOrigin)
        {
            StartAt(endFrame, phoneTime);
            return false;
        }

        var x = (double)(endFrame - _originFrame);
        var residual = phoneTime - _originTime - x * _invRate;
        var excess = residual - (_a + _b * x);

        if (excess < -BreakThresholdSeconds)
        {
            // Earlier than physically possible on the current line: the line is wrong. A mature line means the
            // clocks jumped; a young one was simply anchored on a late first chunk.
            var mature = SpanSeconds >= 2.0;
            StartAt(endFrame, phoneTime);
            return mature;
        }

        if (excess > BreakThresholdSeconds)
        {
            if (breakHint)
            {
                StartAt(endFrame, phoneTime);
                return true;
            }
            if (!_inRun)
            {
                _inRun = true;
                _runStartFrame = endFrame;
                _runStartExcess = excess;
                _runMinFrame = endFrame;
                _runMinTime = phoneTime;
                _runMinResidual = residual;
            }
            else if (residual < _runMinResidual)
            {
                _runMinFrame = endFrame;
                _runMinTime = phoneTime;
                _runMinResidual = residual;
            }

            var persisted = (endFrame - _runStartFrame) * _invRate >= BreakPersistSeconds;
            if (persisted && excess >= _runStartExcess - BreakRecoverySlackSeconds)
            {
                var minFrame = _runMinFrame;
                var minTime = _runMinTime;
                StartAt(minFrame, minTime);
                if (endFrame != minFrame) Add(endFrame, phoneTime);
                return true;
            }
            return false;
        }

        _inRun = false;
        Insert(x, residual);
        Fit();
        return false;
    }

    /// <summary>Phone clock time (seconds) at which <paramref name="frame"/> became available, on the fitted line.</summary>
    public double TimeOfFrame(long frame)
    {
        var x = (double)(frame - _originFrame);
        return _originTime + x * _invRate + _a + _b * x;
    }

    private void StartAt(long frame, double time)
    {
        _hasOrigin = true;
        _originFrame = frame;
        _originTime = time;
        _start = _count = 0;
        _a = _b = 0;
        _inRun = false;
        Insert(0, 0);
    }

    private int Index(int i) => (_start + i) % Capacity;

    private void Insert(double x, double residual)
    {
        var id = (long)Math.Floor(x * _invRate / BucketSeconds);
        if (_count > 0)
        {
            var last = Index(_count - 1);
            if (id <= _bucket[last])
            {
                if (residual < _r[last])
                {
                    _x[last] = x;
                    _r[last] = residual;
                }
                return;
            }
        }

        // Drop buckets that left the window, then append.
        while (_count > 0 && (_count == Capacity || _bucket[Index(0)] <= id - Capacity))
        {
            _start = (_start + 1) % Capacity;
            _count--;
        }
        var slot = Index(_count);
        _bucket[slot] = id;
        _x[slot] = x;
        _r[slot] = residual;
        _count++;
    }

    private void Fit()
    {
        if (_count == 0) return;
        var minResidual = double.PositiveInfinity;
        double sumX = 0, sumR = 0;
        for (var i = 0; i < _count; i++)
        {
            var k = Index(i);
            minResidual = Math.Min(minResidual, _r[k]);
            sumX += _x[k];
            sumR += _r[k];
        }

        if (_count < 5 || SpanSeconds < MinSlopeSpanSeconds)
        {
            _a = minResidual;
            _b = 0;
            return;
        }

        var meanX = sumX / _count;
        var meanR = sumR / _count;
        double sxx = 0, sxy = 0;
        for (var i = 0; i < _count; i++)
        {
            var k = Index(i);
            var dx = _x[k] - meanX;
            sxx += dx * dx;
            sxy += dx * (_r[k] - meanR);
        }
        var slope = sxx > 0 ? sxy / sxx : 0;
        if (Math.Abs(slope * _rate) > MaxRateError)
        {
            _a = minResidual;
            _b = 0;
            return;
        }

        // Lower the least-squares line until it touches the lowest minimum: delays only add.
        var intercept = meanR - slope * meanX;
        var lowest = double.PositiveInfinity;
        for (var i = 0; i < _count; i++)
        {
            var k = Index(i);
            lowest = Math.Min(lowest, _r[k] - (intercept + slope * _x[k]));
        }
        _a = intercept + lowest;
        _b = slope;
    }
}
