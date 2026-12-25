using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

// #286: failures as the window shows them, in words.
[Trait("Kind", "Unit")]
[Trait("Component", "Notices")]
[Trait("Component", "Failures")]
public sealed class ErrorScreens
{
    static string Timeout() =>
        $"Could not read build contoso-web: {Failures.Explain(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing."), "screenshot")}";

    [Fact]
    public Task A_timeout_in_a_toast_is_said_in_words() => HeadlessUi.Run(() =>
    {
        var vm = TestShell.New();
        vm.Notices.ShowError(Timeout());
        Assert.StartsWith("Could not read build contoso-web: It did not answer in time.", Assert.Single(vm.Notices.Toasts).Message);
        return Task.CompletedTask;
    });
}
