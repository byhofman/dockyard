using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Dockyard.Dashboard.Features.Containers;

public partial class ContainerDetailView : UserControl
{
    public ContainerDetailView() => InitializeComponent();

    async void CopySection(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: InspectSection section } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(section.CopyText);
    }
}
