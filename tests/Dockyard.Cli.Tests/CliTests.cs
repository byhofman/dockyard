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
    public void Wrong_arguments_are_refused_before_anything_runs(params string[] args) =>
        Assert.ThrowsAny<CommandAppException>(() => Run(args));

    [Theory]
    [InlineData(new[] { "frobnicate" }, "dockyard --help")]
    [InlineData(new[] { "cluster", "use" }, "dockyard cluster use --help")]
    [InlineData(new[] { "cluster", "frob", "dev" }, "dockyard cluster --help")]
    [InlineData(new[] { "update", "nope", "--check" }, "dockyard update --help")]
    [InlineData(new[] { "--typo" }, "dockyard --help")]
    public void A_wrong_argument_points_at_the_help_of_its_own_command(string[] args, string help) =>
        Assert.Equal(help, Commands.HelpFor(args));

    [Theory]
    [InlineData("cluster", "list", "--help")]
    [InlineData("cluster", "rm", "--help")]
    [InlineData("component", "rm", "--help")]
    [InlineData("engine", "list", "--help")]
    public void Docker_s_names_work_too(params string[] args) => Assert.Equal(0, Run(args));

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
    public void Clusters_use_the_Linux_engine_Dockyard_set_up() =>
        Assert.Equal(OperatingSystem.IsWindows() ? "linux" : OperatingSystem.IsMacOS() ? "dockyard" : "default", Clusters.Context);
}
