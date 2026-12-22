using Avalonia;
using Avalonia.Input;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// Scrolling time-domain view of the most recent audio. Each pixel column shows the minimum and maximum of all
/// samples in it and, as a brighter core, their RMS; short windows show the individual samples as a line. Columns with
/// full-scale samples are marked in the critical colour.
/// <para>The amplitude axis adapts to the signal by default, because PC noise is usually far below full scale; the
/// labels always state the scale in use (1 = digital full scale).</para>
/// </summary>
public sealed class WaveformView : InteractiveChart
{
    /// <summary>Defines the <see cref="Source"/> property.</summary>
    public static readonly StyledProperty<ISampleSource?> SourceProperty =
        AvaloniaProperty.Register<WaveformView, ISampleSource?>(nameof(Source));

    /// <summary>Defines the <see cref="WindowSeconds"/> property.</summary>
    public static readonly StyledProperty<double> WindowSecondsProperty =
        AvaloniaProperty.Register<WaveformView, double>(nameof(WindowSeconds), 5.0);

    /// <summary>Defines the <see cref="AmplitudeRange"/> property.</summary>
    public static readonly StyledProperty<double> AmplitudeRangeProperty =
        AvaloniaProperty.Register<WaveformView, double>(nameof(AmplitudeRange), double.NaN);

    /// <summary>Defines the <see cref="ShowRms"/> property.</summary>
    public static readonly StyledProperty<bool> ShowRmsProperty =
        AvaloniaProperty.Register<WaveformView, bool>(nameof(ShowRms), true);

    private readonly WaveformEnvelope _envelope = new();
    private readonly WaveformScene _scene = new();
    private float _autoRange = 1f;
    private long _autoSmallerSince = -1;

    static WaveformView() =>
        AffectsRender<WaveformView>(WindowSecondsProperty, AmplitudeRangeProperty, ShowRmsProperty);

    /// <summary>The audio samples to show. It must hold at least <see cref="WindowSeconds"/> of audio to fill the plot after a resize.</summary>
    public ISampleSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Time span across the plot in seconds, 0.005 to 120 (default 5).</summary>
    public double WindowSeconds
    {
        get => GetValue(WindowSecondsProperty);
        set => SetValue(WindowSecondsProperty, value);
    }

    /// <summary>Amplitude at the top of the plot, 0.0001 to 1 (full scale); NaN (default) = adapt to the signal. The wheel changes it, a double click returns to automatic.</summary>
    public double AmplitudeRange
    {
        get => GetValue(AmplitudeRangeProperty);
        set => SetValue(AmplitudeRangeProperty, value);
    }

    /// <summary>Shows the RMS of each column as a brighter core (default true).</summary>
    public bool ShowRms
    {
        get => GetValue(ShowRmsProperty);
        set => SetValue(ShowRmsProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => Source is not null;

    private protected override long DataVersion => Source?.SamplesWritten ?? 0;

    internal WaveformScene Scene => _scene;

    internal WaveformEnvelope Envelope => _envelope;

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        lock (Gate) _envelope.Clear();
        OnSourceChanged();
    }

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        scene.Layout();
        scene.Paused = IsPaused;
        scene.ShowRms = ShowRms;
        scene.Window = double.IsFinite(WindowSeconds) ? Math.Clamp(WindowSeconds, 0.005, 120) : 5;
        var columns = Math.Max(1, (int)scene.Plot.Width);
        // While paused nothing new is read, but a resize still has to rebuild the frozen picture from the source.
        if (Source is { } source) _envelope.Update(source, columns, scene.Window, pullData);
        scene.Envelope = _envelope;
        scene.Range = ResolveRange();
        UpdateHover();
    }

    private protected override StandardCursorType CursorFor(SKPoint point) => StandardCursorType.Cross;

    private protected override bool OnWheel(SKPoint point, double notches, KeyModifiers modifiers) =>
        OnZoomKey(ViewportMath.WheelFactor(notches));

    private protected override bool OnZoomKey(double factor)
    {
        SetCurrentValue(AmplitudeRangeProperty, Math.Clamp(_scene.Range / factor, 0.0001, 1));
        return true;
    }

