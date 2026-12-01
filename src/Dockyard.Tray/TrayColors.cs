using Avalonia.Media;

namespace Dockyard.Tray;

// A blue from the logo container's own gradient, amber, grey, the green of the running dot and the update arrow's brighter
// blue, each at least 3:1 on a light and a dark menu bar or taskbar.
static class TrayColors
{
    public static readonly Color Running = Color.Parse("#2E86DA");
    public static readonly Color Stopped = Color.Parse("#8A8A8A");
    public static readonly Color Busy = Color.Parse("#B8800E");
    public static readonly Color RunningDot = Color.Parse("#18924A");
    public static readonly Color Update = Color.Parse("#2D7FF9");
    // The context badge is a filled disc that carries its own contrast: its white letter is at least 4.5:1 on it, whatever bar it sits on.
    public static readonly Color Badge = Color.Parse("#4B5563");
    public static readonly Color BadgeText = Colors.White;

    public static Color For(TrayLevel level) => level switch
    {
        TrayLevel.Busy => Busy,
        TrayLevel.Running => Running,
        _ => Stopped,
    };
}
