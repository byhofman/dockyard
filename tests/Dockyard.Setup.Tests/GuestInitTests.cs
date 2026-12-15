using System.Diagnostics;

namespace Dockyard.Setup.Tests;

// dockyard-init's loop that keeps the agent running in WSL, run with sh and a stand-in agent.
[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "EngineUpdate")]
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

    [Fact]
    public void Containers_the_user_stopped_are_marked_before_dockerd_starts()
    {
        var script = Script();
        var call = script.IndexOf("\nkeep_stopped /var/lib/docker/containers\n", StringComparison.Ordinal);
        Assert.True(call > script.IndexOf("while pidof dockerd", StringComparison.Ordinal), "a second start must not touch a running engine's containers");
        Assert.True(call < script.IndexOf("exec dockerd", StringComparison.Ordinal));
    }

    // dockerd's config.v2.json, as it writes it: compact, with a label whose value only looks like the flag.
    static string Config(bool manuallyStopped, bool startedBefore = true) =>
        $"{{\"State\":{{\"Running\":false,\"ExitCode\":137}},\"Config\":{{\"Labels\":{{\"note\":\"\\\"HasBeenStartedBefore\\\":true\"}}}}," +
        $"\"HasBeenManuallyStopped\":{(manuallyStopped ? "true" : "false")},\"HasBeenStartedBefore\":{(startedBefore ? "true" : "false")}}}";

    [Fact]
    public async Task A_container_the_user_stopped_is_not_brought_back_and_one_that_ran_is()
    {
        if (OperatingSystem.IsWindows()) return;
        var containers = Directory.CreateDirectory(Path.Combine(dir, "containers")).FullName;
        string Write(string id, string json)
        {
            var file = Path.Combine(Directory.CreateDirectory(Path.Combine(containers, id)).FullName, "config.v2.json");
            File.WriteAllText(file, json);
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return file;
        }
        var stopped = Write("stopped", Config(manuallyStopped: true));
        var ran = Write("ran", Config(manuallyStopped: false));
        var created = Write("created", Config(manuallyStopped: true, startedBefore: false));
        Directory.CreateDirectory(Path.Combine(containers, "no-config"));

        var script = Script();
        var from = script.IndexOf("keep_stopped() {", StringComparison.Ordinal);
        var to = script.IndexOf("\n}\n", from, StringComparison.Ordinal) + 3;
        var start = new ProcessStartInfo("/bin/sh", ["-eu", "-c", script[from..to] + $"keep_stopped '{containers}'\n"]) { RedirectStandardError = true };
        using var sh = Process.Start(start)!;
        await sh.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);

        Assert.Equal(0, sh.ExitCode);
        Assert.Equal(Config(manuallyStopped: true).Replace(",\"HasBeenStartedBefore\":true}", ",\"HasBeenStartedBefore\":false}"), File.ReadAllText(stopped));
        Assert.Contains("\\\"HasBeenStartedBefore\\\":true", File.ReadAllText(stopped));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(stopped));
        Assert.Equal(Config(manuallyStopped: false), File.ReadAllText(ran));
        Assert.Equal(Config(manuallyStopped: true, startedBefore: false), File.ReadAllText(created));
        Assert.Empty(Directory.GetFiles(containers, "*.dockyard", SearchOption.AllDirectories));
    }
}
