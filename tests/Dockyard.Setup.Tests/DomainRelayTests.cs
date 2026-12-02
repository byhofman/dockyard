using System.Net;
using System.Net.Sockets;
using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "HostDns")]
public sealed class DomainRelayTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dy-domains").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void Ports_80_and_443_go_to_the_agents_plain_and_tls_entry_points_on_wsls_loopback()
    {
        Assert.Equal([(80, 2382), (443, 2383)], DomainRelay.Ports);
        Assert.Equal(IPAddress.Parse("127.77.0.1"), DomainRelay.Address);
    }

    // HTTPS is ended by the agent's proxy: what the browser sends, a TLS ClientHello first, must reach it byte for byte,
    // and what it answers must come back the same way.
    [Fact]
    public async Task Https_is_carried_as_it_is_both_ways_to_the_agents_proxy()
    {
        var ct = TestContext.Current.CancellationToken;
        using var proxy = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        proxy.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        proxy.Listen(1);
        var proxyPort = ((IPEndPoint)proxy.LocalEndPoint!).Port;
        using var relay = new DomainRelay(_ => { });
        relay.Start(IPAddress.Loopback, [(0, proxyPort)], IPAddress.Loopback);

        byte[] hello = [0x16, 0x03, 0x01, 0x00, 0x05, 0x01, 0x00, 0x00, 0x01, 0x03];
        byte[] answer = [0x16, 0x03, 0x03, 0x00, 0x02, 0x02, 0x00];
        using var browser = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await browser.ConnectAsync(relay.Listening.Single(), ct);
        await browser.SendAsync(hello, ct);
        using var arrived = await proxy.AcceptAsync(ct);
        var received = new byte[hello.Length];
        await new NetworkStream(arrived).ReadExactlyAsync(received, ct);
        await arrived.SendAsync(answer, ct);
        var back = new byte[answer.Length];
        await new NetworkStream(browser).ReadExactlyAsync(back, ct);

        Assert.Equal(hello, received);
        Assert.Equal(answer, back);
    }

    [Fact]
    public void A_port_already_taken_is_reported_and_the_others_still_listen()
    {
        using var taken = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        taken.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        taken.Listen(1);
        var logged = new List<string>();
        using var relay = new DomainRelay(logged.Add);

        relay.Start(IPAddress.Loopback, [(((IPEndPoint)taken.LocalEndPoint!).Port, 1), (0, 2)], IPAddress.Loopback);

        Assert.Single(relay.Listening);
        Assert.Contains(logged, l => l.Contains("is not available"));
    }

    [Fact]
    public void Domains_are_on_until_setup_says_off_and_stay_as_said()
    {
        var marker = Path.Combine(dir, "Dockyard", "domains.off");

        Assert.True(DomainsSwitch.On(marker));
        DomainsSwitch.Set(on: false, marker);
        Assert.False(DomainsSwitch.On(marker));
        DomainsSwitch.Set(on: true, marker);
        Assert.True(DomainsSwitch.On(marker));
        DomainsSwitch.Set(on: true, marker);
        Assert.True(DomainsSwitch.On(marker));
    }
}
