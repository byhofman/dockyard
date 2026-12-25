using System.Formats.Asn1;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using Dockyard.Engine;

namespace Dockyard.Core;

// A certificate authority that exists on this device only and can only ever vouch for one name space, so even a stolen
// key could not impersonate any real site. Its key never leaves the host: the agent next to the engine, which any
// privileged container could read, only gets a short-lived certificate for the domains themselves.
static class LocalCa
{
    public const string Zone = DomainNames.Zone;
    public const string SubjectName = "Dockyard Local CA";
    const string NameConstraintsOid = "2.5.29.30";
    const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";
    static readonly TimeSpan CaLifetime = TimeSpan.FromDays(3650);
    public static readonly TimeSpan LeafLifetime = TimeSpan.FromDays(90);

    public static PemPair Create(DateTimeOffset now) => Root(SubjectName, Zone, now);

    // A declared domain's root is its own, constrained to that domain alone, so it goes with the domain and leaves the rest.
    public const string DomainSubjectPrefix = "Dockyard CA for ";
    public static string DomainSubject(string domain) => DomainSubjectPrefix + domain;
    public static PemPair CreateForDomain(string domain, DateTimeOffset now) => Root(DomainSubject(domain), domain, now);

    static PemPair Root(string subject, string zone, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={subject}, O=Dockyard on this device", key, HashAlgorithmName.SHA256);
        // One level below it: the intermediate a cluster's cert-manager signs with.
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 1, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(new X509Extension(NameConstraintsOid, Constraints(zone), critical: true));
        // Windows and NSS take a CA's extended key usage as a limit on what it may vouch for: web servers, not code or mail.
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthOid)], false));
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now + CaLifetime);
        return new PemPair(certificate.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem());
    }

    // A constraint only limits the name forms it lists, so a permitted DNS name alone would leave every IP address open.
    // NameConstraints ::= SEQUENCE { permittedSubtrees [0] { SEQUENCE { base [2] dNSName } },
    //                                excludedSubtrees [1] { SEQUENCE { base [7] 0.0.0.0/0 }, SEQUENCE { base [7] ::/0 } } }
    static byte[] Constraints(string name)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
            using (writer.PushSequence())
                writer.WriteCharacterString(UniversalTagNumber.IA5String, name, new Asn1Tag(TagClass.ContextSpecific, 2));
            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1)))
            {
                foreach (var addressAndMask in new[] { new byte[8], new byte[32] })
                    using (writer.PushSequence())
                        writer.WriteOctetString(addressAndMask, new Asn1Tag(TagClass.ContextSpecific, 7));
            }
        }
        return writer.Encode();
    }

    public static PemPair Leaf(PemPair ca, DateTimeOffset now, string[]? names = null)
    {
        using var authority = X509Certificate2.CreateFromPem(ca.Certificate);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=*.{Zone}", key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        foreach (var name in names ?? [$"*.{Zone}", Zone]) san.AddDnsName(name);
        request.CertificateExtensions.Add(san.Build(critical: true));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, includeKeyIdentifier: true, includeIssuerAndSerial: false));
        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        using var issued = Issue(request, authority, ca.Key, now.AddDays(-1), now + LeafLifetime, serial);
        return new PemPair(issued.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem());
    }

    public static readonly TimeSpan ClusterCaLifetime = TimeSpan.FromDays(365);

    // For one kind cluster's cert-manager: a CA that can only vouch for names under <cluster>.dockyard.internal, so its key
    // in the cluster cannot sign for another cluster or for a container's name, and no CA below it.
    public static PemPair ClusterIntermediate(PemPair ca, string cluster, DateTimeOffset now) =>
        Intermediate(ca, $"{cluster}.{Zone}", $"Dockyard {cluster} cluster CA", now);

    // A declared domain is the user's to publish to from any cluster, so each cluster's CA gets the whole domain.
    public static PemPair ClusterIntermediateForDomain(PemPair ca, string cluster, string domain, DateTimeOffset now) =>
        Intermediate(ca, domain, $"Dockyard {cluster} cluster CA for {domain}", now);

    static PemPair Intermediate(PemPair ca, string name, string subject, DateTimeOffset now)
    {
        using var authority = X509Certificate2.CreateFromPem(ca.Certificate);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={subject}, O=Dockyard on this device", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, includeKeyIdentifier: true, includeIssuerAndSerial: false));
        request.CertificateExtensions.Add(new X509Extension(NameConstraintsOid, Constraints(name), critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthOid)], false));
        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        using var issued = Issue(request, authority, ca.Key, now.AddDays(-1), now + ClusterCaLifetime, serial);
        return new PemPair(issued.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem());
    }

    // Signs with the authority's key itself rather than a certificate that carries it: on macOS such a certificate goes
    // through a keychain, which takes about a second each time.
    static X509Certificate2 Issue(CertificateRequest request, X509Certificate2 authority, string authorityKey, DateTimeOffset notBefore, DateTimeOffset notAfter, byte[] serial)
    {
        if (notAfter > authority.NotAfter) throw new ArgumentException("The certificate would outlive its authority", nameof(notAfter));
        if (notBefore < authority.NotBefore) throw new ArgumentException("The certificate would start before its authority", nameof(notBefore));
        using var key = ECDsa.Create();
        key.ImportFromPem(authorityKey);
        // The key and ca.pem are kept apart (the key in the keychain or under DPAPI), so they can come apart; a certificate
        // signed with the wrong key would never verify.
        if (!key.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(authority.PublicKey.ExportSubjectPublicKeyInfo()))
            throw new CryptographicException("The certificate authority's key does not belong to its certificate");
        return request.Create(authority.SubjectName, X509SignatureGenerator.CreateForECDsa(key), notBefore, notAfter, serial);
    }

    public static string CertificateFile(string directory) => Path.Combine(directory, "ca.pem");

    public static async Task<PemPair?> Load(string directory, ICaKeyStore keys) =>
        File.Exists(CertificateFile(directory)) && await keys.Read() is { } key
            ? new PemPair(await File.ReadAllTextAsync(CertificateFile(directory)), key)
            : null;

    public static Task<PemPair> LoadOrCreate(string directory, ICaKeyStore keys) => LoadOrCreate(directory, keys, () => Create(DateTimeOffset.UtcNow));

    public static async Task<PemPair> LoadOrCreate(string directory, ICaKeyStore keys, Func<PemPair> create)
    {
        if (await Load(directory, keys) is { } existing) return existing;
        var ca = create();
        Directory.CreateDirectory(directory);
        if (OperatingSystem.IsWindows()) OwnerOnly(directory);
        else File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await keys.Write(ca.Key);
        await File.WriteAllTextAsync(CertificateFile(directory), ca.Certificate);
        return ca;
    }

    // What an elevated step adds to the machine's trust store comes in from a less trusted process, so it must be what
    // this code would have made: a root that can only vouch for the one name space.
    public static bool IsConstrainedRoot(string certificatePem) => IsConstrainedRoot(certificatePem, SubjectName, Zone);

    public static bool IsDomainRoot(string certificatePem, string domain) => IsConstrainedRoot(certificatePem, DomainSubject(domain), domain);

    static bool IsConstrainedRoot(string certificatePem, string subject, string zone)
    {
        try
        {
            using var certificate = X509Certificate2.CreateFromPem(certificatePem);
            return certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false) == subject
                && certificate.Extensions[NameConstraintsOid] is { Critical: true } constraint
                && constraint.RawData.AsSpan().SequenceEqual(Constraints(zone))
                && certificate.Extensions.OfType<X509BasicConstraintsExtension>().SingleOrDefault() is { CertificateAuthority: true, HasPathLengthConstraint: true, PathLengthConstraint: 1 }
                && certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().SingleOrDefault() is { } usage
                && usage.EnhancedKeyUsages.Count == 1 && usage.EnhancedKeyUsages[0].Value == ServerAuthOid;
        }
        catch (CryptographicException) { return false; }
    }

    [SupportedOSPlatform("windows")]
    static void OwnerOnly(string directory)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(directory).SetAccessControl(security);
    }

    public static async Task Remove(string directory, ICaKeyStore keys)
    {
        await keys.Delete();
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    public static string Thumbprint(string certificatePem)
    {
        using var certificate = X509Certificate2.CreateFromPem(certificatePem);
        return certificate.Thumbprint;
    }
}
