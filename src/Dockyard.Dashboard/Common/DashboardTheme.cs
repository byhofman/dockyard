using Avalonia;
using Avalonia.Styling;

namespace Dockyard.Dashboard.Common;

// Day or night for the dashboard, kept in dashboard.json. Until it is first chosen it follows the OS.
sealed class DashboardTheme : Observable
{
    public const string SettingKey = "theme";
    readonly DashboardSettings settings;
    readonly Application? app;

    public DashboardTheme(DashboardSettings settings, Application? app)
    {
        this.settings = settings;
        this.app = app;
        if (app is not null) app.ActualThemeVariantChanged += (_, _) => RaiseShown();
        ToggleCommand = new Command(() => { Toggle(); return Task.CompletedTask; });
    }

    public static string MatchSystemTitle =>
        OperatingSystem.IsWindows() ? "Match Windows" : OperatingSystem.IsMacOS() ? "Match macOS" : "Match the system";

    public ThemeChoice Choice => settings.Theme;
    public bool IsNight => Choice switch
    {
        ThemeChoice.Day => false,
        ThemeChoice.Night => true,
        _ => app?.ActualThemeVariant == ThemeVariant.Dark,
    };
    public string ToggleName => IsNight ? "Switch to day" : "Switch to night";
    public string ToggleTip => IsNight ? "Night: click for day" : "Day: click for night";
    public Command ToggleCommand { get; }

    public void Toggle() => Choose(IsNight ? ThemeChoice.Day : ThemeChoice.Night);

    public void Choose(ThemeChoice choice)
    {
        if (settings.Theme != choice)
        {
            settings.Theme = choice;
            settings.Save();
        }
        Apply();
        Raise(nameof(Choice));
        RaiseShown();
    }

    public void Apply()
    {
        if (app is not null) app.RequestedThemeVariant = Variant(Choice);
    }

    public static ThemeVariant Variant(ThemeChoice choice) => choice switch
    {
        ThemeChoice.Day => ThemeVariant.Light,
        ThemeChoice.Night => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    void RaiseShown() => Raise(nameof(IsNight), nameof(ToggleName), nameof(ToggleTip));
}
