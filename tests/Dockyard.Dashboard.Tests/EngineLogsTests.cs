using System.Text;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Logs")]
public sealed class EngineLogsTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("dy-logs").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    string Write(string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    static List<string> Lines(LogsViewModel logs) => logs.Rows.Select(r => r.Line.Text).ToList();

    [Fact]
    public void The_runs_of_the_Mac_s_engine_are_found_newest_first()
    {
        Write("vm-console.log", "");
        Write("vm-console.2.log", "");
        Write("host.log", "");
        var until = new DateTime(2026, 12, 9, 14, 5, 6, DateTimeKind.Local);
        File.SetLastWriteTime(Path.Combine(folder, "vm-console.2.log"), until);

        var found = EngineLogs.OnMac(folder);

        Assert.Equal([("Latest run", true), ("Run until 9 Dec 2026 14:05:06", false), (EngineLogs.HostTitle, true)], found.Select(f => (f.Title, f.IsLive)));
        Assert.Empty(EngineLogs.OnMac(Path.Combine(folder, "none")));
    }

    [Fact]
    public Task Engine_logs_opens_the_latest_run_and_an_earlier_one_can_be_chosen() => HeadlessUi.Run(async () =>
    {
        var setup = new RecordingSetup
        {
            LogFiles = [new("Latest run", Write("a.log", "booted\r\n"), true), new("Run before", Write("b.log", "one\r\nKernel panic - not syncing"), false)],
        };
        var shell = TestShell.New(setup);
        Assert.False(shell.Engine.HasLogs);
        shell.Engine.IsMenuOpen = true;
        Assert.True(shell.Engine.HasLogs);
        shell.Engine.LogsCommand.Execute(null);

        Assert.False(shell.Engine.IsMenuOpen);
        Assert.True(shell.Notices.Activity.IsOpen);
        var logs = shell.Logs.Selected.Logs!;
        await Until(() => logs.Rows.Count == 1);
        Assert.Equal(["booted"], Lines(logs));

        logs.File = setup.LogFiles[1];
        await Until(() => logs.Rows.Count == 2);
        Assert.Equal(["one", "Kernel panic - not syncing"], Lines(logs));

        shell.Engine.LogsCommand.Execute(null);
        Assert.Equal(2, shell.Logs.Tabs.Count);
        Assert.Equal("Latest run", logs.File!.Title);
        logs.Dispose();
    });

    [Fact]
    public Task Without_any_log_the_menu_offers_none() => HeadlessUi.Run(() =>
    {
        var shell = TestShell.New();
        shell.Engine.IsMenuOpen = true;
        Assert.False(shell.Engine.HasLogs);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_log_that_cannot_be_read_says_so_and_can_be_tried_again() => HeadlessUi.Run(async () =>
    {
        var path = Path.Combine(folder, "gone.log");
        var logs = new LogsViewModel();
        logs.Show([new("Run before", path, false)]);
        await Until(() => logs.HasProblem);
        File.WriteAllText(path, "back\n");
        logs.RetryCommand.Execute(null);
        await Until(() => logs.Rows.Count == 1);
        Assert.False(logs.HasProblem);
        logs.Dispose();
    });

    [Fact]
    public async Task A_live_log_is_followed_over_half_lines_and_a_fresh_start()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(TimeSpan.FromSeconds(20));
        var path = Write("live.log", "a long first line\nhalf");
        await using var lines = LogFileReader.Read(path, follow: true, TimeSpan.FromMilliseconds(20), stop.Token).GetAsyncEnumerator(stop.Token);
        async Task<string> Next()
        {
            while (await lines.MoveNextAsync()) if (lines.Current is { } line) return line.Text;
            return "";
        }

        Assert.Equal("a long first line", await Next());
        Assert.True(await lines.MoveNextAsync());
        Assert.Null(lines.Current);
        File.AppendAllText(path, " done\n");
        Assert.Equal("half done", await Next());
        File.WriteAllText(path, "new run\n");
        Assert.Equal("new run", await Next());
    }

    [Fact]
    public async Task Of_a_long_log_the_end_is_read()
    {
        var path = Path.Combine(folder, "long.log");
        await using (var file = File.Create(path))
        {
            file.Write(Encoding.UTF8.GetBytes("the very first line\n"));
            file.Write(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(new string('x', 1023) + "\n", LogFileReader.MaxBytes / 1024))));
        }
        var read = new List<string>();
        await foreach (var line in LogFileReader.Read(path, follow: false, TimeSpan.Zero, TestContext.Current.CancellationToken))
            if (line is { } l) read.Add(l.Text);
        Assert.Equal(LogFileReader.MaxBytes / 1024, read.Count);
        Assert.DoesNotContain("the very first line", read);
    }
}