    private protected override bool OnReset()
    {
        SetCurrentValue(AmplitudeRangeProperty, double.NaN);
        return true;
    }

    /// <summary>
    /// The automatic range is the smallest of 1, 0.5, 0.2, 0.1 ... that holds the visible peak with a little headroom.
    /// It grows at once and shrinks only after the smaller range would have been enough for two seconds of audio.
    /// </summary>
    private float ResolveRange()
    {
        var wanted = AmplitudeRange;
        if (double.IsFinite(wanted)) return (float)Math.Clamp(wanted, 0.0001, 1);
        if (_envelope.IsEmpty) return _autoRange;
        var fitting = NiceRange(_envelope.VisiblePeak() * 1.08f);
        var now = _envelope.End;
        if (fitting >= _autoRange)
        {
            _autoRange = fitting;
            _autoSmallerSince = -1;
        }
        else if (_autoSmallerSince < 0 || _autoSmallerSince > now)
        {
            _autoSmallerSince = now;
            if (!_envelope.HasShownData) _autoRange = fitting;
        }
        else if (now - _autoSmallerSince > 2L * _envelope.SampleRate)
        {
            _autoRange = fitting;
            _autoSmallerSince = -1;
        }

        _envelope.HasShownData = true;
        return _autoRange;
    }

    internal static float NiceRange(float peak)
    {
        if (!(peak > 0.0005f)) return 0.0005f;
        if (peak >= 0.5f) return 1f;
        var decade = MathF.Pow(10, MathF.Floor(MathF.Log10(peak)));
        var m = peak / decade;
        return MathF.Min(1f, decade * (m <= 1.0001f ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10));
    }

    private void UpdateHover()
    {
        var scene = _scene;
        scene.HoverVisible = IsHovering && !_envelope.IsEmpty && scene.Plot.Contains(PointerPixel);
        var tag = scene.Tag;
        tag.Clear();
        if (!scene.HoverVisible) return;
        scene.Hover = PointerPixel;
        var unit = (PointerPixel.X - scene.Plot.Left) / scene.Plot.Width;
        float min, max, rms;
        if (_envelope.IsLine)
        {
            min = max = _envelope.SampleNear(unit);
            rms = float.NaN;
        }
        else if (!_envelope.TryGetColumn((int)(unit * _envelope.Columns), out min, out max, out rms, out _))
        {
            min = max = rms = float.NaN;
        }

        tag.Add(ChartStrings.Get(ChartStringKeys.Peak), TextTone.Secondary);
        tag.Add("  ");
        tag.AddDb(Level(MathF.Max(MathF.Abs(min), MathF.Abs(max))));
        if (!float.IsNaN(rms))
        {
            tag.NewLine();
            tag.Add(ChartStrings.Get(ChartStringKeys.Rms), TextTone.Secondary);
            tag.Add("  ");
            // dBFS RMS uses the full-scale-sine convention of the rest of NoiseTrace: a full-scale sine reads 0 dBFS.
            tag.AddDb(Level(rms * MathF.Sqrt(2)));
        }

        tag.NewLine();
        var decimals = scene.Window < 0.1 ? 4 : scene.Window < 2 ? 3 : 2;
        if (ChartFormat.TrySeconds((unit - 1) * scene.Window, tag.Reserve(), out var n, decimals, false))
            tag.Commit(n, TextTone.Secondary, tabular: true);
    }

    /// <summary>Digital silence has no finite level; the read-out then shows a dash.</summary>
    private static float Level(float linear) => linear > 0 ? 20 * MathF.Log10(linear) : float.NegativeInfinity;
}

/// <summary>
/// Minimum, maximum and RMS per pixel column of a sample stream, updated incrementally: samples are folded into a ring
/// of columns on an absolute grid, so scrolling never re-reads old audio and the shape does not shimmer.
/// </summary>
internal sealed class WaveformEnvelope
{
    /// <summary>Samples at or beyond this magnitude count as full scale (covers 16-bit positive full scale, 32767/32768).</summary>
    public const float ClipLevel = 0.9995f;

