using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Charts;

/// <summary>Visual category of a marker line. Each kind has its own colour and line style, and always a text label.</summary>
public enum ChartMarkerKind
{
    /// <summary>Placed by the user (solid, primary text colour).</summary>
    User,

    /// <summary>Detected automatically, neutral information (dashed, info colour).</summary>
    Automatic,

    /// <summary>Boundary of a guided-test phase (dotted, secondary colour).</summary>
    Phase,

    /// <summary>Something worth a look (solid, attention colour).</summary>
    Attention,

    /// <summary>A severe data problem such as lost samples (solid, critical colour).</summary>
    Critical,
}

/// <summary>A labelled point in time drawn as a vertical line across a time-based chart.</summary>
/// <param name="Time">Time in the chart's time base, seconds.</param>
/// <param name="Label">Text shown next to the line (already localised).</param>
/// <param name="Kind">Visual category.</param>
public sealed record ChartMarker(double Time, string Label, ChartMarkerKind Kind = ChartMarkerKind.User)
{
    /// <summary>Anything the application wants to find again when the marker is clicked (for example the event id).</summary>
    public object? Tag { get; init; }

    /// <summary>Suggested visual category for a session event.</summary>
    public static ChartMarkerKind KindFor(EventKind kind, EventOrigin origin) => kind switch
    {
        EventKind.DataGap => ChartMarkerKind.Critical,
        EventKind.DeviceChanged or EventKind.Suspended or EventKind.Resumed => ChartMarkerKind.Attention,
        EventKind.PhaseStarted or EventKind.PhaseEnded => ChartMarkerKind.Phase,
        _ => origin switch
        {
            EventOrigin.User => ChartMarkerKind.User,
            EventOrigin.GuidedTest => ChartMarkerKind.Phase,
            _ => ChartMarkerKind.Automatic,
        },
    };

    /// <summary>Creates a marker for a session event; <paramref name="label"/> is the localised event name or the user's text.</summary>
    public static ChartMarker FromEvent(TimelineEvent timelineEvent, string label)
    {
        ArgumentNullException.ThrowIfNull(timelineEvent);
        return new ChartMarker(timelineEvent.Time, label, KindFor(timelineEvent.Kind, timelineEvent.Origin))
        {
            Tag = timelineEvent.Id,
        };
    }
}

/// <summary>A labelled stretch of time drawn as a band (a guided-test phase, a recording condition).</summary>
/// <param name="Start">Start time, seconds.</param>
/// <param name="End">End time, seconds.</param>
/// <param name="Label">Text shown in the band (already localised).</param>
/// <param name="Group">Bands with the same group share a tint; use it to make repeats of one condition look alike.</param>
public sealed record ChartSegment(double Start, double End, string Label, int Group = 0)
{
    /// <summary>Anything the application wants to find again (for example the segment id).</summary>
    public object? Tag { get; init; }
}

/// <summary>A time range, in seconds.</summary>
/// <param name="Start">Start of the range.</param>
/// <param name="End">End of the range.</param>
public readonly record struct TimeRange(double Start, double End)
{
    /// <summary>Length of the range in seconds.</summary>
    public double Duration => End - Start;

    /// <summary>True when the range contains <paramref name="time"/>.</summary>
    public bool Contains(double time) => time >= Start && time <= End;
}

/// <summary>Raised when the user changes a range selection.</summary>
public sealed class ChartSelectionChangedEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public ChartSelectionChangedEventArgs(TimeRange? range, bool isFinal, double minHz = double.NaN,
        double maxHz = double.NaN)
    {
        Range = range;
        IsFinal = isFinal;
        MinHz = minHz;
        MaxHz = maxHz;
    }

    /// <summary>The selected time range, or null when the selection was cleared.</summary>
    public TimeRange? Range { get; }

    /// <summary>False while the user is still dragging, true once the mouse button is released.</summary>
    public bool IsFinal { get; }

    /// <summary>Lower frequency of the selection in hertz, NaN when the selection covers all frequencies.</summary>
    public double MinHz { get; }

    /// <summary>Upper frequency of the selection in hertz, NaN when the selection covers all frequencies.</summary>
    public double MaxHz { get; }
}

/// <summary>Raised when the user moves the detection band of a spectrum.</summary>
public sealed class FrequencyBandChangedEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public FrequencyBandChangedEventArgs(double lowHz, double highHz, bool isFinal)
    {
        LowHz = lowHz;
        HighHz = highHz;
        IsFinal = isFinal;
    }

    /// <summary>Lower band edge in hertz.</summary>
    public double LowHz { get; }

    /// <summary>Upper band edge in hertz.</summary>
    public double HighHz { get; }

    /// <summary>False while the user is still dragging, true once the mouse button is released.</summary>
    public bool IsFinal { get; }
}

/// <summary>Raised when the user clicks a position on a time-based chart.</summary>
public sealed class ChartTimeEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public ChartTimeEventArgs(double time, ChartMarker? marker = null)
    {
        Time = time;
        Marker = marker;
    }

    /// <summary>The time under the pointer, seconds.</summary>
    public double Time { get; }

    /// <summary>The marker that was clicked, if the click hit one.</summary>
    public ChartMarker? Marker { get; }
}
