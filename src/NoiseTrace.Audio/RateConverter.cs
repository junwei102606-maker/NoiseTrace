namespace NoiseTrace.Audio;

/// <summary>
/// Brings sound with an unusual sample rate into the range the analysis supports (8 to 192 kHz) by a whole-number factor:
/// higher rates are low-pass filtered and thinned out, lower ones interpolated. Frequencies are not changed, and nothing
/// appears above the original range: interpolated sound is empty there. Not thread-safe.
/// </summary>
public sealed class RateConverter
{
    public const int LowestRate = 8000;
    public const int HighestRate = 192000;
    private const int CrossingsPerSide = 32;

    private readonly int _up;
    private readonly int _down;
    private readonly float[] _filter;
    private readonly List<float> _input = [];
    private readonly int _delay;
    private long _firstInput; // index of _input[0]
    private long _nextOutput;

    public RateConverter(int sourceRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceRate);
        _up = sourceRate < LowestRate ? (LowestRate + sourceRate - 1) / sourceRate : 1;
        _down = sourceRate > HighestRate ? (sourceRate + HighestRate - 1) / HighestRate : 1;
        Rate = sourceRate * _up / _down;

        // Blackman-windowed sinc at the lower of the two Nyquist frequencies.
        var factor = Math.Max(_up, _down);
        _delay = CrossingsPerSide * factor;
        _filter = new float[2 * _delay + 1];
        for (var i = 0; i < _filter.Length; i++)
        {
            var x = (i - _delay) * 0.94 / factor; // slightly below Nyquist, so the slope ends there
            var window = 0.42 + 0.5 * Math.Cos(Math.PI * (i - _delay) / (_delay + 1)) + 0.08 * Math.Cos(2 * Math.PI * (i - _delay) / (_delay + 1));
            _filter[i] = (float)((x == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x)) * 0.94 / factor * window * _up);
        }
    }

    /// <summary>Sample rate of the output.</summary>
    public int Rate { get; }

    public static bool IsNeeded(int sourceRate) => sourceRate is < LowestRate or > HighestRate;

    /// <summary>Converts the next samples and returns what can be calculated so far. Call it with <paramref name="isLast"/> to get the rest.</summary>
    public float[] Process(ReadOnlySpan<float> samples, bool isLast = false)
    {
        _input.AddRange(samples);
        var end = _firstInput + _input.Count; // in input samples
        var outputs = new List<float>(samples.Length * _up / _down + 8);
        while (true)
        {
            // Centre of the filter on a grid _up times finer than the input.
            var centre = _nextOutput * _down;
            if (isLast ? centre >= end * _up : (centre + _delay) / _up + 1 >= end) break;
            double sum = 0;
            var first = Math.Max(_firstInput, (centre - _delay + _up - 1) / _up);
            var last = Math.Min(end - 1, (centre + _delay) / _up);
            for (var i = Math.Max(0, first); i <= last; i++) sum += _input[(int)(i - _firstInput)] * _filter[(int)(centre - i * _up) + _delay];
            outputs.Add((float)sum);
            _nextOutput++;
        }
        var obsolete = (int)Math.Clamp((_nextOutput * _down - _delay) / _up - _firstInput - 1, 0, _input.Count);
        _input.RemoveRange(0, obsolete);
        _firstInput += obsolete;
        return [.. outputs];
    }
}
