using System.Net;
using System.Net.Sockets;
using System.Text;
using Dockyard.Engine;

namespace Dockyard.Agent.Tests;

/// <summary>What Windows reaches the WSL engine and the agent API through. Only with the tray's token, and docker exec,
/// attach and run without -d half-close their side once stdin is done, after which the engine writes what the command printed.</summary>
[Trait("Kind", "Integration")]
[Trait("Component", "Agent.WindowsEngine")]
public sealed class WindowsEngineTests : IDisposable
{
    const string Token = "0123456789abcdef0123456789abcdef";
    readonly string dir = Directory.CreateTempSubdirectory("dy-we").FullName;
    readonly AgentApi api = Api();

    static AgentApi Api()
    {
        var table = new DomainTable(() => throw new InvalidOperationException("no engine here"), Path.GetTempFileName(), _ => { });
        return new AgentApi(table, new DomainProxy(table, _ => { }));
    }
    string EngineSocket => Path.Combine(dir, "e.sock");

    public void Dispose() => Directory.Delete(dir, recursive: true);

    // Like dockerd answering an exec: it reads the request to the end, which the client marks with a half-close, then writes.
    async Task FakeEngine(CancellationToken ct)
    {
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(EngineSocket));
        listener.Listen(4);
        using var engine = await listener.AcceptAsync(ct);
        var request = new MemoryStream();
        var buffer = new byte[1024];
        int n;
        while ((n = await engine.ReceiveAsync(buffer, ct)) > 0) request.Write(buffer, 0, n);
        await engine.SendAsync(Encoding.ASCII.GetBytes($"output after '{Encoding.ASCII.GetString(request.ToArray())}'"), ct);
        engine.Shutdown(SocketShutdown.Send);
    }

    (Socket Listener, int Port) Listen()
    {
        var listener = WindowsEngine.Listen(IPAddress.Loopback, 0);
        return (listener, ((IPEndPoint)listener.LocalEndPoint!).Port);
    }

    Task Serve(Socket listener, Func<IPAddress, bool> isWindows, CancellationToken ct) =>
        WindowsEngine.Serve(listener, isWindows, () => Token, EngineSocket, api, ct);

    // As dockyard-host asks: the token and the service, then the request in frames once the agent has taken it.
    static async Task<string> Exchange(int port, string request, CancellationToken ct, string service = "engine")
    {
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        await client.SendAsync(Encoding.ASCII.GetBytes($"{Token} {service} {UpstreamFrames.Mark}\n"), ct);
        var accepted = new byte[1];
        if (await client.ReceiveAsync(accepted, ct) != 1 || accepted[0] != UpstreamFrames.Accepted) return "";
        await client.SendAsync(Frame(request), ct);
        await client.SendAsync(UpstreamFrames.End, ct);
        return await ReadToEnd(client, ct);
    }

    // Whatever bytes Windows sends, with no header of dockyard-host's.
    static async Task<string> Raw(int port, string bytes, CancellationToken ct)
    {
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        await client.SendAsync(Encoding.ASCII.GetBytes(bytes), ct);
        client.Shutdown(SocketShutdown.Send);
        return await ReadToEnd(client, ct);
    }

    static async Task<string> ReadToEnd(Socket client, CancellationToken ct)
    {
        var reply = new MemoryStream();
        var buffer = new byte[1024];
        int n;
        while ((n = await client.ReceiveAsync(buffer, ct)) > 0) reply.Write(buffer, 0, n);
        return Encoding.ASCII.GetString(reply.ToArray());
    }

    [Fact]
    public async Task Only_Windows_is_let_in()
    {
        var ct = TestContext.Current.CancellationToken;
        var (listener, port) = Listen();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serving = Serve(listener, IPAddress.Parse("172.20.0.1").Equals, cts.Token);

        // Closing with the request still unread resets the connection on macOS and Windows and ends it on Linux; either
        // way nothing of the engine's comes back.
        string reply;
        try { reply = await Raw(port, $"{Token} engine {UpstreamFrames.Mark}\nGET /_ping", ct); }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted) { reply = ""; }
        Assert.Equal("", reply);

        cts.Cancel();
        await serving;
    }

    [Theory]
    [InlineData("GET /_ping")]
    [InlineData("ffffffffffffffffffffffffffffffff engine framed\nGET /_ping")]
    [InlineData("0123456789abcdef0123456789abcdef\nGET /_ping")]
    [InlineData("0123456789abcdef0123456789abcdef engine\nGET /_ping")]
    public async Task Windows_without_the_token_gets_nothing(string request)
    {
        var ct = TestContext.Current.CancellationToken;
        var (listener, port) = Listen();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serving = Serve(listener, IPAddress.IsLoopback, cts.Token);

        string reply;
        try { reply = await Raw(port, request, ct); }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted) { reply = ""; }
        Assert.Equal("", reply);

        cts.Cancel();
        await serving;
    }

    [Fact]
    public async Task The_token_also_opens_the_agent_API()
    {
        var ct = TestContext.Current.CancellationToken;
        var (listener, port) = Listen();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serving = Serve(listener, IPAddress.IsLoopback, cts.Token);

        var reply = await Exchange(port, "{\"op\":\"nonsense\"}\n", ct, service: "api");

        Assert.Contains("unknown request", reply);
        cts.Cancel();
        await serving;
    }

    [Theory]
    [InlineData(null, Token)]
    [InlineData("", Token)]
    [InlineData(Token + " engine framed", null)]
    [InlineData(Token + " engine framed", "")]
    [InlineData(Token + " shell framed", Token)]
    [InlineData(Token + " engine", Token)]
    [InlineData(Token + " engine extra", Token)]
    [InlineData(Token + " framed engine", Token)]
    [InlineData("ffffffffffffffffffffffffffffffff engine framed", Token)]
    public void A_header_without_the_right_token_and_a_known_service_is_refused(string? header, string? token) =>
        Assert.Null(WindowsEngine.Admit(header, token));

    [Fact]
    public void The_right_token_admits_the_service_it_names()
    {
        Assert.Equal("engine", WindowsEngine.Admit($"{Token} engine framed", Token));
        Assert.Equal("api", WindowsEngine.Admit($"{Token} api framed", Token));
    }

    // #399: dockyard-host marks the end of what docker sends with the empty frame instead of a half-close, which Windows
    // drops after 120 quiet seconds. The engine still gets its half-close, and the connection to Windows stays open until
    // the engine is done.
    [Fact]
    public async Task A_framed_client_is_told_so_and_the_engine_gets_the_end_as_a_half_close()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), LinuxOnly.UnixSocketEnd);
        var ct = TestContext.Current.CancellationToken;
        var engine = FakeEngine(ct);
        var (listener, port) = Listen();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serving = Serve(listener, IPAddress.IsLoopback, cts.Token);
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(IPAddress.Loopback, port, ct);

        await client.SendAsync(Encoding.ASCII.GetBytes($"{Token} engine framed\n"), ct);
        var accepted = new byte[1];
        await client.ReceiveAsync(accepted, ct);
        await client.SendAsync(Frame("POST /exec/1/"), ct);
        await client.SendAsync(Frame("start"), ct);
        await client.SendAsync(UpstreamFrames.End, ct);
        var reply = new MemoryStream();
        var buffer = new byte[1024];
        int n;
        while ((n = await client.ReceiveAsync(buffer, ct)) > 0) reply.Write(buffer, 0, n);

        Assert.Equal(UpstreamFrames.Accepted, accepted[0]);
        Assert.Equal("output after 'POST /exec/1/start'", Encoding.ASCII.GetString(reply.ToArray()));
        await engine;
        cts.Cancel();
        await serving;
    }

    static byte[] Frame(string text)
    {
        var buffer = new byte[UpstreamFrames.HeaderSize + text.Length];
        Encoding.ASCII.GetBytes(text, buffer.AsSpan(UpstreamFrames.HeaderSize));
        return UpstreamFrames.Seal(buffer, text.Length).ToArray();
    }
}
