namespace Dockyard.Engine.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "Engine.Transport")]
public sealed class DockerClientTimeoutTests
{
    [Fact]
    public async Task Missing_named_pipe_is_reported_as_unavailable()
    {
        var endpoint = Transport.DockerEndpoint.Parse($"npipe:////./pipe/dy{Guid.NewGuid():N}"[..40]);
        using var client = new DockerClient(endpoint, Transport.DockerTransport.CreateHandler(endpoint, TimeSpan.FromMilliseconds(200)));
        await Assert.ThrowsAsync<EngineUnavailableException>(() => client.PingAsync(TestContext.Current.CancellationToken));
    }
}
