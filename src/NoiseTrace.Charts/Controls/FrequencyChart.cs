using Avalonia;
using Avalonia.Data;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Charts;

/// <summary>
/// Base class of charts with a frequency axis and a level range. <see cref="MinFrequency"/> / <see cref="MaxFrequency"/>
/// are the full range; <see cref="ViewMinHz"/> / <see cref="ViewMaxHz"/> are the zoomed part of it. Bind the view
/// properties of several charts to the same values to keep a spectrum and a waterfall on the same frequencies.
/// </summary>
public abstract class FrequencyChart : InteractiveChart
{
    /// <summary>Defines the <see cref="FrequencyScale"/> property.</summary>
    public static readonly StyledProperty<FrequencyScale> FrequencyScaleProperty =
        AvaloniaProperty.Register<FrequencyChart, FrequencyScale>(nameof(FrequencyScale));

    /// <summary>Defines the <see cref="MinFrequency"/> property.</summary>
    public static readonly StyledProperty<double> MinFrequencyProperty =
        AvaloniaProperty.Register<FrequencyChart, double>(nameof(MinFrequency), 20.0);

    /// <summary>Defines the <see cref="MaxFrequency"/> property.</summary>
    public static readonly StyledProperty<double> MaxFrequencyProperty =
        AvaloniaProperty.Register<FrequencyChart, double>(nameof(MaxFrequency), 20000.0);

    /// <summary>Defines the <see cref="ViewMinHz"/> property.</summary>
    public static readonly StyledProperty<double> ViewMinHzProperty =
        AvaloniaProperty.Register<FrequencyChart, double>(nameof(ViewMinHz), double.NaN,
            defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="ViewMaxHz"/> property.</summary>
    public static readonly StyledProperty<double> ViewMaxHzProperty =
        AvaloniaProperty.Register<FrequencyChart, double>(nameof(ViewMaxHz), double.NaN,
            defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Defines the <see cref="FloorDb"/> property.</summary>
    public static readonly StyledProperty<double> FloorDbProperty =
        AvaloniaProperty.Register<FrequencyChart, double>(nameof(FloorDb), -120.0);

    /// <summary>Defines the <see cref="CeilingDb"/> property.</summary>
    public static readonly StyledProperty<double> CeilingDbProperty =
        AvaloniaProperty.Register<FrequencyChart, double>(nameof(CeilingDb), -10.0);

    private FrequencyAxis _dragStartAxis;

    static FrequencyChart()
    {
        AffectsRender<FrequencyChart>(FrequencyScaleProperty, MinFrequencyProperty, MaxFrequencyProperty,
            ViewMinHzProperty, ViewMaxHzProperty, FloorDbProperty, CeilingDbProperty);
    }

    private protected FrequencyChart()
    {
    }

    /// <summary>Logarithmic (default) or linear frequency axis.</summary>
    public FrequencyScale FrequencyScale
    {
        get => GetValue(FrequencyScaleProperty);
        set => SetValue(FrequencyScaleProperty, value);
    }

    /// <summary>Lowest frequency the chart can show, hertz (default 20).</summary>
    public double MinFrequency
    {
        get => GetValue(MinFrequencyProperty);
        set => SetValue(MinFrequencyProperty, value);
    }

    /// <summary>Highest frequency the chart can show, hertz (default 20000). Set it to the Nyquist frequency to show everything.</summary>
    public double MaxFrequency
    {
        get => GetValue(MaxFrequencyProperty);
        set => SetValue(MaxFrequencyProperty, value);
    }

    /// <summary>Lower end of the zoomed view, hertz; NaN (default) = <see cref="MinFrequency"/>. Binds two-way.</summary>
    public double ViewMinHz
    {
        get => GetValue(ViewMinHzProperty);
        set => SetValue(ViewMinHzProperty, value);
    }

    /// <summary>Upper end of the zoomed view, hertz; NaN (default) = <see cref="MaxFrequency"/>. Binds two-way.</summary>
    public double ViewMaxHz
    {
        get => GetValue(ViewMaxHzProperty);
        set => SetValue(ViewMaxHzProperty, value);
    }

    /// <summary>Bottom of the displayed level range in dBFS (default -120).</summary>
    public double FloorDb
    {
        get => GetValue(FloorDbProperty);
        set => SetValue(FloorDbProperty, value);
    }

    /// <summary>Top of the displayed level range in dBFS (default -10).</summary>
    public double CeilingDb
    {
        get => GetValue(CeilingDbProperty);
        set => SetValue(CeilingDbProperty, value);
    }

    /// <summary>True while the chart shows less than its full frequency range.</summary>
    public bool IsZoomed => !double.IsNaN(ViewMinHz) || !double.IsNaN(ViewMaxHz);

    /// <summary>Shows the full frequency range.</summary>
    public void ResetZoom()
    {
        SetCurrentValue(ViewMinHzProperty, double.NaN);
        SetCurrentValue(ViewMaxHzProperty, double.NaN);
    }

    /// <summary>The full range the view can be zoomed out to.</summary>
    private protected virtual FrequencyAxis LimitAxis => new(FrequencyScale, MinFrequency, MaxFrequency);

    private protected FrequencyAxis VisibleAxis
    {
        get
        {
            var limits = LimitAxis;
            var lo = ViewMinHz;
            var hi = ViewMaxHz;
            return new FrequencyAxis(limits.Scale,
                double.IsFinite(lo) ? Math.Clamp(lo, limits.MinHz, limits.MaxHz) : limits.MinHz,
                double.IsFinite(hi) ? Math.Clamp(hi, limits.MinHz, limits.MaxHz) : limits.MaxHz);
        }
    }

    private protected void SetVisibleAxis(FrequencyAxis axis)
    {
        var limits = LimitAxis;
        SetCurrentValue(ViewMinHzProperty, axis.MinHz <= limits.MinHz * (1 + 1e-9) + 1e-9 ? double.NaN : axis.MinHz);
        SetCurrentValue(ViewMaxHzProperty, axis.MaxHz >= limits.MaxHz * (1 - 1e-9) ? double.NaN : axis.MaxHz);
    }

    private protected void ZoomFrequency(double anchorUnit, double factor) =>
        SetVisibleAxis(VisibleAxis.ZoomAt(anchorUnit, factor, LimitAxis));

    private protected void PanFrequency(double deltaUnit) => SetVisibleAxis(VisibleAxis.PanBy(deltaUnit, LimitAxis));

    /// <summary>Remembers the view at the start of a drag; <see cref="PanFrequencyFromDragStart"/> is relative to it, so rounding never accumulates.</summary>
    private protected void BeginFrequencyPan() => _dragStartAxis = VisibleAxis;

    private protected void PanFrequencyFromDragStart(double deltaUnit) =>
        SetVisibleAxis(_dragStartAxis.PanBy(deltaUnit, LimitAxis));

    private protected override bool OnReset()
    {
        ResetZoom();
        return true;
    }

    private protected override bool OnZoomKey(double factor)
    {
        ZoomFrequency(0.5, factor);
        return true;
    }
}
