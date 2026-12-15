using System.Runtime.Versioning;

namespace Dockyard.Core;

// The dedicated Alpine distro that runs the Linux engine on Windows.
[SupportedOSPlatform("windows")]
sealed class WslDistro(ICommandRunner runner, string name = WslDistro.DefaultName)
{
    public const string DefaultName = "dockyard";
    public const string InitPath = "/usr/local/sbin/dockyard-init";
    public const string UpdatePath = "/usr/local/sbin/dockyard-update";
    public const string AgentPath = "/usr/local/sbin/dockyard-agent";
    public const string GuestMarker = "/etc/dockyard-guest";

    public string Name { get; } = name;
    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockyard", "wsl");

    public static async Task<string[]> List(ICommandRunner runner) => Names(await runner.Run("wsl.exe", "-l", "-q"));

    static string[] Names(ShellResult r) =>
        r.ExitCode != 0 ? [] : r.Output.Split('\n').Select(l => l.Trim().Trim('\0')).Where(l => l.Length > 0).ToArray();

    public async Task<bool> Exists() => (await List(runner)).Contains(Name, StringComparer.OrdinalIgnoreCase);

    public async Task Import(string tarball, string? directory = null)
    {
        var dir = directory ?? InstallDir;
        Directory.CreateDirectory(dir);
        await runner.Check("wsl.exe", "--import", Name, dir, tarball, "--version", "2");
    }

    public Task Unregister() => runner.Check("wsl.exe", "--unregister", Name);

    public string[] KeepAliveArgs(string? tcp = null) => tcp is null
        ? ["-d", Name, "-u", "root", "--", InitPath]
        : ["-d", Name, "-u", "root", "--", "env", $"DOCKYARD_TCP={tcp}", InitPath];

    // Asked of the distro itself, without booting it: dockyard-host is not always there to ask, as in setup, which replaces
    // it while the engine keeps running.
    public async Task<bool> EngineRuns() =>
        Names(await runner.Run("wsl.exe", "-l", "--running", "-q")).Contains(Name, StringComparer.OrdinalIgnoreCase)
        && (await runner.Run("wsl.exe", "-d", Name, "-u", "root", "--", "pidof", "dockerd")).ExitCode == 0;

    public Task<ShellResult> StopEngine() => runner.Run("wsl.exe", "-d", Name, "-u", "root", "-e", "sh", "-c", Shared.WslPaths.StopEngineScript);

    public const string ReleaseFile = "/etc/" + EngineRelease.File;

    // The engine release the distro's Dockyard part is from: the image's, or the last engine update's.
    public async Task<SemVer?> EngineVersion()
    {
        var r = await runner.Run("wsl.exe", "-d", Name, "-u", "root", "--", "cat", ReleaseFile);
        return r.ExitCode == 0 ? EngineRelease.Version(r.Output) : null;
    }

    public async Task<SemVer?> DockerVersion()
    {
        var r = await runner.Run("wsl.exe", "-d", Name, "-u", "root", "--", "cat", ReleaseFile);
        if (r.ExitCode != 0) return null;
        var line = r.Output.Split('\n').FirstOrDefault(l => l.StartsWith("DOCKER_VERSION=", StringComparison.Ordinal));
        return line is null ? null : Version.TryParse(line["DOCKER_VERSION=".Length..].Trim(), out var v) ? v : null;
    }

