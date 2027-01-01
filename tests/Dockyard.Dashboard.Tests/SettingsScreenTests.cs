using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Ui")]
[Trait("Component", "Settings")]
public sealed class SettingsScreenTests
{
    [Fact]
    public async Task Every_definition_has_a_row_and_a_change_calls_SetSetting()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SettingsScreenTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup();
            var shell = TestShell.New(setup);
            shell.SettingsCommand.Execute(null);
            Assert.Equal("Settings", shell.CurrentSection.Title);
            var window = new MainWindow { DataContext = shell, Width = 1240, Height = 760 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            List<string> titles = [];
            foreach (var tab in shell.SettingsPage.Tabs.Where(t => t.Content is SettingGroup or DomainsPage))
            {
                shell.SettingsPage.SelectedTab = tab;
                Dispatcher.UIThread.RunJobs();
                titles.AddRange(window.GetVisualDescendants().OfType<SettingRow>().Select(r => r.Title!));
            }
            var shown = setup.SettingDefinitions.Where(d => d.Group != SettingDefinitions.ToolsGroup).Select(d => d.Title).ToList();
            Assert.Equal([.. shown, "Day or night"], titles);

            Assert.Equal(shell.SettingsPage.Tabs.Select(t => t.Title).Distinct(), shell.SettingsPage.Tabs.Select(t => t.Title));
            shell.SettingsPage.ShowTools();
            Dispatcher.UIThread.RunJobs();
            var inTools = window.GetVisualDescendants().OfType<SettingRow>().Select(r => r.Title).ToList();
            Assert.All(setup.SettingDefinitions.Where(d => d.Group == SettingDefinitions.ToolsGroup), d => Assert.Contains(d.Title, inTools));

            shell.SettingsPage.SelectedTab = shell.SettingsPage.Tabs[0];
            Dispatcher.UIThread.RunJobs();
            var rows = window.GetVisualDescendants().OfType<SettingRow>().ToList();
            var https = rows.Single(r => r.Title == setup.SettingDefinitions.Single(d => d.Key == SettingDefinitions.TrustedHttps).Title);
            https.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([$"set {SettingDefinitions.TrustedHttps} on"], setup.Calls);
            Assert.Equal("Waiting for your approval…", https.Status);

            setup.Release();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(https.Status);
            window.Close();
        }, TestContext.Current.CancellationToken);
    }
}
