using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace NoiseTrace.Charts;

/// <summary>
/// The shared render tick of all charts. One animation-frame loop per window polls the visible live charts; a chart
/// repaints only when the version of its data source changed.
/// <list type="bullet">
/// <item>The tick rate is capped by <see cref="MaxFrameRate"/> (60 by default) or by
/// <see cref="LowResourceFrameRate"/> (15) while <see cref="LowResourceMode"/> is on. Capture and analysis never
/// depend on this clock, so lowering it only makes the pictures update less often.</item>
/// <item>The loop stops completely (no animation frames are requested, no timer runs) when no chart needs it: the
/// window is minimised or hidden, every live chart is detached, not effectively visible, scrolled out of view, paused
/// or has no source.
/// It restarts from the event that changes any of that.</item>
/// </list>
/// All members must be used on the UI thread.
/// </summary>
public sealed class ChartClock
{
    /// <summary>Default frame-rate cap.</summary>
    public const int DefaultFrameRate = 60;

    /// <summary>Frame-rate cap in low-resource mode.</summary>
    public const int LowResourceFrameRate = 15;

    private static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(1.5);
    private static readonly TimeSpan TimerThreshold = TimeSpan.FromMilliseconds(24);
    private static readonly TimeSpan TimerLead = TimeSpan.FromMilliseconds(10);

    private readonly Dictionary<TopLevel, Loop> _loops = new();
    private readonly Action _wakeAll;
    private int _maxFrameRate = DefaultFrameRate;
    private bool _lowResourceMode;
    private bool _wakePosted;

    private ChartClock()
    {
        // A chart can become visible or hidden because any of its ancestors changed IsVisible. Avalonia keeps the
        // "effectively visible" notification internal, so the clock listens for IsVisible changes on all visuals
        // and re-checks its charts once, after the change has propagated. This is the only thing that restarts a
        // stopped loop besides attach, window state and source/pause changes.
        _wakeAll = WakeAll;
        Visual.IsVisibleProperty.Changed.AddClassHandler<Visual>((_, _) => ScheduleWakeAll());
    }

    /// <summary>The clock all charts use.</summary>
    public static ChartClock Shared { get; } = new();

    /// <summary>Highest number of chart updates per second (1..240, default 60).</summary>
    public int MaxFrameRate
    {
        get => _maxFrameRate;
        set
        {
            _maxFrameRate = Math.Clamp(value, 1, 240);
            WakeAll();
        }
    }

    /// <summary>When on, charts update at most <see cref="LowResourceFrameRate"/> times per second.</summary>
    public bool LowResourceMode
    {
        get => _lowResourceMode;
        set
        {
            _lowResourceMode = value;
            WakeAll();
        }
    }

    /// <summary>The cap currently in effect.</summary>
    public int EffectiveFrameRate => _lowResourceMode ? Math.Min(_maxFrameRate, LowResourceFrameRate) : _maxFrameRate;

    /// <summary>True while at least one window has a pending animation frame or wake-up timer for charts.</summary>
    public bool IsRunning
    {
        get
        {
            foreach (var loop in _loops.Values)
                if (loop.IsActive) return true;
            return false;
        }
    }

    /// <summary>Number of charts currently attached to a window.</summary>
    public int RegisteredCharts
    {
        get
        {
            var count = 0;
            foreach (var loop in _loops.Values) count += loop.Charts.Count;
            return count;
        }
    }

    /// <summary>Number of ticks delivered to charts since start (after frame-rate limiting). For diagnostics.</summary>
    public long TickCount { get; private set; }

    /// <summary>Number of chart repaints requested because data changed. For diagnostics.</summary>
    public long InvalidationCount { get; private set; }

    internal void Register(ChartControl chart)
    {
        var root = TopLevel.GetTopLevel(chart);
        if (root is null) return;
        if (!_loops.TryGetValue(root, out var loop))
        {
            loop = new Loop(this, root);
            _loops.Add(root, loop);
        }

        if (!loop.Charts.Contains(chart)) loop.Charts.Add(chart);
        chart.ClockLoop = loop;
        loop.Evaluate();
    }

    internal void Unregister(ChartControl chart)
    {
        if (chart.ClockLoop is not Loop loop) return;
        chart.ClockLoop = null;
        loop.Charts.Remove(chart);
        if (loop.Charts.Count > 0) return;
        loop.Dispose();
        _loops.Remove(loop.Root);
    }

