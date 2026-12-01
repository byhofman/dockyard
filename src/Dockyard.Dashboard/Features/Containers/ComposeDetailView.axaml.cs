using Avalonia.Controls;

namespace Dockyard.Dashboard.Features.Containers;

public partial class ComposeDetailView : UserControl
{
    public ComposeDetailView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ComposeDetailViewModel detail) detail.PickFile = () => ContainersView.PickComposeFile(this);
        };
    }
}
