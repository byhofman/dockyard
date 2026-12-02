using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Dockyard.Agent;
using Xunit;
using Dockyard.Engine;

namespace Dockyard.Agent.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Agent.Domains")]
public class DeclaredZoneTests
{
    static readonly DnsView Containers = new("containers", IPAddress.Parse("198.19.250.1"), 53, IPAddress.Parse("198.19.250.1"), [IPAddress.Parse("10.0.0.2")], Recursive: true);
    static readonly DnsView Host = new("host", IPAddress.Loopback, 2353, IPAddress.Parse("127.77.0.1"), [], Recursive: false);

    [Fact]
    public void A_declared_domain_is_a_zone_of_its_own_in_every_view()
    {
        var corefile = ServiceConfig.Corefile([Containers, Host], ["dev.example.com"]);

        Assert.Contains("dev.example.com:53 {\n    bind 198.19.250.1\n    reload 2s\n    file /etc/dockyard/containers.dev.example.com.zone", corefile);
        Assert.Contains("dev.example.com:2353 {\n    bind 127.0.0.1\n    reload 2s\n    file /etc/dockyard/host.dev.example.com.zone", corefile);
        Assert.Contains("file /etc/dockyard/host.zone", corefile);
    }

    [Fact]
    public void A_name_that_does_not_belong_in_corefile_is_left_out()
    {
        var corefile = ServiceConfig.Corefile([Host], ["evil.com {\n forward . 1.1.1.1\n}", "com", "a.dockyard.internal"]);

        Assert.DoesNotContain("evil", corefile);
        Assert.DoesNotContain("com:", corefile.Replace("dockyard.internal:", ""));
    }

    [Fact]
    public void A_declared_zone_holds_only_what_clusters_published_under_it()
    {
        var address = IPAddress.Parse("127.77.0.1");
        var zone = ServiceConfig.Zone(address, ["web.dockyard.internal"], ["dev"], 7,
            [("shop.dev.example.com", address), ("dev.example.com", IPAddress.Parse("172.18.0.5")), ("shop.dockyard.internal", address), ("www.example.com", address)],
            origin: "dev.example.com");

        Assert.StartsWith("$ORIGIN dev.example.com.\n@ 5 IN SOA ns.dockyard.internal. hostmaster.dockyard.internal. 7 ", zone);
        Assert.Contains("@ 5 IN NS ns.dockyard.internal.\n", zone);
        Assert.Contains("\nshop 5 IN A 127.77.0.1\n", zone);
        Assert.Contains("\n@ 5 IN A 172.18.0.5\n", zone);
        Assert.DoesNotContain("web", zone);
        Assert.DoesNotContain("*.dev", zone);
        Assert.DoesNotContain("www", zone);
        Assert.DoesNotContain("\nns 5", zone);
    }

    [Fact]
    public void Published_names_under_a_declared_domain_are_read_and_others_still_left_out()
    {
        static string B64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        var response = new JsonObject
        {
            ["kvs"] = new JsonArray(
                new JsonObject { ["key"] = B64("/dockyard/dev/com/example/dev/shop/1a2b3c4d"), ["value"] = B64("""{"host":"172.18.0.5"}""") },
                new JsonObject { ["key"] = B64("/dockyard/dev/com/example/www/1a2b3c4d"), ["value"] = B64("""{"host":"172.18.0.6"}""") }),
        }.ToJsonString();

        var records = ExternalRecords.Parse(response, ["dev.example.com"]);

        Assert.Equal([new ExternalRecord("dev", "shop.dev.example.com", IPAddress.Parse("172.18.0.5"))], records);
        Assert.Empty(ExternalRecords.Parse(response));
    }

    [Theory]
    [InlineData("dev.example.com", true)]
    [InlineData("a-b.c1.io", true)]
    [InlineData("com", false)]
    [InlineData("dockyard.internal", false)]
    [InlineData("shop.dockyard.internal", false)]
    [InlineData("internal", false)]
    [InlineData("Dev.Example.com", false)]
    [InlineData("-dev.example.com", false)]
    [InlineData("dev..example.com", false)]
    [InlineData("dev.example.com {", false)]
    public void Only_plain_domains_are_declarable(string zone, bool declarable) =>
        Assert.Equal(declarable, DomainNames.IsDeclarable(zone));

    [Fact]
    public void The_agent_keeps_the_declared_domains_and_refuses_a_bad_one()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var choices = Path.Combine(dir, "domain-ports.json");
            var table = new DomainTable(() => throw new InvalidOperationException(), choices, _ => { });
            table.SetZones(["dev.example.com"]);
            Assert.Throws<ArgumentException>(() => table.SetZones(["bad zone"]));

            Assert.Equal(["dev.example.com"], new DomainTable(() => throw new InvalidOperationException(), choices, _ => { }).Zones());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void The_host_gets_each_declared_zone_with_the_records_its_zone_file_holds()
    {
        var address = IPAddress.Parse("127.77.0.1");
        (string, IPAddress)[] published = [("shop.dev.example.com", address), ("dev.example.com", IPAddress.Parse("172.18.0.5")), ("shop.dockyard.internal", address)];
        var zones = ServiceConfig.Zones(["dev.example.com", "bad zone"]);

        var records = ServiceConfig.Records(address, ["web.dockyard.internal"], ["dev"], published, zones);

        Assert.Equal(["dockyard.internal", "dev.example.com"], zones);
        Assert.Equal([
            ("web.dockyard.internal", address),
            ("*.dev.dockyard.internal", address),
            ("shop.dockyard.internal", address),
            ("dev.example.com", IPAddress.Parse("172.18.0.5")),
            ("shop.dev.example.com", address),
        ], records);
        var zoneFile = ServiceConfig.Zone(address, ["web.dockyard.internal"], ["dev"], 1, published, "dev.example.com");
        Assert.Contains("\n@ 5 IN A 172.18.0.5\n", zoneFile);
        Assert.Contains("\nshop 5 IN A 127.77.0.1\n", zoneFile);
    }

    [Fact]
    public void Host_names_list_the_declared_domains_after_dockyard_internal()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var table = new DomainTable(() => throw new InvalidOperationException(), Path.Combine(dir, "domain-ports.json"), _ => { });
            var api = new AgentApi(table, new DomainProxy(table, _ => { }));
            Assert.Null(api.Reply("""{"op":"zones","zones":["dev.example.com"]}""").Error);

            var reply = api.Reply("""{"op":"host-names"}""");

            Assert.Null(reply.Error);
            Assert.Equal(["dockyard.internal", "dev.example.com"], reply.Zones!);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
