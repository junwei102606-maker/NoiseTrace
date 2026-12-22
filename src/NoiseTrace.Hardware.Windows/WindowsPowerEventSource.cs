using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core.Hardware;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Windows;

/// <summary>
/// Reduces raw Windows power notifications to changes. The first value of each setting is the current state, which
/// Windows delivers right after subscribing; it is a baseline, not an event.
/// </summary>
internal sealed class PowerNotificationFilter
{
    private readonly Lock _gate = new();
    private bool? _onAc;
    private bool? _displayOn;
    private bool _suspended;

    /// <summary>True once Windows has told us the current power source.</summary>
    public bool KnowsPowerSource
    {
        get { lock (_gate) return _onAc is not null; }
    }

    /// <param name="value">SYSTEM_POWER_CONDITION: 0 mains, 1 battery, 2 short-term source such as a UPS.</param>
    public PowerEventKind? PowerSource(uint value)
    {
        var onAc = value == 0;
        lock (_gate)
        {
            var previous = _onAc;
            _onAc = onAc;
            if (previous is null || previous == onAc) return null;
            return onAc ? PowerEventKind.AcConnected : PowerEventKind.AcDisconnected;
        }
    }

    /// <param name="value">Console display state: 0 off, 1 on, 2 dimmed (still on).</param>
    public PowerEventKind? Display(uint value)
    {
        var on = value != 0;
        lock (_gate)
        {
            var previous = _displayOn;
            _displayOn = on;
            if (previous is null || previous == on) return null;
            return on ? PowerEventKind.DisplayOn : PowerEventKind.DisplayOff;
        }
    }

    /// <summary>Windows sends up to two resume messages (automatic, then user present); only the first one counts.</summary>
    public PowerEventKind? Broadcast(uint type)
    {
        lock (_gate)
        {
            switch (type)
            {
                case PBT_APMSUSPEND when !_suspended:
                    _suspended = true;
                    return PowerEventKind.Suspending;
                case PBT_APMRESUMEAUTOMATIC or PBT_APMRESUMESUSPEND when _suspended:
                    _suspended = false;
                    return PowerEventKind.Resumed;
                default:
                    return null;
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _onAc = null;
            _displayOn = null;
            _suspended = false;
        }
    }
}

/// <summary>
/// AC plug / unplug, display on / off and suspend / resume notifications through powrprof callbacks. Needs neither a
/// window nor administrator rights. If Windows refuses the AC subscription, the AC state is polled every second.
/// Events are raised on a Windows thread-pool thread.
/// </summary>
public sealed unsafe class WindowsPowerEventSource : IPowerEventSource
{
    private static readonly Guid AcDcPowerSource = new("5D3E9A59-E9D5-4B00-A6BD-FF34FF516548");
    private static readonly Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    // The callback context is an id into this table rather than an object handle, so a notification that arrives
    // after unsubscribing finds nothing instead of a freed handle.
    private static readonly ConcurrentDictionary<nint, WindowsPowerEventSource> Active = new();
    private static int s_lastId;

    private readonly ILogger _logger;
    private readonly PowerNotificationFilter _filter = new();
    private readonly Lock _gate = new();
    private nint _id;
    private nint _acRegistration, _displayRegistration, _suspendRegistration;
    private Timer? _pollTimer;
    private bool _disposed;

    /// <summary>Creates the source; nothing is subscribed before <see cref="Start"/>.</summary>
    public WindowsPowerEventSource(ILogger<WindowsPowerEventSource>? logger = null) =>
        _logger = logger ?? NullLogger<WindowsPowerEventSource>.Instance;

    /// <inheritdoc />
    public event Action<PowerEventKind>? PowerEventReceived;

    /// <inheritdoc />
    public bool IsRunning
    {
        get { lock (_gate) return _id != 0; }
    }

    /// <summary>True when the AC state is polled because Windows refused the subscription.</summary>
    public bool IsPolling
    {
        get { lock (_gate) return _pollTimer is not null; }
    }

    /// <summary>True once the first notification has arrived (Windows sends the current state right after subscribing).</summary>
    internal bool HasBaseline => _filter.KnowsPowerSource;

    /// <inheritdoc />
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _id != 0) return;
            _filter.Reset();
            _id = Interlocked.Increment(ref s_lastId);
            Active[_id] = this;

            var recipient = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { Callback = &OnNotification, Context = _id };
            _acRegistration = Subscribe(AcDcPowerSource, recipient);
            _displayRegistration = Subscribe(ConsoleDisplayState, recipient);
            var error = PowerRegisterSuspendResumeNotification(DEVICE_NOTIFY_CALLBACK, in recipient, out _suspendRegistration);
            if (error != 0)
            {
                _suspendRegistration = 0;
                _logger.LogWarning("Windows refused the suspend / resume subscription (error {Error}).", error);
            }
            if (_acRegistration == 0) _pollTimer = new Timer(static state => ((WindowsPowerEventSource)state!).PollAc(), this, 0, 1000);
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        nint ac, display, suspend;
        lock (_gate)
        {
            if (_id == 0) return;
            Active.TryRemove(_id, out _);
            _id = 0;
            (ac, display, suspend) = (_acRegistration, _displayRegistration, _suspendRegistration);
            _acRegistration = _displayRegistration = _suspendRegistration = 0;
            _pollTimer?.Dispose();
            _pollTimer = null;
        }
        // Outside the lock: unregistering may wait for a callback that is running right now.
        if (ac != 0) _ = PowerSettingUnregisterNotification(ac);
        if (display != 0) _ = PowerSettingUnregisterNotification(display);
        if (suspend != 0) _ = PowerUnregisterSuspendResumeNotification(suspend);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Stop();
        lock (_gate) _disposed = true;
    }

    private nint Subscribe(Guid setting, in DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient)
    {
        var error = PowerSettingRegisterNotification(in setting, DEVICE_NOTIFY_CALLBACK, in recipient, out var handle);
        if (error == 0) return handle;
        _logger.LogWarning("Windows refused a power setting subscription (error {Error}).", error);
        return 0;
    }

    private void PollAc()
    {
        if (PowerReader.Read().AcOnline is { } online) Raise(_filter.PowerSource(online ? 0u : 1u));
    }

    private void Raise(PowerEventKind? kind)
    {
        if (kind is { } value) PowerEventReceived?.Invoke(value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint OnNotification(nint context, uint type, nint setting)
    {
        // An exception must not cross into native code.
        try
        {
            if (!Active.TryGetValue(context, out var source)) return 0;
            if (type != PBT_POWERSETTINGCHANGE)
            {
                source.Raise(source._filter.Broadcast(type));
                return 0;
            }
            if (setting == 0) return 0;
            var header = (POWERBROADCAST_SETTING*)setting;
            if (header->DataLength < sizeof(uint)) return 0;
            var value = *(uint*)(setting + sizeof(POWERBROADCAST_SETTING));
            if (header->PowerSetting == AcDcPowerSource) source.Raise(source._filter.PowerSource(value));
            else if (header->PowerSetting == ConsoleDisplayState) source.Raise(source._filter.Display(value));
        }
        catch (Exception)
        {
            // The monitor already logs failing handlers; there is nobody to report to at this point.
        }
        return 0;
    }
}
