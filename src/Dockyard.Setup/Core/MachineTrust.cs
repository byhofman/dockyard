using System.Security.Cryptography.X509Certificates;

namespace Dockyard.Core;

// Dockyard's local CA in the machine's root store. Runs elevated.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static class MachineTrust
{
    public static string EncodeCertificate(string pem) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(pem));
    public static string DecodeCertificate(string encoded) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded));

    public static void TrustCa(Action<string> log, string certificatePem)
    {
        if (!LocalCa.IsConstrainedRoot(certificatePem)) throw new InvalidOperationException("That is not Dockyard's certificate, so it was not trusted");
        using var certificate = X509Certificate2.CreateFromPem(certificatePem);
        using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        store.Add(certificate);
        log("Windows trusts Dockyard's certificate, for names under dockyard.internal only");
    }

    public static void UntrustCa(Action<string> log)
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        var removed = 0;
        foreach (var certificate in store.Certificates.Find(X509FindType.FindBySubjectName, LocalCa.SubjectName, validOnly: false))
        {
            store.Remove(certificate);
            removed++;
        }
        if (removed > 0) log("Dockyard's certificate is out of Windows' trust store");
    }

    // The domain and the certificate come from a less trusted process, so both are checked as the unelevated side did.
    public static async Task DeclareDomain(Action<string> log, string domain, string certificatePem)
    {
        if (DeclaredDomains.Problem(domain, []) is { } problem) throw new InvalidOperationException(problem);
        if (!LocalCa.IsDomainRoot(certificatePem, domain)) throw new InvalidOperationException($"That is not Dockyard's certificate for {domain}, so it was not trusted");
        await MachineSetup.RouteDeclaredDomain(log, domain);
        using var certificate = X509Certificate2.CreateFromPem(certificatePem);
        using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        store.Add(certificate);
        log($"Windows trusts Dockyard's certificate for {domain}, for names under {domain} only");
    }

    public static async Task RemoveDomain(Action<string> log, string domain)
    {
        if (DeclaredDomains.Problem(domain, []) is { } problem) throw new InvalidOperationException(problem);
        if (Untrust(certificate => certificate.GetNameInfo(X509NameType.SimpleName, false) == LocalCa.DomainSubject(domain)) > 0)
            log($"Dockyard's certificate for {domain} is out of Windows' trust store");
        await MachineSetup.UnrouteDeclaredDomain(domain);
    }

    public static void UntrustDomains(Action<string> log)
    {
        if (Untrust(certificate => certificate.GetNameInfo(X509NameType.SimpleName, false).StartsWith(LocalCa.DomainSubjectPrefix, StringComparison.Ordinal)) > 0)
            log("Dockyard's certificates for declared domains are out of Windows' trust store");
    }

    static int Untrust(Func<X509Certificate2, bool> which)
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        var removed = 0;
        foreach (var certificate in store.Certificates.Find(X509FindType.FindBySubjectName, LocalCa.DomainSubjectPrefix.TrimEnd(), validOnly: false).Where(which))
        {
            store.Remove(certificate);
            removed++;
        }
        return removed;
    }
}
