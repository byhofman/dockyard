using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Kind;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "CliContext")]
public sealed class CliRunnerTests
{
    // #420: the lines go to the UI thread, and the run ends only after its last line got there, however late the UI thread
    // takes them. Before, compose's failure could miss its own error line and say only "exit code 1".
    [Fact]
    public Task A_run_ends_after_its_last_line_reached_the_ui_thread() => HeadlessUi.Run(async () =>
    {
        if (CliLocator.Locate("docker") is null) { Assert.Skip("No docker CLI"); return; }
        List<string> lines = [];
        string[]? atTheEnd = null;
        var run = Task.Run(() => CliRunner.Run(["--context", "dockyard-test-no-such-context", "ps"], lines.Add))
            .ContinueWith(t => { atTheEnd = [.. lines]; return t.Result; }, TaskContinuationOptions.ExecuteSynchronously);

        // The UI thread takes nothing while docker runs and ends.
        run.Wait(TimeSpan.FromSeconds(5));
        while (!run.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.NotEqual(0, await run);
        Assert.Contains(atTheEnd!, l => l.Contains("dockyard-test-no-such-context"));
    });
}
