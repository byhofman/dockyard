using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Dockyard.Core;
using Dockyard.Engine;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "HostDns")]
public sealed class HostDnsTests
{
    static readonly IPAddress Proxy = IPAddress.Parse("127.77.0.1");

    static HostNames Names(params (string Name, string Address)[] records) =>
        new(["dockyard.internal"], [.. records.Select(r => new NameRecord { Name = r.Name, Address = r.Address })]);

    static NameTable Table(params (string Name, string Address)[] records)
    {
        var names = Names(records);
        return new NameTable(names.Zones, names.Records);
    }

    internal static byte[] Query(string name, ushort type, ushort id = 0x1234, bool edns = false, ushort klass = DnsMessage.In)
    {
        using var packet = new MemoryStream();
        packet.Write([(byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, (byte)(edns ? 1 : 0)]);
        foreach (var label in name.Split('.'))
        {
            packet.WriteByte((byte)label.Length);
            packet.Write(Encoding.ASCII.GetBytes(label));
        }
        packet.Write([0, (byte)(type >> 8), (byte)type, (byte)(klass >> 8), (byte)klass]);
        // An OPT record, as Windows sends with every query.
        if (edns) packet.Write([0, 0, 41, 0x10, 0x00, 0, 0, 0, 0, 0, 0]);
        return packet.ToArray();
    }

    sealed record Parsed(ushort Id, bool Authoritative, bool Truncated, bool RecursionDesired, int Rcode, List<IPAddress> Answers, List<(string Zone, uint Minimum)> Soa);

    static Parsed Read(byte[] reply)
    {
        var answers = new List<IPAddress>();
        var soa = new List<(string, uint)>();
        var i = DnsMessage.HeaderLength;
        string Name()
        {
            if ((reply[i] & 0xC0) == 0xC0) { i += 2; return "(pointer)"; }
            var labels = new List<string>();
            while (reply[i] != 0)
            {
                labels.Add(Encoding.ASCII.GetString(reply, i + 1, reply[i]));
                i += reply[i] + 1;
            }
            i++;
            return string.Join('.', labels);
        }
        Name();
        i += 4;
        var count = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(6..)) + BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(8..));
        for (var n = 0; n < count; n++)
        {
            var owner = Name();
            var type = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(i..));
            var length = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan((i + 8)..));
            i += 10;
            if (type is DnsMessage.A or DnsMessage.Aaaa) answers.Add(new IPAddress(reply.AsSpan(i, length)));
            if (type == DnsMessage.Soa) soa.Add((owner, BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(i + length - 4, 4))));
            i += length;
        }
        Assert.Equal(reply.Length, i);
        return new Parsed(BinaryPrimitives.ReadUInt16BigEndian(reply), (reply[2] & 0x04) != 0, (reply[2] & 0x02) != 0, (reply[2] & 0x01) != 0, reply[3] & 0x0F, answers, soa);
    }

    [Fact]
    public void Parses_a_question_and_ignores_what_follows_it()
    {
        var question = DnsMessage.Parse(Query("Web.Dockyard.Internal", DnsMessage.A, edns: true))!.Value;

        Assert.Equal(("web.dockyard.internal", DnsMessage.A, DnsMessage.In, (ushort)0x1234, true), (question.Name, question.Type, question.Class, question.Id, question.RecursionDesired));
    }

    public static TheoryData<byte[]> NotQueries => new()
    {
        Array.Empty<byte>(),
        new byte[12],
        // A reply, not a query.
        new byte[] { 0, 1, 0x80, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1 },
        // Two questions.
        new byte[] { 0, 1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1 },
        // A label running past the end.
        new byte[] { 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 9, (byte)'a', 0, 1 },
        // A compression pointer in the question.
        new byte[] { 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0xC0, 12, 0, 1, 0, 1 },
    };

    [Theory]
    [MemberData(nameof(NotQueries))]
    public void What_is_not_one_query_is_not_parsed(byte[] packet) => Assert.Null(DnsMessage.Parse(packet));

    [Fact]
    public void A_name_answers_with_its_address_and_keeps_the_id_and_question()
    {
        var query = Query("web.dockyard.internal", DnsMessage.A, id: 0xBEEF, edns: true);

        var reply = Read(DnsMessage.Answer(query, DnsMessage.Parse(query)!.Value, [Proxy]));

        Assert.Equal((0xBEEF, true, true, 0), (reply.Id, reply.Authoritative, reply.RecursionDesired, reply.Rcode));
        Assert.Equal([Proxy], reply.Answers);
    }

    [Fact]
    public void A_negative_answer_carries_the_zone_with_a_short_minimum()
    {
        var query = Query("gone.dockyard.internal", DnsMessage.A);

        var reply = Read(DnsMessage.Negative(query, DnsMessage.Parse(query)!.Value, DnsMessage.NameError, "dockyard.internal"));

        Assert.Equal((DnsMessage.NameError, true), ((byte)reply.Rcode, reply.Authoritative));
        Assert.Empty(reply.Answers);
        Assert.Equal([("dockyard.internal", DnsMessage.Ttl)], reply.Soa);
    }

    [Fact]
    public void A_reply_too_long_for_udp_is_cut_to_its_question_and_truncated()
    {
        var query = Query("big.dockyard.internal", DnsMessage.A);
        var question = DnsMessage.Parse(query)!.Value;
        var full = DnsMessage.Answer(query, question, [.. Enumerable.Range(1, 40).Select(n => IPAddress.Parse($"10.0.0.{n}"))]);

        var cut = Read(DnsMessage.ForUdp(full, question));

        Assert.True(cut.Truncated);
        Assert.Empty(cut.Answers);
        var small = DnsMessage.Answer(query, question, [Proxy]);
        Assert.Same(small, DnsMessage.ForUdp(small, question));
    }

    [Fact]
    public void Exact_names_win_over_a_cluster_wildcard_which_covers_any_depth()
    {
        var table = Table(("web.dockyard.internal", "127.77.0.1"), ("*.dev.dockyard.internal", "127.77.0.1"), ("api.dev.dockyard.internal", "172.18.0.9"));

        Assert.Equal([Proxy], table.Lookup("WEB.dockyard.internal.", DnsMessage.A).Addresses);
        Assert.Equal([IPAddress.Parse("172.18.0.9")], table.Lookup("api.dev.dockyard.internal", DnsMessage.A).Addresses);
        Assert.Equal([Proxy], table.Lookup("app.dev.dockyard.internal", DnsMessage.A).Addresses);
        Assert.Equal([Proxy], table.Lookup("a.b.dev.dockyard.internal", DnsMessage.A).Addresses);
    }

    [Theory]
    [InlineData("web.dockyard.internal", DnsMessage.Aaaa, (int)NameOutcome.NoData)]
    [InlineData("dockyard.internal", DnsMessage.A, (int)NameOutcome.NoData)]
    [InlineData("dev.dockyard.internal", DnsMessage.A, (int)NameOutcome.NoData)]
    [InlineData("nope.dockyard.internal", DnsMessage.A, (int)NameOutcome.NameError)]
    [InlineData("web.dockyard.internal.evil.com", DnsMessage.A, (int)NameOutcome.NotOurs)]
    [InlineData("xdockyard.internal", DnsMessage.A, (int)NameOutcome.NotOurs)]
    [InlineData("web.dockyard.internal", DnsMessage.Any, (int)NameOutcome.Answer)]
    public void Names_without_an_address_of_the_kind_asked_are_told_apart(string name, ushort type, int outcome)
    {
        var table = Table(("web.dockyard.internal", "127.77.0.1"), ("*.dev.dockyard.internal", "127.77.0.1"));

        Assert.Equal((NameOutcome)outcome, table.Lookup(name, type).Outcome);
    }

    [Fact]
    public void Records_outside_the_zones_or_without_an_address_are_left_out()
    {
        var table = Table(("web.example.com", "127.77.0.1"), ("db.dockyard.internal", "not an address"));

        Assert.Equal(NameOutcome.NotOurs, table.Lookup("web.example.com", DnsMessage.A).Outcome);
        Assert.Equal(NameOutcome.NameError, table.Lookup("db.dockyard.internal", DnsMessage.A).Outcome);
    }

    [Fact]
    public void More_than_one_zone_is_answered_each_from_its_own_names()
    {
        var table = new NameTable(["dockyard.internal", "shop.test"],
            [new NameRecord { Name = "web.shop.test", Address = "127.77.0.1" }, new NameRecord { Name = "web.dockyard.internal", Address = "127.77.0.1" }]);

        Assert.Equal(("shop.test", NameOutcome.Answer), (table.Lookup("web.shop.test", DnsMessage.A).Zone, table.Lookup("web.shop.test", DnsMessage.A).Outcome));
        Assert.Equal("shop.test", table.Lookup("other.shop.test", DnsMessage.A).Zone);
        Assert.Equal(NameOutcome.NameError, table.Lookup("other.shop.test", DnsMessage.A).Outcome);
    }

    sealed class Agent
    {
        public HostNames? Names = HostDnsTests.Names(("web.dockyard.internal", "127.77.0.1"));
        public int Asked;
        public Exception? Fails;

        public Task<HostNames?> Fetch(CancellationToken ct)
        {
            Asked++;
            return Fails is { } e ? Task.FromException<HostNames?>(e) : Task.FromResult(Names);
        }
    }

    static DomainResolver Resolver(Agent agent, Func<DateTime> clock) => new(agent.Fetch, _ => { }) { Clock = clock };

    [Fact]
    public async Task A_known_name_is_answered_from_what_was_fetched_and_an_unknown_one_asks_again_first()
    {
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        var agent = new Agent();
        using var resolver = Resolver(agent, () => now);
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal([Proxy], Read((await resolver.Reply(Query("web.dockyard.internal", DnsMessage.A), ct))!).Answers);
        now += TimeSpan.FromSeconds(1);
        Assert.Equal([Proxy], Read((await resolver.Reply(Query("web.dockyard.internal", DnsMessage.A), ct))!).Answers);
        Assert.Equal(1, agent.Asked);

        agent.Names = Names(("web.dockyard.internal", "127.77.0.1"), ("new.dockyard.internal", "127.77.0.1"));
        Assert.Equal([Proxy], Read((await resolver.Reply(Query("new.dockyard.internal", DnsMessage.A), ct))!).Answers);
        Assert.Equal(2, agent.Asked);
    }

    [Fact]
    public async Task A_name_that_went_away_stops_answering_once_the_names_are_old()
    {
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        var agent = new Agent();
        using var resolver = Resolver(agent, () => now);
        var ct = TestContext.Current.CancellationToken;
        await resolver.Reply(Query("web.dockyard.internal", DnsMessage.A), ct);

        agent.Names = Names();
        now += DomainResolver.FreshFor;

        Assert.Equal(DnsMessage.NameError, Read((await resolver.Reply(Query("web.dockyard.internal", DnsMessage.A), ct))!).Rcode);
    }

    [Fact]
    public async Task Without_the_agent_names_fail_and_other_names_are_refused()
    {
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        var agent = new Agent { Fails = new IOException("The agent next to the engine did not answer") };
        using var resolver = Resolver(agent, () => now);
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(DnsMessage.ServerFailure, Read((await resolver.Reply(Query("web.dockyard.internal", DnsMessage.A), ct))!).Rcode);

        agent.Fails = null;
        now += DomainResolver.MissRefetchAfter;
        Assert.Equal(DnsMessage.NoError, Read((await resolver.Reply(Query("web.dockyard.internal", DnsMessage.A), ct))!).Rcode);
        Assert.Equal(DnsMessage.Refused, Read((await resolver.Reply(Query("example.com", DnsMessage.A), ct))!).Rcode);
        Assert.Equal(DnsMessage.Refused, Read((await resolver.Reply(Query("web.dockyard.internal", DnsMessage.A, klass: 3), ct))!).Rcode);
        Assert.Null(await resolver.Reply([1, 2, 3], ct));
    }

    [Fact]
    public async Task Answers_over_udp_and_tcp_on_its_address()
    {
        var agent = new Agent();
        using var resolver = new DomainResolver(agent.Fetch, _ => { });
        resolver.Start(IPAddress.Loopback, 0);
        var ct = TestContext.Current.CancellationToken;

        using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        await udp.ConnectAsync(resolver.UdpEndPoint!, ct);
        await udp.SendAsync(Query("web.dockyard.internal", DnsMessage.A, edns: true), ct);
        var buffer = new byte[4096];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var n = await udp.ReceiveAsync(buffer, timeout.Token);
        Assert.Equal([Proxy], Read(buffer[..n]).Answers);

        using var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await tcp.ConnectAsync(resolver.TcpEndPoint!, ct);
        await using var stream = new NetworkStream(tcp);
        var query = Query("nope.dockyard.internal", DnsMessage.A);
        await stream.WriteAsync(new[] { (byte)(query.Length >> 8), (byte)query.Length }, timeout.Token);
        await stream.WriteAsync(query, timeout.Token);
        var length = new byte[2];
        await stream.ReadExactlyAsync(length, timeout.Token);
        var reply = new byte[length[0] << 8 | length[1]];
        await stream.ReadExactlyAsync(reply, timeout.Token);
        Assert.Equal(DnsMessage.NameError, Read(reply).Rcode);
    }

    [Fact]
    public void The_nrpt_rule_names_each_zone_the_address_and_dockyards_comment()
    {
        var script = NrptRules.Set(["dockyard.internal", "shop.test"], Proxy);

        Assert.StartsWith("$zones = @('.dockyard.internal', '.shop.test'); ", script);
        Assert.Contains("Get-DnsClientNrptRule | Where-Object { $_.Comment -eq 'Dockyard' -or @($_.Namespace | Where-Object { $zones -contains $_ }).Count -gt 0 } | Remove-DnsClientNrptRule -Force", script);
        Assert.EndsWith("foreach ($zone in $zones) { Add-DnsClientNrptRule -Namespace $zone -NameServers '127.77.0.1' -Comment 'Dockyard' | Out-Null }", script);
        Assert.Equal("$zones = @('.dockyard.internal'); Get-DnsClientNrptRule | Where-Object { $_.Comment -eq 'Dockyard' -or @($_.Namespace | Where-Object { $zones -contains $_ }).Count -gt 0 } | Remove-DnsClientNrptRule -Force",
            NrptRules.Remove(["dockyard.internal"]));
    }

    [Theory]
    [InlineData("dockyard")]
    [InlineData("x'; Remove-Item C:\\ -Recurse; '.test")]
    [InlineData("Shop.Test")]
    [InlineData("-shop.test")]
    [InlineData("shop..test")]
    [InlineData(".shop.test")]
    public void A_zone_that_is_not_a_plain_dns_name_gets_no_rule(string zone) =>
        Assert.Throws<ArgumentException>(() => NrptRules.Set([zone], Proxy));

    [Fact]
    public async Task A_declared_domain_is_answered_from_its_own_records_and_nothing_else()
    {
        var agent = new Agent
        {
            Names = new(["dockyard.internal", "dev.example.com"],
            [
                new NameRecord { Name = "web.dockyard.internal", Address = "127.77.0.1" },
                new NameRecord { Name = "shop.dev.example.com", Address = "127.77.0.1" },
                new NameRecord { Name = "dev.example.com", Address = "172.18.0.5" },
            ]),
        };
        using var resolver = Resolver(agent, () => DateTime.UtcNow);
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal([Proxy], Read((await resolver.Reply(Query("shop.dev.example.com", DnsMessage.A), ct))!).Answers);
        Assert.Equal([IPAddress.Parse("172.18.0.5")], Read((await resolver.Reply(Query("dev.example.com", DnsMessage.A), ct))!).Answers);
        var unknown = Read((await resolver.Reply(Query("www.dev.example.com", DnsMessage.A), ct))!);
        Assert.Equal((DnsMessage.NameError, true), ((byte)unknown.Rcode, unknown.Authoritative));
        Assert.Equal([("dev.example.com", DnsMessage.Ttl)], unknown.Soa);
        Assert.Equal(DnsMessage.Refused, Read((await resolver.Reply(Query("www.example.com", DnsMessage.A), ct))!).Rcode);
    }

    [Fact]
    public void A_declared_domain_gets_a_rule_of_its_own_that_setup_leaves_alone_and_uninstall_removes()
    {
        var declare = NrptRules.Declare("dev.example.com", Proxy);
        var undeclare = NrptRules.Undeclare("dev.example.com");
        var all = NrptRules.RemoveAll(["dockyard.internal"]);

        Assert.Equal("$zones = @('.dev.example.com'); Get-DnsClientNrptRule | Where-Object { $_.Comment -eq 'Dockyard declared domain' -and @($_.Namespace | Where-Object { $zones -contains $_ }).Count -gt 0 } | Remove-DnsClientNrptRule -Force",
            undeclare);
        Assert.StartsWith(undeclare + "; ", declare);
        Assert.EndsWith("if (-not (Get-DnsClientNrptRule | Where-Object { @($_.Namespace | Where-Object { $zones -contains $_ }).Count -gt 0 })) { Add-DnsClientNrptRule -Namespace $zones[0] -NameServers '127.77.0.1' -Comment 'Dockyard declared domain' | Out-Null }", declare);
        Assert.DoesNotContain("Dockyard declared domain", NrptRules.Set(["dockyard.internal"], Proxy));
        Assert.Contains("$_.Comment -eq 'Dockyard' -or $_.Comment -eq 'Dockyard declared domain' -or ", all);
        Assert.Throws<ArgumentException>(() => NrptRules.Declare("x'; Remove-Item C:\\ -Recurse; '.test", Proxy));
        Assert.Throws<ArgumentException>(() => NrptRules.Undeclare("Dev.Example.com"));
    }
}
