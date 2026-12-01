using Dockyard.Cli;
using Spectre.Console.Cli;

namespace Dockyard.Cli.Tests;

public sealed class CliTests
{
    static int Run(params string[] args)
    {
        using var h = new CliHarness();
        return CliApp.Create(h.Environment).Run(args);
    }

    [Fact]
    public void Help_and_version_answer_without_an_install()
    {
        Assert.Equal(0, Run("--help"));
        Assert.Equal(0, Run("cluster", "--help"));
        Assert.Equal(0, Run("version"));
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("cluster", "create", "Not_A_Name")]
    [InlineData("cluster", "create", "dev", "--workers", "many")]
    [InlineData("https", "maybe")]
    [InlineData("config", "apply")]
    [InlineData("engine", "start")]
    [InlineData("cluster", "load", "dev")]
    [InlineData("cluster", "load", "Not_A_Name", "myapp:1.0")]
    [InlineData("image", "scan")]
    [InlineData("image", "scan", "myapp:1.0", "--fail-on", "bad")]
    [InlineData("image", "scan", "myapp:1.0", "--severity", "3")]
    [InlineData("image", "scan", "myapp:1.0", "--format", "yaml")]
    public void Wrong_arguments_are_refused_before_anything_runs(params string[] args) =>
        Assert.ThrowsAny<CommandAppException>(() => Run(args));

    [Theory]
    [InlineData(new[] { "frobnicate" }, "dockyard --help")]
    [InlineData(new[] { "cluster", "use" }, "dockyard cluster use --help")]
    [InlineData(new[] { "cluster", "frob", "dev" }, "dockyard cluster --help")]
    [InlineData(new[] { "update", "nope", "--check" }, "dockyard update --help")]
    [InlineData(new[] { "--typo" }, "dockyard --help")]
    [InlineData(new[] { "domain", "add", "bad_name" }, "dockyard domain add --help")]
    [InlineData(new[] { "domain", "rm" }, "dockyard domain rm --help")]
    public void A_wrong_argument_points_at_the_help_of_its_own_command(string[] args, string help) =>
        Assert.Equal(help, Commands.HelpFor(args));

    [Theory]
    [InlineData("cluster", "list", "--help")]
    [InlineData("cluster", "rm", "--help")]
    [InlineData("component", "rm", "--help")]
    [InlineData("engine", "list", "--help")]
    public void Docker_s_names_work_too(params string[] args) => Assert.Equal(0, Run(args));

