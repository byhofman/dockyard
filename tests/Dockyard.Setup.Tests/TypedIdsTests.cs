using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

#pragma warning disable CA1416 // The catalogs and engine tables are plain data on any system.
[Trait("Kind", "Unit")]
[Trait("Component", "ComponentIds")]
public sealed class TypedIdsTests : IDisposable
{
    readonly TempSettings settings = new();
    readonly ProgressLines progress = new();

    public void Dispose() => settings.Dispose();

    static readonly IReadOnlyList<ComponentInfo>[] Catalogs = [WindowsHost.Catalog, MacHost.Catalog, LinuxHost.Catalog];

    // settings.json, updates.json, the rows and the elevated step's arguments carry these names: they never change.
    [Theory]
    [InlineData(Component.DockyardCli, "DockyardCli")]
    [InlineData(Component.DockerCli, "DockerCli")]
    [InlineData(Component.Engine, "Engine")]
    [InlineData(Component.Compose, "Compose")]
    [InlineData(Component.Buildx, "Buildx")]
    [InlineData(Component.LinuxEngine, "LinuxEngine")]
    [InlineData(Component.Tray, "Tray")]
    [InlineData(Component.Dashboard, "Dashboard")]
    [InlineData(Component.Kind, "Kind")]
    [InlineData(Component.Kubectl, "Kubectl")]
    [InlineData(Component.Helm, "Helm")]
    [InlineData(Component.SystemDocker, "Engine")]
    public void A_component_keeps_the_name_it_is_stored_under(Component component, string name) =>
        Assert.Equal(name, ComponentIds.Name(component));

    [Fact]
    public void Every_name_in_a_catalog_reads_back_as_its_own_component()
    {
        foreach (var catalog in Catalogs)
        {
            Assert.Equal(catalog.Count, catalog.Select(c => c.Name).Distinct().Count());
            Assert.All(catalog, c => Assert.Equal(c.Id, ComponentIds.Find(catalog, c.Name)));
        }
    }

    [Fact]
    public void Engine_is_the_Windows_engine_on_Windows_and_the_system_s_Docker_on_Linux()
    {
        Assert.Equal(Component.Engine, ComponentIds.Find(WindowsHost.Catalog, "Engine"));
        Assert.Equal(Component.SystemDocker, ComponentIds.Find(LinuxHost.Catalog, "Engine"));
        Assert.Null(ComponentIds.Find(MacHost.Catalog, "Engine"));
        Assert.DoesNotContain(LinuxHost.Catalog, c => c.Id == Component.Engine);
        Assert.DoesNotContain(WindowsHost.Catalog, c => c.Id == Component.SystemDocker);
    }

    [Fact]
    public void Another_system_s_component_or_a_misspelt_one_is_not_found()
    {
        Assert.Null(ComponentIds.Find(LinuxHost.Catalog, "LinuxEngine"));
        Assert.Null(ComponentIds.Find(WindowsHost.Catalog, "SystemDocker"));
        Assert.Null(ComponentIds.Find(WindowsHost.Catalog, "engine"));
        Assert.Throws<ArgumentException>(() => ComponentIds.Parse(WindowsHost.Catalog, "Engin"));
        Assert.Equal(Component.LinuxEngine, ComponentIds.Parse(WindowsHost.Catalog, "LinuxEngine"));
    }

    [Theory]
    [InlineData(EngineId.Linux, "linux")]
    [InlineData(EngineId.Windows, "win")]
    public void An_engine_keeps_the_name_the_command_line_and_its_files_use(EngineId engine, string name)
    {
        Assert.Equal(name, EngineIds.Name(engine));
        Assert.Equal(engine, EngineIds.Parse(name));
        Assert.EndsWith(Path.DirectorySeparatorChar + name + ".daemon.json", EngineSettings.UserFile(engine, "settings"));
    }

