using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Dashboard.Tests;

// #303: Containers picks, keeps picks and runs its work with the code every other list uses, and every compose action,
// from a project's row or from its detail, runs compose the one way ComposeProjects does.
[Trait("Kind", "Unit")]
[Trait("Kind", "Architecture")]
[Trait("Component", "Containers")]
[Trait("Component", "Images")]
public sealed class SharedListCodeTests
{
    static Task Ui(Func<Task> test) => HeadlessUi.Run(test);

    static void Set(object target, string member, object? value)
    {
        var type = target.GetType();
        if (type.GetField(member, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) is { } field) field.SetValue(target, value);
        else type.GetProperty(member)!.SetValue(target, value);
    }

    static ContainerSummary Box(string id, string name, string state, string? project = null) => new()
    {
        Id = id,
        Names = ["/" + name],
        Image = "alpine",
        State = state,
        Labels = project is null ? [] : new() { [ContainerItem.ProjectLabel] = project, [ContainerItem.ServiceLabel] = name },
    };

    sealed record Call(IReadOnlyList<string> Args);

    static async Task<(ShellViewModel Shell, ContainersViewModel Vm, List<Call> Calls)> Containers(int exit = 0, params string[] output)
    {
        var shell = TestShell.New();
        await shell.Tools.Refresh();
        Set(shell.Session, "client", new DockerClient(DockerEndpoint.Parse("unix:///nonexistent-dockyard-s14.sock")));
        Set(shell.Session, "ContextName", "linux");
        List<Call> calls = [];
        var vm = TestSections.Containers(shell, shell.Session, (args, onLine, _) =>
        {
            calls.Add(new Call(args));
            foreach (var line in output) onLine(line);
            return Task.FromResult(exit);
        });
        shell.Session.Containers.Reset([Box("1", "api", "running", "shop"), Box("2", "db", "running", "shop"), Box("3", "redis", "exited")]);
        return (shell, vm, calls);
    }

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void A_selection_picks_again_by_key_after_the_rows_are_made_again_and_all_means_every_pickable_row()
    {
        List<string> rows = ["a", "b", "locked"];
        var selection = new Selection<string>(() => rows, r => r.ToUpperInvariant(), r => r != "locked");
        var changes = 0;
        selection.Changed += _ => changes++;

        selection.Pick(["b"]);
        Assert.Equal("b", selection.Single);
        Assert.Equal(1, changes);

        selection.Keep();
        selection.Items.Clear();
        rows = [new string("a"), new string("b"), "c", "locked"];
        Assert.Equal(1, changes);
        Assert.Equal(["b"], selection.Restore());
        Assert.Same(rows[1], selection.Single);

        selection.All = true;
        Assert.Equal(["a", "b", "c"], selection.Picked);
        Assert.True(selection.All);
        Assert.Null(selection.Single);
        selection.Pick(["a"]);
        Assert.Null(selection.All);
        Assert.True(selection.PickKey("C"));
        Assert.Equal("c", selection.Single);
        Assert.False(selection.PickKey("gone"));
        Assert.False(selection.All);
    }

    [Fact]
    public Task Picks_in_containers_survive_a_change_of_the_rows_and_the_header_box_leaves_dockyards_own_rows_out() => Ui(async () =>
    {
        var (shell, vm, _) = await Containers();
        var redis = vm.Store.Rows.OfType<ContainerItem>().Single(c => c.Name == "redis");
        var shop = vm.Store.FindProject("shop")!;
        vm.SelectedItems.Add(redis);
        vm.SelectedItems.Add(shop);
        Assert.True(vm.HasMany);

        shell.Session.Containers.Upsert(Box("3", "redis", "running"));
        Assert.Equal(["c:3", "p:shop"], vm.SelectedItems.Select(r => r is ContainerItem c ? "c:" + c.Id : "p:" + ((ProjectRow)r).Name).Order());
        Assert.NotSame(shop, vm.Store.FindProject("shop"));

        shell.Session.Containers.Upsert(new ContainerSummary
        {
            Id = "9", Names = ["/dockyard-dns"], Image = "dns", State = "running",
            Labels = new() { [ContainerLabels.Service] = "dns" },
        });
        vm.AllSelected = true;
        Assert.True(vm.AllSelected);
        Assert.DoesNotContain(vm.SelectedItems, r => r is SystemRow or ContainerItem { IsSystem: true });
    });

