using NAudio.CoreAudioApi;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// Turns the per-packet position data of IAudioCaptureClient::GetBuffer into block timestamps and flags.
/// One instance per opened stream, used by the capture thread only, allocation-free.
/// <list type="bullet">
/// <item>The device's QPC position is used whenever it is plausible: not flagged as an error, close to the present
/// and later than the previous packet.</item>
/// <item>Otherwise the time is extrapolated from the previous packet, steered slowly towards the arrival time, and
/// the block is flagged <see cref="AudioBlockFlags.TimestampEstimated"/>. Timestamps never run backwards.</item>
/// <item>The discontinuity bit that Windows sets on the first packet after a start is not a loss and is dropped.</item>
/// </list>
/// </summary>
internal sealed class PacketTimeline(int sampleRate)
{
    private const double MaxAgeSeconds = 5.0;          // longer than any capture buffer we request
    private const double MaxFutureSeconds = 0.05;      // tolerance for drivers that stamp slightly ahead
    private const double ReanchorSeconds = 0.5;
    private const double ArrivalTracking = 0.02;
    private const double MinReportedGapSeconds = 0.001;

    private bool _first = true;
    private double _lastTimestamp;
    private int _lastFrames;
    private long _nextDevicePosition;

    /// <summary>Returns the time of the first frame of a packet on the application clock.</summary>
    /// <param name="deviceTime">QPC position converted to clock seconds, or NaN when the driver gave none.</param>
    /// <param name="devicePosition">Stream-relative index of the first frame, as reported by the device.</param>
    /// <param name="frames">Frames in the packet (more than zero).</param>
    /// <param name="packetFlags">Flags reported with the packet.</param>
    /// <param name="now">Current clock time.</param>
    /// <param name="flags">Flags for the block.</param>
    public double Stamp(double deviceTime, long devicePosition, int frames, AudioClientBufferFlags packetFlags, double now,
        out AudioBlockFlags flags)
    {
        flags = (packetFlags & AudioClientBufferFlags.Silent) != 0 ? AudioBlockFlags.Silent : AudioBlockFlags.None;
        var expected = _lastTimestamp + _lastFrames / (double)sampleRate;
        var usable = (packetFlags & AudioClientBufferFlags.TimestampError) == 0 &&
                     deviceTime > now - MaxAgeSeconds && deviceTime < now + MaxFutureSeconds && // false for NaN
                     (_first || deviceTime > _lastTimestamp);

        var lost = false;
        if (!_first)
        {
            // A jump of the device position alone is not trusted (some drivers report odd positions): the clock has to agree.
            var gap = (devicePosition - _nextDevicePosition) / (double)sampleRate;
            lost = (packetFlags & AudioClientBufferFlags.DataDiscontinuity) != 0 ||
                   (gap > MinReportedGapSeconds && usable && deviceTime - expected > gap * 0.5);
            if (lost) flags |= AudioBlockFlags.Discontinuity;
        }

        double timestamp;
        if (usable)
        {
            timestamp = deviceTime;
        }
        else
        {
            flags |= AudioBlockFlags.TimestampEstimated;
            var arrival = now - frames / (double)sampleRate;
            if (_first)
            {
                timestamp = arrival;
            }
            else
            {
                var error = arrival - expected;
                timestamp = lost || Math.Abs(error) > ReanchorSeconds ? arrival : expected + ArrivalTracking * error;
                timestamp = Math.Max(timestamp, _lastTimestamp + 0.5 * _lastFrames / sampleRate);
            }
        }

        _first = false;
        _lastTimestamp = timestamp;
        _lastFrames = frames;
        _nextDevicePosition = devicePosition + frames;
        return timestamp;
    }
}
