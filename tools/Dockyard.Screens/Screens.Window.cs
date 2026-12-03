using Avalonia.Controls;
using Avalonia.Headless;
using Dockyard.Dashboard.Common;

namespace Dockyard.Screens;

static partial class Screens
{
    public static double Scale { get; set; } = 1;

    // The computer the screens are drawn on: its title row, catalog, engines and paths. Screens whose name says the
    // platform (setup-*, tools-windows, volume-*, engine-*) keep their own.
    public static HostOs Os { get; set; } = HostOs.MacOS;
    static bool OnWindows => Os == HostOs.Windows;
    static string ToolPath(string name) => OnWindows ? $@"C:\Users\me\AppData\Local\Microsoft\WinGet\Links\{name}.exe" : $"/opt/homebrew/bin/{name}";

    static void Show(Window window)
    {
        window.Show();
        window.SetRenderScaling(Scale);
    }
}
