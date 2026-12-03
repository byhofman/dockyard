using Avalonia.Controls;
using Avalonia.Headless;

namespace Dockyard.Screens;

static partial class Screens
{
    public static double Scale { get; set; } = 1;

    static void Show(Window window)
    {
        window.Show();
        window.SetRenderScaling(Scale);
    }
}
