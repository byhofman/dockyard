using Avalonia.Controls;

namespace Dockyard.Dashboard.Features.Setup;

public partial class ToolsView : UserControl
{
    public ToolsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Progress.Height = ProgressHeight(e.NewSize.Height);
    }

    // A run's lines take a share of the page, so on a short window the components stay in view under them.
    internal static double ProgressHeight(double page) => Math.Clamp(page * 0.3, 90, 150);
}
