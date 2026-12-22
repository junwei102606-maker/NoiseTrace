using System.ComponentModel;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// Enumerates Windows capture endpoints and opens them. Thread-safe; all audio-system calls run on the thread pool,
/// so the service can be used from a UI thread.
/// <para>
/// <see cref="GetDevices"/> returns a cached list. The first call takes as long as the enumeration does (typically
/// well under a second); afterwards the list is refreshed in the background when Windows reports a change, and
/// <see cref="DevicesChanged"/> is raised on a thread-pool thread once the new list is in place and only if it
/// actually differs.
/// </para>
/// <para>Enumerating does not open the microphone and does not show the Windows "in use" indicator.</para>
/// </summary>
public sealed class WasapiDeviceService : IAudioDeviceService
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Endpoint properties shown in <see cref="AudioDeviceInfo"/>. Others are ignored: Windows updates some property
    /// stores as a side effect of reading effects, which would otherwise make the service chase its own tail.
    /// </summary>
    private static readonly HashSet<(Guid, int)> s_relevantProperties =
    [
        ToTuple(PropertyKeys.PKEY_AudioEngine_DeviceFormat), ToTuple(PropertyKeys.PKEY_Device_FriendlyName),
        ToTuple(PropertyKeys.PKEY_Device_DeviceDesc), ToTuple(PropertyKeys.PKEY_DeviceInterface_FriendlyName),
        ToTuple(PropertyKeys.PKEY_AudioEndpoint_FormFactor), ToTuple(PropertyKeys.PKEY_AudioEndpoint_Disable_SysFx),
        ToTuple(EndpointInspector.RawProcessingSupportedKey),
    ];

    private readonly Lock _enumerationGate = new();
    private readonly Timer _refreshTimer;
    private MMDeviceEnumerator? _enumerator;
    private MMDeviceNotificationClient? _notifications;
    private IReadOnlyList<AudioDeviceInfo>? _devices;   // null until enumerated, and again after a failure
    private IReadOnlyList<AudioDeviceInfo>? _announced; // what subscribers know about; refresh timer only
    private Action? _devicesChanged;
    private int _refreshPending;
    private volatile bool _disposed;

    /// <summary>Creates the service. Nothing is enumerated until the list is first asked for or a subscriber appears.</summary>
    public WasapiDeviceService() => _refreshTimer = new Timer(_ => RefreshAfterChange());

    /// <inheritdoc />
    /// <remarks>Subscribing also starts watching for changes, even when nobody has asked for the list yet.</remarks>
    public event Action? DevicesChanged
    {
        add
        {
            _devicesChanged += value;
            if (!_disposed && Volatile.Read(ref _devices) is null) Task.Run(() => Enumerate(force: false));
        }
        remove => _devicesChanged -= value;
    }

    /// <inheritdoc />
    public Tristate MicrophoneAccessAllowed => MicrophoneAccess.Query();

    /// <inheritdoc />
    /// <remarks>An empty list means no endpoints, or that the Windows audio service is not running.</remarks>
    public IReadOnlyList<AudioDeviceInfo> GetDevices()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Volatile.Read(ref _devices) ?? Task.Run(() => Enumerate(force: false)).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public AudioDeviceInfo? GetDefaultDevice() => GetDevices().FirstOrDefault(static d => d.IsDefault);

    /// <summary>Enumerates again right now, for a manual "refresh" command. Blocks until done.</summary>
    public IReadOnlyList<AudioDeviceInfo> Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.Run(() => Enumerate(force: true)).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    /// <remarks>
    /// Never fails for an unknown or unplugged device: the returned source reports the problem in its status once
    /// started. The source is independent of this service and must be disposed by the caller.
    /// </remarks>
    public IAudioSource Open(string? deviceId, AudioCaptureOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(options);
        var known = Volatile.Read(ref _devices)?.FirstOrDefault(d => deviceId is null ? d.IsDefault : d.Id == deviceId);
        return new WasapiAudioSource(new WasapiCaptureBackend(), deviceId, options, known, CaptureTiming.Default);
    }

    /// <inheritdoc />
    public bool OpenPrivacySettings() => Launch("ms-settings:privacy-microphone");

    /// <inheritdoc />
    public bool OpenSoundSettings() => Launch("ms-settings:sound");

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _refreshTimer.Dispose();
        lock (_enumerationGate) Disconnect();
    }

    private IReadOnlyList<AudioDeviceInfo> Enumerate(bool force)
    {
        lock (_enumerationGate)
        {
            if (!force && _devices is { } cached) return cached;
            if (_disposed) return _devices ?? [];
            try
            {
                var devices = EnumerateCore(Connect());
                Volatile.Write(ref _devices, devices);
                return devices;
            }
            catch (Exception)
            {
                // The audio service is stopped or restarting. Reconnect next time; do not cache the failure.
                Disconnect();
                Volatile.Write(ref _devices, null);
                if (!_disposed) _refreshTimer.Change(RetryAfterFailure, Timeout.InfiniteTimeSpan);
                return [];
            }
        }
    }

    private static IReadOnlyList<AudioDeviceInfo> EnumerateCore(MMDeviceEnumerator enumerator)
    {
        var defaultId = EndpointInspector.DefaultEndpointId(enumerator, Role.Console);
        var communicationsId = EndpointInspector.DefaultEndpointId(enumerator, Role.Communications);
        var result = new List<AudioDeviceInfo>();
        // Endpoints in the NotPresent state are leftovers of hardware that was attached at some time; nobody wants them listed.
        using var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Capture,
            DeviceState.Active | DeviceState.Disabled | DeviceState.Unplugged);
        foreach (var device in endpoints)
        {
            using (device)
            {
                try
                {
                    result.Add(EndpointInspector.Describe(device, defaultId, communicationsId));
                }
                catch (Exception)
                {
                    // Not even the id can be read: the endpoint disappeared during the enumeration.
                }
            }
        }

        return
        [
            .. result.OrderByDescending(static d => d.IsActive).ThenByDescending(static d => d.IsDefault)
                .ThenBy(static d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(static d => d.Id, StringComparer.Ordinal),
        ];
    }

    private MMDeviceEnumerator Connect()
    {
        if (_enumerator is not null) return _enumerator;
        var enumerator = new MMDeviceEnumerator();
        try
        {
            var notifications = enumerator.CreateNotificationClient(useSynchronizationContext: false);
            notifications.DeviceAdded += (_, _) => ScheduleRefresh();
            notifications.DeviceRemoved += (_, _) => ScheduleRefresh();
            notifications.DeviceStateChanged += (_, _) => ScheduleRefresh();
            notifications.DefaultDeviceChanged += (_, e) =>
            {
                if (e.Flow == DataFlow.Capture) ScheduleRefresh();
            };
            notifications.PropertyValueChanged += (_, e) =>
            {
                if (s_relevantProperties.Contains(ToTuple(e.PropertyKey))) ScheduleRefresh();
            };
            _notifications = notifications;
        }
        catch
        {
            enumerator.Dispose();
            throw;
        }

        return _enumerator = enumerator;
    }

    private void Disconnect()
    {
        try
        {
            _notifications?.Dispose();
            _enumerator?.Dispose();
        }
        catch (Exception)
        {
            // The audio service is gone; the registration died with it.
        }

        _notifications = null;
        _enumerator = null;
    }

    /// <summary>Runs inside an audio-service callback: only arms the timer. Further notifications join the pending refresh.</summary>
    private void ScheduleRefresh()
    {
        if (_disposed || Interlocked.Exchange(ref _refreshPending, 1) != 0) return;
        try
        {
            _refreshTimer.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void RefreshAfterChange()
    {
        Volatile.Write(ref _refreshPending, 0); // a change that arrives from here on needs another round
        if (_disposed) return;
        var before = Volatile.Read(ref _devices) ?? _announced;
        var after = Enumerate(force: true);
        _announced = after;
        if (_disposed || (before is not null && SameDevices(before, after))) return;
        foreach (var handler in (_devicesChanged?.GetInvocationList() ?? []).Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception)
            {
                // One faulty subscriber must not keep the others from learning about the change.
            }
        }
    }

    internal static bool SameDevices(IReadOnlyList<AudioDeviceInfo> a, IReadOnlyList<AudioDeviceInfo> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            // Record equality compares the rate list by reference, so it is compared separately.
            if (!a[i].SupportedSampleRates.SequenceEqual(b[i].SupportedSampleRates)) return false;
            if (a[i] with { SupportedSampleRates = b[i].SupportedSampleRates } != b[i]) return false;
        }

        return true;
    }

    private static (Guid, int) ToTuple(PropertyKey key) => (key.formatId, key.propertyId);

    private static bool Launch(string uri)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true; // no process object is returned when an already running Settings app takes the request
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return false;
        }
    }
}
