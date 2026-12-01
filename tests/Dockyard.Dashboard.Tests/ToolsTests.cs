using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Setup;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

public sealed class ToolsTests
{
    static bool HasButton(Control row, string text) =>
        row.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == text && b.IsEffectivelyVisible && b.Opacity > 0);

    static (MainWindow Window, ShellViewModel Shell, ToolsViewModel Tools) Open(RecordingSetup setup)
    {
        var shell = new ShellViewModel(setup);
        shell.ShowSection(SectionId.Tools);
        var window = new MainWindow { DataContext = shell, Width = 1240, Height = 760 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, shell, shell.ToolsPage);
    }

    [Fact]
    public async Task Every_catalog_row_is_drawn_and_a_required_one_has_no_remove_button()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToolsTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup();
            var (window, _, _) = Open(setup);
            var rows = window.GetVisualDescendants().OfType<ComponentRowView>().ToList();
            Assert.Equal(setup.Components().Select(r => r.Title), rows.Select(r => r.Title));
            foreach (var row in rows)
            {
                var data = setup.Components().Single(r => r.Title == row.Title);
                if (data.RequiredBecause is not null) Assert.False(HasButton(row, "Remove"), $"{row.Title} is required but can be removed");
                Assert.False(HasButton(row, "Uninstall…"), $"{row.Title} has an Uninstall button of its own");
            }
            Assert.True(HasButton(rows.Single(r => r.Title == "Docker Compose"), "Remove"));
            Assert.True(HasButton(rows.Single(r => r.Title == "Helm"), "Add"));
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Uninstall…" && b.IsEffectivelyVisible && b.FindAncestorOfType<ComponentRowView>() is null);
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Add_runs_through_the_facade_and_shows_numbered_progress()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToolsTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup
            {
                Lines = [new("Adding Helm", Step: 1, Steps: 2), new("brew install helm", SetupProgressKind.Command), new("Setting up kubectl in your .zshrc", Step: 2, Steps: 2)],
            };
            var (window, _, tools) = Open(setup);
            var helm = tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Helm");
            tools.AddCommand.Execute(helm);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(["add Helm"], setup.Calls);
            Assert.Equal("Adding…", helm.BusyText);
            var panel = window.GetVisualDescendants().OfType<ProgressPanel>().Single(p => p.IsEffectivelyVisible);
            Assert.Equal((2, 2), (panel.Step, panel.Steps));
            Assert.Contains(panel.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Step 2 of 2");
            Assert.Contains(panel.GetVisualDescendants().OfType<SelectableTextBlock>(), t => t.Text == "brew install helm");

            setup.Release();
            Dispatcher.UIThread.RunJobs();
            Assert.False(tools.IsBusy);
            Assert.Null(tools.Run!.Error);
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Update_all_takes_Dockyard_itself_along()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToolsTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup
            {
                Rows = PrototypeScreens.MacRows(installed: true)
                    .Select(r => r.Id == "DockyardCli" ? r with { Newest = "0.15.0", CanUpdate = true } : r).ToList(),
            };
            var tools = new ToolsViewModel(setup);
            _ = tools.Load();
            Dispatcher.UIThread.RunJobs();

            tools.UpdateAllCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(["update DockyardCli,DockerCli,Kind"], setup.Calls);
            setup.Release();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Tools_says_it_is_checking_until_the_first_check_and_shows_no_rows_before_it()
    {
        var tools = new ToolsViewModel(new RecordingSetup());
        Assert.False(tools.HasLoaded);
        Assert.False(tools.IsEmpty);
        Assert.Equal("Checking what is installed…", tools.Summary);
        _ = tools.Load();
        Assert.True(tools.HasLoaded);
        Assert.StartsWith("9 of 10 installed", tools.Summary);
    }

    [Fact]
    public void The_run_panel_takes_a_share_of_a_short_page()
    {
        Assert.Equal(150, ToolsView.ProgressHeight(900));
        Assert.Equal(90, ToolsView.ProgressHeight(250));
    }

    [Fact]
    public async Task Deleting_images_is_scoped_to_the_engines_that_go_and_gone_when_every_engine_stays()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToolsTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup
            {
                KeepableOnUninstall = ["Engine", "LinuxEngine"],
                Rows = [.. PrototypeScreens.MacRows(installed: true),
                    new ComponentRow("Engine", "Docker Engine (Windows)", "Docker", "29.0.2", "29.0.2", SettingDefinitions.DockyardSource, "it runs Windows containers.", null, null, CanAdd: false, CanRemove: false, CanUpdate: false) { HoldsContainers = true }],
            };
            var (window, shell, tools) = Open(setup);
            tools.UninstallCommand.Execute(null);
            var dialog = shell.Notices.Dialog!;
            Assert.Equal("Also delete my images and containers", dialog.OptionText);

            dialog.Option = true;
            dialog.Field("Keep Docker Engine (Windows)").IsChecked = true;
            Assert.Equal("Also delete the images and containers of Docker Engine (Linux VM)", dialog.OptionText);
            dialog.Field("Keep Docker Engine (Linux VM)").IsChecked = true;
            Assert.False(dialog.HasOption);
            Assert.False(dialog.Option);
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Download_source_is_set_in_Tools_and_not_in_Settings()
    {
        var setup = new RecordingSetup();
        Assert.Equal(SettingDefinitions.Source, new ToolsViewModel(setup).SourceSetting.Definition.Key);
        Assert.DoesNotContain(new SettingsViewModel(setup).Items, i => i.Definition.Key == SettingDefinitions.Source);
    }

    [Fact]
    public async Task Uninstall_offers_to_keep_what_Dockyard_installed_and_can_stay_and_keeps_what_is_ticked()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToolsTests).Assembly);
        await session.Dispatch(() =>
        {
            // The Mac rows: the Linux engine is Dockyard's own, the docker command and kind are Homebrew's and stay anyway.
            var setup = new RecordingSetup { KeepableOnUninstall = ["LinuxEngine", "DockerCli", "Kind"] };
            var (window, shell, tools) = Open(setup);
            tools.UninstallCommand.Execute(null);
            var dialog = shell.Notices.Dialog!;
            Assert.Equal(["Keep Docker Engine (Linux VM)"], dialog.Fields.Select(f => f.Label));

            dialog.Field("Keep Docker Engine (Linux VM)").IsChecked = true;
            dialog.ConfirmCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["uninstall keep=LinuxEngine"], setup.Calls);
            setup.Release();
            Dispatcher.UIThread.RunJobs();
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_row_reloaded_during_a_run_is_busy_until_the_run_ends_and_a_failed_run_still_reloads()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToolsTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup();
            var (window, _, tools) = Open(setup);
            ComponentItem Kubectl() => tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Kubectl");
            tools.UpdateCommand.Execute(Kubectl());
            Dispatcher.UIThread.RunJobs();

            // Leaving Settings and coming back makes the rows anew while the update runs.
            tools.Load();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Updating…", Kubectl().BusyText);
            var loads = setup.ComponentLoads;

            setup.Fail("kubectl could not be downloaded");
            Dispatcher.UIThread.RunJobs();
            Assert.Null(Kubectl().BusyText);
            Assert.Equal("kubectl could not be downloaded", tools.Run!.Error);
            Assert.True(setup.ComponentLoads > loads, "a failed run did not read the components again");
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_source_picker_shows_what_is_set_after_a_move_that_did_not_happen()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToolsTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup();
            var (window, _, tools) = Open(setup);
            var before = tools.SourceSetting.Value;
            var other = tools.SourceSetting.Definition.Choices!.First(c => c != before);

            tools.UpdateCommand.Execute(tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Kubectl"));
            Dispatcher.UIThread.RunJobs();
            // While the update runs the move cannot start, so the picker goes back.
            tools.SourceSetting.Value = other;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, tools.SourceSetting.Value);
            setup.Release();
            Dispatcher.UIThread.RunJobs();

            // Set from the command line meanwhile.
            setup.Set(SettingDefinitions.Source, other);
            tools.Load();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(other, tools.SourceSetting.Value);
            window.Close();
        }, TestContext.Current.CancellationToken);
    }
}
