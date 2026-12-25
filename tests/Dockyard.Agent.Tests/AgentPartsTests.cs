using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Dockyard.Engine;

namespace Dockyard.Agent.Tests;

// Each of the agent's parts on its own, over real sockets: the docker proxy, the port forwarder, the control channel,
// the port watcher, the memory report and the process runner.
[Trait("Kind", "Integration")]
[Trait("Component", "Agent.Proxy")]
[Trait("Component", "Agent.Control")]
[Trait("Component", "Agent.ResourceSaver")]
[Trait("Component", "Agent.Ports")]
[Trait("Component", "Agent.Domains")]
public sealed class AgentPartsTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-parts-").FullName;
    readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_domain_watcher_writes_a_failing_engine_to_the_log_once_and_keeps_trying()
    {
        List<string> lines = [];
        var tries = 0;
        var table = new DomainTable(() => { Interlocked.Increment(ref tries); throw new IOException("no engine here"); }, Path.Combine(dir, "domain-ports.json"), line => { lock (lines) lines.Add(line); });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var running = table.Run(stop.Token);
        while (Volatile.Read(ref tries) < 2) await Task.Delay(50, ct);
        await stop.CancelAsync();
        try { await running; }
        catch (OperationCanceledException) { }

        lock (lines) Assert.Equal(["container domains: watching containers: no engine here"], lines);
    }

    [Fact]
    public async Task The_domain_watcher_ends_as_stopped_when_the_engine_fails_while_it_stops()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        List<string> lines = [];
        var table = new DomainTable(() => { stop.Cancel(); throw new IOException("the engine went with it"); }, Path.Combine(dir, "domain-ports.json"), lines.Add);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => table.Run(stop.Token));
        Assert.Empty(lines);
    }

    public void Dispose()
    {
        try { Directory.Delete(dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task The_docker_proxy_pipes_a_connection_to_the_engines_socket_once_it_appears()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), LinuxOnly.UnixSocketEnd);
        var socket = Path.Combine(dir, "docker.sock");
        var (client, agentSide) = await Pair();
        var proxy = DockerProxy.Serve(new SocketConnection(agentSide), socket, ct);
        // Past the proxy's first try and into its 200 ms retry, so the socket appears while it waits.
        await Task.Delay(500, ct);
        using var engine = EchoUnix(socket);

        await client.SendAsync("GET /_ping HTTP/1.1\r\n\r\n"u8.ToArray(), ct);
        client.Shutdown(SocketShutdown.Send);
        Assert.Equal("GET /_ping HTTP/1.1\r\n\r\n", await ReadToEnd(client));
        await proxy;
        client.Dispose();
    }

    [Theory]
    [InlineData("curl/8.0", true)]
    [InlineData("Dockyard/1.0", false)]
    public async Task A_docker_command_from_outside_dockyard_keeps_the_engine_in_use_while_it_runs(string userAgent, bool inUse)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), LinuxOnly.UnixSocketEnd);
        var socket = Path.Combine(dir, "docker.sock");
        using var engine = EchoUnix(socket);
        var saver = new ResourceSaver(() => DateTime.UtcNow, _ => Task.FromResult(false), () => Task.CompletedTask, _ => { });
        var (client, agentSide) = await Pair();
        var proxy = DockerProxy.Serve(new SocketConnection(agentSide), socket, ct, saver: saver);

        await client.SendAsync(Encoding.ASCII.GetBytes($"GET /events HTTP/1.1\r\nUser-Agent: {userAgent}\r\n\r\n"), ct);
        if (inUse) await Until(() => saver.Idle is null);
        else await Task.Delay(300, ct);
        Assert.Equal(inUse, saver.Idle is null);
        client.Shutdown(SocketShutdown.Send);
        await ReadToEnd(client);
        await proxy;
        Assert.NotNull(saver.Idle);
        client.Dispose();
    }

    [Fact]
    public async Task The_forwarder_connects_a_tcp_header_to_that_port_on_loopback()
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var echo = Task.Run(async () =>
        {
            using var s = await server.AcceptSocketAsync(ct);
            await s.SendAsync(Encoding.ASCII.GetBytes(await ReadToEnd(s)), ct);
            s.Shutdown(SocketShutdown.Send);
        }, ct);
        var (client, agentSide) = await Pair();
        var forward = Forwarder.Serve(new SocketConnection(agentSide), ct);

        await client.SendAsync(Encoding.ASCII.GetBytes($"tcp {((IPEndPoint)server.LocalEndpoint).Port}\nhello"), ct);
        client.Shutdown(SocketShutdown.Send);
        Assert.Equal("hello", await ReadToEnd(client));
        await forward;
        await echo;
        server.Stop();
        client.Dispose();
    }

    [Fact]
    public async Task The_forwarder_relays_framed_datagrams_to_a_udp_port_and_back()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var echo = Task.Run(async () =>
        {
            var received = await server.ReceiveAsync(ct);
            await server.SendAsync(received.Buffer.Reverse().ToArray(), received.RemoteEndPoint, ct);
        }, ct);
        var (client, agentSide) = await Pair();
        var forward = Forwarder.Serve(new SocketConnection(agentSide), ct);
        using var stream = new NetworkStream(client, ownsSocket: true);

        await stream.WriteAsync(Encoding.ASCII.GetBytes($"udp {((IPEndPoint)server.Client.LocalEndPoint!).Port}\n"), ct);
        await stream.WriteAsync(UdpFrame.Encode("abc"u8), ct);
        Assert.Equal("cba"u8.ToArray(), await UdpFrame.ReadAsync(stream, ct));
        await echo;
        client.Shutdown(SocketShutdown.Send);
        await forward;
    }

    [Theory]
    [InlineData("tcp 0\n")]
    [InlineData("sctp 80\n")]
    [InlineData("")]
    public async Task The_forwarder_ends_a_connection_without_a_header_it_knows(string header)
    {
        var (client, agentSide) = await Pair();
        var forward = Forwarder.Serve(new SocketConnection(agentSide), ct);
        await client.SendAsync(Encoding.ASCII.GetBytes(header), ct);
        client.Shutdown(SocketShutdown.Send);
        await forward.WaitAsync(TimeSpan.FromSeconds(10), ct);
        client.Dispose();
    }

    [Fact]
    public async Task The_control_channel_tells_the_ports_and_takes_clock_saver_and_stop()
    {
        long? clock = null;
        var stopped = new TaskCompletionSource();
        var saver = new ResourceSaver(() => DateTime.UtcNow, _ => Task.FromResult(false), () => Task.CompletedTask, _ => { });
        var control = new ControlChannel(_ => { }, () => [new PublishedPort("tcp", "0.0.0.0", 8080)], saver, ns => clock = ns,
            () => { stopped.SetResult(); return Task.CompletedTask; });
        var (client, agentSide) = await Pair();
        var serving = control.Serve(new SocketConnection(agentSide), ct);
        using var stream = new NetworkStream(client, ownsSocket: true);
        using var reader = new StreamReader(stream);

        var first = Message(await reader.ReadLineAsync(ct));
        Assert.Equal(ControlTypes.Ports, first.Type);
        Assert.Equal(8080, Assert.Single(first.Ports!).Port);

        control.Send(new ControlMessage { Type = ControlTypes.Memory, TotalKb = 10, AvailableKb = 5 });
        Assert.Equal(5, Message(await reader.ReadLineAsync(ct)).AvailableKb);

        await stream.WriteAsync("{\"type\":\"clock\",\"unixNs\":42}\n{\"type\":\"saver\",\"freeAfterSeconds\":300}\n{\"type\":\"stop\"}\n"u8.ToArray(), ct);
        await serving.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.True(stopped.Task.IsCompleted);
        Assert.Equal(42, clock);
        Assert.Equal(TimeSpan.FromMinutes(5), saver.FreeAfter);

        control.Send(new ControlMessage { Type = ControlTypes.Memory });
    }

    [Fact]
    public void The_port_watcher_reports_what_running_containers_publish_once_per_change()
    {
        List<ControlMessage> sent = [];
        var watcher = new PortWatcher(_ => { }, sent.Add);
        ContainerSummary web = new() { Id = "web", State = "running", Ports = [new PortMapping { IP = "0.0.0.0", PrivatePort = 80, PublicPort = 8080, Type = "tcp" }] };
        ContainerSummary stopped = new() { Id = "old", State = "exited", Ports = [new PortMapping { PrivatePort = 80, PublicPort = 9090, Type = "tcp" }] };

        watcher.Update([web, stopped], _ => null);
        watcher.Update([web, stopped], _ => null);

        var message = Assert.Single(sent);
        Assert.Equal(ControlTypes.Ports, message.Type);
        Assert.Equal([new PublishedPort("tcp", "0.0.0.0", 8080)], message.Ports);
        Assert.Equal(message.Ports, watcher.Current);

        watcher.Update([], _ => null);
        Assert.Empty(sent[^1].Ports!);
        Assert.Empty(watcher.Current);
    }

    [Fact]
    public void The_port_watcher_reads_listening_ports_only_while_a_host_network_container_runs()
    {
        List<string> read = [];
        var watcher = new PortWatcher(_ => { }, _ => { });
        watcher.Update([new ContainerSummary { Id = "web", State = "running" }], f => { read.Add(f); return null; });
        Assert.Empty(read);

        var hostNetwork = new ContainerSummary { Id = "host", State = "running", HostConfig = new HostConfigSummary { NetworkMode = "host" } };
        watcher.Update([hostNetwork], f => { read.Add(f); return null; });
        Assert.NotEmpty(read);
    }

    [Fact]
    public async Task The_memory_report_sends_the_guests_memory_and_idle_time()
    {
        var memInfo = Path.Combine(dir, "meminfo");
        await File.WriteAllTextAsync(memInfo, "MemTotal:        8000 kB\nMemFree:         1000 kB\nMemAvailable:    4000 kB\n", ct);
        var saver = new ResourceSaver(() => DateTime.UtcNow, _ => Task.FromResult(false), () => Task.CompletedTask, _ => { });
        var first = new TaskCompletionSource<ControlMessage>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var report = MemoryReport.Run(m => first.TrySetResult(m), saver, memInfo, stop.Token);
        var message = await first.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report);

        Assert.Equal(ControlTypes.Memory, message.Type);
        Assert.Equal(8000, message.TotalKb);
        Assert.Equal(4000, message.AvailableKb);
        Assert.NotNull(message.IdleSeconds);
    }

    [Fact]
    public async Task A_program_that_is_not_there_exits_127() =>
        Assert.Equal(127, await Processes.Exit(Path.Combine(dir, "no-such-program"), []));

    [Fact]
    public async Task A_program_gives_its_exit_code() =>
        Assert.Equal(3, OperatingSystem.IsWindows() ? await Processes.Exit("cmd", ["/c", "exit 3"]) : await Processes.Exit("sh", ["-c", "exit 3"]));

    static ControlMessage Message(string? line) => JsonSerializer.Deserialize(line!, ControlJson.Default.ControlMessage)!;

    Socket EchoUnix(string path)
    {
        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(4);
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var s = await listener.AcceptAsync(ct);
                    _ = Task.Run(async () =>
                    {
                        using (s)
                        {
                            await s.SendAsync(Encoding.ASCII.GetBytes(await ReadToEnd(s)), ct);
                            s.Shutdown(SocketShutdown.Send);
                        }
                    }, ct);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { }
        }, ct);
        return listener;
    }

    async Task<string> ReadToEnd(Socket socket)
    {
        var buffer = new byte[4096];
        var text = new StringBuilder();
        int n;
        while ((n = await socket.ReceiveAsync(buffer, ct)) > 0) text.Append(Encoding.ASCII.GetString(buffer, 0, n));
        return text.ToString();
    }

    async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) await Task.Delay(50, ct);
    }

    async Task<(Socket Client, Socket Server)> Pair()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var accept = listener.AcceptSocketAsync(ct).AsTask();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, ct);
        var server = await accept;
        listener.Stop();
        return (client, server);
    }
}
