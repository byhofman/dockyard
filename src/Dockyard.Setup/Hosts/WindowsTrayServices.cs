using System.Runtime.Versioning;
using Dockyard.Core;
using Dockyard.Shared;

namespace Dockyard.Hosts;

// What has to run on Windows itself (the engine's pipes, published ports on loopback, the relay for container domains)
// runs in dockyard-host: Dockyard.Setup only asks for it.
[SupportedOSPlatform("windows")]
sealed class WindowsTrayServices
{
    public bool Started { get; private set; }

    public void Start(bool linuxEngineWanted, Func<Task<bool>> relayToEngine, Action<string> warn)
    {
        if (Started) return;
        Started = true;
        if (!linuxEngineWanted) return;
        // An engine that runs already, for example from before this process started, is attached by dockyard-host.
        _ = Task.Run(relayToEngine);
        _ = Task.Run(async () =>
        {
            try { await StartDomainRelay(); }
            catch (InvalidOperationException e) { warn(e.Message); }
        });
    }

    public static async Task StartDomainRelay(string? pipe = null)
    {
        if (!await WslEngine.EnsureHost(pipe))
            throw new InvalidOperationException($"Container domains are off: {Paths.HostExe} is not installed or does not start; run dockyard setup again");
        if (HostPipe.Failure(await HostPipe.Ask(HostRequest.DomainsOn, TimeSpan.FromSeconds(10), pipe)) is { } failure)
            throw new InvalidOperationException($"Container domains are off: {failure}");
    }

    // Without dockyard-host there is no relay to switch off.
    public static async Task StopDomainRelay(string? pipe = null)
    {
        if (!HostPipe.Listens(pipe)) return;
        if (HostPipe.Failure(await HostPipe.Ask(HostRequest.DomainsOff, TimeSpan.FromSeconds(10), pipe)) is { } failure)
            throw new InvalidOperationException($"Container domains may still answer on {DomainRelay.Address}: {failure}");
    }
}
