using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using NoiseTrace.App.Localization;
using NoiseTrace.Core;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            AppHost host;
            try
            {
                host = new AppHost();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Write-protected or missing drive. Without its folder there is neither a window nor a log that could say so.
                Loc.Current.SetLanguage(Loc.SystemDefault());
                _ = MessageBoxW(0, Loc.T("error.dataFolder", AppPaths.Resolve().DataRoot, e.Message), AppInfo.Name, 0x10 /* MB_ICONERROR */);
                Environment.Exit(1);
                return;
            }
            var window = host.CreateMainWindow();
            desktop.MainWindow = window;
            // "--demo [situation]" starts in Demo Mode, for example from a shortcut.
            if (desktop.Args is { } args && Array.IndexOf(args, "--demo") is var at and >= 0)
                window.Opened += (_, _) => _ = host.EnterDemoAsync(at + 1 < args.Length ? args[at + 1] : null);
            // Files opened with NoiseTrace from Explorer or named on the command line.
            if (desktop.Args is { } named && Program.Files(named) is { Count: > 0 } files)
                window.Opened += (_, _) => _ = host.AnalyseFilesAsync(files);
            if (desktop.Args is { } options && Array.IndexOf(options, "--stats") is var stats and >= 0 && stats + 1 < options.Length)
                DeveloperMode.WriteStatistics(host, window, options[stats + 1]);
            desktop.Exit += (_, _) => host.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
}
