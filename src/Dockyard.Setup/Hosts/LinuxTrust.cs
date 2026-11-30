using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// Dockyard's local CA in the system's trust store and in this user's browser store.
[SupportedOSPlatform("linux")]
sealed class LinuxTrust(LinuxRoot root)
{
    static string NssDb => Path.Combine(Paths.UserProfile, ".pki", "nssdb");

    public async Task<bool> TrustCa(Action<string> log, string certificateFile)
    {
        try
        {
            // A browser run by this user reads its own store on Linux, where it exists; the system's covers curl and the rest.
            await root.RunSetup(log, "trust-ca", "", certificateFile);
            var nss = NssDb;
            if (Environment.UserName != "root" && Directory.Exists(nss))
                await root.TryRun("certutil", "-d", "sql:" + nss, "-A", "-t", "C,,", "-n", LocalCa.SubjectName, "-i", certificateFile);
            return true;
        }
        catch (InvalidOperationException e)
        {
            log(e.Message);
            return false;
        }
    }

    public async Task UntrustCa(Action<string> log, string certificateFile)
    {
        if (!File.Exists(certificateFile)) return;
        var nss = NssDb;
        if (Directory.Exists(nss)) await root.TryRun("certutil", "-d", "sql:" + nss, "-D", "-n", LocalCa.SubjectName);
        await root.RunSetup(log, "untrust-ca");
    }

    // The routing and the system's trust store in one administrator step; a declined one throws.
    public async Task<bool> DeclareDomain(Action<string> log, string domain, string certificateFile)
    {
        await root.RunSetup(log, "declare-domain", domain, certificateFile);
        var nss = NssDb;
        if (Environment.UserName != "root" && Directory.Exists(nss))
            await root.TryRun("certutil", "-d", "sql:" + nss, "-A", "-t", "C,,", "-n", LocalCa.DomainSubject(domain), "-i", certificateFile);
        return true;
    }

    public async Task RemoveDomain(Action<string> log, string domain)
    {
        await UntrustDomainForUser(domain);
        await root.RunSetup(log, "remove-domain", domain);
    }

    // Uninstall's own step takes every domain out of the system's store; this user's browser store is this user's.
    public async Task UntrustDomainForUser(string domain)
    {
        if (Directory.Exists(NssDb)) await root.TryRun("certutil", "-d", "sql:" + NssDb, "-D", "-n", LocalCa.DomainSubject(domain));
    }
}
