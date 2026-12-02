namespace Dockyard.Core;

// dockyard-host's verdict on the Linux engine. One probe that goes unanswered is no verdict: waking from standby, WSL's
// network comes back seconds after the distro does. The pipes close only once the distro is gone, or once the engine has
// stayed silent for SilentFor over at least SilentProbes probes; then the watch attaches again as soon as it answers.
// An engine whose distro is gone without anyone asking it to stop is started again: at once, then after each Backoff wait,
// and after Starts failed starts in a row it stays stopped until someone starts it.
sealed class EngineWatch(IEngineLink link, Func<DateTime> now, Action<string> log)
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan SilentFor = TimeSpan.FromMinutes(1);
    public const int SilentProbes = 3;
    public static readonly TimeSpan[] Backoff = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];
    public static int Starts => Backoff.Length + 1;

    bool wanted;
    int silent;
    DateTime silentSince;
    bool restart;
    int failures;
    DateTime startAt;
    DateTime lostAt;
    volatile EngineRecovery? recovery;

    // Read off the gate: the tray and the dashboard ask while a start holds it.
    public EngineRecovery? Recovery => recovery;

    public void Attached()
    {
        wanted = true;
        silent = 0;
        restart = false;
        failures = 0;
        if (recovery?.State != RecoveryState.Restarted) recovery = null;
    }

    // Asked to stop, or stopped for being idle: nothing to attach again until it is started.
    public void Stopped()
    {
        wanted = false;
        silent = 0;
        restart = false;
        failures = 0;
        recovery = null;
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
            if (wanted)
            {
                Lose("its distro is not running", "starting it again");
                StartAgain();
            }
            else Lose("its distro is not running");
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

    // An engine that was lost gets its pipes back as soon as it answers; one whose distro went away is started again when due.
    public async Task<bool> Recover()
    {
        if (!wanted || link.Attached) return false;
        if (await link.Attach()) return true;
        if (!restart && recovery?.State != RecoveryState.GaveUp && !await link.DistroRuns())
        {
            log("The Linux engine's distro is not running any more: starting it again");
            StartAgain();
        }
        if (!restart || now() < startAt) return false;
        recovery = new(RecoveryState.Starting, $"The Linux engine stopped without being asked; starting it again (try {failures + 1} of {Starts})");
        if (await link.Start() is not { } failure)
        {
            recovery = new(RecoveryState.Restarted, $"The Linux engine stopped without being asked at {lostAt.ToLocalTime():HH:mm}; Dockyard started it again");
            log(recovery.Text);
            return true;
        }
        if (++failures < Starts)
        {
            var wait = Backoff[failures - 1];
            startAt = now() + wait;
            recovery = new(RecoveryState.Starting, $"The Linux engine stopped without being asked and did not start again ({failure}); trying again in {Seconds(wait)}");
            log($"Starting the Linux engine again failed ({failure}); trying again in {Seconds(wait)}");
            return false;
        }
        restart = false;
        recovery = new(RecoveryState.GaveUp, $"The Linux engine stopped without being asked and did not start again after {Starts} tries: {failure}");
        log($"{recovery.Text}. It stays stopped until it is started");
        return false;
    }

    void StartAgain()
    {
        restart = true;
        failures = 0;
        startAt = lostAt = now();
        recovery = new(RecoveryState.Starting, $"The Linux engine stopped without being asked; starting it again (try 1 of {Starts})");
    }

    static string Seconds(TimeSpan wait) => wait.TotalSeconds < 120 ? $"{wait.TotalSeconds:0} seconds" : $"{wait.TotalMinutes:0} minutes";

    void Lose(string why, string then = "its pipes are closed until it answers again")
    {
        silent = 0;
        log($"The Linux engine stopped ({why}): {then}");
        link.Release();
    }
}
