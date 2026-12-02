using System.Text.Json;
using Dockyard.Engine;

namespace Dockyard.Agent.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Agent.Ports")]
public sealed class ChosenPortTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-ports-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    DomainTable Table() => new(() => throw new InvalidOperationException("no engine here"), Path.Combine(dir, "domain-ports.json"), _ => { });

    static string ChoosePort(int? port) =>
        JsonSerializer.Serialize(new AgentRequest { Op = AgentOps.ChoosePort, Container = "web", Port = port }, AgentApiJson.Default.AgentRequest);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    [InlineData(int.MaxValue)]
    public void Choose_port_refuses_a_number_that_is_not_a_port(int port)
    {
        var table = Table();
        var reply = new AgentApi(table, new DomainProxy(table, _ => { })).Reply(ChoosePort(port));
        Assert.Equal($"{port} is not a port (1 to 65535)", reply.Error);
        Assert.False(File.Exists(Path.Combine(dir, "domain-ports.json")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(65535)]
    [InlineData(null)]
    public void Choose_port_takes_a_port_or_nothing(int? port)
    {
        var table = Table();
        Assert.Null(new AgentApi(table, new DomainProxy(table, _ => { })).Reply(ChoosePort(port)).Error);
    }

    [Fact]
    public void A_kept_choice_that_is_not_a_port_is_dropped_when_the_agent_starts()
    {
        File.WriteAllText(Path.Combine(dir, "domain-ports.json"), """{"web":70000,"api":8080,"db":0}""");
        var table = Table();
        Assert.Null(table.Port(Target("web")));
        Assert.Equal(8080, table.Port(Target("api")));
        Assert.Null(table.Port(Target("db")));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(65535, true)]
    [InlineData(0, false)]
    [InlineData(65536, false)]
    public void A_port_is_1_to_65535(int port, bool valid) => Assert.Equal(valid, PortNumber.IsValid(port));

    [Fact]
    public void Labels_follow_the_same_rule() =>
        Assert.Equal([8080, null, null], new[] { "8080", "0", "65536" }.Select(p => DomainNames.LabelPort(new Dictionary<string, string> { [DomainNames.PortLabel] = p })));

    static DomainTarget Target(string name) => new($"{name}-id", name, $"{name}.dockyard.internal", null, null, [], null, false);
}
