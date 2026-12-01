using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

// #286: failures as the window shows them, in words. With DOCKYARD_SCREENSHOTS set they are also saved there.
public sealed class ErrorScreens
{
    static void Capture(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        if (Environment.GetEnvironmentVariable("DOCKYARD_SCREENSHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"));
    }

    static bool Shows(Window window, string text) =>
        window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text, StringComparison.Ordinal) == true);

    [Fact]
    public Task A_bug_in_a_toast_points_at_the_log() => HeadlessUi.Run(() =>
    {
        var vm = new ShellViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 640 };
        window.Show();
        try
        {
            vm.Notices.ShowError(Failures.Explain(new NullReferenceException("Object reference not set to an instance of an object."), "screenshot"));
            Capture(window, "error-toast-bug");

            Assert.True(Shows(window, "Something went wrong inside Dockyard. The details are in"));
            Assert.False(Shows(window, "Object reference not set"));
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_refused_connection_in_a_dialog_is_said_in_words() => HeadlessUi.Run(async () =>
    {
        var vm = new ShellViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 640 };
        window.Show();
        try
        {
            var dialog = new Dialog("Pull an image", "", "Pull", _ => throw new HttpRequestException("An error occurred while sending the request.",
                new SocketException((int)SocketError.ConnectionRefused)), fields: [new DialogField("Image") { Text = "contoso/web:1.4" }]);
            vm.Notices.Open(dialog);
            await dialog.Confirm();
            Capture(window, "error-dialog-refused");

            Assert.True(Shows(window, "Nothing answered: the connection was refused."));
            Assert.False(Shows(window, "An error occurred while sending the request"));
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task A_timeout_in_a_toast_is_said_in_words() => HeadlessUi.Run(() =>
    {
        var vm = new ShellViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 640 };
        window.Show();
        try
        {
            vm.Notices.ShowError($"Could not read build contoso-web: {Failures.Explain(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing."), "screenshot")}");
            Capture(window, "error-toast-timeout");

            Assert.True(Shows(window, "Could not read build contoso-web: It did not answer in time."));
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });
}