    // The image is only imported once, so every later engine release reaches the distro from here, as its guest bundle.
    // A bundle that is already there is left alone, by its hash.
    // A running engine is compared with what it started with, so one that missed a restart before still gets it.
    // Returns what the running engine needs now; the caller restarts the engine, the agent is restarted here. The release
    // goes in the VERSION line of the distro's dockyard-release, which keeps its DOCKER_VERSION.
    public async Task<GuestRestart> ApplyGuest(Stream bundle, SemVer version, Action<string> log)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"dockyard-guest-{Guid.NewGuid():N}.tar.gz");
        await using (var file = File.Create(temp)) await bundle.CopyToAsync(file);
        try
        {
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(temp)));
            Dictionary<string, string> incoming;
            await using (var read = File.OpenRead(temp)) incoming = await GuestBundle.FileHashes(read);
            var current = await runner.Run("wsl.exe", "-d", Name, "-u", "root", "--", "cat", GuestMarker);
            var changed = !(current.ExitCode == 0 && current.Output.Trim() == hash);
            var started = await runner.Run("wsl.exe", "-d", Name, "-u", "root", "-e", "sh", "-c", Shared.WslPaths.EngineStartedScript);
            var runs = started.ExitCode == 0 && started.Output.StartsWith(Shared.WslPaths.EngineRuns, StringComparison.Ordinal);
            var record = runs ? started.Output[Shared.WslPaths.EngineRuns.Length..].Trim() : "";
            var sinceStart = runs ? EngineRestartRule.ChangedSinceStart(incoming, record.Length == 0 ? null : record) : [];
            var restart = EngineRestartRule.For(runs, startTimeChanged: sinceStart.Count > 0, agentChanged: changed);
            if (changed)
            {
                var path = await ToLinuxPath(temp);
                await runner.Check("wsl.exe", "-d", Name, "-u", "root", "-e", "sh", "-c",
                    $"mkdir -p /etc/docker && tar -xzf {Shell.ShQuote(path)} -C / && chmod 0755 {InitPath} {UpdatePath} {AgentPath} && echo {hash} > {GuestMarker}" +
                    // KILL, not TERM: dockyard-init brings a running agent back on its new binary only after a non-zero exit.
                    (restart == GuestRestart.Agent ? " && { pid=$(pidof dockyard-agent) && kill -KILL $pid; true; }" : ""));
                log("Linux engine: Dockyard's part is up to date");
            }
            await runner.Check("wsl.exe", "-d", Name, "-u", "root", "-e", "sh", "-c",
                $"sed -i 's/^VERSION=.*/VERSION={version}/' {ReleaseFile} && grep -q '^VERSION=' {ReleaseFile} || echo VERSION={version} >> {ReleaseFile}");
            if (restart == GuestRestart.Engine) log(EngineRestartRule.EngineReason(sinceStart));
            return restart;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    // Everything in the distro ends, so the next start also boots it on the wsl.conf it has now.
    public Task Terminate() => runner.Check("wsl.exe", "--terminate", Name);

    // Asked the way the agent reaches Windows (WslHost.Address): by loopback when networking is mirrored, else by the gateway.
    // Separate commands, because wsl.exe hands its command line to a shell first, which would expand any $ in it.
    public async Task<bool> ReachesHostPort(int port)
    {
        var mirrored = (await runner.Run("wsl.exe", "-d", Name, "-u", "root", "--", "test", "-d", "/sys/class/net/loopback0")).ExitCode == 0;
        var host = mirrored ? "127.0.0.1" : DefaultGateway((await runner.Run("wsl.exe", "-d", Name, "-u", "root", "--", "ip", "route", "show", "default")).Output);
        return host is not null && (await runner.Run("wsl.exe", "-d", Name, "-u", "root", "--", "nc", "-z", "-w", "3", host, port.ToString())).ExitCode == 0;
    }

    // Output of `ip route show default`: "default via 172.20.0.1 dev eth0 ...".
    public static string? DefaultGateway(string route)
    {
        var words = route.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var via = Array.IndexOf(words, "via");
        return via >= 0 && via + 1 < words.Length ? words[via + 1] : null;
    }

    // Readable by root alone with secret, which is everyone who could run the engine anyway.
    // docker compose with COMPOSE_CONVERT_WINDOWS_PATHS turns C:\x into /c/x, so each drive needs /<letter>. A bind mount
    // of a /c/... the engine did not have yet made docker create empty folders there; only those give way to the link.
    public const string DriveLinksScript =
        "for m in /mnt/?; do [ -d \"$m\" ] || continue; d=\"/${m#/mnt/}\"; [ -L \"$d\" ] && continue; " +
        "[ -d \"$d\" ] && find \"$d\" -depth -type d -empty -delete 2>/dev/null; [ -e \"$d\" ] || ln -s \"$m\" \"$d\"; done";

    public Task<ShellResult> LinkDrives() => runner.Run("wsl.exe", "-d", Name, "-u", "root", "-e", "sh", "-c", DriveLinksScript);

    public async Task WriteFile(string path, string content, bool secret = false)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(temp, content);
        try
        {
            var mode = secret ? "0600" : "0644";
            await runner.Check("wsl.exe", "-d", Name, "-u", "root", "-e", "sh", "-c", $"mkdir -p \"$(dirname {Shell.ShQuote(path)})\" && install -m {mode} {Shell.ShQuote(await ToLinuxPath(temp))} {Shell.ShQuote(path)}");
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public async Task<string> ToLinuxPath(string windowsPath) =>
        (await runner.Check("wsl.exe", "-d", Name, "-u", "root", "--", "wslpath", "-a", windowsPath.Replace('\\', '/'))).Trim();

    public async Task<string> Update(string dockerTgz, string? pluginsDir)
    {
        List<string> args = ["-d", Name, "-u", "root", "--", UpdatePath, await ToLinuxPath(dockerTgz)];
        if (pluginsDir is not null) args.Add(await ToLinuxPath(pluginsDir));
        return (await runner.Check("wsl.exe", [.. args])).Trim();
    }
}
