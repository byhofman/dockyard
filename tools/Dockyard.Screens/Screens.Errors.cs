using System.Net.Sockets;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Tests;

namespace Dockyard.Screens;

// #286: failures as the window shows them, in words.
static partial class Screens
{
    public static readonly string[] ErrorNames = ["error-toast-bug", "error-dialog-refused", "error-toast-timeout"];

    public static async Task RenderError(string name, string folder)
    {
        var vm = TestShell.New();
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 640 };
        window.Show();
        try
        {
            switch (name)
            {
                case "error-toast-bug": vm.Notices.ShowError(Failures.Explain(new NullReferenceException("Object reference not set to an instance of an object."), "screenshot")); break;
                case "error-toast-timeout": vm.Notices.ShowError($"Could not read build contoso-web: {Failures.Explain(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing."), "screenshot")}"); break;
                default:
                    var dialog = new Dialog("Pull an image", "", "Pull", _ => throw new HttpRequestException("An error occurred while sending the request.",
                        new SocketException((int)SocketError.ConnectionRefused)), fields: [new DialogField("Image") { Text = "contoso/web:1.4" }]);
                    vm.Notices.Open(dialog);
                    await dialog.Confirm();
                    break;
            }
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        finally { window.Close(); }
    }
}
