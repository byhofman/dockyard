using System.Diagnostics;

namespace Dockyard.Setup.Tests;

// dockyard-init's loop that keeps the agent running in WSL, run with sh and a stand-in agent.
[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "GuestStep")]
public sealed class GuestInitTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-init-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    static string Script()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Dockyard.slnx"))) root = root.Parent;
        return File.ReadAllText(Path.Combine(root!.FullName, "image", "rootfs", "usr", "local", "sbin", "dockyard-init")).ReplaceLineEndings("\n");
    }

    [Fact]
    public void The_agent_s_output_goes_to_its_log_not_to_dev_null()
    {
        var script = Script();
        Assert.Contains("dockyard-agent --mode=wsl >>\"$agent_log\" 2>&1", script);
        Assert.Contains("agent_log=/var/log/dockyard-agent.log", script);
        Assert.DoesNotContain("dockyard-agent --mode=wsl; do sleep 1; done) >/dev/null", script);
    }

    // Setup compares what this records with a new bundle's start-time files, so the two lists are one.
    [Fact]
    public void The_engine_records_exactly_the_start_time_files_as_it_starts()
    {
        var line = Script().Split('\n').Single(l => l.StartsWith("sha256sum ", StringComparison.Ordinal));
        var redirect = line.IndexOf(" > ", StringComparison.Ordinal);
        Assert.Equal(Core.EngineRestartRule.StartTimeFiles.Select(f => f.Path), line["sha256sum ".Length..redirect].Split(' '));
        Assert.StartsWith(Shared.WslPaths.StartedRecord + " ", line[(redirect + 3)..]);
        var script = Script();
        Assert.True(script.IndexOf(line, StringComparison.Ordinal) > script.IndexOf("while pidof dockerd", StringComparison.Ordinal), "a second start must not overwrite the running engine's record");
        Assert.True(script.IndexOf(line, StringComparison.Ordinal) < script.IndexOf("exec dockerd", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_the_engine_records_is_read_back_as_unchanged_for_the_same_files()
    {
        if (OperatingSystem.IsWindows()) return;
        var init = Path.Combine(dir, "init");
        var conf = Path.Combine(dir, "wsl.conf");
        File.WriteAllText(init, "#!/bin/sh\n");
        File.WriteAllText(conf, "[boot]\n");
        var record = Path.Combine(dir, "started");
        using var sh = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", $"sha256sum '{init}' '{conf}' > '{record}'"]))!;
        await sh.WaitForExitAsync(TestContext.Current.CancellationToken);
        var recorded = File.ReadAllText(record).Replace(init, "/usr/local/sbin/dockyard-init").Replace(conf, "/etc/wsl.conf");
        var hashes = new Dictionary<string, string>
        {
            ["/usr/local/sbin/dockyard-init"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(init))),
            ["/etc/wsl.conf"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(conf))),
        };

        Assert.Empty(Core.EngineRestartRule.ChangedSinceStart(hashes, recorded));
        hashes["/etc/wsl.conf"] = "0";
        Assert.Equal(["/etc/wsl.conf"], Core.EngineRestartRule.ChangedSinceStart(hashes, recorded));
    }

    [Fact]
    public async Task An_agent_that_crashes_leaves_why_and_its_exit_code_in_its_log_and_runs_again()
    {
        if (OperatingSystem.IsWindows()) return;
        var log = Path.Combine(dir, "agent.log");
        var runs = Path.Combine(dir, "runs");
        File.WriteAllText(Path.Combine(dir, "dockyard-agent"),
            $"#!/bin/sh\necho run >> '{runs}'\n[ \"$(wc -l < '{runs}')\" -ge 3 ] && exit 0\necho 'port 2375 is taken' >&2\nexit 3\n");
        File.SetUnixFileMode(Path.Combine(dir, "dockyard-agent"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var script = Script();
        var from = script.IndexOf("agent_log=", StringComparison.Ordinal);
        var to = script.IndexOf("mkdir -p /var/log", from, StringComparison.Ordinal);
        var loop = script[from..to].Replace("/var/log/dockyard-agent.log", log) + "keep_agent\n";

        var start = new ProcessStartInfo("/bin/sh", ["-eu", "-c", loop]) { RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["PATH"] = dir + ":/usr/bin:/bin";
        using var sh = Process.Start(start)!;
        await sh.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);

        Assert.Equal(0, sh.ExitCode);
        var text = File.ReadAllText(log);
        Assert.Equal(2, text.Split('\n').Count(l => l == "port 2375 is taken"));
        Assert.Equal(2, text.Split('\n').Count(l => l.StartsWith("dockyard-init: ", StringComparison.Ordinal) && l.EndsWith("dockyard-agent ended with exit code 3; starting it again", StringComparison.Ordinal)));
    }
}
