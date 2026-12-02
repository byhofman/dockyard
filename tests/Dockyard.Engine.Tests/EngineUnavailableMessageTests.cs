namespace Dockyard.Engine.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Engine.Failures")]
public sealed class EngineUnavailableMessageTests
{
    static readonly Transport.DockerEndpoint Pipe = Transport.DockerEndpoint.Parse("npipe:////./pipe/dockyard_linux");

    [Fact]
    public void Says_what_happened_in_words_whatever_the_transport_threw()
    {
        var timedOut = new EngineUnavailableException(Pipe, new HttpRequestException("net_http_connect_timedout", new TimeoutException("Arg_TimeoutException")));
        var refused = new EngineUnavailableException(Pipe, new HttpRequestException("x", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused)));
        var denied = new EngineUnavailableException(Pipe, new HttpRequestException("x", new UnauthorizedAccessException("UnauthorizedAccess_IODenied_Path")));

        Assert.Equal("The Docker engine at npipe:////./pipe/dockyard_linux did not answer in time: it is not running, or still starting.", timedOut.Message);
        Assert.Equal("Nothing answers at npipe:////./pipe/dockyard_linux: the Docker engine is not running.", refused.Message);
        Assert.Equal("Dockyard may not connect to the Docker engine at npipe:////./pipe/dockyard_linux: your account has no access to it.", denied.Message);
        Assert.DoesNotContain("_", string.Concat(timedOut.Message, refused.Message, denied.Message).Replace("dockyard_linux", ""));
    }
}
