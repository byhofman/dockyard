using Dockyard.Kind;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "ClusterAddons")]
public sealed class CertManagerTests
{
    const string ClusterCa = """
        -----BEGIN CERTIFICATE-----
        AAAA
        -----END CERTIFICATE-----
        -----BEGIN PRIVATE KEY-----
        BBBB
        -----END PRIVATE KEY-----
        -----BEGIN CERTIFICATE-----
        CCCC
        -----END CERTIFICATE-----
        """;

    [Fact]
    public void The_cluster_ca_is_the_chain_and_the_key()
    {
        var (chain, key) = CertManager.Parse(ClusterCa)!.Value;

        Assert.StartsWith("-----BEGIN CERTIFICATE-----\nAAAA", chain);
        Assert.Contains("CCCC", chain);
        Assert.DoesNotContain("BBBB", chain);
        Assert.Contains("BBBB", key);
        Assert.Null(CertManager.Parse("Trusted HTTPS is off"));
    }

    [Fact]
    public void The_issuer_takes_the_chain_from_a_tls_secret()
    {
        var (chain, key) = CertManager.Parse(ClusterCa)!.Value;
        var manifest = CertManager.IssuerManifest(chain, key).Replace("\r\n", "\n");

        Assert.Contains("kind: ClusterIssuer\nmetadata:\n  name: dockyard\nspec:\n  ca:\n    secretName: dockyard-cluster-ca", manifest);
        Assert.Contains("  tls.crt: |\n    -----BEGIN CERTIFICATE-----\n    AAAA\n", manifest);
        Assert.Contains("  tls.key: |\n    -----BEGIN PRIVATE KEY-----\n    BBBB\n", manifest);
        Assert.Contains("cert-manager", ClusterAddons.All.Select(a => a.Release));
    }

    [Fact]
    public void A_declared_domain_gets_an_issuer_and_a_secret_named_after_it()
    {
        var (chain, key) = CertManager.Parse(ClusterCa)!.Value;
        var issuer = CertManager.DomainIssuerName("dev.example.com");
        var manifest = CertManager.IssuerManifest(chain, key, issuer, issuer).Replace("\r\n", "\n");

        Assert.Equal("dockyard-dev.example.com", issuer);
        Assert.Contains("kind: Secret\nmetadata:\n  name: dockyard-dev.example.com\n  namespace: cert-manager", manifest);
        Assert.Contains("kind: ClusterIssuer\nmetadata:\n  name: dockyard-dev.example.com\nspec:\n  ca:\n    secretName: dockyard-dev.example.com", manifest);
    }

    [Fact]
    public void External_dns_publishes_to_dockyard_internal_and_each_declared_domain()
    {
        var manifest = ExternalDns.Manifest("dev", ["dev.example.com", "lab.example.org"]).Replace("\r\n", "\n");

        Assert.Contains("        - --domain-filter=dockyard.internal\n        - --domain-filter=dev.example.com\n        - --domain-filter=lab.example.org\n        - --registry=noop", manifest);
        Assert.Contains("        - --domain-filter=dockyard.internal\n        - --registry=noop", ExternalDns.Manifest("dev").Replace("\r\n", "\n"));
    }
}
