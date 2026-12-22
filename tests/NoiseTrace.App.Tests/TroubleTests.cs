using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using NoiseTrace.App.Services;
using NoiseTrace.Audio;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.App.Tests;

/// <summary>What happens to the user when something goes wrong underneath.</summary>
public class TroubleTests
{
    internal static void Feed(ManualAudioSource source, int blocks, ref double time)
    {
        var block = new float[4800];
        for (var i = 0; i < block.Length; i++) block[i] = 0.1f * MathF.Sin(i * 0.13f);
        for (var i = 0; i < blocks; i++, time += 0.1) Assert.True(source.Write(block, time));
    }

    /// <summary>One recording is the sound of one source: choosing another one finishes it instead of mixing the two.</summary>
    [AvaloniaFact]
    public void Another_source_finishes_the_recording_of_the_first()
    {
        using var test = new TestHost();
        test.Devices.List.Add(new AudioDeviceInfo { Id = "mic2", Name = "Second microphone" });
        test.Devices.RaiseChanged();
        TestHost.Wait(() => test.Monitor.DeviceChoices.Count > 2);
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        test.Monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => test.Monitor.IsRunning);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
        var time = NoiseTrace.Core.MonotonicClock.Shared.Now;
        var first = test.Devices.Last!;
        Feed(first, 20, ref time);

        test.Monitor.SelectedDevice = test.Monitor.DeviceChoices.First(c => Equals(c.Value, "mic2"));
        TestHost.Wait(() => !ReferenceEquals(test.Devices.Last, first) && test.Monitor.IsRunning);
        Feed(test.Devices.Last!, 50, ref time);
        TestHost.Wait(() => !recording.IsRecording && store.List() is [{ State: SessionState.Complete }]);
        Assert.InRange(store.List()[0].DurationSeconds, 1.5, 2.1);
        Assert.True(test.Monitor.IsListening);
    }

    /// <summary>The window is closed while recording, and something else needs all the time there is for closing.</summary>
    [AvaloniaFact]
    public void Closing_the_window_finishes_the_recording_first()
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-closing-").FullName;
        var data = new NoiseTrace.Core.Settings.AppPaths(folder, false);
        var devices = new FakeDevices();
        var probe = new FakeProbe { Farewell = TimeSpan.FromSeconds(20) };
        var host = new AppHost(data, s =>
        {
            s.AddSingleton<NoiseTrace.Core.Hardware.IHardwareMonitor>(new FakeHardware());
            s.AddSingleton<IAudioDeviceService>(devices);
            s.AddSingleton<NoiseTrace.Probe.IProbeServer>(_ => probe);
        });
        var window = host.CreateMainWindow();
        window.Show();
        var monitor = host.Services.GetRequiredService<MonitorService>();
        var recording = host.Services.GetRequiredService<RecordingService>();
        TestHost.Wait(() => monitor.IsHardwareReady);
        monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => monitor.IsRunning);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
        var time = NoiseTrace.Core.MonotonicClock.Shared.Now;
        Feed(devices.Last!, 20, ref time);
        window.Close();
        host.Dispose();

        using var store = new NoiseTrace.Storage.SessionStore(data.DefaultSessionDirectory);
        Assert.Equal(SessionState.Complete, Assert.Single(store.List()).State);
        store.Dispose();
        try { Directory.Delete(folder, true); } catch (IOException) { /* the host is still closing in the background */ }
    }

    /// <summary>On a slow PC the search for sensors takes many seconds. A recording started meanwhile would have no reading at all.</summary>
    [AvaloniaFact]
    public void Recording_waits_until_the_sensors_are_known()
    {
        var discovery = new TaskCompletionSource();
        using var test = new TestHost(hardware: new FakeHardware { Discovery = discovery.Task });
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        test.Monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => test.Monitor.IsRunning);
        recording.ToggleCommand.Execute(null);
        var until = Environment.TickCount64 + 500;
        TestHost.Wait(() => Environment.TickCount64 > until);
        Assert.False(recording.IsRecording);
        discovery.SetResult();
        TestHost.Wait(() => recording.IsRecording);
        Assert.Equal(2, store.List()[0].SensorCount);
    }

    /// <summary>The closing entry cannot be written, as on a full disk: the user is told and can record again.</summary>
    [AvaloniaFact]
    public void A_recording_that_cannot_be_closed_does_not_block_the_next_one()
    {
        using var test = new TestHost();
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        test.Monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => test.Monitor.IsRunning);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
        var time = NoiseTrace.Core.MonotonicClock.Shared.Now;
        Feed(test.Devices.Last!, 20, ref time);
        var folder = Path.Combine(test.Folder, "Sessions", store.List()[0].Id.ToString("D"));
        using (File.Open(Path.Combine(folder, "manifest.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            recording.ToggleCommand.Execute(null);
            TestHost.Wait(() => test.Host.Shell.Dialog is not null, 10000);
        }
        TestHost.Wait(() => !recording.IsRecording);
        test.Host.Shell.Dialog!.ConfirmCommand.Execute(null);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording && store.List().Count == 2);
    }
}
