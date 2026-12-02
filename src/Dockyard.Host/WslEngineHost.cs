using System.Diagnostics;
using System.Runtime.Versioning;
using Dockyard.Core;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Shared;

namespace Dockyard.Host;

// The Linux engine in WSL as Windows needs it: the process that keeps the distro up, the pipes the docker CLI reaches it
// by, the DNS server and relay for container domains on 127.77.0.1, and published ports on Windows' loopback. Dockyard.Setup sets the
// engine up and asks for it to start or stop; this keeps it running whether the tray or the dashboard is open or not.
[SupportedOSPlatform("windows")]
sealed class WslEngineHost : IEngineLink, IDisposable
{
    readonly Action<string> log;
    readonly EngineWatch watch;
    readonly SemaphoreSlim gate = new(1, 1);
    Process? keepAlive;
    WslEngineRelay? relay;
    DomainRelay? domains;
    DomainResolver? names;
    CancellationTokenSource? ports;
    bool asleep;
    static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(30);

    public WslEngineHost(Action<string> log)
    {
        this.log = log;
        watch = new EngineWatch(this, () => DateTime.UtcNow, log);
    }

    public async Task<string> Handle(HostRequest request)
    {
        if (request == HostRequest.Recovery) return watch.Recovery?.Wire() ?? HostPipe.Ok;
        await gate.WaitAsync();
        try
        {
            return request switch
            {
                HostRequest.Status => await watch.Check() ? HostPipe.Running : HostPipe.Stopped,
                HostRequest.Attach => await Attach() ? HostPipe.Running : HostPipe.Stopped,
                HostRequest.Start => await Start(),
                HostRequest.Stop => await Stop(),
                HostRequest.DomainsOn => StartDomains(),
                HostRequest.DomainsOff => StopDomains(forget: true),
                _ => HostPipe.Error($"unknown request {request}"),
            };
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            return HostPipe.Error(e.Message);
        }
        finally { gate.Release(); }
    }

    bool IEngineLink.Attached => relay is not null && !asleep;

    // A busy engine can miss the quick check.
    bool Answers() => relay is { } active && !asleep && (active.EngineAnswers(300) || active.EngineAnswers(3000));

    bool IEngineLink.Answers() => Answers();

    async Task<bool> IEngineLink.DistroRuns() => DistroRunning(await Run("wsl.exe", "-l", "--running", "-q"));

    static bool DistroRunning(string list) =>
        list.Split('\n').Select(l => l.Trim().Trim('\0')).Contains(WslPaths.DistroName, StringComparer.OrdinalIgnoreCase);

    void IEngineLink.Release() => Release();

    async Task<string?> IEngineLink.Start()
    {
        try { return HostPipe.Failure(await Start()); }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { return e.Message; }
    }

    // An engine that runs already, started before this one or by an older Dockyard, gets its pipes.
    public async Task<bool> Attach()
    {
        if (Answers())
        {
            watch.Attached();
            return true;
        }
        if (!DistroRunning(await Run("wsl.exe", "-l", "--running", "-q"))) return false;
        var ip = await Run("wsl.exe", "-d", WslPaths.DistroName, "-u", "root", "-e", "sh", "-c", "[ -d /sys/class/net/loopback0 ] && echo mirrored || ip -4 -o addr show eth0");
        if (WslEngineGate.AddressFromIp(ip) is not { } address || !WslEngineRelay.Answers(address, EngineEndpoints.WslEnginePort, 500)) return false;
        if (relay is { } kept)
        {
            kept.Gate = address;
            asleep = false;
            FollowPorts();
            watch.Attached();
            log("The Linux engine runs again");
            return true;
        }
        var candidate = new WslEngineRelay(address, WslEngineGate.Token(WslPaths.EngineTokenFile), () => asleep, Wake);
        if (!candidate.Start())
        {
            candidate.Dispose();
            return false;
        }
        relay = candidate;
        FollowPorts();
        watch.Attached();
        log("The Linux engine is reachable from Windows");
        return true;
    }

    async Task<string> Start()
    {
        if (await Attach()) return HostPipe.Ok;
        if (keepAlive is null || keepAlive.HasExited)
        {
            keepAlive?.Dispose();
            keepAlive = Process.Start(new ProcessStartInfo("wsl.exe", ["-d", WslPaths.DistroName, "-u", "root", "--", WslPaths.InitPath])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new InvalidOperationException("Could not start the WSL distro");
        }
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            if (keepAlive.HasExited) return HostPipe.Error($"the {WslPaths.DistroName} distro stopped while starting (exit code {keepAlive.ExitCode})");
            if (await Attach()) return HostPipe.Ok;
            await Task.Delay(1000);
        }
        return HostPipe.Error("the Linux engine did not answer within 90 seconds");
    }

