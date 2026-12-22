using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Engine;

namespace NoiseTrace.Verification.Engine;

internal static class Microphones
{
    /// <summary>Phones and files are sources as well, but not microphones of this PC.</summary>
    public static bool IsMicrophone(AudioDeviceInfo device) => device.Kind is AudioSourceKind.Microphone or AudioSourceKind.Simulator;

    public static IReadOnlyList<AudioDeviceInfo> Active(IAudioDeviceService devices) => [.. devices.GetDevices().Where(d => d.IsActive && IsMicrophone(d))];

    /// <summary>The wanted microphone, or the default one of Windows, or any; null when there is none (any more).</summary>
    public static AudioDeviceInfo? Choose(IAudioDeviceService devices, string? id)
    {
        var active = Active(devices);
        if (id is not null) return active.FirstOrDefault(d => d.Id == id);
        return active.FirstOrDefault(d => d.IsDefault) ?? active.FirstOrDefault();
    }

    /// <summary>For the checks after one that found the microphone out of order: one failure is reported once.</summary>
    public static CheckResult NotAgain(ICheck check, CheckContext context) => context.Result(check, CheckOutcome.NotRun, new LocalizedText("verify.microphone.before"));

    /// <summary>The result when a microphone could not be opened or delivers nothing. Null when it is working.</summary>
    public static CheckResult? Trouble(ICheck check, CheckContext context, AudioSourceStatus status, bool sound)
    {
        CheckResult Bad(CheckOutcome outcome, string text, string? why, string todo) => context.Result(check, outcome, new LocalizedText("verify.microphone." + text),
            causes: why is null ? [] : [new("verify.why." + why)], advice: [new("verify.do." + todo)], facts: new Dictionary<string, string> { ["microphone_state"] = $"{status.State} {status.Issue}" });
        if (sound && status.State == AudioSourceState.Running) return null;
        return status.Issue switch
        {
            AudioIssue.PermissionDenied => Bad(CheckOutcome.PermissionDenied, "denied", null, "allowMicrophone"),
            AudioIssue.DeviceNotFound or AudioIssue.DeviceUnplugged or AudioIssue.ConnectionLost => Bad(CheckOutcome.NotConnected, "gone", "unplugged", "connectMicrophone"),
            AudioIssue.DeviceInUseExclusively => Bad(CheckOutcome.Failed, "busy", "exclusive", "closeSoundPrograms"),
            AudioIssue.FormatNotSupported => Bad(CheckOutcome.NotSupported, "format", null, "otherMicrophone"),
            _ => Bad(CheckOutcome.Failed, "silent", "soundService", "reconnectMicrophone"),
        };
    }
}

/// <summary>
/// One opened microphone with everything listening to it. Always closed again: by the check, or by the runner when the check does not get to it.
/// </summary>
internal sealed class OpenMicrophone : IAsyncDisposable
{
    private readonly CheckContext _context;
    private bool _disposed;

    private OpenMicrophone(CheckContext context)
    {
        _context = context;
        Collector = new SoundCollector(context.Host.Clock);
    }

    public AudioMonitor Monitor { get; } = new();
    public SoundCollector Collector { get; private set; }
    /// <summary>Clock time at which opening began.</summary>
    public double Opened { get; private set; }
    public AudioDeviceInfo? Device => Monitor.Source?.Device;
    /// <summary>Latest status while the microphone was working; a stopped source forgets its counters.</summary>
    public AudioSourceStatus Status => Monitor.Status;
    public double LevelDb => Monitor.Meter.Latest.FastRmsDb;
    public bool HasSound => Collector.Read(c => c.Timeline.Blocks > 0);

    public static async Task<OpenMicrophone> OpenAsync(CheckContext context, string? deviceId, AudioCaptureOptions options, CancellationToken cancellationToken)
    {
        var microphone = new OpenMicrophone(context);
        context.Set(RunKeys.Monitor, microphone.Monitor);
        await microphone.StartAsync(deviceId, options, cancellationToken).ConfigureAwait(false);
        return microphone;
    }

    /// <summary>Changes to another device, the way the app does: the running one is closed first.</summary>
    public async Task SwitchAsync(string? deviceId, AudioCaptureOptions options, CancellationToken cancellationToken)
    {
        Monitor.RemoveConsumer(Collector);
        Collector = new SoundCollector(_context.Host.Clock);
        await StartAsync(deviceId, options, cancellationToken).ConfigureAwait(false);
    }

    private async Task StartAsync(string? deviceId, AudioCaptureOptions options, CancellationToken cancellationToken)
    {
        Monitor.AddConsumer(Collector);
        Opened = _context.Host.Clock.Now;
        try
        {
            await Monitor.StartAsync(() => _context.Host.AudioDevices.Open(deviceId, options), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Waits for the first sound. False when the device refuses, or when nothing arrives in time.</summary>
    public async Task<bool> WaitForSoundAsync(double seconds, CancellationToken cancellationToken)
    {
        await Waiting.UntilAsync(_context.Host.Clock, seconds, () => HasSound || Status.State is AudioSourceState.Faulted or AudioSourceState.Stopped, cancellationToken).ConfigureAwait(false);
        return HasSound;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await Monitor.DisposeAsync().ConfigureAwait(false);
        _context.Report(double.NaN); // the level disappears from the display: nobody listens any more
    }
}
