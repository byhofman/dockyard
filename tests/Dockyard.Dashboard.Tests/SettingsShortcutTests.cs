using Avalonia.Controls;
using Avalonia.Headless;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Settings")]
[Trait("Component", "Shell")]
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
}
