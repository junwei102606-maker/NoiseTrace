using NAudio.CoreAudioApi;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>The real <see cref="ICaptureBackend"/>: one device enumerator plus its notification registration.</summary>
internal sealed class WasapiCaptureBackend : ICaptureBackend
{
    private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(2);

    private readonly Lock _gate = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDeviceNotificationClient? _notifications;
    private volatile bool _disposed;

    public event Action<DeviceSignals>? Signalled;

    public string? GetDefaultDeviceId()
    {
        lock (_gate) return EndpointInspector.DefaultEndpointId(Connect(), Role.Console);
    }

    public bool IsActive(string deviceId)
    {
        lock (_gate)
        {
            try
            {
                using var device = Connect().GetDevice(deviceId);
                return device.State == DeviceState.Active;
            }
            catch (Exception ex) when (ex.HResult is HResults.E_NOTFOUND or HResults.E_INVALIDARG)
            {
                return false;
            }
        }
    }

    public ICaptureStream Open(string? deviceId, AudioCaptureOptions options)
    {
        lock (_gate)
        {
            var enumerator = Connect();
            var defaultId = EndpointInspector.DefaultEndpointId(enumerator, Role.Console);
            var id = deviceId ?? defaultId
                ?? throw new EndpointUnavailableException(AudioIssue.DeviceNotFound, "Windows reports no default capture device.");
            MMDevice device;
            try
            {
                device = enumerator.GetDevice(id);
            }
            catch (Exception ex) when (ex.HResult is HResults.E_NOTFOUND or HResults.E_INVALIDARG)
            {
                throw new EndpointUnavailableException(AudioIssue.DeviceNotFound, $"Windows knows no capture device with the id '{id}'.");
            }

            try
            {
                var state = device.State;
                if (state != DeviceState.Active)
                    throw new EndpointUnavailableException(AudioIssue.DeviceUnplugged, $"The device state is {state}.");
                var info = EndpointInspector.Describe(device, defaultId, EndpointInspector.DefaultEndpointId(enumerator, Role.Communications));
                return WasapiCaptureStream.Open(device, info, options);
            }
            catch
            {
                device.Dispose();
                throw;
            }
        }
    }

    public void Renew()
    {
        lock (_gate) Disconnect();
    }

    public void Dispose()
    {
        _disposed = true;
        // An open call can hang inside Windows (a permission prompt, a wedged driver). Do not hang with it.
        if (!_gate.TryEnter(DisposeTimeout)) return;
        try
        {
            Disconnect();
        }
        finally
        {
            _gate.Exit();
        }
    }

    private MMDeviceEnumerator Connect()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_enumerator is not null) return _enumerator;
        var enumerator = new MMDeviceEnumerator();
        try
        {
            var notifications = enumerator.CreateNotificationClient(useSynchronizationContext: false);
            notifications.DeviceAdded += (_, _) => Signal(DeviceSignals.EndpointsChanged);
            notifications.DeviceRemoved += (_, _) => Signal(DeviceSignals.EndpointsChanged);
            notifications.DeviceStateChanged += (_, _) => Signal(DeviceSignals.EndpointsChanged);
            notifications.DefaultDeviceChanged += (_, e) =>
            {
                if (e.Flow == DataFlow.Capture && e.Role == Role.Console) Signal(DeviceSignals.DefaultChanged);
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

    private void Signal(DeviceSignals signals) => Signalled?.Invoke(signals);
}