    private readonly float[] _chunk = new float[4096];
    private float[] _min = [];
    private float[] _max = [];
    private double[] _sumSquares = [];
    private int[] _count = [];
    private bool[] _clipped = [];
    private long[] _number = [];
    private float[] _line = [];
    private int _lineCount;
    private long _lineStart;
    private double _samplesPerColumn;
    private long _next;

    public int Columns { get; private set; }

    public int SampleRate { get; private set; }

    /// <summary>Absolute index one past the newest sample shown.</summary>
    public long End { get; private set; }

    public bool IsEmpty => End == 0;

    /// <summary>True when there are too few samples per pixel for an envelope; individual samples are drawn instead.</summary>
    public bool IsLine => _samplesPerColumn < 2;

    /// <summary>Set by the view once an automatic range was chosen from real data.</summary>
    public bool HasShownData { get; set; }

    public double SamplesPerColumn => _samplesPerColumn;

    public ReadOnlySpan<float> Line => _line.AsSpan(0, _lineCount);

    /// <summary>Absolute index of the first sample in <see cref="Line"/>.</summary>
    public long LineStart => _lineStart;

    /// <summary>Samples from the left to the right edge of the plot.</summary>
    public double WindowSamples => _samplesPerColumn * Columns;

    /// <summary>Absolute number of the newest column.</summary>
    public long NewestColumn => (long)Math.Floor((End - 1) / _samplesPerColumn);

    public void Clear()
    {
        End = 0;
        _next = 0;
        _samplesPerColumn = 0;
        HasShownData = false;
    }

    /// <summary>Takes in new samples; rebuilds from the source when the layout or the stream changed.</summary>
    public void Update(ISampleSource source, int columns, double windowSeconds, bool pullNew)
    {
        var rate = source.SampleRate;
        var written = source.SamplesWritten;
        if (rate <= 0) return;
        if (written < End)
        {
            if (!pullNew) return; // paused while the stream restarted: keep the frozen picture
            Clear();
        }

        var target = pullNew ? written : End;
        if (target <= 0) return;
        var perColumn = windowSeconds * rate / columns;
        if (perColumn != _samplesPerColumn || columns != Columns || rate != SampleRate)
        {
            Columns = columns;
            SampleRate = rate;
            _samplesPerColumn = perColumn;
            if (_min.Length < columns)
            {
                _min = new float[columns];
                _max = new float[columns];
                _sumSquares = new double[columns];
                _count = new int[columns];
                _clipped = new bool[columns];
                _number = new long[columns];
            }

            Array.Fill(_number, -1);
            _next = Math.Max(0, target - (long)Math.Ceiling(windowSeconds * rate));
        }

        End = target;
        if (IsLine) ReadLine(source, target);
        else Fold(source, target);
    }

    /// <summary>Values of a visible column, 0 = left edge. False when it holds no samples.</summary>
    public bool TryGetColumn(int column, out float min, out float max, out float rms, out bool clipped)
    {
        min = max = rms = float.NaN;
        clipped = false;
        if ((uint)column >= (uint)Columns || IsLine) return false;
        var number = NewestColumn - Columns + 1 + column;
        if (number < 0) return false;
        var i = (int)(number % Columns);
        if (_number[i] != number || _count[i] == 0) return false;
        min = _min[i];
        max = _max[i];
        rms = (float)Math.Sqrt(_sumSquares[i] / _count[i]);
        clipped = _clipped[i];
        return true;
    }

    /// <summary>The sample drawn closest to a horizontal position (0..1) in line mode; NaN when there is none.</summary>
    public float SampleNear(double unit)
    {
        var index = (long)Math.Round(End - 1 - (1 - unit) * WindowSamples) - _lineStart;
        return index >= 0 && index < _lineCount ? _line[index] : float.NaN;
    }

    public float VisiblePeak()
    {
        var peak = 0f;
        if (IsLine)
        {
            foreach (var v in Line) peak = MathF.Max(peak, MathF.Abs(v));
            return peak;
        }

        for (var c = 0; c < Columns; c++)
            if (TryGetColumn(c, out var min, out var max, out _, out _))
                peak = MathF.Max(peak, MathF.Max(-min, max));
        return peak;
    }

