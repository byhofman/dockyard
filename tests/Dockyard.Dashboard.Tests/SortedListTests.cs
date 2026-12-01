using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Dashboard.Tests;

// #339: Containers and Images sort by a column, Containers by type (kind, Compose, the rest) unless told otherwise; the
// choice is remembered per list, and picks, kept picks and search reveal work under any order.
public sealed class SortedListTests
{
    static Task Ui(Func<Task> test) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SortedListTests).Assembly).Dispatch(test, TestContext.Current.CancellationToken);

    static ContainerItem Item(string id, string name, string image, string state = "running", Dictionary<string, string>? labels = null)
    {
        var item = new ContainerItem(id);
        item.Update(Summary(id, name, image, state, labels));
        return item;
    }

    static ContainerSummary Summary(string id, string name, string image, string state = "running", Dictionary<string, string>? labels = null) =>
        new() { Id = id, Names = ["/" + name], Image = image, State = state, Labels = labels ?? [] };

    static Dictionary<string, string> Compose(string project) => new() { [ContainerItem.ProjectLabel] = project, [ContainerItem.ServiceLabel] = "svc" };
    static Dictionary<string, string> Kind(string cluster) => new() { [KindClusters.ClusterLabel] = cluster, [KindClusters.RoleLabel] = "control-plane" };

    // zeta is a kind cluster, beta and alpha Compose projects, the rest containers of their own.
    static List<ContainerItem> Mixed() =>
    [
        Item("1", "zulu", "nginx:1", "exited"),
        Item("2", "alpha-web-1", "web:2", "running", Compose("alpha")),
        Item("3", "beta-db-1", "postgres:17", "exited", Compose("beta")),
        Item("4", "Mike", "alpine:3"),
        Item("5", "zeta-control-plane", "kindest/node:v1.34.0", "running", Kind("zeta")),
        Item("6", "alpha-api-1", "api:2", "exited", Compose("alpha")),
    ];

    static List<string> Names(IEnumerable<object> rows) => rows.Select(r => r switch
    {
        ClusterRow k => "kind:" + k.Name,
        ProjectRow p => "compose:" + p.Name,
        ContainerItem c => c.Name,
        SystemRow => "system",
        _ => "?",
    }).ToList();

    [Fact]
    public void By_default_kind_clusters_come_first_then_compose_projects_then_the_rest_each_by_name()
    {
        Assert.Equal(["kind:zeta", "zeta-control-plane", "compose:alpha", "alpha-api-1", "alpha-web-1", "compose:beta", "beta-db-1", "Mike", "zulu"],
            Names(ContainerStore.BuildRows(Mixed(), "")));
        Assert.Equal(["Mike", "zulu", "compose:alpha", "alpha-api-1", "alpha-web-1", "compose:beta", "beta-db-1", "kind:zeta", "zeta-control-plane"],
            Names(ContainerStore.BuildRows(Mixed(), "", order: new ContainerOrder(ContainerColumn.Type, true))));
    }

    [Fact]
    public void A_column_orders_every_level_and_dockyards_own_row_stays_last()
    {
        var system = Item("9", "dockyard-dns", "dns", "running", new() { [ContainerLabels.Service] = "dns" });
        List<ContainerItem> all = [.. Mixed(), system];

        Assert.Equal(["zulu", "kind:zeta", "zeta-control-plane", "Mike", "compose:beta", "beta-db-1", "compose:alpha", "alpha-web-1", "alpha-api-1", "system", "dockyard-dns"],
            Names(ContainerStore.BuildRows(all, "", order: new ContainerOrder(ContainerColumn.Name, true))));
        Assert.Equal(["kind:zeta", "zeta-control-plane", "compose:alpha", "alpha-web-1", "alpha-api-1", "Mike", "compose:beta", "beta-db-1", "zulu", "system", "dockyard-dns"],
            Names(ContainerStore.BuildRows(all, "", order: new ContainerOrder(ContainerColumn.State, false))));
        Assert.Equal(["Mike", "compose:alpha", "alpha-api-1", "alpha-web-1", "kind:zeta", "zeta-control-plane", "zulu", "compose:beta", "beta-db-1", "system", "dockyard-dns"],
            Names(ContainerStore.BuildRows(all, "", order: new ContainerOrder(ContainerColumn.Image, false))));
    }

    [Fact]
    public void A_click_on_another_column_starts_its_way_a_second_click_reverses_and_the_choice_is_remembered_per_list()
    {
        var settings = DashboardSettings.InMemory();
        var sort = new ListSort<ImageColumn>("images", ImageColumn.Name, settings, c => c is ImageColumn.Size);
        var changes = 0;
        sort.Changed += () => changes++;
        Assert.Equal((ImageColumn.Name, false), (sort.Column, sort.Descending));

        sort.Toggle(ImageColumn.Size);
        Assert.Equal((ImageColumn.Size, true), (sort.Column, sort.Descending));
        sort.Toggle(ImageColumn.Size);
        Assert.Equal((ImageColumn.Size, false), (sort.Column, sort.Descending));
        ((IListSort)sort).Toggle(ImageColumn.Name);
        Assert.Equal((ImageColumn.Name, false), (sort.Column, sort.Descending));
        sort.Toggle(ImageColumn.Name);
        Assert.Equal(4, changes);

        var again = new ListSort<ImageColumn>("images", ImageColumn.Name, settings);
        Assert.Equal((ImageColumn.Name, true), (again.Column, again.Descending));
        var other = new ListSort<ContainerColumn>("containers", ContainerColumn.Type, settings);
        Assert.Equal((ContainerColumn.Type, false), (other.Column, other.Descending));

        settings.Sorts["images"] = new SavedSort { Column = "Colour", Descending = true };
        var unknown = new ListSort<ImageColumn>("images", ImageColumn.Name, settings);
        Assert.Equal((ImageColumn.Name, false), (unknown.Column, unknown.Descending));

        var json = System.Text.Json.JsonSerializer.Serialize(settings, DashboardJson.Default.DashboardSettings);
        var read = System.Text.Json.JsonSerializer.Deserialize(json, DashboardJson.Default.DashboardSettings)!;
        Assert.Equal("Colour", read.Sorts["images"].Column);
    }

    static (ShellViewModel Shell, ContainersViewModel Vm) Containers()
    {
        var shell = new ShellViewModel(new RecordingSetup(), new ToolCheck(_ => Task.FromResult(true)));
        var vm = shell.Containers;
        shell.Session.Containers.Reset(Mixed().Select(c => Summary(c.Id, c.Name, c.Image, c.State, c.Labels.ToDictionary())));
        return (shell, vm);
    }

    [Fact]
    public Task Picks_stay_picked_when_the_containers_are_sorted_and_a_search_reveals_a_row_in_any_order() => Ui(() =>
    {
        var (shell, vm) = Containers();
        try
        {
            var mike = vm.Store.Rows.OfType<ContainerItem>().Single(c => c.Name == "Mike");
            var beta = vm.Store.FindProject("beta")!;
            vm.SelectedItems.Add(mike);
            vm.SelectedItems.Add(beta);

            vm.Sort.Toggle(ContainerColumn.Name);
            vm.Sort.Toggle(ContainerColumn.Name);
            Assert.Equal(["zulu", "kind:zeta", "zeta-control-plane", "Mike", "compose:beta", "beta-db-1", "compose:alpha", "alpha-web-1", "alpha-api-1"], Names(vm.Store.Rows));
            Assert.Equal(["Mike", "compose:beta"], Names(vm.SelectedItems).Order(StringComparer.Ordinal));
            Assert.True(vm.HasMany);

            vm.ToggleProjectCommand.Execute(vm.Store.FindProject("alpha")!);
            Assert.DoesNotContain("alpha-api-1", Names(vm.Store.Rows));
            var result = vm.Find("alpha-api").Single();
            vm.Reveal(result.Row);
            Assert.Equal("alpha-api-1", Assert.IsType<ContainerItem>(vm.SelectedRow).Name);
            Assert.Contains("alpha-api-1", Names(vm.Store.Rows));
            Assert.IsType<ContainerDetailViewModel>(vm.Detail);

            vm.Sort.Toggle(ContainerColumn.State);
            Assert.Equal("alpha-api-1", Assert.IsType<ContainerItem>(vm.SelectedRow).Name);
            Assert.Equal(["kind:zeta", "zeta-control-plane", "compose:alpha", "alpha-web-1", "alpha-api-1", "Mike", "compose:beta", "beta-db-1", "zulu"], Names(vm.Store.Rows));
        }
        finally { vm.Sort.Toggle(ContainerColumn.Type); if (vm.Sort.Descending) vm.Sort.Toggle(ContainerColumn.Type); }
        return Task.CompletedTask;
    });

    static ImagesViewModel Images(ShellViewModel shell)
    {
        var session = new EngineSession();
        typeof(EngineSession).GetField("client", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(session, new DockerClient(DockerEndpoint.Parse("unix:///nonexistent.sock")));
        var vm = new ImagesViewModel(shell, session);
        var images = new List<ImageSummary>
        {
            new() { Id = "sha256:" + new string('a', 64), RepoTags = ["web:2"], Size = 50, Created = 300 },
            new() { Id = "sha256:" + new string('b', 64), RepoTags = ["alpine:3"], Size = 900, Created = 100 },
            new() { Id = "sha256:" + new string('c', 64), RepoTags = ["<none>:<none>"], Size = 400, Created = 200 },
            new() { Id = "sha256:" + new string('d', 64), RepoTags = ["postgres:17"], Size = 600, Created = 400 },
        };
        typeof(ImagesViewModel).GetField("images", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(vm, images);
        typeof(ImagesViewModel).GetMethod("Recompute", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, []);
        return vm;
    }

    [Fact]
    public Task Images_sort_by_a_column_keep_their_picks_and_untagged_ones_stay_last_by_name() => Ui(() =>
    {
        var shell = new ShellViewModel(new RecordingSetup(), new ToolCheck(_ => Task.FromResult(true)));
        var vm = Images(shell);
        var refs = () => vm.Rows.Select(r => r.Reference).ToList();
        try
        {
            Assert.Equal(["alpine:3", "postgres:17", "web:2", "<none>"], refs());
            vm.Sort.Toggle(ImageColumn.Name);
            Assert.Equal(["web:2", "postgres:17", "alpine:3", "<none>"], refs());

            vm.SelectedItems.Add(vm.Rows.Single(r => r.Reference == "web:2"));
            vm.SelectedItems.Add(vm.Rows.Single(r => r.Reference == "<none>"));
            vm.Sort.Toggle(ImageColumn.Size);
            Assert.Equal(["alpine:3", "postgres:17", "<none>", "web:2"], refs());
            Assert.Equal(["<none>", "web:2"], vm.Picked.Select(r => r.Reference).Order(StringComparer.Ordinal));
            vm.Sort.Toggle(ImageColumn.Created);
            Assert.Equal(["postgres:17", "web:2", "<none>", "alpine:3"], refs());
            vm.Sort.Toggle(ImageColumn.Created);
            Assert.Equal(["alpine:3", "<none>", "web:2", "postgres:17"], refs());
            Assert.Equal(2, vm.SelectionCount);

            vm.ApplySearch("p");
            vm.Reveal(vm.Find("postgres").Single().Row);
            Assert.Equal("postgres:17", vm.Selected?.Reference);
        }
        finally { vm.Sort.Toggle(ImageColumn.Name); if (vm.Sort.Descending) vm.Sort.Toggle(ImageColumn.Name); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_click_on_a_rendered_header_sorts_the_list_and_shows_which_way() => Ui(() =>
    {
        var shell = new ShellViewModel(new RecordingSetup(), new ToolCheck(_ => Task.FromResult(true)));
        var vm = Images(shell);
        var window = new Window { Width = 1100, Height = 640, Content = new ImagesView { DataContext = vm } };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var headers = window.GetVisualDescendants().OfType<SortHeader>().ToList();
            Assert.Equal(["Name", "Usage", "Created", "Size"], headers.Select(h => h.Text));
            Assert.True(headers[0].IsSorted);
            var size = headers.Single(h => h.Text == "Size");
            var at = size.TranslatePoint(new Point(size.Bounds.Width / 2, size.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal((ImageColumn.Size, true), (vm.Sort.Column, vm.Sort.Descending));
            Assert.True(size.IsSorted);
            Assert.False(headers[0].IsSorted);
            Assert.Equal("Size, sorted descending", Avalonia.Automation.AutomationProperties.GetName(size));
            Assert.Equal("alpine:3", vm.Rows[0].Reference);
        }
        finally
        {
            window.Close();
            vm.Sort.Toggle(ImageColumn.Name);
            if (vm.Sort.Descending) vm.Sort.Toggle(ImageColumn.Name);
        }
        return Task.CompletedTask;
    });
}
