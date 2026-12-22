using NoiseTrace.Core;

namespace NoiseTrace.Hardware;

/// <summary>
/// Parks the poll thread until a deadline on the monitor's clock. Separating "what time is it" (<see cref="IClock"/>)
/// from "sleep until then" lets tests drive the monitor with a virtual clock and no real waiting.
/// </summary>
public interface IPollWaiter
{
    /// <summary>
    /// Blocks until the clock reaches <paramref name="deadlineClockSeconds"/> or <paramref name="wake"/> is signalled.
    /// </summary>
    /// <param name="deadlineClockSeconds">Absolute time on the monitor's clock, in seconds.</param>
    /// <param name="wake">Signalled by the monitor when it needs the poll thread early (stop, interval change).</param>
    /// <returns><c>true</c> when the deadline was reached; <c>false</c> when <paramref name="wake"/> fired first.</returns>
    bool WaitUntil(double deadlineClockSeconds, WaitHandle wake);
}

/// <summary>
/// Default waiter: sleeps on the wake handle with a timeout derived from an <see cref="IClock"/>.
/// The wake-up can be late by one OS timer period (up to ~16 ms on Windows) but never early, and because the
/// monitor schedules against absolute deadlines the lateness never accumulates.
/// </summary>
public sealed class ClockPollWaiter : IPollWaiter
{
    /// <summary>Longest single sleep. Bounds the reaction time if the clock is not a real-time clock.</summary>
    private const double MaxSliceSeconds = 1.0;

    private readonly IClock _clock;

    /// <summary>Creates a waiter that measures remaining time on <paramref name="clock"/>.</summary>
    public ClockPollWaiter(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    /// <inheritdoc />
    public bool WaitUntil(double deadlineClockSeconds, WaitHandle wake)
    {
        ArgumentNullException.ThrowIfNull(wake);
        while (true)
        {
            var remaining = deadlineClockSeconds - _clock.Now;
            if (!(remaining > 0)) return true;

            // Round up to whole milliseconds so the sleep never ends before the deadline (which would make the
            // loop spin for the last fraction of a millisecond).
            var milliseconds = (int)Math.Ceiling(Math.Min(remaining, MaxSliceSeconds) * 1000.0);
            if (wake.WaitOne(Math.Max(1, milliseconds))) return false;
        }
    }
}
