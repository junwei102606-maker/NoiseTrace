using Avalonia.Threading;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Verification;

namespace NoiseTrace.App.Services;

/// <summary>
/// What the checks of the validation centre work with: the devices of this PC, or in Demo Mode those of the simulated one. A run keeps the
/// microphone from its start to its end, so nothing here changes under a running check.
/// </summary>
public sealed class AppVerificationHost(MonitorService monitor, RecordingService recording, DemoViewModel demo, IAudioDeviceService devices, ISessionStore sessions, AppPaths paths, ISpeakerOutput? speaker = null) : IVerificationHost
{
    private volatile bool _closing;

    public DataOrigin Origin => demo.IsOn ? DataOrigin.Simulated : DataOrigin.Real;
    public IAudioDeviceService AudioDevices => demo.Devices ?? devices;
    public IHardwareMonitor Hardware => monitor.Hardware;
    public ISessionStore Sessions => sessions;
    public ISpeakerOutput? Speaker => demo.Devices ?? speaker;
    public IClock Clock => MonotonicClock.Shared;

    /// <summary>Every run makes a folder of its own in here and removes it; what a crash has left behind is removed at the next start.</summary>
    public string TemporaryDirectory { get; } = TemporaryRoot(paths);
    /// <summary>The same place for whoever tidies up at the start.</summary>
    public static string TemporaryRoot(AppPaths paths) => Path.Combine(paths.CacheDirectory, "Verification");

    /// <summary>Whether the window is minimised, for the check that measures in the background. May be asked from any thread.</summary>
    public bool IsMinimized { get => _minimized; internal set => _minimized = value; }
    private volatile bool _minimized;

    public async Task<IAsyncDisposable?> BorrowAudioAsync(CancellationToken cancellationToken)
    {
        if (_closing) return null;
        // The centre holds the microphone for the whole run; a check that asks for it in between has it already.
        if (monitor.IsLent) return Nothing.Instance;
        var loan = await Dispatcher.UIThread.InvokeAsync(async () => recording.IsRecording ? null : await monitor.LendAsync());
        if (loan is null) return null;
        var borrowed = new Borrowed(this, loan);
        if (!cancellationToken.IsCancellationRequested) return borrowed;
        await borrowed.DisposeAsync();
        throw new OperationCanceledException(cancellationToken);
    }

    /// <summary>The window is closing: its thread waits for the services, so nothing may wait for it any more.</summary>
    internal void Close() => _closing = true;

    private sealed class Borrowed(AppVerificationHost host, IAsyncDisposable loan) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            if (!host._closing) await Dispatcher.UIThread.InvokeAsync(async () => await loan.DisposeAsync());
        }
    }

    private sealed class Nothing : IAsyncDisposable
    {
        public static Nothing Instance { get; } = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}