    // Stopped for being idle, the pipes stay, so the next docker command starts it again.
    async Task<string> Stop(bool idle = false)
    {
        watch.Stopped();
        if (keepAlive is { HasExited: false } || Answers())
            await Run("wsl.exe", "-d", WslPaths.DistroName, "-u", "root", "-e", "sh", "-c", WslPaths.StopEngineScript);
        if (idle && relay is not null)
        {
            ports?.Cancel();
            ports = null;
            asleep = true;
        }
        else Release();
        if (keepAlive is { HasExited: false }) keepAlive.Kill(entireProcessTree: true);
        keepAlive?.Dispose();
        keepAlive = null;
        return HostPipe.Ok;
    }

    string StartDomains()
    {
        try { DomainsSwitch.Set(on: true, DomainsSwitch.OffMarker); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"Cannot keep container domains on: {e.Message}"); }
        if (domains is not null) return HostPipe.Ok;
        domains = new DomainRelay(log);
        domains.Start();
        names = new DomainResolver(Names, log);
        names.Start(DomainRelay.Address);
        return HostPipe.Ok;
    }

    // Through this user's own agent pipe, which only answers while the engine is attached.
    async Task<HostNames?> Names(CancellationToken ct) =>
        relay is null ? null : await new AgentClient(DockerEndpoint.Parse(EngineEndpoints.WslAgentHost)).HostNamesAsync(ct);

    string StopDomains(bool forget = false)
    {
        if (forget)
        {
            try { DomainsSwitch.Set(on: false, DomainsSwitch.OffMarker); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"Cannot keep container domains off: {e.Message}"); }
        }
        domains?.Dispose();
        domains = null;
        names?.Dispose();
        names = null;
        return HostPipe.Ok;
    }

    void Release()
    {
        ports?.Cancel();
        ports = null;
        relay?.Dispose();
        relay = null;
        asleep = false;
    }

    async Task<string?> Wake(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (!asleep) return relay is null ? "The Linux engine is stopped" : null;
            log("A docker command starts the Linux engine again");
            var started = await Start();
            return HostPipe.Failure(started);
        }
        finally { gate.Release(); }
    }

    // Asks the agent how long the engine has been idle, telling it when to free memory, and stops the engine once it has
    // been idle for as long as the settings say.
    public async Task WatchIdle(CancellationToken ct)
    {
        var agent = AgentClient.For(DockerEndpoint.Parse(EngineEndpoints.WslEngineHost))!;
        var failures = new FailureStretch(log, "Idle check");
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(IdleCheck, ct);
            await gate.WaitAsync(ct);
            try
            {
                if (relay is null || asleep) continue;
                var wanted = IdleSettings.Read(IdleSettings.SettingsFile);
                var idle = await agent.IdleAsync(wanted.FreeAfter, ct);
                failures.Recovered();
                if (!wanted.StopDue(idle)) continue;
                log($"Idle for {(int)idle!.Value.TotalMinutes} minutes: stopping the Linux engine until the next docker command");
                await Stop(idle: true);
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { failures.Failed(e); }
            finally { gate.Release(); }
        }
    }

    // Probes the attached engine, attaches again to one that was lost once it answers, and starts again one whose distro
    // stopped without being asked.
    public async Task WatchEngine(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(EngineWatch.Every, ct);
            await gate.WaitAsync(ct);
            try
            {
                if (!await watch.Check()) await watch.Recover();
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { log($"Engine watch: {e.Message}"); }
            finally { gate.Release(); }
        }
    }

    void FollowPorts()
    {
        ports?.Cancel();
        ports = new CancellationTokenSource();
        var token = ports.Token;
        _ = Task.Run(() => FollowPortsUntil(token), token);
    }

    async Task FollowPortsUntil(CancellationToken ct)
    {
        using var forwarder = new LoopbackForwarder(log);
        var follower = new PortFollower(() => new DockerClient(DockerEndpoint.Parse(EngineEndpoints.WslEngineHost)), forwarder.Apply, log, TimeSpan.FromSeconds(3));
        await follower.Run(ct);
    }

    static async Task<string> Run(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {exe}");
        var output = process.StandardOutput.ReadToEndAsync();
        await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (await output).Replace("\0", "");
    }

    // Leaving keeps the engine running: dockyard-host stops at logoff, and the next one attaches to it.
    public void Dispose()
    {
        Release();
        StopDomains();
        keepAlive?.Dispose();
    }
}
