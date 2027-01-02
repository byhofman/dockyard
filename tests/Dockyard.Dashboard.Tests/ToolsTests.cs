using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Setup;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "Tools")]
public sealed class ToolsTests
{
    static bool HasButton(Control row, string text) =>
        row.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == text && b.IsEffectivelyVisible && b.Opacity > 0);

    static (MainWindow Window, ShellViewModel Shell, ToolsViewModel Tools) Open(RecordingSetup setup)
    {
        var shell = TestShell.New(setup);
        shell.ShowSection(SectionId.Tools);
        var window = new MainWindow { DataContext = shell, Width = 1240, Height = 760 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, shell, shell.ToolsPage);
    }

    static (ShellViewModel Shell, ToolsViewModel Tools) Page(RecordingSetup setup)
    {
        var shell = TestShell.New(setup);
        shell.ShowSection(SectionId.Tools);
        Dispatcher.UIThread.RunJobs();
        return (shell, shell.ToolsPage);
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
    public Task Add_runs_through_the_facade_shows_its_step_and_says_how_it_ended_while_its_lines_go_to_the_activity_log() => HeadlessUi.Run(() =>
    {
        var setup = new RecordingSetup
        {
            Lines = [new("Adding Helm", Step: 1, Steps: 2), new("brew install helm", SetupProgressKind.Command), new("Setting up kubectl in your .zshrc", Step: 2, Steps: 2)],
        };
        var (shell, tools) = Page(setup);
        var helm = tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Helm");
        tools.AddCommand.Execute(helm);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["add Helm"], setup.Calls);
        Assert.Equal("Adding…", helm.BusyText);
        Assert.True(tools.ShowsProgress);
        Assert.Equal("Setting up kubectl in your .zshrc", tools.Run!.Heading);
        Assert.Contains(shell.Notices.Activity.Lines, l => l.Text == "brew install helm" && l.Kind == ActivityKind.Command);

        setup.Release();
        Dispatcher.UIThread.RunJobs();
        Assert.False(tools.IsBusy);
        Assert.Equal([("Added Helm", false)], shell.Notices.Toasts.Select(t => (t.Message, t.IsError)));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Update_all_takes_Dockyard_itself_along()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToolsTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup
            {
                Rows = Fictive.MacRows(installed: true)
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
    public Task Deleting_images_is_scoped_to_the_engines_that_go_and_gone_when_every_engine_stays() => HeadlessUi.Run(() =>
    {
        var setup = new RecordingSetup
        {
            KeepableOnUninstall = ["Engine", "LinuxEngine"],
            Rows = [.. Fictive.MacRows(installed: true),
                new ComponentRow("Engine", "Docker Engine (Windows)", "Docker", "29.0.2", "29.0.2", SettingDefinitions.DockyardSource, "it runs Windows containers.", null, null, CanAdd: false, CanRemove: false, CanUpdate: false) { HoldsContainers = true }],
        };
        var (shell, tools) = Page(setup);
        tools.UninstallCommand.Execute(null);
        var dialog = shell.Notices.Dialog!;
        Assert.Equal("Also delete my images and containers", dialog.OptionText);

        dialog.Option = true;
        dialog.Field("Keep Docker Engine (Windows)").IsChecked = true;
        Assert.Equal("Also delete the images and containers of Docker Engine (Linux VM)", dialog.OptionText);
        dialog.Field("Keep Docker Engine (Linux VM)").IsChecked = true;
        Assert.False(dialog.HasOption);
        Assert.False(dialog.Option);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Uninstall_offers_to_keep_what_Dockyard_installed_and_can_stay_and_keeps_what_is_ticked() => HeadlessUi.Run(() =>
    {
        // The Mac rows: the Linux engine is Dockyard's own, the docker command and kind are Homebrew's and stay anyway.
        var setup = new RecordingSetup { KeepableOnUninstall = ["LinuxEngine", "DockerCli", "Kind"] };
        var (shell, tools) = Page(setup);
        tools.UninstallCommand.Execute(null);
        var dialog = shell.Notices.Dialog!;
        Assert.Equal(["Keep Docker Engine (Linux VM)"], dialog.Fields.Select(f => f.Label));

        dialog.Field("Keep Docker Engine (Linux VM)").IsChecked = true;
        dialog.ConfirmCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["uninstall keep=LinuxEngine"], setup.Calls);
        setup.Release();
        Dispatcher.UIThread.RunJobs();
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_row_reloaded_during_a_run_is_busy_until_the_run_ends_and_a_failed_run_still_reloads() => HeadlessUi.Run(() =>
    {
        var setup = new RecordingSetup();
        var (shell, tools) = Page(setup);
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
        Assert.Equal([("kubectl could not be downloaded", true)], shell.Notices.Toasts.Select(t => (t.Message, t.IsError)));
        Assert.True(setup.ComponentLoads > loads, "a failed run did not read the components again");
        return Task.CompletedTask;
    });

    [Fact]
    public Task An_update_that_ends_while_an_earlier_check_runs_shows_the_version_it_installed() => HeadlessUi.Run(() =>
    {
        static IReadOnlyList<ComponentRow> Rows(string kubectl, bool canUpdate) => Fictive.MacRows(installed: true)
            .Select(r => r.Id == "Kubectl" ? r with { Installed = kubectl, Newest = "1.34.0", CanUpdate = canUpdate } : r).ToList();
        var setup = new RecordingSetup { Rows = Rows("1.33.0", canUpdate: true), LoadHold = new() };
        var (_, tools) = Page(setup);
        ComponentItem Kubectl() => tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Kubectl");

        tools.UpdateCommand.Execute(Kubectl());
        Dispatcher.UIThread.RunJobs();
        setup.Rows = Rows("1.34.0", canUpdate: false);
        setup.Release();
        Dispatcher.UIThread.RunJobs();
        setup.LoadHold.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("1.34.0", Kubectl().Row.Installed);
        Assert.False(Kubectl().Row.CanUpdate);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_source_picker_shows_what_is_set_after_a_move_that_did_not_happen() => HeadlessUi.Run(() =>
    {
        var setup = new RecordingSetup();
        var (_, tools) = Page(setup);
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
        return Task.CompletedTask;
    });

    [Fact]
    public Task Version_sets_the_chosen_one_and_says_why_where_there_is_none_to_choose() => HeadlessUi.Run(async () =>
    {
        var setup = new RecordingSetup { Rows = Fictive.WindowsRows() };
        var (shell, tools) = Page(setup);
        ComponentItem Item(string id) => tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == id);

        tools.HoldCommand.Execute(Item("Kubectl"));
        var dialog = shell.Notices.Dialog!;
        Assert.False(dialog.Field("Version").HasProblem);
        dialog.Field("Updates").Choice = ToolsViewModel.HoldAt;
        Assert.True(dialog.Field("Version").IsShown);
        dialog.Field("Version").Text = "v1.34.1";
        await dialog.Confirm();
        Assert.Equal(["target Kubectl 1.34.1"], setup.Calls);
        Assert.Contains("held at 1.34.1", shell.Notices.Toasts.Last().Message);

        tools.HoldCommand.Execute(Item("LinuxEngine"));
        dialog = shell.Notices.Dialog!;
        Assert.Contains("no checksums", dialog.Message);
        Assert.Empty(dialog.Fields);
        await dialog.Confirm();
        Assert.Single(setup.Calls);
    });

    [Fact]
    public Task A_version_that_breaks_a_rule_is_set_only_after_its_warning_was_read() => HeadlessUi.Run(async () =>
    {
        var setup = new RecordingSetup { Rows = Fictive.WindowsRows(), Warnings = ["kubectl 1.30.0 and cluster dev are too far apart."] };
        var (shell, tools) = Page(setup);
        tools.HoldCommand.Execute(tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Kubectl"));
        var dialog = shell.Notices.Dialog!;
        dialog.Field("Updates").Choice = ToolsViewModel.HoldAt;
        dialog.Field("Version").Text = "1.30.0";

        await dialog.Confirm();
        Assert.Empty(setup.Calls);
        Assert.Contains("too far apart", dialog.Error);
        Assert.Equal(("Do it anyway", true), (dialog.ConfirmText, dialog.IsDanger));

        dialog.Field("Version").Text = "1.31.0";
        Assert.Equal("Set", dialog.ConfirmText);
        await dialog.Confirm();
        Assert.Empty(setup.Calls);
        await dialog.Confirm();
        Assert.Equal(["target Kubectl 1.31.0"], setup.Calls);
    });

    [Fact]
    public Task Going_back_is_in_the_version_dialog_where_there_is_an_earlier_one() => HeadlessUi.Run(async () =>
    {
        var setup = new RecordingSetup
        {
            Rows = Fictive.WindowsRows().Select(r => r.Id == "Tray" ? r with { Previous = "0.13.0" } : r).ToList(),
            Earlier = new RollBackPlan([("Tray", "Dockyard tray", "0.14.0", "0.13.0"), ("Dashboard", "Dashboard", "0.14.0", "0.13.0")], []),
        };
        var (shell, tools) = Page(setup);
        tools.HoldCommand.Execute(tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Tray"));
        var dialog = shell.Notices.Dialog!;
        dialog.Field("Updates").Choice = "Go back to 0.13.0";
        await dialog.Confirm();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["rollback Tray 0.13.0,Dashboard 0.13.0"], setup.Calls);
        setup.Release();
    });

    static RecordingSetup WithKubectl(Func<ComponentRow, ComponentRow> change) =>
        new() { Rows = Fictive.MacRows(installed: true).Select(r => r.Id == "Kubectl" ? change(r with { CanUpdate = false }) : r with { CanUpdate = false }).ToList() };

    [Fact]
    public Task A_check_that_failed_is_said_and_not_counted_as_up_to_date() => HeadlessUi.Run(() =>
    {
        var (window, _, tools) = Open(WithKubectl(r => r with { Newest = null, CheckError = "No connection to github.com" }));
        Assert.EndsWith("installed, 1 could not be checked", tools.Summary);
        var texts = window.GetVisualDescendants().OfType<ComponentRowView>().Single(r => r.Title == "kubectl").GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("not checked", texts);
        Assert.Contains(texts, t => t?.Contains("No connection to github.com") == true);
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_release_that_waits_is_counted_and_can_be_taken_now() => HeadlessUi.Run(() =>
    {
        var setup = WithKubectl(r => r with { Installed = "1.33.0", Newest = "1.34.0", WaitsUntil = DateTime.UtcNow.AddDays(3) });
        var (window, _, tools) = Open(setup);
        Assert.EndsWith("installed, 1 update waiting", tools.Summary);
        Assert.False(tools.HasUpdates);
        Assert.True(HasButton(window.GetVisualDescendants().OfType<ComponentRowView>().Single(r => r.Title == "kubectl"), "Update now"));
        tools.UpdateCommand.Execute(tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Kubectl"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["update Kubectl"], setup.Calls);
        setup.Release();
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_move_to_the_chosen_version_is_not_called_an_update() => HeadlessUi.Run(() =>
    {
        var setup = WithKubectl(r => r with { Installed = "1.34.0", Newest = "1.33.0", Target = "1.33.0", CanUpdate = true });
        var (shell, tools) = Page(setup);
        Assert.EndsWith("installed, 1 to move to the version you chose", tools.Summary);
        tools.UpdateAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Moving kubectl to 1.33.0", tools.Run!.Heading);
        setup.Release();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Moved kubectl to 1.33.0", shell.Notices.Toasts.Last().Message);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Update_shows_at_once_that_it_checks_what_uses_the_files() => HeadlessUi.Run(() =>
    {
        var setup = WithKubectl(r => r with { Installed = "1.33.0", Newest = "1.34.0", CanUpdate = true });
        setup.LockHold = new();
        var (shell, tools) = Page(setup);
        ComponentItem Kubectl() => tools.Groups.SelectMany(g => g.Items).Single(i => i.Row.Id == "Kubectl");

        tools.UpdateCommand.Execute(Kubectl());
        Dispatcher.UIThread.RunJobs();
        Assert.True(tools.IsBusy);
        Assert.True(tools.ShowsProgress);
        Assert.Equal(ToolsViewModel.CheckingText, Kubectl().BusyText);
        Assert.Empty(setup.Calls);

        setup.LockHold.SetResult([new Dockyard.Core.LockingProcess(1, "kubectl", "kubectl get pods")]);
        Dispatcher.UIThread.RunJobs();
        Assert.False(tools.IsBusy);
        Assert.Null(Kubectl().BusyText);
        Assert.Equal("Stop running processes?", shell.Notices.Dialog!.Title);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("1.2.3", true)]
    [InlineData("0.17.0-beta.1", true)]
    [InlineData("latest", false)]
    [InlineData("1.2", false)]
    [InlineData(" v1.2.3 ", true)]
    [InlineData("version", false)]
    [InlineData("", true)]
    public void A_held_version_is_a_version_or_its_tag(string text, bool accepted) =>
        Assert.Equal(accepted, ToolsViewModel.HoldProblem(text) is null);
}
