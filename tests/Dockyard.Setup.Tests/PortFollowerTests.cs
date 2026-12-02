using System.Net;
using System.Text;
using Dockyard.Core;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Windows")]
public sealed class PortFollowerTests
{
    // An engine whose running containers publish what ports says, and whose events stream sends events and then ends.
    sealed class FakeEngine(Func<int[]> ports, string events) : HttpMessageHandler
    {
        static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath).TrimStart('/');
            if (path == "_ping")
            {
                var ping = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("OK") };
                ping.Headers.Add("Api-Version", "1.47");
                return Task.FromResult(ping);
            }
            path = path[(path.IndexOf('/') + 1)..];
            return Task.FromResult(path switch
            {
                "containers/json" => Json("[{\"Id\":\"web\",\"State\":\"running\",\"Ports\":[" +
                    string.Join(",", ports().Select(p => $"{{\"PrivatePort\":80,\"PublicPort\":{p},\"Type\":\"tcp\",\"IP\":\"0.0.0.0\"}}")) + "]}]"),
                "events" => Json(events),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"not expected\"}") },
            });
        }
    }

    static DockerClient Engine(Func<int[]> ports, string events = "") => new(DockerEndpoint.Parse("tcp://127.0.0.1:2375"), new FakeEngine(ports, events));

    [Fact]
    public async Task A_container_event_hands_on_the_ports_published_then()
    {
        int[] published = [8080];
        List<int[]> applied = [];
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var follower = new PortFollower(() => Engine(() => published, "{\"Type\":\"container\",\"Action\":\"start\",\"Actor\":{\"ID\":\"web\"}}\n"),
            p => { lock (applied) applied.Add([.. p]); if (applied.Count == 2) stop.Cancel(); }, _ => { }, TimeSpan.FromHours(1));
        published = [8080, 9090];

        await follower.Run(stop.Token);

        lock (applied) Assert.Equal([[8080, 9090], [8080, 9090]], applied);
    }

    [Fact]
    public async Task An_engine_that_cannot_be_read_forwards_nothing_says_so_once_and_is_tried_again()
    {
        var tries = 0;
        List<int[]> applied = [];
        List<string> logged = [];
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var follower = new PortFollower(() =>
        {
            if (++tries <= 3) throw new IOException("the pipe is gone");
            return Engine(() => [5173]);
        }, p =>
        {
            lock (applied) applied.Add([.. p]);
            if (p.Any()) stop.Cancel();
        }, logged.Add, TimeSpan.FromMilliseconds(10));

        await follower.Run(stop.Token);

        Assert.Equal(4, tries);
        lock (applied) Assert.Equal([[], [], [], [5173]], applied);
        Assert.Equal(["Published ports on Windows' loopback: the pipe is gone", "Published ports on Windows' loopback: works again"], logged);
    }

    [Fact]
    public async Task Cancelled_it_returns_without_an_exception()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await new PortFollower(() => throw new IOException("unused"), _ => { }, _ => { }, TimeSpan.FromHours(1)).Run(stop.Token);
    }
}
