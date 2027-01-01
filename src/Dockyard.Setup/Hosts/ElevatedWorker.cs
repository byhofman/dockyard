using System.Text;
using Dockyard.Core;

namespace Dockyard.Hosts;

// What the elevated copy of Dockyard does on Windows, as Elevation.Run asked for it.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static class ElevatedWorker
{
    // --source and --assets as setup reads them; the rest of the worker's arguments are its own.
    internal static (ToolSource Source, string? Assets) Options(IReadOnlyList<string> args)
    {
        string? source = null, assets = null;
        for (var i = 0; i < args.Count - 1; i++)
            if (args[i] == "--source") source = args[++i];
            else if (args[i] == "--assets") assets = args[++i];
        List<string> problems = [];
        var parsed = SourceAndAssets.Source(source, problems);
        var folder = SourceAndAssets.Assets(assets, problems);
        if (problems.Count > 0) throw new ArgumentException(string.Join("; ", problems));
        return (parsed ?? ToolSource.PackageManager, folder);
    }

    public static int Run(string[] args)
    {
        string? Opt(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
        string Arg(string name) => Opt(name) ?? throw new ArgumentException($"Missing {name}");
        IReadOnlyCollection<Component> Components(string? names) =>
            names is null ? [] : names.Split(',').Select(n => ComponentIds.Parse(WindowsHost.Catalog, n)).ToList();

        FileStream log;
        try { log = Elevation.OpenCallerLog(Arg("--log")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Nowhere to report to; the caller reads the exit code and says the administrator step failed.
            return 1;
        }
        using var writer = new StreamWriter(log, Encoding.UTF8) { AutoFlush = true };
        void Log(string line) { lock (writer) writer.WriteLine(line); }

        try
        {
            var (source, assets) = Options(args);
            var versions = TargetVersions.Parse(Opt(TargetVersions.Flag));
            var http = Downloads.NewClient();
            var releases = ComponentReleases.For(WindowsVersions.Installed, assets, http, id => versions.GetValueOrDefault(id));
            var pinned = new PinnedDownloads(http);
            var keepPid = int.Parse(Arg("--keep-pid"));
            if (args.Contains("--machine-uninstall"))
            {
                MachineSetup.Uninstall(Log, keepPid, Components(Opt("--keep"))).GetAwaiter().GetResult();
                return 0;
            }
            if (args.Contains("--machine-update"))
            {
                foreach (var name in Arg("--machine-update").Split(','))
                    MachineSetup.Update(releases, pinned, Log, ComponentIds.Parse(WindowsHost.Catalog, name), Opt("--tag"), keepPid, source, versions).GetAwaiter().GetResult();
                return 0;
            }
            if (Opt("--machine-component") is { } component)
            {
                var change = args.SkipWhile(a => a != "--machine-component").Skip(2).First();
                MachineSetup.SetComponent(releases, pinned, Log, ComponentIds.Parse(WindowsHost.Catalog, component), change == "add", Arg("--user-sid"), Arg("--user-name"), source, versions, keepPid).GetAwaiter().GetResult();
                return 0;
            }
            if (Opt("--machine-dashboard") == "update")
            {
                MachineSetup.UpdateDashboard(releases, Log, Opt("--tag"), keepPid).GetAwaiter().GetResult();
                return 0;
            }
            if (Opt("--machine-trust-ca") is { } certificate)
            {
                MachineTrust.TrustCa(Log, MachineTrust.DecodeCertificate(certificate));
                return 0;
            }
            if (Opt("--machine-daemon-json") is { } daemonJson)
            {
                MachineEngine.ApplyDaemonJson(Log, MachineTrust.DecodeCertificate(daemonJson), Arg("--user-sid"), Arg("--user-name")).GetAwaiter().GetResult();
                return 0;
            }
            if (Opt("--machine-declare-domain") is { } declared)
            {
                var declaredCertificate = args.SkipWhile(a => a != "--machine-declare-domain").Skip(2).First();
                MachineTrust.DeclareDomain(Log, declared, MachineTrust.DecodeCertificate(declaredCertificate)).GetAwaiter().GetResult();
                return 0;
            }
            if (Opt("--machine-remove-domain") is { } removed)
            {
                MachineTrust.RemoveDomain(Log, removed).GetAwaiter().GetResult();
                return 0;
            }
            if (args.Contains("--machine-untrust-ca"))
            {
                MachineTrust.UntrustCa(Log);
                return 0;
            }
            if (Opt("--machine-dashboard") is { } dashboard)
            {
                MachineSetup.SetDashboard(releases, Log, dashboard == "add", keepPid).GetAwaiter().GetResult();
                return 0;
            }
            var reboot = MachineSetup.Install(releases, pinned, Log, Arg("--user-sid"), Arg("--user-name"), keepPid, args.Contains("--engine-only"), Components(Opt("--without")), source, Opt("--cli-file"), versions).GetAwaiter().GetResult();
            return reboot ? Elevation.RebootExitCode : 0;
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ErrorLog.For("setup").Explain(ex, "elevated setup"));
            return 1;
        }
    }
}
