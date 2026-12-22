using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using NoiseTrace.App;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Engine;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

// Usage: DesktopBench <data folder> <control port>
// The desktop application as it is, with its real probe server on the network address of this PC, but without a window on the
// screen. No microphone is opened. One command per line on the control port (127.0.0.1), one line back.
AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
using var host = new AppHost(new AppPaths(Path.GetFullPath(args[0]), isPortable: false));
Loc.Current.SetLanguage("en");
var window = host.CreateMainWindow();
window.Show();
T Get<T>() where T : notnull => host.Services.GetRequiredService<T>();
var (monitor, probe, map, recording, store) = (Get<MonitorService>(), Get<ProbeViewModel>(), Get<MapViewModel>(), Get<RecordingService>(), Get<ISessionStore>());

var work = new ConcurrentQueue<(string Command, TaskCompletionSource<string> Answer)>();
var control = new TcpListener(IPAddress.Loopback, int.Parse(args[1]));
control.Start();
_ = Task.Run(async () =>
{
    while (true)
    {
        var client = await control.AcceptTcpClientAsync();
        _ = Task.Run(async () =>
        {
            using (client)
            {
                using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
                await using var writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                while (await reader.ReadLineAsync() is { } line)
                {
                    var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    work.Enqueue((line.Trim(), answer));
                    await writer.WriteLineAsync(await answer.Task);
                }
            }
        });
    }
});
Settle(10000, () => monitor.IsHardwareReady);
host.Shell.Navigate(PageId.Devices, 1);
probe.SwitchOnCommand.Execute(null);
Settle(20000, () => probe.Pairing is not null);
Console.WriteLine($"ready, {probe.Status.Origin}, control {args[1]}");

var running = true;
while (running)
{
    Settle(20);
    if (!work.TryDequeue(out var item)) continue;
    try { item.Answer.SetResult(Run(item.Command)); }
    catch (Exception e) { item.Answer.SetResult("error " + e.Message.ReplaceLineEndings(" ")); }
}
window.Close();
return 0;

string Run(string command)
{
    var parts = command.Split(' ', 2);
    switch (parts[0])
    {
        case "link": return probe.Pairing?.Url ?? "none";
        case "status":
            return JsonSerializer.Serialize(new
            {
                state = probe.Status.State.ToString(), code = probe.Status.ConfirmCode, device = probe.Status.Client?.DeviceName, seconds = probe.Status.SecondsReceived, gaps = probe.Status.Gaps,
                phones = probe.Phones.Count, listening = monitor.IsRunning, level = Finite(monitor.Level.SlowRmsDb), testSignal = probe.IsTestSignal,
                measured = map.Positions.Where(p => p.IsMeasured).Select(p => p.Position.Id), files = store.List().Count(m => m.Kind == SessionKind.ImportedAudio && m.Headline is not null),
            });
        case "confirm":
            Settle(5000, () => probe.IsConfirming);
            probe.ConfirmPairingCommand.Execute(null);
            return "ok";
        case "listen":
            probe.ListenCommand.Execute(null);
            Settle(10000, () => monitor.IsRunning);
            return monitor.IsRunning ? "ok" : monitor.IssueTitle;
        case "record": // as the button in the top bar does it, for some seconds
            recording.Start(new RecordingRequest { Name = "From the phone" });
            Settle(1000 * int.Parse(parts[1]));
            var stop = recording.StopAsync();
            Settle(10000, () => stop.IsCompleted);
            return JsonSerializer.Serialize(new { seconds = stop.Result?.DurationSeconds, origin = stop.Result?.Origin.ToString(), kind = stop.Result?.Audio.Kind.ToString(), level = stop.Result?.AverageLevelDb });
        case "map":
            host.Shell.Navigate(PageId.Map);
            return "ok";
        case "file":
            var m = store.List().FirstOrDefault(m => m.Kind == SessionKind.ImportedAudio);
            var received = ProbeViewModel.ReceivedFolder(Get<AppPaths>());
            return JsonSerializer.Serialize(new { name = m?.Name, notes = m?.Notes, origin = m?.Origin.ToString(), seconds = m?.DurationSeconds, sound = m?.HasAudio, left = Directory.Exists(received) ? Directory.GetFiles(received).Length : 0 });
        case "picture":
            Settle(400);
            window.CaptureRenderedFrame()?.Save(parts[1], new PngBitmapEncoderOptions());
            return "ok";
        case "page":
            host.Shell.Navigate(Enum.Parse<PageId>(parts[1]), 1);
            return "ok";
        case "quit":
            running = false;
            return "ok";
        default: return "unknown command";
    }
}

static double? Finite(double x) => double.IsFinite(x) ? x : null;

static void Settle(int milliseconds, Func<bool>? until = null)
{
    var end = Environment.TickCount64 + milliseconds;
    while (Environment.TickCount64 < end && until?.Invoke() != true)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(10);
    }
}