    private void ReadLine(ISampleSource source, long target)
    {
        var wanted = (int)Math.Min(target, (long)Math.Ceiling(WindowSamples) + 1);
        if (_line.Length < wanted) _line = new float[wanted];
        _lineCount = source.Read(target - wanted, _line.AsSpan(0, wanted), out _lineStart);
        _next = target;
    }

    private void Fold(ISampleSource source, long target)
    {
        // After a long pause only the part that is still visible matters.
        _next = Math.Max(_next, target - (long)Math.Ceiling(WindowSamples));
        while (_next < target)
        {
            var chunk = _chunk.AsSpan(0, (int)Math.Min(_chunk.Length, target - _next));
            var read = source.Read(_next, chunk, out var start);
            if (read <= 0) break;
            var i = 0;
            while (i < read)
            {
                var column = (long)Math.Floor((start + i) / _samplesPerColumn);
                var columnEnd = (long)Math.Ceiling((column + 1) * _samplesPerColumn);
                var take = (int)Math.Clamp(columnEnd - (start + i), 1, read - i);
                FoldInto(column, chunk.Slice(i, take));
                i += take;
            }

            _next = start + read;
        }
    }

    private void FoldInto(long column, ReadOnlySpan<float> samples)
    {
        var slot = (int)(column % Columns);
        if (_number[slot] != column)
        {
            _number[slot] = column;
            _min[slot] = float.PositiveInfinity;
            _max[slot] = float.NegativeInfinity;
            _sumSquares[slot] = 0;
            _count[slot] = 0;
            _clipped[slot] = false;
        }

        float min = _min[slot], max = _max[slot];
        var sum = 0.0;
        var counted = 0;
        foreach (var s in samples)
        {
            if (!float.IsFinite(s)) continue;
            if (s < min) min = s;
            if (s > max) max = s;
            sum += s * (double)s;
            counted++;
        }

        _min[slot] = min;
        _max[slot] = max;
        _sumSquares[slot] += sum;
        _count[slot] += counted;
        if (max >= ClipLevel || min <= -ClipLevel) _clipped[slot] = true;
    }
}

/// <summary>Drawing half of <see cref="WaveformView"/>.</summary>
internal sealed class WaveformScene : ChartScene
{
    private readonly TickList _timeTicks = new();
    private readonly TickList _amplitudeTicks = new();
    private readonly ColumnBars _outer = new();
    private readonly ColumnBars _core = new();
    private readonly ColumnBars _clipped = new();
    private SKPath? _path;

    public SKRect Plot;
    public WaveformEnvelope? Envelope;
    public float Range = 1f;
    public double Window = 5;
    public bool ShowRms = true;
    public bool Paused;
    public bool HoverVisible;
    public SKPoint Hover;

    public TagText Tag { get; } = new();

    public void Layout() => Plot = PlotRect();

    public override void ReleaseResources()
    {
        _path?.Dispose();
        _path = null;
        base.ReleaseResources();
    }

    protected override void OnDraw(SKCanvas canvas)
    {
        DrawPlotBackground(canvas, Plot);
        var axis = new ValueAxis(-Range, Range);
        axis.GetTicks(_amplitudeTicks, Plot.Height / Scale, 34);
        new TimeAxis(-Window, 0).GetTicks(_timeTicks, Plot.Width / Scale, TimeLabelMode.RelativeToEnd);
        DrawGridVertical(canvas, Plot, _timeTicks);
        DrawGridHorizontal(canvas, Plot, _amplitudeTicks);
        HLine(canvas, Plot.Left, Plot.Right, Plot.MidY, Theme.BorderStrong);

        var clipped = false;
        if (Envelope is { IsEmpty: false } envelope)
        {
            canvas.Save();
            canvas.ClipRect(Plot);
            if (envelope.IsLine) clipped = DrawSamples(canvas, envelope);
            else clipped = DrawEnvelope(canvas, envelope);
            canvas.Restore();
        }
        else
        {
            DrawEmptyState(canvas, Plot, ChartStrings.Get(ChartStringKeys.NoData));
        }

        var inset = Paused
            ? DrawBadge(canvas, Plot, ChartStrings.Get(ChartStringKeys.Paused), Theme.Attention, pauseGlyph: true)
            : 0f;
        if (clipped) DrawBadge(canvas, Plot, ChartStrings.Get(ChartStringKeys.Clipping), Theme.Critical, inset);
        if (HoverVisible)
        {
            VLine(canvas, Hover.X, Plot.Top, Plot.Bottom, WithOpacity(Theme.TextSecondary, 0.6f));
            DrawTag(canvas, Plot, Hover.X, Hover.Y, Tag);
        }

        DrawFocusFrame(canvas, Plot);
        DrawLabelsBottom(canvas, Plot, _timeTicks, Theme.TextMuted);
        DrawLabelsSide(canvas, Plot, _amplitudeTicks, Theme.TextMuted, left: true);
    }

