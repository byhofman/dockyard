using System.Text.Json;
using Avalonia;
using Avalonia.Styling;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

public sealed class ThemeToggleTests
{
    static Application App => Application.Current!;

    static void Restore(DashboardTheme theme)
    {
        theme.Choose(ThemeChoice.MatchSystem);
        App.RequestedThemeVariant = ThemeVariant.Default;
    }

    [Fact]
    public Task Until_the_first_click_the_dashboard_follows_the_OS_and_a_click_flips_day_and_night() => HeadlessUi.Run(() =>
    {
        var settings = DashboardSettings.InMemory();
        var theme = new DashboardTheme(settings, App);
        try
        {
            Assert.Equal(ThemeChoice.MatchSystem, theme.Choice);
            theme.Apply();
            Assert.Equal(ThemeVariant.Default, App.RequestedThemeVariant);
            var startsNight = App.ActualThemeVariant == ThemeVariant.Dark;
            Assert.Equal(startsNight, theme.IsNight);

            theme.Toggle();
            Assert.Equal(startsNight ? ThemeChoice.Day : ThemeChoice.Night, settings.Theme);
            Assert.Equal(startsNight ? ThemeVariant.Light : ThemeVariant.Dark, App.ActualThemeVariant);
            Assert.Equal(!startsNight, theme.IsNight);
            Assert.Equal(startsNight ? "Switch to night" : "Switch to day", theme.ToggleName);

            theme.Toggle();
            Assert.Equal(startsNight, theme.IsNight);
        }
        finally { Restore(theme); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_choice_is_kept_in_dashboard_json_and_applied_at_the_next_start() => HeadlessUi.Run(() =>
    {
        var settings = DashboardSettings.InMemory();
        var theme = new DashboardTheme(settings, App);
        try
        {
            theme.Choose(ThemeChoice.Night);
            var read = JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, DashboardJson.Default.DashboardSettings), DashboardJson.Default.DashboardSettings)!;
            Assert.Equal(ThemeChoice.Night, read.Theme);
            App.RequestedThemeVariant = ThemeVariant.Default;
            new DashboardTheme(read, App).Apply();
            Assert.Equal(ThemeVariant.Dark, App.RequestedThemeVariant);

            Assert.Equal(ThemeChoice.MatchSystem, JsonSerializer.Deserialize("{}", DashboardJson.Default.DashboardSettings)!.Theme);
        }
        finally { Restore(theme); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Settings_pick_match_the_OS_again_and_follow_the_toggle() => HeadlessUi.Run(() =>
    {
        var shell = new ShellViewModel(new RecordingSetup(), new ToolCheck(_ => Task.FromResult(true)));
        try
        {
            var tab = shell.SettingsPage.Tabs.Single(t => t.Title == SettingsViewModel.AppearanceGroup);
            var item = Assert.Single(Assert.IsType<SettingGroup>(tab.Content).Items);

            shell.Theme.Toggle();
            Assert.Equal(shell.Theme.Choice.ToString(), item.Value);

            item.Value = nameof(ThemeChoice.MatchSystem);
            Assert.Equal(ThemeChoice.MatchSystem, DashboardSettings.Current.Theme);
            Assert.Equal(ThemeVariant.Default, App.RequestedThemeVariant);
        }
        finally { Restore(shell.Theme); }
        return Task.CompletedTask;
    });
}