    [Fact]
    public void The_help_lists_every_command_of_the_tree_and_each_group_every_command_of_its_own()
    {
        static string Help(params string[] args)
        {
            using var h = new CliHarness();
            Assert.Equal(0, CliApp.Create(h.Environment).Run(args));
            return h.Output;
        }
        static bool Lists(string help, string name) =>
            help.Split('\n').Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, $@"^\s+{System.Text.RegularExpressions.Regex.Escape(name)}\b"));

        var top = Help("--help");
        foreach (var node in CliApp.Tree.Where(n => n is not CliCommand { Hidden: true }))
            Assert.True(Lists(top, node.Name), $"dockyard --help does not list {node.Name}");
        foreach (var branch in CliApp.Tree.OfType<CliBranch>())
        {
            var help = Help(branch.Name, "--help");
            foreach (var command in branch.Commands)
                Assert.True(Lists(help, command.Name), $"dockyard {branch.Name} --help does not list {command.Name}");
        }
        Assert.Equal(CliApp.Tree.OfType<CliBranch>().Select(b => b.Name), CliApp.Branches.Keys);
    }

    public static TheoryData<string> ClusterCommands => [.. CliApp.Tree.OfType<CliBranch>().Single(b => b.Name == "cluster").Commands.Select(c => c.Name)];

    [Theory]
    [MemberData(nameof(ClusterCommands))]
    public void Every_cluster_command_s_name_carries_the_one_cluster_name_rule(string command)
    {
        var settings = CliApp.Tree.OfType<CliBranch>().Single(b => b.Name == "cluster").Commands.Single(c => c.Name == command).Settings;
        if (command == "ls") { Assert.DoesNotContain(settings.GetProperties(), p => p.GetCustomAttributes(typeof(CommandArgumentAttribute), true).Length > 0); return; }
        var name = Assert.Single(settings.GetProperties(), p => p.GetCustomAttributes(typeof(CommandArgumentAttribute), true)
            .OfType<CommandArgumentAttribute>().Any(a => a.ValueName == "name"));
        Assert.NotNull(name.GetCustomAttributes(typeof(ClusterNameAttribute), true).SingleOrDefault());
    }

    [Theory]
    [MemberData(nameof(ClusterCommands))]
    public void A_bad_cluster_name_is_refused_with_the_same_message_by_every_cluster_command(string command)
    {
        if (command == "ls") return;
        var e = Assert.ThrowsAny<CommandAppException>(() => Run(command == "load" ? ["cluster", command, "Not_A_Name", "myapp:1.0"] : ["cluster", command, "Not_A_Name"]));
        Assert.Equal(ClusterNameAttribute.Message, e.Message);
    }

    [Fact]
    public void Every_command_the_help_hint_names_has_help()
    {
        foreach (var (branch, commands) in CliApp.Branches)
            foreach (var command in commands) Assert.Equal(0, Run(branch, command, "--help"));
        foreach (var command in CliApp.TopCommands) Assert.Equal(0, Run(command, "--help"));
    }

    [Fact]
    public void Cluster_storage_as_json_has_each_volume_s_claim_and_folders_and_a_waiting_claim_without_a_volume()
    {
        var volume = new Kind.ClusterVolume("pvc-1", "shop", "uploads", "shared", "1Gi", ["ReadWriteMany"], "Bound", Kind.VolumeProvider.SharedFolder,
            "/var/lib/dockyard/shared/shop/uploads/files", "/var/lib/dockyard/shared/shop/uploads/files");
        var json = ClusterStorageCommand.Json(volume);
        Assert.Equal(("pvc-1", "shop", "uploads", "host-folder", "/var/lib/dockyard/shared/shop/uploads/files"),
            ((string?)json["volume"], (string?)json["namespace"], (string?)json["claim"], (string?)json["provider"], (string?)json["engineFolder"]));
        Assert.Equal("ReadWriteMany", (string?)json["accessModes"]![0]);

        var waiting = ClusterStorageCommand.Json(new Kind.ClusterVolume(null, "shop", "logs", "standard", "500Mi", [], "Pending", Kind.VolumeProvider.Other, "Not provisioned yet", null));
        Assert.Equal((null, null, null, "Pending"), ((string?)waiting["volume"], (string?)waiting["provider"], (string?)waiting["location"], (string?)waiting["status"]));
    }

    [Fact]
    public void A_cluster_that_is_not_there_is_named_with_the_ones_that_are()
    {
        Assert.Equal("There is no cluster dev. Clusters: ckad, test", Clusters.Missing("dev", ["ckad", "test"]));
        Assert.Contains("dockyard cluster create dev", Clusters.Missing("dev", []));
    }

    [Fact]
    public async Task A_docker_command_that_fails_is_an_error_with_dockers_message_not_an_empty_answer()
    {
        if (Kind.CliLocator.Locate("docker") is null) { Assert.Skip("No docker CLI"); return; }
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Kind.DockerCommand.Output("read the nodes of dev", ["--context", "dockyard-test-no-such-context", "ps", "-a"]));
        Assert.StartsWith("Could not read the nodes of dev: ", e.Message);
        Assert.Contains("dockyard-test-no-such-context", e.Message);
    }

    [Theory]
    [InlineData("Error: No such object: dev-control-plane", true)]
    [InlineData("error: no such object: dev-control-plane", true)]
    [InlineData("Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?", false)]
    public void Only_a_missing_control_plane_reads_as_no_cluster(string error, bool missing) =>
        Assert.Equal(missing, Kind.DockerCommand.NoSuchObject(error));

    [Fact]
    public void Cluster_options_are_checked_where_they_are_read()
    {
        Assert.Throws<UsageException>(() => Clusters.Storage("tape"));
        Assert.Equal(Kind.ClusterStorage.Nfs, Clusters.Storage("nfs"));
        Assert.Equal([8080, 8443], Clusters.Ports("8080,8443"));
        Assert.Throws<UsageException>(() => Clusters.Ports("80,eighty"));
        Assert.Throws<UsageException>(() => Clusters.Addons("metrics-server,istio"));
        Assert.Equal(["metrics-server"], Clusters.Addons("metrics-server").Select(a => a.Release));
    }

    [Fact]
    public void Headlamp_without_Traefik_is_refused_for_create_and_edit_before_anything_runs()
    {
        Assert.Equal("Headlamp needs Traefik, so add traefik too", Assert.Throws<UsageException>(() => Clusters.Addons("headlamp")).Message);
        Assert.Throws<UsageException>(() => ClusterCreateCommand.Request(new CreateSettings { Name = "dev", Addons = "metrics-server,headlamp" }));
        Assert.Equal(["traefik", "headlamp"], Clusters.Addons("headlamp,traefik").Select(a => a.Release));
    }

    [Fact]
    public void Cluster_create_has_the_load_balancer_unless_it_is_turned_off_and_keeps_each_option_in_the_definition()
    {
        var request = ClusterCreateCommand.Request(new CreateSettings { Name = "dev", Workers = 2, Addons = "traefik", Storage = "nfs", Ports = "80,443" });
        var definition = Clusters.Definition(request, "yaml");

        Assert.Equal((2, true, (string?)null), (request.Workers, request.LoadBalancer, request.Definition));
        Assert.Equal("yaml", definition.Yaml);
        Assert.Equal(Kind.ClusterStorage.Nfs, definition.Storage);
        Assert.Equal(["traefik"], definition.Addons);
        Assert.True(definition.LoadBalancer);
        Assert.Equal([80, 443], definition.LoadBalancerPorts);
        Assert.Equal(Kind.KindImages.Default.Version, definition.KubernetesVersion);

        var without = ClusterCreateCommand.Request(new CreateSettings { Name = "dev", NoLoadBalancer = true, Ports = "80" });
        Assert.False(without.LoadBalancer);
        Assert.False(Clusters.Definition(without, "yaml").LoadBalancer);
        Assert.Empty(Clusters.Definition(without, "yaml").LoadBalancerPorts);
    }

    [Fact]
    public void Cluster_create_takes_its_options_by_name_and_never_a_bare_flag() =>
        Assert.Equal([typeof(string), typeof(ClusterRequest)], typeof(Clusters).GetMethod(nameof(Clusters.Create))!.GetParameters().Select(p => p.ParameterType));

    static readonly Engine.ScanReport Report = new("myapp:1.0",
    [
        new("CVE-2026-1", Engine.Severity.High, "musl", "apk", "1.2.5-r3", "1.2.5-r4", "https://nvd.nist.gov/vuln/detail/CVE-2026-1"),
        new("CVE-2026-2", Engine.Severity.Low, "zlib", "apk", "1.3", null, null),
    ]);

    [Fact]
    public void A_scan_prints_the_counts_and_the_vulnerabilities_down_to_the_severity_asked_for()
    {
        Assert.Equal(
        [
            "myapp:1.0: 1 high, 1 low",
            "",
            "SEVERITY  ID          PACKAGE  INSTALLED  FIXED     LINK",
            "high      CVE-2026-1  musl     1.2.5-r3   1.2.5-r4  https://nvd.nist.gov/vuln/detail/CVE-2026-1",
            "low       CVE-2026-2  zlib     1.3        no fix    -",
        ], ImageScanCommand.Lines(Report, Engine.Severity.Unknown, null));
        Assert.Equal(4, ImageScanCommand.Lines(Report, Engine.Severity.Medium, null).Count);
        Assert.Single(ImageScanCommand.Lines(Report, Engine.Severity.Critical, null));
    }

    [Fact]
    public void A_scans_json_has_every_count_and_nulls_for_what_is_not_known()
    {
        var json = ImageScanCommand.Json(Report);
        Assert.Equal(1, (int)json["counts"]!["high"]!);
        Assert.Equal(0, (int)json["counts"]!["critical"]!);
        Assert.Null(json["vulnerabilities"]![1]!["fixed"]);
        Assert.Equal("low", (string)json["vulnerabilities"]![1]!["severity"]!);
    }

    [Fact]
    public void Clusters_use_the_Linux_engine_Dockyard_set_up() =>
        Assert.Equal(OperatingSystem.IsWindows() ? "linux" : OperatingSystem.IsMacOS() ? "dockyard" : "default", Clusters.Context);
}
