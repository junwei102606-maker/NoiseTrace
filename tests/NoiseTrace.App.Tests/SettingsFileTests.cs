using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.App.Tests;

/// <summary>A settings file in a state no version of the app has written.</summary>
public class SettingsFileTests
{
    /// <summary>A virus scanner or a backup holds the settings for a moment while NoiseTrace starts. That is no reason to forget them.</summary>
    [AvaloniaFact]
    public void Settings_that_cannot_be_read_for_a_moment_are_not_lost()
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-settings-").FullName;
        var file = Path.Combine(folder, "settings.json");
        File.WriteAllText(file, """{ "TelemetryIntervalMs": 500, "SaveAudioByDefault": true }""");
        var held = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Run(async () => { await Task.Delay(300); held.Dispose(); });
        using var test = new TestHost(folder: folder);
        Assert.Equal(500, test.Host.Settings.Current.TelemetryIntervalMs);
        release.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Valid JSON with values that make no sense, as a broken disk or an editor may leave it.</summary>
    [AvaloniaTheory]
    [InlineData("""{ "FanBladeCounts": null, "TimelineSensorIds": null, "Colormap": null }""")]
    [InlineData("""{ "FftSize": 1000, "SampleRate": -5, "TelemetryIntervalMs": 0, "SpectrumSmoothingSeconds": -1, "PeakHoldSeconds": -3, "DisplayFloorDb": 50, "DisplayCeilingDb": -500 }""")]
    [InlineData("""{ "Theme": 99, "PerformanceMode": 77, "Window": 55, "FrequencyScale": 44, "Language": "xx", "Colormap": "none", "LastPage": "Nowhere", "WindowWidth": -10, "WindowHeight": 1e300 }""")]
    [InlineData("""{ "SessionDirectory": "Q:\\not\\there", "ProbePort": 99999, "MainsFrequencyHz": 0, "DefaultFanBladeCount": -1, "DetectionBandLowHz": 1e9, "DetectionBandHighHz": -4 }""")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("")]
    public void Settings_that_make_no_sense_do_not_stop_the_app(string json)
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-settings-").FullName;
        File.WriteAllText(Path.Combine(folder, "settings.json"), json);
        using var test = new TestHost(folder: folder);
        foreach (var page in Enum.GetValues<PageId>())
        {
            test.Host.Shell.Navigate(page);
            Dispatcher.UIThread.RunJobs();
        }
        var recording = test.Host.Services.GetRequiredService<RecordingService>();
        test.Monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => test.Monitor.IsRunning);
        var time = NoiseTrace.Core.MonotonicClock.Shared.Now;
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
        TroubleTests.Feed(test.Devices.Last!, 20, ref time);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => !recording.IsRecording);
        var store = test.Host.Services.GetRequiredService<ISessionStore>();
        var report = test.Host.Services.GetRequiredService<AnalysisService>().AnalyseAsync(store.List()[0].Id);
        TestHost.Wait(() => report.IsCompleted, 30000);
        Assert.Null(report.Exception);
        Assert.Null(test.Host.Shell.Dialog);
    }
}
