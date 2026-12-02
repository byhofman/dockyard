using System.Text.RegularExpressions;
using Dockyard.Core;
using Dockyard.Engine;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Architecture")]
[Trait("Component", "Registries")]
public sealed class DockerConfigTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-config").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void Config_json_is_in_DOCKER_CONFIG_when_it_is_set()
    {
        Assert.Equal(Path.Combine(dir, "config.json"), DockerContext.ConfigFile(name => name == "DOCKER_CONFIG" ? dir : null));
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".docker", "config.json"),
            DockerContext.ConfigFile(name => name == "DOCKER_CONFIG" ? "" : null));
    }

    [Theory]
    [InlineData("{\"currentContext\":\"win\"}", EngineId.Windows)]
    [InlineData("{\"currentContext\":\"linux\"}", EngineId.Linux)]
    [InlineData("{}", EngineId.Linux)]
    [InlineData("{ not json", EngineId.Linux)]
    [InlineData(null, EngineId.Linux)]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void The_active_engine_is_the_context_in_the_config_docker_reads(string? config, EngineId expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The win context is an engine only on Windows");
        if (config is not null) File.WriteAllText(Path.Combine(dir, "config.json"), config);
        Assert.Equal(expected, WindowsHost.ActiveEngineIn(dir));
    }

    [Fact]
    public void Mac_cli_plugins_are_in_DOCKER_CONFIG_when_it_is_set()
    {
        Assert.Equal(Path.Combine(dir, "cli-plugins"), MacLayout.PluginDirIn(name => name == "DOCKER_CONFIG" ? dir : null));
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".docker", "cli-plugins"),
            MacLayout.PluginDirIn(_ => null));
    }

    // docker reads $DOCKER_CONFIG/config.json and $DOCKER_CONFIG/cli-plugins when the variable is set; a second copy of that
    // rule would use another folder.
    [Fact]
    public void Only_DockerContext_works_out_where_docker_keeps_its_config()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        var src = Path.Combine(root, "src");
        var owners = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f) is var text && (text.Contains("\"DOCKER_CONFIG\"", StringComparison.Ordinal)
                || Regex.IsMatch(text, @"""\.docker""\s*,\s*""(config\.json|cli-plugins)""")))
            .Select(f => Path.GetRelativePath(src, f).Replace('\\', '/'));
        Assert.Equal(["Dockyard.Engine/DockerContext.cs"], owners);
    }
}
