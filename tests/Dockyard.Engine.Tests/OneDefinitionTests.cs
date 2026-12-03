namespace Dockyard.Engine.Tests;

// Values that only work when every app, the agent and setup agree on them are spelled in exactly one file.
[Trait("Kind", "Architecture")]
[Trait("Component", "Engine.Client")]
public sealed class OneDefinitionTests
{
    [Theory]
    [InlineData("\"dockyard.helper", "ContainerLabels.cs")]
    [InlineData("\"dockyard.service\"", "ContainerLabels.cs")]
    [InlineData("\"io.x-k8s.kind.cluster\"", "ContainerLabels.cs")]
    [InlineData("dockyard-empty", "HelperImages.cs")]
    [InlineData("alpine:3.22@", "HelperImages.cs")]
    [InlineData("/var/run/docker.sock\"", "EngineEndpoints.cs")]
    [InlineData("\"dockyard_linux", "EngineEndpoints.cs")]
    [InlineData("/run/dockyard/agent.sock", "EngineEndpoints.cs")]
    [InlineData("198.19.250.1\"", "GuestAddresses.cs")]
    [InlineData("198.19.250.254\"", "GuestAddresses.cs")]
    [InlineData("127.77.0.1\"", "GuestAddresses.cs")]
    [InlineData("\"dockyard.internal\"", "DomainNames.cs")]
    [InlineData("65535", "PortNumber.cs")]
    [InlineData(":2379\"", null)]
    public void Is_spelled_only_where_it_is_defined(string literal, string? home)
    {
        var src = Path.Combine(RepositoryRoot(), "src");
        var found = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) != home && File.ReadAllText(f).Contains(literal, StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(src, f))
            .ToList();
        Assert.True(found.Count == 0, $"{literal} is spelled again in: {string.Join(", ", found)}");
    }

    static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Dockyard.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Dockyard.slnx not found above " + AppContext.BaseDirectory);
    }
}