    [Fact]
    public Task A_container_started_from_its_row_shows_in_the_busy_bar_and_its_failure_names_it() => Ui(async () =>
    {
        var (shell, vm, _) = await Containers();
        var redis = vm.Store.Rows.OfType<ContainerItem>().Single(c => c.Name == "redis");
        string? busy = null;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Busy) && vm.Busy is { } b) busy = b; };

        vm.ToggleCommand.Execute(redis);
        await Until(() => shell.Notices.Toasts.Count > 0);

        Assert.Equal("Starting redis…", busy);
        Assert.False(vm.IsBusy);
        Assert.StartsWith("redis: ", Assert.Single(shell.Notices.Toasts).Message);
        Assert.Contains(shell.Notices.Activity.Lines, l => l.IsStep && l.Text == "Starting redis");
    });

    [Fact]
    public Task Compose_from_a_projects_row_and_from_its_detail_runs_on_one_runner_and_shows_in_activity() => Ui(async () =>
    {
        var (shell, vm, calls) = await Containers(0, "Container shop-api-1  Stopped");
        var shop = vm.Store.FindProject("shop")!;

        vm.ProjectDownCommand.Execute(shop);
        var dialog = shell.Notices.Dialog!;
        dialog.Field("Also remove its volumes, with the data in them").IsChecked = true;
        await dialog.Confirm();
        Assert.Equal(["--context", "linux", "compose", "-p", "shop", "down", "--volumes"], calls[^1].Args);
        Assert.Contains(shell.Notices.Activity.Lines, l => l.IsCommand && l.Text == "docker --context linux compose -p shop down --volumes");
        Assert.Contains(shell.Notices.Activity.Lines, l => l.Text == "Container shop-api-1  Stopped");

        vm.SelectedRow = shop;
        var detail = Assert.IsType<ComposeDetailViewModel>(vm.Detail);
        await detail.Restart();
        Assert.Equal(["--context", "linux", "compose", "-p", "shop", "restart"], calls[^1].Args);
        Assert.Contains(shell.Notices.Activity.Lines, l => l.IsCommand && l.Text == "docker --context linux compose -p shop restart");
        Assert.Contains(shell.Notices.Activity.Lines, l => l.IsStep && l.Text == "Restarting shop…");
        Assert.Empty(shell.Notices.Toasts);
    });

    [Fact]
    public Task A_failed_compose_command_says_composes_last_line_in_the_detail_and_in_the_dialog_alike() => Ui(async () =>
    {
        var (shell, vm, _) = await Containers(1, "pulling", "no such image: shop/api", "");
        var shop = vm.Store.FindProject("shop")!;

        vm.SelectedRow = shop;
        await ((ComposeDetailViewModel)vm.Detail!).Restart();
        Assert.Equal("docker compose restart failed for shop: no such image: shop/api", Assert.Single(shell.Notices.Toasts).Message);

        vm.ProjectDownCommand.Execute(shop);
        var dialog = shell.Notices.Dialog!;
        await dialog.Confirm();
        Assert.Contains("docker compose down failed for shop: no such image: shop/api", dialog.Error);
    });

    static (ComposeProjects Compose, List<IReadOnlyList<string>> Calls, ComposeProject Project) WithFile(string file, Func<IReadOnlyList<string>, (int Exit, string Line)> answer)
    {
        List<IReadOnlyList<string>> calls = [];
        var compose = new ComposeProjects(Fictive.Session("linux", "unix:///nonexistent.sock"), new ActivityLog(), DashboardSettings.InMemory(), _ => { }, (args, onLine, _) =>
        {
            calls.Add(args);
            var (exit, line) = answer(args);
            onLine(line);
            return Task.FromResult(exit);
        });
        return (compose, calls, new ComposeProject("audit-real", null, [file], []));
    }

    [Fact]
    public async Task Down_finds_the_containers_by_name_when_the_file_does_not_load_here()
    {
        var file = Path.GetTempFileName();
        try
        {
            const string problem = "invalid spec: :/docker-entrypoint-initdb.d:ro: empty section between colons";
            var (compose, calls, project) = WithFile(file, args => args.Contains("-f") ? (1, problem) : (0, "Container audit-real-db-1  Removed"));
            await compose.Run(project, "Removing the containers of", ["down", "--volumes"]);
            Assert.Equal(["--context", "linux", "compose", "-p", "audit-real", "down", "--volumes"], calls[^1]);

            await Assert.ThrowsAsync<ComposeFailedException>(() => compose.Run(project, "Starting", ["up", "-d"]));
            Assert.Contains("-f", calls[^1]);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task A_down_that_fails_with_a_file_that_loads_is_not_tried_another_way()
    {
        var file = Path.GetTempFileName();
        try
        {
            var (compose, calls, project) = WithFile(file, args => args.Contains("config") ? (0, "") : (1, "network shop is in use"));
            var failed = await Assert.ThrowsAsync<ComposeFailedException>(() => compose.Run(project, "Removing the containers of", ["down"]));
            Assert.Contains("network shop is in use", failed.Message);
            Assert.All(calls, c => Assert.Contains("-f", c));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Only_ComposeProjects_runs_docker_compose()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        var sep = Path.DirectorySeparatorChar;
        var running = Directory.EnumerateFiles(Path.Combine(root, "src", "Dockyard.Dashboard"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}") && File.ReadAllText(f).Contains("ComposeCli.Args("))
            .Select(Path.GetFileName).Order();
        Assert.Equal(["ComposeProjects.cs"], running);
    }
}
