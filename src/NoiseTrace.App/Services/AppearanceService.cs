using Avalonia;
using Avalonia.Styling;
using NoiseTrace.App.Localization;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.App.Services;

/// <summary>Applies theme and language to the running app. Persisting them is up to the caller.</summary>
public sealed class AppearanceService
{
    public void SetTheme(ThemePreference theme)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = theme switch
            {
                ThemePreference.Light => ThemeVariant.Light,
                ThemePreference.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
    }

    public void SetLanguage(string code)
    {
        Loc.Current.SetLanguage(code);
        if (Application.Current is not { } app) return;
        // Chinese is hard to read below 12 px and must not be letter-spaced (docs/DESIGN.md section 3).
        app.Resources["NtFontSizeCaption"] = Loc.IsChinese ? 12.0 : 11.0;
        app.Resources["NtCaptionLetterSpacing"] = Loc.IsChinese ? 0.0 : 0.4;
    }
}
