namespace Dockyard.Agent.Tests;

[Trait("Kind", "Architecture")]
[Trait("Component", "Agent.SwiftContract")]
public sealed class SwiftSocketTests
{
    [Fact]
    public void Only_withUnixAddress_builds_a_unix_socket_address()
    {
        var sources = Directory.GetFiles(Path.Combine(RepositoryRoot(), "macos", "DockyardVM", "Sources"), "*.swift", SearchOption.AllDirectories);
        var builders = sources.Sum(f => File.ReadAllText(f).Split("sockaddr_un()").Length - 1);
        Assert.Equal(1, builders);
        Assert.Contains("static func withUnixAddress", File.ReadAllText(sources.Single(f => File.ReadAllText(f).Contains("sockaddr_un()", StringComparison.Ordinal))));
    }

    static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Dockyard.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Dockyard.slnx not found above " + AppContext.BaseDirectory);
    }
}
