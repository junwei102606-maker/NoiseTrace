using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using NAudio.Wave;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Probe;

namespace NoiseTrace.App.Tests;

/// <summary>What the desktop app does with the phone app: recordings, positions, the list of paired phones.</summary>
public class PhoneTests
{
    /// <summary>Six seconds of a 3 kHz tone in noise, silent from 2 to 3 s because the microphone was taken away.</summary>
    private static string Recording(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "phone-test.wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(48000, 24, 1));
        var random = new Random(5);
        for (var n = 0; n < 6 * 48000; n++)
        {
            var t = n / 48000.0;
            writer.WriteSample(t is >= 2 and < 3 ? 0 : (float)(0.01 * Math.Sin(2 * Math.PI * 3000 * t) + 0.002 * (random.NextDouble() - 0.5)));
        }
        return path;
    }

    [AvaloniaFact]
    public void A_recording_from_the_phone_is_analysed_and_its_sound_is_not_kept()
    {
        using var test = new TestHost();
        var probe = test.Probe;
        test.Host.Shell.Navigate(PageId.Diagnostics);
        var path = Recording(ProbeViewModel.ReceivedFolder(test.Host.Services.GetRequiredService<AppPaths>()));
        var started = new DateTimeOffset(2026, 12, 20, 21, 5, 0, TimeSpan.Zero);
        probe.Receive(new ProbeRecording
        {
            Path = path, Bytes = new FileInfo(path).Length, Name = "Behind the desk", DeviceName = "Test phone", StartedAt = started, LayoutId = "tower", PositionId = "gpu",
            CaptureSource = ProbeCaptureSource.Unprocessed, Gaps = [new ProbeRecordingGap(2, 1)],
        });
        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        TestHost.Wait(() => store.List().Any(m => m.Headline is not null) && test.Host.Shell.ToastActionText is not null, 30000);

        var session = store.Load(store.List().Single().Id);
        Assert.Equal(("Behind the desk", SessionKind.ImportedAudio, DataOrigin.Imported, started), (session.Manifest.Name, session.Manifest.Kind, session.Manifest.Origin, session.Manifest.CreatedUtc));
        Assert.Equal("Test phone", session.Manifest.Audio.DeviceName);
        Assert.NotEqual("", session.Manifest.Notes); // the position
        Assert.False(session.Manifest.HasAudio);
        Assert.False(File.Exists(path)); // nobody asked to keep the sound
        // The interruption is missing sound, not silence.
        var times = session.Features!.Time;
        Assert.InRange(times.Zip(times.Skip(1), (a, b) => b - a).Max(), 0.9, 1.6);
        Assert.DoesNotContain(session.Features.RmsDb, l => l < -100);
        Assert.Contains(session.Analysis!.DataQualityNotes, n => n.Key == "analysis.quality.gaps");
        // Whoever is in the middle of something stays there; the message leads to the result.
        Assert.Equal(PageId.Diagnostics, test.Host.Shell.Current);
        test.Host.Shell.RunToastActionCommand.Execute(null);
        Assert.Equal(PageId.History, test.Host.Shell.Current);
    }

    /// <summary>The app was killed while a recording arrived. The half nobody knows about must not stay on the disk.</summary>
    [AvaloniaFact]
    public void Half_received_recordings_are_removed_at_the_next_start()
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-phone-").FullName;
        var received = ProbeViewModel.ReceivedFolder(new AppPaths(folder, false));
        var whole = Recording(received);
        var part = Path.Combine(received, "phone-20261221-101500-abcdef.wav.part");
        File.WriteAllBytes(part, new byte[100000]);
        using var test = new TestHost(folder: folder);
        Assert.False(File.Exists(part));
        TestHost.Wait(() => !File.Exists(whole), 30000); // the complete one is analysed as before
    }

    [AvaloniaFact]
    public void An_artificial_signal_from_a_debug_app_is_marked_as_simulated()
    {
        using var test = new TestHost();
        var probe = test.Probe;
        var path = Recording(ProbeViewModel.ReceivedFolder(test.Host.Services.GetRequiredService<AppPaths>()));
        probe.Receive(new ProbeRecording { Path = path, Bytes = 1, Name = "Test", CaptureSource = ProbeCaptureSource.TestSignal });
        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        TestHost.Wait(() => store.List().Any(m => m.Headline is not null), 30000);
        Assert.Equal(DataOrigin.Simulated, store.List().Single().Origin);
    }

    [AvaloniaFact]
    public void The_map_is_shared_with_the_phone_which_can_start_and_cancel_a_measurement()
    {
        using var test = new TestHost();
        var probe = test.Probe;
        var demo = test.Host.Services.GetRequiredService<DemoViewModel>();
        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && test.Monitor.IsRunning, 15000);
        var map = test.Host.Services.GetRequiredService<MapViewModel>();
        test.Host.Shell.Navigate(PageId.Map);
        TestHost.Wait(() => probe.Map?.Measurement == ProbeMeasurementState.Ready);
        Assert.Equal("tower", probe.Map!.LayoutId);
        Assert.Equal(map.Positions.Select(p => p.Position.Id), probe.Map.Positions.Select(p => p.Id));

        probe.AskToMeasure(new ProbeMeasurementRequest(true, "gpu"));
        TestHost.Wait(() => map.IsMeasuring && probe.Map.Measurement is ProbeMeasurementState.Settling or ProbeMeasurementState.Measuring);
        Assert.Equal("gpu", probe.Map.MeasuredPositionId);
        probe.AskToMeasure(new ProbeMeasurementRequest(false, null));
        TestHost.Wait(() => !map.IsMeasuring);

        // Away from the page nothing can be started from the phone.
        test.Host.Shell.Navigate(PageId.Overview);
        TestHost.Wait(() => probe.Map.Measurement == ProbeMeasurementState.Unavailable);
        probe.AskToMeasure(new ProbeMeasurementRequest(true, "gpu"));
        TestHost.Wait(() => true);
        Assert.False(map.IsMeasuring);
        map.StartOverCommand.Execute(null);
    }

    [AvaloniaFact]
    public void Paired_phones_are_listed_and_can_be_forgotten()
    {
        using var test = new TestHost();
        var probe = test.Probe;
        var view = test.Host.Services.GetRequiredService<ProbeViewModel>();
        probe.Pair(new ProbeDevice { Id = "a", Name = "Pixel", LastSeen = DateTimeOffset.UtcNow });
        TestHost.Wait(() => view.HasPhones);
        Assert.Equal("Pixel", view.Phones.Single().Name);
        view.ForgetCommand.Execute(view.Phones.Single());
        TestHost.Wait(() => !view.HasPhones);
        Assert.Empty(probe.PairedDevices);
    }
}