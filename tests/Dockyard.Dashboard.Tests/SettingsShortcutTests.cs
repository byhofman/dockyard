using Avalonia.Headless;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;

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
            shell.ShowSection("Images");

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
            shell.ShowSection("Images");

            shell.OpenRegistriesCommand.Execute(null);

            Assert.True(shell.IsSettingsOpen);
            Assert.IsType<RegistriesViewModel>(shell.SettingsPage.SelectedTab?.Content);
            shell.CloseSettingsCommand.Execute(null);
            Assert.Equal("Images", shell.CurrentSection.Title);
        }, TestContext.Current.CancellationToken);
    }
}
