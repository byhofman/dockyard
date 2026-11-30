using System.Net;
using System.Net.Sockets;
using Dockyard.Engine;

namespace Dockyard.Core;

// The DNS server Windows' NRPT rules send Dockyard's zones to, answering from the agent's names itself. A name that is
// there is answered from what was fetched a moment ago; one that is not makes it ask again first, so a container that
// just started resolves on the first try.
sealed class DomainResolver(Func<CancellationToken, Task<HostNames?>> fetch, Action<string> log) : IDisposable
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MissRefetchAfter = TimeSpan.FromMilliseconds(250);
    static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(2);
    const int SioUdpConnReset = unchecked((int)0x9800000C);

    readonly SemaphoreSlim fetching = new(1, 1);
    readonly CancellationTokenSource lifetime = new();
    readonly List<Socket> sockets = [];
    NameTable? table;
    bool fetched;
    DateTime fetchedAt = DateTime.MinValue;
    bool failing;

    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    public void Start(IPAddress address, int port = 53)
    {
        try
        {
            var udp = new Socket(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            sockets.Add(udp);
            // Windows reports an ICMP "port unreachable" for an earlier reply as a reset on the next receive, which would
            // end the loop: a client that gave up before its answer came would leave DNS dead until a restart.
            if (OperatingSystem.IsWindows()) udp.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
            udp.Bind(new IPEndPoint(address, port));
            _ = ServeUdp(udp);
        }
        catch (SocketException e) { log($"Container domains: DNS on {address}:{port} is not available ({e.SocketErrorCode})"); }
        try
        {
            var tcp = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            sockets.Add(tcp);
            tcp.Bind(new IPEndPoint(address, port));
            tcp.Listen(32);
            _ = ServeTcp(tcp);
        }
        catch (SocketException e) { log($"Container domains: DNS over TCP on {address}:{port} is not available ({e.SocketErrorCode})"); }
    }

    public IPEndPoint? UdpEndPoint => sockets.FirstOrDefault(s => s.SocketType == SocketType.Dgram)?.LocalEndPoint as IPEndPoint;
    public IPEndPoint? TcpEndPoint => sockets.FirstOrDefault(s => s.SocketType == SocketType.Stream)?.LocalEndPoint as IPEndPoint;

    // Null when the query is no query at all, which is better left unanswered than echoed.
    public async Task<byte[]?> Reply(byte[] query, CancellationToken ct)
    {
        if (DnsMessage.Parse(query) is not { } question) return null;
        if (!DnsMessage.IsStandardQuery(query)) return DnsMessage.Failure(query, question, DnsMessage.NotImplemented);
        if (question.Class != DnsMessage.In) return DnsMessage.Failure(query, question, DnsMessage.Refused);
        if (await Table(fresh: FreshFor, ct) is not { } names) return DnsMessage.Failure(query, question, DnsMessage.ServerFailure);
        var lookup = names.Lookup(question.Name, question.Type);
        if (lookup.Outcome is NameOutcome.NameError or NameOutcome.NotOurs && await Table(fresh: MissRefetchAfter, ct) is { } again)
            lookup = again.Lookup(question.Name, question.Type);
        return lookup.Outcome switch
        {
            NameOutcome.Answer => DnsMessage.Answer(query, question, lookup.Addresses),
            NameOutcome.NoData => DnsMessage.Negative(query, question, DnsMessage.NoError, lookup.Zone!),
            NameOutcome.NameError => DnsMessage.Negative(query, question, DnsMessage.NameError, lookup.Zone!),
            _ => DnsMessage.Failure(query, question, DnsMessage.Refused),
        };
    }

    async Task<NameTable?> Table(TimeSpan fresh, CancellationToken ct)
    {
        if (fetched && Clock() - fetchedAt < (table is null ? MissRefetchAfter : fresh)) return table;
        await fetching.WaitAsync(ct);
        try
        {
            // Another query may have fetched while this one waited.
            if (fetched && Clock() - fetchedAt < (table is null ? MissRefetchAfter : fresh)) return table;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(FetchTimeout);
            HostNames? names;
            try { names = await fetch(timeout.Token); }
            catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException
                                          || e is OperationCanceledException && !ct.IsCancellationRequested)
            {
                if (!failing) log($"Container domains: the engine's names are not available ({e.Message})");
                failing = true;
                names = null;
            }
            if (names is not null && failing)
            {
                log("Container domains: the engine's names are available again");
                failing = false;
            }
            table = names is null ? null : new NameTable(names.Zones, names.Records);
            fetchedAt = Clock();
            fetched = true;
            return table;
        }
        finally { fetching.Release(); }
    }

    async Task ServeUdp(Socket socket)
    {
        var buffer = new byte[4096];
        EndPoint any = new IPEndPoint(socket.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
        try
        {
            while (true)
            {
                SocketReceiveFromResult received;
                try { received = await socket.ReceiveFromAsync(buffer, any, lifetime.Token); }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset) { continue; }
                var query = buffer[..received.ReceivedBytes];
                var client = received.RemoteEndPoint;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        if (await Reply(query, lifetime.Token) is { } reply)
                            await socket.SendToAsync(DnsMessage.ForUdp(reply, DnsMessage.Parse(query)!.Value), client, lifetime.Token);
                    }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException) { }
                });
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException) { }
    }

    async Task ServeTcp(Socket listener)
    {
        try
        {
            while (true)
            {
                var client = await listener.AcceptAsync(lifetime.Token);
                _ = Task.Run(async () =>
                {
                    using var owned = client;
                    try
                    {
                        await using var stream = new NetworkStream(owned);
                        var length = new byte[2];
                        while (true)
                        {
                            await stream.ReadExactlyAsync(length, lifetime.Token);
                            var query = new byte[length[0] << 8 | length[1]];
                            await stream.ReadExactlyAsync(query, lifetime.Token);
                            if (await Reply(query, lifetime.Token) is not { } reply) return;
                            await stream.WriteAsync(new[] { (byte)(reply.Length >> 8), (byte)reply.Length }, lifetime.Token);
                            await stream.WriteAsync(reply, lifetime.Token);
                        }
                    }
                    catch (Exception e) when (e is SocketException or IOException or EndOfStreamException or ObjectDisposedException or OperationCanceledException) { }
                });
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException) { }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        foreach (var socket in sockets) socket.Dispose();
    }
}