    [Theory]
    [InlineData("Linux")]
    [InlineData("windows")]
    [InlineData("default")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_no_engine(string? name) => Assert.Null(EngineIds.Parse(name));

    [Fact]
    public void Each_host_s_engines_are_named_by_their_id()
    {
        Assert.Equal([EngineId.Linux, EngineId.Windows], EngineTables.Windows.Select(e => e.Engine));
        Assert.Equal(["linux", "win"], EngineTables.Windows.Select(e => e.Id));
        Assert.Equal([Component.LinuxEngine, Component.Engine], EngineTables.Windows.Select(e => e.Component));
        Assert.Equal(Component.LinuxEngine, Assert.Single(EngineTables.Mac).Component);
        Assert.Null(Assert.Single(EngineTables.Linux).Component);
    }

    [Fact]
    public void A_context_names_Dockyard_s_engine_only_as_this_system_s_setup_made_it()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(EngineId.Linux, EngineIds.ForContext("linux"));
            Assert.Equal(EngineId.Windows, EngineIds.ForContext("win"));
            Assert.Null(EngineIds.ForContext("default"));
            Assert.Null(EngineIds.ForContext("dockyard"));
        }
        else
        {
            Assert.Equal(EngineId.Linux, EngineIds.ForContext("default"));
            Assert.Null(EngineIds.ForContext("win"));
            Assert.Equal(OperatingSystem.IsMacOS() ? EngineId.Linux : null, EngineIds.ForContext("dockyard"));
        }
        Assert.Null(EngineIds.ForContext("desktop-linux"));
        Assert.Null(EngineIds.ForContext(""));
    }

    [Fact]
    public void Engine_settings_keys_carry_the_engine_s_name_and_a_wrong_one_is_refused()
    {
        var keys = SettingDefinitions.For(EngineTables.Windows).Select(d => d.Key).ToList();
        Assert.Contains(SettingDefinitions.EngineFilePrefix + "linux", keys);
        Assert.Contains(SettingDefinitions.EngineFilePrefix + "win", keys);
        var setup = Facade.For(new FakeHost { Installed = true }, settings);
        Assert.Throws<ArgumentException>(() => setup.GetSetting(SettingDefinitions.EngineFilePrefix + "Linux"));
    }

    [Fact]
    public async Task The_command_line_s_engine_names_reach_the_host_typed_and_a_wrong_one_is_refused()
    {
        List<EngineId> started = [];
        var setup = Facade.For(new FakeHost { Installed = true, StartedEngine = started.Add }, settings);

        await setup.StartEngine("linux");
        await setup.StartEngine(EngineId.Linux);
        Assert.Equal([EngineId.Linux, EngineId.Linux], started);
        Assert.Equal("linux", setup.ActiveEngine());
        await Assert.ThrowsAsync<ArgumentException>(() => setup.StartEngine("Linux"));
        await Assert.ThrowsAsync<ArgumentException>(() => setup.StartEngine(EngineId.Windows));
    }

    [Fact]
    public async Task The_system_s_Docker_on_Linux_is_stored_as_Engine_and_read_back_as_itself()
    {
        var host = new FakeHost
        {
            Installed = true,
            Newest = new Version(2, 0, 0),
            Components = [new(Component.DockyardCli, "Dockyard CLI"), new(Component.SystemDocker, "Docker Engine & CLI"), new(Component.Compose, "Docker Compose", Flag: "compose")],
        };
        settings.Settings.RemovedComponents = ["Compose", "LinuxEngine", "Toolbox"];
        settings.Settings.Save();
        var setup = Facade.For(host, settings);

        var rows = await setup.ComponentsAsync(CancellationToken.None);
        Assert.Equal(["DockyardCli", "Engine", "Compose"], rows.Select(r => r.Id));
        Assert.Contains("Engine", setup.KnownUpdates()!);
        Assert.False(setup.IsPresent(Component.Compose));
        Assert.True(setup.IsPresent(Component.SystemDocker));

        await setup.Update(["Engine"], progress);
        Assert.Contains("update Engine", host.Calls);
        Assert.DoesNotContain("Engine", setup.KnownUpdates()!);

        await setup.Add("compose", progress);
        Assert.Equal(["LinuxEngine", "Toolbox"], Settings.Load(settings.File).RemovedComponents);
    }

    [Fact]
    public async Task A_setup_run_stores_removed_components_by_name_and_keeps_names_this_system_does_not_know()
    {
        var host = new FakeHost
        {
            Installed = true,
            Components = [new(Component.DockyardCli, "Dockyard CLI"), new(Component.Compose, "Docker Compose", Flag: "compose"), new(Component.Kind, "kind", Flag: "kind")],
        };
        settings.Settings.RemovedComponents = ["Kind", "LinuxEngine"];
        settings.Settings.Save();

        await Facade.For(host, settings).Setup(new SetupRequest(["kind"], ["compose"], null, false, false, Silent: true, Resume: false) { Start = false }, progress, CancellationToken.None);

        Assert.Equal(["Compose", "LinuxEngine"], Settings.Load(settings.File).RemovedComponents);
        Assert.DoesNotContain(Component.Kind, host.Requests.Single().Without);
        Assert.Contains(Component.Compose, host.Requests.Single().Without);
    }

    [Fact]
    public void Only_an_engine_s_row_holds_containers()
    {
        var host = new FakeHost
        {
            Installed = true,
            Components = [new(Component.DockyardCli, "Dockyard CLI"), new(Component.LinuxEngine, "Linux engine"), new(Component.SystemDocker, "Docker Engine & CLI")],
            EngineTable = [new(EngineId.Linux, "Linux", "Linux containers", "", "ctx", "unix:///x", Component.LinuxEngine)],
        };
        var rows = Facade.For(host, settings).Components();
        Assert.Equal(["LinuxEngine"], rows.Where(r => r.HoldsContainers).Select(r => r.Id));
    }
}
#pragma warning restore CA1416