    /// <summary>Called by a chart when something changed that may require the loop to (re)start.</summary>
    internal void Wake(ChartControl chart) => (chart.ClockLoop as Loop)?.Evaluate();

    private void WakeAll()
    {
        _wakePosted = false;
        foreach (var loop in _loops.Values) loop.Evaluate();
    }

    private void ScheduleWakeAll()
    {
        if (_wakePosted || _loops.Count == 0) return;
        _wakePosted = true;
        Dispatcher.UIThread.Post(_wakeAll, DispatcherPriority.Render);
    }

    private sealed class Loop : IDisposable
    {
        private readonly ChartClock _clock;
        private readonly Action<TimeSpan> _onFrame;
        private DispatcherTimer? _timer;
        private bool _frameRequested;
        private bool _timerPending;
        private bool _disposed;
        private TimeSpan _nextDue = TimeSpan.MinValue;

        public Loop(ChartClock clock, TopLevel root)
        {
            _clock = clock;
            Root = root;
            _onFrame = OnFrame;
            root.PropertyChanged += OnRootPropertyChanged;
        }

        public TopLevel Root { get; }

        public List<ChartControl> Charts { get; } = new();

        public bool IsActive => _frameRequested || _timerPending;

        public void Evaluate()
        {
            if (_disposed || _frameRequested) return;
            if (!ShouldRun())
            {
                StopTimer();
                return;
            }

            // A pending wake-up timer was armed for an older frame rate; re-arm with a frame so a change applies at once.
            StopTimer();
            RequestFrame();
        }

        public void Dispose()
        {
            _disposed = true;
            Root.PropertyChanged -= OnRootPropertyChanged;
            StopTimer();
        }

        private bool RootIsShowing() =>
            Root.IsVisible && Root is not Window { WindowState: WindowState.Minimized };

        private bool ShouldRun()
        {
            if (!RootIsShowing()) return false;
            foreach (var chart in Charts)
                if (chart.WantsFrames) return true;
            return false;
        }

        private void OnRootPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Window.WindowStateProperty || e.Property == Visual.IsVisibleProperty) Evaluate();
        }

        private void RequestFrame()
        {
            _frameRequested = true;
            try
            {
                Root.RequestAnimationFrame(_onFrame);
            }
            catch (Exception)
            {
                // The window is closing or has no renderer yet; the next Wake/attach starts the loop again.
                _frameRequested = false;
            }
        }

        private void OnFrame(TimeSpan now)
        {
            _frameRequested = false;
            if (_disposed || !RootIsShowing()) return;

            var due = _nextDue == TimeSpan.MinValue || now + Tolerance >= _nextDue;
            var anyLive = false;
            for (var i = Charts.Count - 1; i >= 0; i--)
            {
                if (i >= Charts.Count) continue;
                var chart = Charts[i];
                if (!chart.WantsFrames) continue;
                anyLive = true;
                if (due && chart.OnClockTick()) _clock.InvalidationCount++;
            }

            var interval = TimeSpan.FromSeconds(1.0 / _clock.EffectiveFrameRate);
            if (due)
            {
                _clock.TickCount++;
                _nextDue = _nextDue == TimeSpan.MinValue ? now + interval : _nextDue + interval;
                if (_nextDue <= now) _nextDue = now + interval;
            }
            else if (_nextDue - now > interval)
            {
                _nextDue = now + interval; // the cap was raised while waiting
            }

            if (!anyLive)
            {
                _nextDue = TimeSpan.MinValue;
                return; // idle: nothing is requested until a chart wakes the loop
            }

            var wait = _nextDue - now;
            if (wait > TimerThreshold) StartTimer(wait - TimerLead);
            else RequestFrame();
        }

        private void StartTimer(TimeSpan delay)
        {
            _timer ??= CreateTimer();
            _timer.Interval = delay;
            _timerPending = true;
            _timer.Start();
        }

        private DispatcherTimer CreateTimer()
        {
            var timer = new DispatcherTimer(DispatcherPriority.Render);
            timer.Tick += OnTimer;
            return timer;
        }

        private void StopTimer()
        {
            if (!_timerPending) return;
            _timerPending = false;
            _timer?.Stop();
        }

        private void OnTimer(object? sender, EventArgs e)
        {
            StopTimer();
            if (!_disposed && ShouldRun()) RequestFrame();
        }
    }
}
