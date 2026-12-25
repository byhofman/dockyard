using System.Net;
using System.Net.Sockets;
using System.Text;
using Dockyard.Engine;

namespace Dockyard.Agent.Tests;

/// <summary>When the engine counts as idle, and that its memory is freed once per idle stretch.</summary>
[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "Agent.ResourceSaver")]
public sealed class ResourceSaverTests : IDisposable
{
    const string Token = "0123456789abcdef0123456789abcdef";
    DateTime now = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
    int freed;
    readonly string dir = Directory.CreateTempSubdirectory("dy-rs").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    ResourceSaver Saver(TimeSpan? freeAfter = null) => new(() => now, _ => Task.FromResult(false), () => { freed++; return Task.CompletedTask; }, _ => { })
    {
        FreeAfter = freeAfter ?? TimeSpan.FromMinutes(5),
    };

    [Fact]
    public async Task Memory_is_freed_once_the_engine_has_been_idle_long_enough_and_only_once()
    {
        var saver = Saver();

        now += TimeSpan.FromMinutes(4);
        Assert.False(await saver.FreeIfDue());
        now += TimeSpan.FromMinutes(1);
        Assert.True(await saver.FreeIfDue());
        now += TimeSpan.FromMinutes(30);
        Assert.False(await saver.FreeIfDue());

        Assert.Equal(1, freed);
        Assert.Equal(TimeSpan.FromMinutes(35), saver.Idle);
    }

    [Fact]
    public async Task A_running_container_is_use_and_idle_counts_from_when_the_last_one_stopped()
    {
        var saver = Saver();
        saver.ContainersRun(true);
        now += TimeSpan.FromHours(1);

        Assert.Null(saver.Idle);
        Assert.False(await saver.FreeIfDue());

        saver.ContainersRun(false);
        now += TimeSpan.FromMinutes(3);
        Assert.Equal(TimeSpan.FromMinutes(3), saver.Idle);
        Assert.False(await saver.FreeIfDue());
        now += TimeSpan.FromMinutes(2);
        Assert.True(await saver.FreeIfDue());
    }

    [Fact]
    public async Task Memory_is_freed_again_after_the_engine_was_used_in_between()
    {
        var saver = Saver();
        now += TimeSpan.FromMinutes(5);
        await saver.FreeIfDue();

        using (saver.Command()) now += TimeSpan.FromMinutes(1);
        now += TimeSpan.FromMinutes(5);

        Assert.True(await saver.FreeIfDue());
        Assert.Equal(2, freed);
    }

    // A pull or a build has no container, and can take longer than the idle time.
    [Fact]
    public async Task An_open_docker_command_is_use_until_it_ends()
    {
        var saver = Saver();
        var pull = saver.Command();
        var events = saver.Command();
        now += TimeSpan.FromMinutes(20);
        Assert.Null(saver.Idle);
        Assert.False(await saver.FreeIfDue());

        pull.Dispose();
        pull.Dispose();
        Assert.Null(saver.Idle);
        events.Dispose();
        now += TimeSpan.FromMinutes(1);
        Assert.Equal(TimeSpan.FromMinutes(1), saver.Idle);
    }

    [Fact]
    public async Task Nothing_is_freed_until_the_host_says_when()
    {
        var saver = Saver();
        saver.FreeAfter = null;
        now += TimeSpan.FromDays(1);

        Assert.False(await saver.FreeIfDue());
        Assert.Equal(0, freed);
    }

    [Fact]
    public async Task The_engine_whose_containers_cannot_be_listed_is_not_taken_for_idle()
    {
        var saver = new ResourceSaver(() => now, _ => throw new IOException("no engine"), () => { freed++; return Task.CompletedTask; }, _ => { })
        {
            FreeAfter = TimeSpan.FromMinutes(5),
        };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var running = saver.Run(cts.Token);
        now += TimeSpan.FromHours(1);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Null(saver.Idle);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }

    [Fact]
    public void The_agent_API_takes_when_to_free_and_says_how_long_the_engine_has_been_idle()
    {
        var saver = Saver();
        var table = new DomainTable(() => throw new InvalidOperationException("no engine here"), Path.Combine(dir, "choices.json"), _ => { });
        var api = new AgentApi(table, new DomainProxy(table, _ => { }), saver: saver);
        now += TimeSpan.FromSeconds(90);

        var reply = api.Reply("{\"op\":\"idle\",\"freeAfter\":600}");

        Assert.Equal(90L, reply.IdleSeconds);
        Assert.Equal(TimeSpan.FromMinutes(10), saver.FreeAfter);
        Assert.Null(api.Reply("{\"op\":\"idle\",\"freeAfter\":0}").Error);
        Assert.Null(saver.FreeAfter);
    }

    // The engine stand-in answers with what it received, once the client is done sending.
    async Task Engine(string socket, TaskCompletionSource<string> received, CancellationToken ct)
    {
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(socket));
        listener.Listen(4);
        using var engine = await listener.AcceptAsync(ct);
        var request = new MemoryStream();
        var buffer = new byte[1024];
        int n;
        while ((n = await engine.ReceiveAsync(buffer, ct)) > 0) request.Write(buffer, 0, n);
        received.SetResult(Encoding.ASCII.GetString(request.ToArray()));
        await engine.SendAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray(), ct);
        engine.Shutdown(SocketShutdown.Send);
    }

    [Theory]
    [InlineData("Docker-Client/28.5.1 (windows)", true)]
    [InlineData("Dockyard", false)]
    public async Task A_docker_command_through_the_engine_port_is_use_and_Dockyards_own_apps_are_not(string userAgent, bool use)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), LinuxOnly.UnixSocketEnd);
        var ct = TestContext.Current.CancellationToken;
        var saver = Saver();
        var socket = Path.Combine(dir, "e.sock");
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var engine = Engine(socket, received, ct);
        var table = new DomainTable(() => throw new InvalidOperationException("no engine here"), Path.Combine(dir, "choices.json"), _ => { });
        var listener = WindowsEngine.Listen(IPAddress.Loopback, 0);
        var port = ((IPEndPoint)listener.LocalEndPoint!).Port;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serving = WindowsEngine.Serve(listener, IPAddress.IsLoopback, () => Token, socket, new AgentApi(table, new DomainProxy(table, _ => { })), cts.Token, saver);

        var request = $"GET /v1.47/events HTTP/1.1\r\nHost: docker\r\nUser-Agent: {userAgent}\r\n\r\n";
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        await client.SendAsync(Encoding.ASCII.GetBytes($"{Token} engine {UpstreamFrames.Mark}\n"), ct);
        var accepted = new byte[1];
        Assert.Equal(1, await client.ReceiveAsync(accepted, ct));
        var frame = new byte[UpstreamFrames.HeaderSize + request.Length];
        Encoding.ASCII.GetBytes(request, frame.AsSpan(UpstreamFrames.HeaderSize));
        await client.SendAsync(UpstreamFrames.Seal(frame, request.Length), ct);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (use && saver.Idle is not null && DateTime.UtcNow < deadline) await Task.Delay(20, ct);
        await Task.Delay(100, ct);

        Assert.Equal(use, saver.Idle is null);
        await client.SendAsync(UpstreamFrames.End, ct);
        Assert.Equal(request, await received.Task);
        await engine;
        var buffer = new byte[256];
        while (await client.ReceiveAsync(buffer, ct) > 0) { }
        deadline = DateTime.UtcNow.AddSeconds(5);
        while (saver.Idle is null && DateTime.UtcNow < deadline) await Task.Delay(20, ct);
        Assert.NotNull(saver.Idle);
        cts.Cancel();
        await serving;
    }
}
