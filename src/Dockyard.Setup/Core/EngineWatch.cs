namespace Dockyard.Core;

// dockyard-host's verdict on the Linux engine. One probe that goes unanswered is no verdict: waking from standby, WSL's
// network comes back seconds after the distro does. The pipes close only once the distro is gone, or once the engine has
// stayed silent for SilentFor over at least SilentProbes probes; then the watch attaches again as soon as it answers.
sealed class EngineWatch(IEngineLink link, Func<DateTime> now, Action<string> log)
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan SilentFor = TimeSpan.FromMinutes(1);
    public const int SilentProbes = 3;

    bool wanted;
    int silent;
    DateTime silentSince;

    public void Attached()
    {
        wanted = true;
        silent = 0;
    }

    // Asked to stop, or stopped for being idle: nothing to attach again until it is started.
    public void Stopped()
    {
        wanted = false;
        silent = 0;
    }

    // True while the pipes stay open.
    public async Task<bool> Check()
    {
        if (!link.Attached) return false;
        if (link.Answers())
        {
            if (silent > 0) log("The Linux engine answers again");
            silent = 0;
            return true;
        }
        if (!await link.DistroRuns())
        {
            Lose("its distro is not running");
            return false;
        }
        if (silent++ == 0)
        {
            silentSince = now();
            log("The Linux engine does not answer; its pipes stay open while its distro runs");
        }
        if (silent < SilentProbes || now() - silentSince < SilentFor) return true;
        Lose($"silent for {(int)(now() - silentSince).TotalSeconds} seconds");
        return false;
    }

    // An engine that was lost gets its pipes back as soon as it answers.
    public async Task<bool> Recover() => wanted && !link.Attached && await link.Attach();

    void Lose(string why)
    {
        silent = 0;
        log($"The Linux engine stopped ({why}): its pipes are closed until it answers again");
        link.Release();
    }
}
