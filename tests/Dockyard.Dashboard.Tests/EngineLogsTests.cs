using System.Text;
using Dockyard.Dashboard.Parts.Logs;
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
        logs.Show(() => [new("Run before", path, false)]);
        await Until(() => logs.HasProblem);
        File.WriteAllText(path, "back\n");
        logs.RetryCommand.Execute(null);
        await Until(() => logs.Rows.Count == 1);
        Assert.False(logs.HasProblem);
        logs.Dispose();
    });

    [Fact]
    public Task A_run_is_found_under_its_new_name_after_the_engine_started_again() => HeadlessUi.Run(async () =>
    {
        string crashed = Write("0.log", "crashed\n"), older = Write("1.log", "older\n");
        IReadOnlyList<EngineLogFile> now = [new("Latest run", crashed, false), new("Run until May", older, false)];
        var logs = new LogsViewModel();
        logs.Show(() => now);
        await Until(() => logs.Rows.Count == 1);

        now = [new("Latest run", Write("new.log", "new\n"), false), new("Run until June", crashed, false), new("Run until May", Write("2.log", "moved\n"), false)];
        logs.RefreshFiles();
        Assert.Equal(["crashed"], Lines(logs));
        logs.File = logs.Files.Single(f => f.Title == "Run until May");
        await Until(() => logs.Rows.Count == 1);
        Assert.Equal(["moved"], Lines(logs));
        logs.Dispose();
    });

    [Fact]
    public Task Every_line_of_a_long_log_file_is_shown_and_found() => HeadlessUi.Run(async () =>
    {
        var path = Write("long.log", "BUG: the first error\n" + string.Concat(Enumerable.Repeat("trace\n", LogBuffer.Streamed * 3)));
        var logs = new LogsViewModel();
        logs.Show(() => [new("Run before", path, false)]);
        await Until(() => logs.Rows.Count == LogBuffer.Streamed * 3 + 1);
        logs.Search = "bug:";
        Assert.Equal(["BUG: the first error"], Lines(logs));
        logs.Dispose();
    });

    [Fact]
    public async Task A_line_cut_off_by_a_restart_stays_apart_from_the_new_run_s_first_also_while_the_engine_writes()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(TimeSpan.FromSeconds(20));
        var path = Path.Combine(folder, "live.log");
        await using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        writer.Write("a long line before\nBUG: una"u8);
        writer.Flush();
        await using var lines = LogFileReader.Read(path, follow: true, TimeSpan.FromMilliseconds(1), stop.Token).GetAsyncEnumerator(stop.Token);
        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("a long line before", lines.Current!.Text);
        Assert.True(await lines.MoveNextAsync());
        Assert.Null(lines.Current);

        writer.SetLength(0);
        writer.Write("Booting\n"u8);
        writer.Flush();

        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("BUG: una", lines.Current!.Text);
        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("Booting", lines.Current!.Text);
    }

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
