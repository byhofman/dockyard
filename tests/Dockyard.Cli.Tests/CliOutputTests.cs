using System.Text.Json.Nodes;
using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Cli.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Cli")]
public sealed class CliOutputTests
{
    static readonly IReadOnlyList<ComponentInfo> Catalog =
    [
        new(Component.DockyardCli, "Dockyard CLI"),
        new(Component.Kind, "kind", Flag: "kind", Note: "Local Kubernetes clusters."),
        new(Component.Dashboard, "Dashboard", Flag: "dashboard"),
    ];

    static string[] Lines(string output) => output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void A_list_as_json_has_a_value_of_its_own_type_per_field()
    {
        using var h = new CliHarness(Catalog);
        h.Host.Installed = true;
        h.Host.Newest = new Version(2, 0, 0);

        Assert.Equal(0, h.Run("component", "ls", "--format", "json"));

        var kind = JsonNode.Parse(h.Output)!.AsArray().Single(c => (string?)c!["name"] == "kind")!;
        Assert.Equal("2.0.0", (string?)kind["newest"]);
        Assert.True((bool)kind["updateAvailable"]!);
        Assert.Null(kind["requiredBecause"]);
    }

    [Fact]
    public void Quiet_lists_only_the_names_and_update_check_only_those_with_an_update()
    {
        using var h = new CliHarness(Catalog);
        h.Host.Installed = true;

        Assert.Equal(0, h.Run("component", "ls", "-q"));
        Assert.Equal(["DockyardCli", "kind", "dashboard"], Lines(h.Output));

        using var updates = new CliHarness(Catalog);
        updates.Host.Installed = true;
        updates.Host.Newest = new Version(2, 0, 0);
        Assert.Equal(0, updates.Run("update", "kind", "--check", "-q"));
        Assert.Equal(["kind"], Lines(updates.Output));
        Assert.Empty(updates.Error);
    }

    [Theory]
    [InlineData("component", "ls", "--format", "yaml")]
    [InlineData("settings", "ls", "-q", "--format", "json")]
    [InlineData("update", "--format", "json")]
    [InlineData("engine", "describe", "linux", "--format", "table")]
    public void A_format_that_does_not_fit_is_a_wrong_argument(params string[] args)
    {
        using var h = new CliHarness(Catalog);

        Assert.Equal(2, h.Run(args));
        Assert.Empty(h.Host.Calls);
    }

    [Fact]
    public void Describe_shows_all_of_a_component_or_names_the_ones_there_are()
    {
        using var h = new CliHarness(Catalog);
        h.Host.Installed = true;

        Assert.Equal(0, h.Run("component", "describe", "kind"));
        Assert.Contains("Local Kubernetes clusters.", h.Output);
        Assert.Matches("(?m)^Can be removed: +yes", h.Output);

        Assert.Equal(2, h.Run("component", "describe", "helm"));
        Assert.Contains("Components: DockyardCli, kind, dashboard", h.Error);
    }

    [Fact]
    public void Describe_of_a_setting_says_how_to_change_it()
    {
        using var h = new CliHarness();

        Assert.Equal(0, h.Run("settings", "describe", SettingDefinitions.StartEngineAtLogon, "--format", "json"));

        var setting = JsonNode.Parse(h.Output)!;
        Assert.Equal(["on", "off"], setting["choices"]!.AsArray().Select(c => (string?)c));
        Assert.Equal($"dockyard settings set {SettingDefinitions.StartEngineAtLogon} <value>", (string?)setting["change"]);
    }

    [Fact]
    public void An_engine_that_does_not_answer_has_no_version_or_containers()
    {
        using var h = new CliHarness();

        Assert.Equal(0, h.Run("engine", "ls", "--format", "json"));

        var engine = JsonNode.Parse(h.Output)!.AsArray().Single()!;
        Assert.False((bool)engine["running"]!);
        Assert.Null(engine["version"]);
        Assert.Null(engine["containers"]);
        Assert.True((bool)engine["active"]!);
    }

    [Fact]
    public void Version_names_Dockyard_and_each_engine()
    {
        using var h = new CliHarness();
        h.Host.Installed = true;

        Assert.Equal(0, h.Run("version", "--format", "json"));

        var version = JsonNode.Parse(h.Output)!;
        Assert.NotNull((string?)version["dockyard"]);
        Assert.Equal("linux", (string?)version["engines"]![0]!["engine"]);
    }

    [Fact]
    public void Details_line_up_their_values_and_keep_the_json_apart()
    {
        var details = new CliDetails().Add("Name", "name", "dev").Add("Made by Dockyard", "madeByDockyard", true).AddJson("ports", null).AddText("  dev-worker", "worker");
        using var h = new CliHarness();

        details.Write(h.Console, new DescribeSettings());
        details.Write(h.Console, new DescribeSettings { Format = "json" });

        var lines = Lines(h.Output);
        Assert.Equal(["Name:              dev", "Made by Dockyard:  yes", "  dev-worker:      worker"], lines.Take(3));
        var json = JsonNode.Parse(string.Join("\n", lines.Skip(3)))!.AsObject();
        Assert.Equal(["name", "madeByDockyard", "ports"], json.Select(p => p.Key));
    }

    [Fact]
    public void Nodes_come_control_plane_first_with_their_role()
    {
        var nodes = ClusterNode.Parse("running\tkindest/node:v1.37.0\tdev-worker\tworker\nrunning\tkindest/node:v1.37.0\tdev-control-plane\tcontrol-plane\n");

        Assert.Equal([new("dev-control-plane", "control-plane", "running", "kindest/node:v1.37.0"), new("dev-worker", "worker", "running", "kindest/node:v1.37.0")], nodes);
    }
}
