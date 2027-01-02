using System.Security.Cryptography.X509Certificates;
using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Https")]
[Trait("Component", "HostDns")]
public sealed class DeclaredDomainTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    static X509Chain ChainTrusting(X509Certificate2 root, X509Certificate2? intermediate = null)
    {
        var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        if (intermediate is not null) chain.ChainPolicy.ExtraStore.Add(intermediate);
        return chain;
    }

    static bool Validates(PemPair root, PemPair issuer, string name, PemPair? intermediate = null)
    {
        var leaf = LocalCa.Leaf(issuer, Now, [name]);
        using var trusted = X509Certificate2.CreateFromPem(root.Certificate);
        using var middle = intermediate is null ? null : X509Certificate2.CreateFromPem(intermediate.Certificate);
        using var certificate = X509Certificate2.CreateFromPem(leaf.Certificate);
        using var chain = ChainTrusting(trusted, middle);
        return chain.Build(certificate);
    }

    [Fact]
    public void A_domain_root_vouches_for_its_own_domain_only()
    {
        var ca = LocalCa.CreateForDomain("dev.example.com", Now);

        Assert.True(Validates(ca, ca, "shop.dev.example.com"));
        Assert.True(Validates(ca, ca, "dev.example.com"));
        Assert.False(Validates(ca, ca, "www.example.com"));
        Assert.False(Validates(ca, ca, "shop.dockyard.internal"));
        Assert.False(Validates(ca, ca, "notdev.example.com"));
    }

    [Fact]
    public void The_name_constraint_is_critical_and_names_the_domain()
    {
        using var root = X509Certificate2.CreateFromPem(LocalCa.CreateForDomain("dev.example.com", Now).Certificate);
        var constraints = root.Extensions.First(e => e.Oid?.Value == "2.5.29.30");

        Assert.True(constraints.Critical);
        Assert.Contains("dev.example.com", System.Text.Encoding.ASCII.GetString(constraints.RawData));
        Assert.DoesNotContain("dockyard.internal", System.Text.Encoding.ASCII.GetString(constraints.RawData));
        Assert.Equal("Dockyard CA for dev.example.com", root.GetNameInfo(X509NameType.SimpleName, false));
        Assert.Equal(1, root.Extensions.OfType<X509BasicConstraintsExtension>().Single().PathLengthConstraint);
    }

    [Fact]
    public void An_elevated_step_trusts_a_domain_root_only_for_the_domain_it_was_made_for()
    {
        var ca = LocalCa.CreateForDomain("dev.example.com", Now);

        Assert.True(LocalCa.IsDomainRoot(ca.Certificate, "dev.example.com"));
        Assert.False(LocalCa.IsDomainRoot(ca.Certificate, "example.com"));
        Assert.False(LocalCa.IsDomainRoot(LocalCa.Create(Now).Certificate, "dev.example.com"));
        Assert.False(LocalCa.IsConstrainedRoot(ca.Certificate));
    }

    [Fact]
    public void A_cluster_ca_for_a_domain_signs_under_that_domain_and_nothing_else()
    {
        var ca = LocalCa.CreateForDomain("dev.example.com", Now);
        var cluster = LocalCa.ClusterIntermediateForDomain(ca, "kind", "dev.example.com", Now);

        Assert.True(Validates(ca, cluster, "shop.dev.example.com", cluster));
        Assert.False(Validates(ca, cluster, "www.example.com", cluster));
        Assert.False(Validates(ca, cluster, "shop.kind.dockyard.internal", cluster));
    }

    [Theory]
    [InlineData("dev.example.com", null)]
    [InlineData("my-lab.test", null)]
    [InlineData("example", "is not a domain")]
    [InlineData("dev_example.com", "is not a domain")]
    [InlineData("-dev.example.com", "is not a domain")]
    [InlineData("dev..example.com", "is not a domain")]
    [InlineData("dockyard.internal", "Dockyard's own")]
    [InlineData("shop.dockyard.internal", "Dockyard's own")]
    [InlineData("internal", "is not a domain")]
    [InlineData("printer.local", ".local")]
    [InlineData("db.localhost", ".localhost")]
    [InlineData("10.in-addr.arpa", ".arpa")]
    [InlineData("dev.example.com", "declared already", "dev.example.com")]
    [InlineData("shop.dev.example.com", "overlaps dev.example.com", "dev.example.com")]
    [InlineData("example.com", "overlaps dev.example.com", "dev.example.com")]
    [InlineData("other.example.com", null, "dev.example.com")]
    public void A_domain_is_checked_before_anything_is_made(string domain, string? problem, string? declared = null)
    {
        var found = DeclaredDomains.Problem(domain, declared is null ? [] : [declared]);
        if (problem is null) Assert.Null(found);
        else Assert.Contains(problem, found);
    }

    [Fact]
    public void A_domain_is_taken_as_people_type_it()
    {
        Assert.Equal("dev.example.com", DeclaredDomains.Normalize(" Dev.Example.COM. "));
    }

    sealed class FakeDns(bool? zone) : IPublicDns
    {
        public List<string> Asked { get; } = [];
        public Task<bool?> HasZone(string domain, CancellationToken ct)
        {
            Asked.Add(domain);
            return Task.FromResult(zone);
        }
    }

    [Fact]
    public async Task A_domain_that_exists_publicly_is_warned_about()
    {
        var dns = new FakeDns(true);
        var check = await DeclaredDomains.CheckPublic("example.com", dns, TestContext.Current.CancellationToken);

        Assert.True(check.Exists);
        Assert.Contains("exists in public DNS", check.Warning);
        Assert.Equal(["example.com"], dns.Asked);
    }

    [Fact]
    public async Task A_domain_nobody_has_goes_without_a_word_and_one_that_could_not_be_checked_says_so()
    {
        Assert.Equal(new PublicDomainCheck(false, null), await DeclaredDomains.CheckPublic("dev.example.com", new FakeDns(false), TestContext.Current.CancellationToken));

        var unknown = await DeclaredDomains.CheckPublic("dev.example.com", new FakeDns(null), TestContext.Current.CancellationToken);
        Assert.Null(unknown.Exists);
        Assert.Contains("could not be checked", unknown.Warning);
    }

    // A reply to "dev.example.com SOA" with the answer's name as a pointer to the question, as servers send it.
    static byte[] Reply(byte rcode, ushort type, string owner = "dev.example.com", bool pointer = true)
    {
        var query = PublicDns.Query("dev.example.com", type);
        var reply = new List<byte>(query);
        reply[2] = 0x81;
        reply[3] = (byte)(0x80 | rcode);
        if (rcode != 0) return [.. reply];
        reply[7] = 1;
        if (pointer && owner == "dev.example.com") reply.AddRange([0xC0, 12]);
        else
        {
            foreach (var label in owner.Split('.'))
            {
                reply.Add((byte)label.Length);
                reply.AddRange(System.Text.Encoding.ASCII.GetBytes(label));
            }
            reply.Add(0);
        }
        byte[] data = [1, 2, 3, 4];
        reply.AddRange([(byte)(type >> 8), (byte)type, 0, 1, 0, 0, 0, 60, 0, (byte)data.Length, .. data]);
        return [.. reply];
    }

    [Fact]
    public void A_zone_at_the_name_itself_counts_and_one_above_it_does_not()
    {
        Assert.Equal(1, PublicDns.Records(Reply(0, PublicDns.Soa), "dev.example.com", PublicDns.Soa));
        Assert.Equal(1, PublicDns.Records(Reply(0, PublicDns.Ns, pointer: false), "dev.example.com", PublicDns.Ns));
        Assert.Equal(0, PublicDns.Records(Reply(0, PublicDns.Soa, "example.com"), "dev.example.com", PublicDns.Soa));
    }

    [Fact]
    public void Nxdomain_is_an_answer_and_a_failure_is_none()
    {
        Assert.Equal(0, PublicDns.Records(Reply(3, PublicDns.Soa), "dev.example.com", PublicDns.Soa));
        Assert.Null(PublicDns.Records(Reply(2, PublicDns.Soa), "dev.example.com", PublicDns.Soa));
        Assert.Null(PublicDns.Records([1, 2, 3], "dev.example.com", PublicDns.Soa));
        Assert.Null(PublicDns.Records([.. Reply(0, PublicDns.Soa)[..^6]], "dev.example.com", PublicDns.Soa));
    }

    [Fact]
    public void A_reply_to_another_question_or_cut_off_before_its_answer_says_nothing()
    {
        var query = PublicDns.Query("dev.example.com", PublicDns.Soa);
        Assert.True(PublicDns.Answers(query, query));
        Assert.False(PublicDns.Answers([(byte)(query[0] ^ 1), .. query[1..]], query));
        Assert.False(PublicDns.Answers(query.AsSpan(0, 2), query));

        var none = Reply(0, PublicDns.Soa, "example.com");
        none[2] |= 0x02;
        Assert.Null(PublicDns.Records(none, "dev.example.com", PublicDns.Soa));
        var found = Reply(0, PublicDns.Soa);
        found[2] |= 0x02;
        Assert.Equal(1, PublicDns.Records(found, "dev.example.com", PublicDns.Soa));
    }

    [Fact]
    public async Task Declaring_makes_a_constrained_root_hands_it_to_the_host_and_removing_takes_it_away()
    {
        using var settings = new TempSettings();
        var host = new FakeHost();
        try
        {
            await DomainDeclaration.Declare(host, settings.Settings, "Dev.Example.com", _ => { });

            Assert.Equal(["declare dev.example.com constrained"], host.Calls);
            Assert.Equal(["dev.example.com"], settings.Settings.OnDisk().DeclaredDomains);
            var issuers = await DomainDeclaration.Issuers(host, settings.Settings, "kind");
            Assert.Equal("dev.example.com", Assert.Single(issuers).Domain);
            Assert.NotNull(Kind.CertManager.Parse(issuers[0].Pem!));
            await Assert.ThrowsAsync<ArgumentException>(() => DomainDeclaration.Declare(host, settings.Settings, "shop.dev.example.com", _ => { }));

            await DomainDeclaration.Remove(host, settings.Settings, "dev.example.com", _ => { });

            Assert.Equal("remove-domain dev.example.com", host.Calls[^1]);
            Assert.Empty(settings.Settings.OnDisk().DeclaredDomains);
            Assert.False(Directory.Exists(((Hosts.IEngineHost)host).DomainCaDirectory("dev.example.com")));
        }
        finally
        {
            if (Directory.Exists(host.DomainCaRoot)) Directory.Delete(host.DomainCaRoot, recursive: true);
        }
    }

    [Fact]
    public async Task A_declined_approval_leaves_no_root_behind()
    {
        using var settings = new TempSettings();
        var host = new FakeHost { TrustFailure = new InvalidOperationException("Administrator approval was declined") };
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => DomainDeclaration.Declare(host, settings.Settings, "dev.example.com", _ => { }));

            Assert.Empty(settings.Settings.OnDisk().DeclaredDomains);
            Assert.False(File.Exists(DomainDeclaration.CertificateFile(host, "dev.example.com")));
        }
        finally
        {
            if (Directory.Exists(host.DomainCaRoot)) Directory.Delete(host.DomainCaRoot, recursive: true);
        }
    }
}