    private float YOf(float value) =>
        Math.Clamp(Plot.MidY - value / Range * Plot.Height / 2f, Plot.Top - 2, Plot.Bottom + 2);

    private bool DrawEnvelope(SKCanvas canvas, WaveformEnvelope envelope)
    {
        _outer.Reset(Plot.Left, Plot.Right);
        _core.Reset(Plot.Left, Plot.Right);
        _clipped.Reset(Plot.Left, Plot.Right);
        var anyClipped = false;
        float previousMin = float.NaN, previousMax = float.NaN;
        for (var c = 0; c < envelope.Columns; c++)
        {
            if (!envelope.TryGetColumn(c, out var min, out var max, out var rms, out var clipped))
            {
                previousMin = previousMax = float.NaN;
                continue;
            }

            // Where the signal moves by more than its range within one column, join the column to its neighbour.
            var target = clipped ? _clipped : _outer;
            target.Include(c, min > previousMax ? previousMax : min);
            target.Include(c, max < previousMin ? previousMin : max);
            (previousMin, previousMax) = (min, max);
            anyClipped |= clipped;
            if (clipped) continue;
            // The core is the RMS range, limited to the samples actually present (one-sided pulses).
            _core.Include(c, MathF.Max(-rms, min));
            _core.Include(c, MathF.Min(rms, max));
        }

        var scale = new VerticalScale(-Range, Range, Plot.Top, Plot.Bottom);
        DrawExtents(canvas, _outer, scale, ShowRms ? Mix(Theme.PlotBackground, Theme.Accent, 0.48f) : Theme.Accent);
        if (ShowRms) DrawExtents(canvas, _core, scale, Theme.Accent);
        if (!anyClipped) return false;
        DrawExtents(canvas, _clipped, scale, Theme.Critical);
        for (var c = 0; c < envelope.Columns; c++)
        {
            if (!envelope.TryGetColumn(c, out _, out _, out _, out var clipped) || !clipped) continue;
            var x = Plot.Left + c;
            FillRect(canvas, x, Plot.Top, x + Dip(2), Plot.Top + Dip(5), Theme.Critical);
            FillRect(canvas, x, Plot.Bottom - Dip(5), x + Dip(2), Plot.Bottom, Theme.Critical);
        }

        return true;
    }

    private bool DrawSamples(SKCanvas canvas, WaveformEnvelope envelope)
    {
        var path = _path ??= new SKPath();
        path.Rewind();
        var line = envelope.Line;
        var step = Plot.Width / envelope.WindowSamples;
        var x0 = Plot.Right - (envelope.End - 1 - envelope.LineStart) * step;
        var started = false;
        var clipped = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (!float.IsFinite(line[i]))
            {
                started = false;
                continue;
            }

            var x = (float)(x0 + i * step);
            if (started) path.LineTo(x, YOf(line[i]));
            else path.MoveTo(x, YOf(line[i]));
            started = true;
        }

        canvas.DrawPath(path, StrokePaint(Theme.Accent, LineWidth(1.25f)));
        for (var i = 0; i < line.Length; i++)
        {
            if (MathF.Abs(line[i]) < WaveformEnvelope.ClipLevel) continue;
            clipped = true;
            FillCircle(canvas, (float)(x0 + i * step), YOf(line[i]), 2f * Scale, Theme.Critical);
        }

        return clipped;
    }
}
