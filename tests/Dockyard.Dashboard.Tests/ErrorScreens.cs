using System.Net.Sockets;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

// #286: failures as the window shows them, in words.
public sealed class ErrorScreens
{
    static NullReferenceException Bug() => new("Object reference not set to an instance of an object.");

    static Dialog RefusedPull() => new("Pull an image", "", "Pull", _ => throw new HttpRequestException("An error occurred while sending the request.",
        new SocketException((int)SocketError.ConnectionRefused)), fields: [new DialogField("Image") { Text = "contoso/web:1.4" }]);

    static string Timeout() =>
        $"Could not read build contoso-web: {Failures.Explain(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing."), "screenshot")}";

    [Fact]
    public Task A_bug_in_a_toast_points_at_the_log() => HeadlessUi.Run(() =>
    {
        var vm = TestShell.New();
        vm.Notices.ShowError(Failures.Explain(Bug(), "screenshot"));
        var message = Assert.Single(vm.Notices.Toasts).Message;
        Assert.Contains("Something went wrong inside Dockyard. The details are in", message);
        Assert.DoesNotContain("Object reference not set", message);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_refused_connection_in_a_dialog_is_said_in_words() => HeadlessUi.Run(async () =>
    {
        var vm = TestShell.New();
        var dialog = RefusedPull();
        vm.Notices.Open(dialog);
        await dialog.Confirm();
        Assert.Contains("Nothing answered: the connection was refused.", dialog.Error);
        Assert.DoesNotContain("An error occurred while sending the request", dialog.Error);
    });

    [Fact]
    public Task A_timeout_in_a_toast_is_said_in_words() => HeadlessUi.Run(() =>
    {
        var vm = TestShell.New();
        vm.Notices.ShowError(Timeout());
        Assert.StartsWith("Could not read build contoso-web: It did not answer in time.", Assert.Single(vm.Notices.Toasts).Message);
        return Task.CompletedTask;
    });

    [ScreenshotTheory]
    [InlineData("error-toast-bug")]
    [InlineData("error-dialog-refused")]
    [InlineData("error-toast-timeout")]
    public Task Error_screen_renders(string name) => HeadlessUi.Run(async () =>
    {
        var vm = TestShell.New();
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 640 };
        window.Show();
        try
        {
            switch (name)
            {
                case "error-toast-bug": vm.Notices.ShowError(Failures.Explain(Bug(), "screenshot")); break;
                case "error-toast-timeout": vm.Notices.ShowError(Timeout()); break;
                default:
                    var dialog = RefusedPull();
                    vm.Notices.Open(dialog);
                    await dialog.Confirm();
                    break;
            }
            Dispatcher.UIThread.RunJobs();
            Directory.CreateDirectory(ScreenshotTheoryAttribute.Folder!);
            window.CaptureRenderedFrame()?.Save(Path.Combine(ScreenshotTheoryAttribute.Folder!, name + ".png"));
        }
        finally { window.Close(); }
    });
}
