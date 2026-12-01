using Avalonia.Controls;
using Avalonia.Headless;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

public sealed class SettingsShortcutTests
{
    static ShellViewModel Shell() => new(new RecordingSetup(), new ToolCheck(_ => Task.FromResult(true)));

    [Fact]
    public async Task The_gear_opens_settings_and_closes_them_again_back_where_it_was()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SettingsShortcutTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = Shell();
            shell.ShowSection(SectionId.Images);

            shell.SettingsCommand.Execute(null);
            Assert.True(shell.IsSettingsOpen);

            shell.SettingsCommand.Execute(null);
            Assert.False(shell.IsSettingsOpen);
            Assert.Equal("Images", shell.CurrentSection.Title);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Registries_in_Images_opens_settings_at_the_registries()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SettingsShortcutTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = Shell();
            shell.ShowSection(SectionId.Images);

            ((ImagesViewModel)shell.CurrentSection.Content).OpenRegistriesCommand.Execute(null);

            Assert.True(shell.IsSettingsOpen);
            Assert.IsType<RegistriesViewModel>(shell.SettingsPage.SelectedTab?.Content);
            shell.SettingsCommand.Execute(null);
            Assert.Equal("Images", shell.CurrentSection.Title);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Settings_keep_the_sidebar_shown_selected_at_its_foot_and_a_section_leaves_them()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SettingsShortcutTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = Shell();
            var window = new MainWindow { DataContext = shell, Width = 1240, Height = 760 };
            window.Show();
            shell.ShowSection(SectionId.Images);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var entry = window.FindControl<Avalonia.Controls.ListBox>("SettingsEntry")!;
            var sections = window.FindControl<Avalonia.Controls.ListBox>("SectionList")!;
            entry.SelectedItem = shell.Settings;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(shell.IsSettingsOpen);
            Assert.True(sections.IsEffectivelyVisible);
            Assert.Null(sections.SelectedItem);
            Assert.False(shell.ShowsSearch);
            Assert.Equal("Settings", Avalonia.Automation.AutomationProperties.GetName(window.FindControl<Avalonia.Controls.Button>("Gear")!));

            sections.SelectedItem = shell.Sections.Single(s => s.Title == "Volumes");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.False(shell.IsSettingsOpen);
            Assert.Equal("Volumes", shell.CurrentSection.Title);
            Assert.Null(entry.SelectedItem);
            Assert.True(shell.ShowsSearch);
            window.Close();
        }, TestContext.Current.CancellationToken);
    }
}
