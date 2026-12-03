using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Dockyard.Core;
using Dockyard.Engine;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "Hosts.Windows")]
[Trait("Component", "Pipes")]
public sealed class WslEngineRelayTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dy-gate").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Theory]
    [InlineData("3: eth0    inet 172.27.48.10/20 brd 172.27.63.255 scope global eth0\\       valid_lft forever preferred_lft forever\n", "172.27.48.10")]
    [InlineData("mirrored\n", "127.0.0.1")]
    [InlineData("", null)]
    public void Finds_the_agent_from_what_the_distro_prints(string output, string? address) =>
        Assert.Equal(address, WslEngineGate.AddressFromIp(output)?.ToString());

    [Fact]
    public void The_token_is_made_once_and_kept()
    {
        var file = Path.Combine(dir, "Dockyard", "engine.token");

        var token = WslEngineGate.Token(file);

        Assert.Matches("^[0-9a-f]{64}$", token);
        Assert.Equal(token, WslEngineGate.Token(file));
    }

    [Fact]
    public void A_token_file_that_is_not_a_token_is_replaced()
    {
        var file = Path.Combine(dir, "engine.token");
        File.WriteAllText(file, "guessable");

        Assert.Matches("^[0-9a-f]{64}$", WslEngineGate.Token(file));
    }

    // docker exec: the client half-closes once it has nothing to send, and only then does the engine write the output.
    // Unframed, for an agent from before frames.
    [Fact]
    public async Task What_the_engine_sends_after_the_client_is_done_sending_comes_through()
    {
        var ct = TestContext.Current.CancellationToken;
        using var engineListener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        engineListener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        engineListener.Listen(4);
        var answering = Task.Run(async () =>
        {
            using var c = await engineListener.AcceptAsync(ct);
            var request = new MemoryStream();
            var buffer = new byte[1024];
            int n;
            while ((n = await c.ReceiveAsync(buffer, ct)) > 0) request.Write(buffer, 0, n);
            await c.SendAsync(Encoding.ASCII.GetBytes($"output after '{Encoding.ASCII.GetString(request.ToArray())}'"), ct);
            c.Shutdown(SocketShutdown.Send);
        }, ct);

        using var clientListener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        clientListener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        clientListener.Listen(1);
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync((IPEndPoint)clientListener.LocalEndPoint!, ct);
        using var relayed = await clientListener.AcceptAsync(ct);
        using var engine = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await engine.ConnectAsync((IPEndPoint)engineListener.LocalEndPoint!, ct);
        var carrying = TcpRelay.Carry(new NetworkStream(relayed), engine, framed: false, ct);

        await client.SendAsync(Encoding.ASCII.GetBytes("POST /exec/1/start"), ct);
        client.Shutdown(SocketShutdown.Send);
        await carrying;
        relayed.Shutdown(SocketShutdown.Send);
        var reply = new MemoryStream();
        var buf = new byte[1024];
        int read;
        while ((read = await client.ReceiveAsync(buf, ct)) > 0) reply.Write(buf, 0, read);

        Assert.Equal("output after 'POST /exec/1/start'", Encoding.ASCII.GetString(reply.ToArray()));
        await answering;
    }

    // #399: Windows ends a half-closed TCP connection that has heard nothing for 120 seconds (FIN_WAIT_2), and with it what
    // docker run or exec still had to print. So the end of what the client sends is the empty frame, and the connection
    // to the agent stays open both ways however long the engine is quiet; the quiet here is short, the rule is the same.
    [Fact]
    public async Task A_client_done_sending_leaves_the_connection_to_the_agent_open_while_the_engine_is_quiet()
    {
        var ct = TestContext.Current.CancellationToken;
        using var agentListener = Listener();
        using var clientListener = Listener();
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync((IPEndPoint)clientListener.LocalEndPoint!, ct);
        using var relayed = await clientListener.AcceptAsync(ct);
        using var engine = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await engine.ConnectAsync((IPEndPoint)agentListener.LocalEndPoint!, ct);
        using var agent = await agentListener.AcceptAsync(ct);
        var carrying = TcpRelay.Carry(new NetworkStream(relayed), engine, framed: true, ct);

        await client.SendAsync(Encoding.ASCII.GetBytes("POST /exec/1/start"), ct);
        client.Shutdown(SocketShutdown.Send);
        var request = await ReadFrames(agent, ct);
        await Task.Delay(TimeSpan.FromSeconds(2), ct);

        Assert.Equal("POST /exec/1/start", request);
        Assert.False(agent.Poll(0, SelectMode.SelectRead), "the agent's side saw the end of the connection");
        Assert.DoesNotContain(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections(),
            c => c.LocalEndPoint.Equals(engine.LocalEndPoint) && c.State == TcpState.FinWait2);
        await agent.SendAsync(Encoding.ASCII.GetBytes("printed after the quiet"), ct);
        agent.Shutdown(SocketShutdown.Send);
        await carrying;
        relayed.Shutdown(SocketShutdown.Send);
        Assert.Equal("printed after the quiet", await ReadToEnd(client, ct));
    }

    [Fact]
    public async Task What_was_read_before_the_relay_started_goes_in_frames_no_larger_than_allowed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var agentListener = Listener();
        using var engine = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await engine.ConnectAsync((IPEndPoint)agentListener.LocalEndPoint!, ct);
        using var agent = await agentListener.AcceptAsync(ct);
        var data = Enumerable.Range(0, UpstreamFrames.MaxPayload * 2 + 10).Select(i => (byte)('a' + i % 26)).ToArray();

        var sending = TcpRelay.Send(engine, data, framed: true, ct);
        var lengths = new List<int>();
        var received = new MemoryStream();
        while (received.Length < data.Length)
        {
            var length = UpstreamFrames.Length(await ReadExactly(agent, UpstreamFrames.HeaderSize, ct));
            lengths.Add(length);
            received.Write(await ReadExactly(agent, length, ct));
        }
        await sending;

        Assert.Equal([UpstreamFrames.MaxPayload, UpstreamFrames.MaxPayload, 10], lengths);
        Assert.Equal(data, received.ToArray());
    }

    [Fact]
    public async Task An_agent_that_takes_frames_says_so_and_gets_them()
    {
        var ct = TestContext.Current.CancellationToken;
        using var listener = Listener();
        var headers = FakeAgent(listener, takesFrames: true, count: 1, ct);
        var dialer = new AgentDialer(IPAddress.Loopback, "secret", ((IPEndPoint)listener.LocalEndPoint!).Port);

        var (engine, framed) = await dialer.Open("engine", ct);
        engine.Dispose();

        Assert.True(framed);
        Assert.Equal(["secret engine framed"], await headers);
    }

    // An app update keeps the running engine's agent, which closes on a header it does not know.
    [Fact]
    public async Task An_agent_from_before_frames_gets_the_plain_header_from_then_on()
    {
        var ct = TestContext.Current.CancellationToken;
        using var listener = Listener();
        var headers = FakeAgent(listener, takesFrames: false, count: 3, ct);
        var dialer = new AgentDialer(IPAddress.Loopback, "secret", ((IPEndPoint)listener.LocalEndPoint!).Port);

        var (first, firstFramed) = await dialer.Open("engine", ct);
        first.Dispose();
        var (second, secondFramed) = await dialer.Open("api", ct);
        second.Dispose();

        Assert.False(firstFramed);
        Assert.False(secondFramed);
        Assert.Equal(["secret engine framed", "secret engine", "secret api"], await headers);
    }

    static Socket Listener()
    {
        var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        listener.Listen(4);
        return listener;
    }

    // Answers a framed header with Accepted, or, as an agent from before frames, closes on it; returns the headers it saw.
    static Task<List<string>> FakeAgent(Socket listener, bool takesFrames, int count, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var seen = new List<string>();
            while (seen.Count < count)
            {
                using var connection = await listener.AcceptAsync(ct);
                var header = new StringBuilder();
                var one = new byte[1];
                while (await connection.ReceiveAsync(one, ct) == 1 && one[0] != '\n') header.Append((char)one[0]);
                seen.Add(header.ToString());
                if (header.ToString().EndsWith(" " + UpstreamFrames.Mark) && takesFrames) await connection.SendAsync(new[] { UpstreamFrames.Accepted }, ct);
            }
            return seen;
        }, ct);

    static async Task<string> ReadFrames(Socket from, CancellationToken ct)
    {
        var text = new StringBuilder();
        while (UpstreamFrames.Length(await ReadExactly(from, UpstreamFrames.HeaderSize, ct)) is var length and > 0)
            text.Append(Encoding.ASCII.GetString(await ReadExactly(from, length, ct)));
        return text.ToString();
    }

    static async Task<byte[]> ReadExactly(Socket from, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        for (var at = 0; at < count;)
        {
            var n = await from.ReceiveAsync(buffer.AsMemory(at), ct);
            if (n == 0) throw new EndOfStreamException();
            at += n;
        }
        return buffer;
    }

    static async Task<string> ReadToEnd(Socket from, CancellationToken ct)
    {
        var reply = new MemoryStream();
        var buffer = new byte[1024];
        int n;
        while ((n = await from.ReceiveAsync(buffer, ct)) > 0) reply.Write(buffer, 0, n);
        return Encoding.ASCII.GetString(reply.ToArray());
    }
}
