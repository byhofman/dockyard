using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dockyard.Dashboard.Controls;

// A container's or load balancer's published ports as links to http://127.0.0.1:<port>: the port alone, or the whole URL.
sealed class PortLinks : ItemsControl
{
    public static readonly StyledProperty<bool> ShowUrlProperty = AvaloniaProperty.Register<PortLinks, bool>(nameof(ShowUrl));
    // Opens a port; the section's own, so a failure is said where it happened.
    public static readonly StyledProperty<System.Windows.Input.ICommand?> OpenCommandProperty = AvaloniaProperty.Register<PortLinks, System.Windows.Input.ICommand?>(nameof(OpenCommand));

    public bool ShowUrl { get => GetValue(ShowUrlProperty); set => SetValue(ShowUrlProperty, value); }
    public System.Windows.Input.ICommand? OpenCommand { get => GetValue(OpenCommandProperty); set => SetValue(OpenCommandProperty, value); }

    protected override Type StyleKeyOverride => typeof(ItemsControl);

    public PortLinks()
    {
        VerticalAlignment = VerticalAlignment.Center;
        ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = 10 });
        ItemTemplate = new FuncDataTemplate<Store.PublishedPort>((port, _) =>
        {
            var icon = new PathIcon { Width = 10, Height = 10 };
            if (this.FindResource("IconOpenExternal") is Geometry g) icon.Data = g;
            var text = new TextBlock { Text = ShowUrl ? port.Url : port.HostPort.ToString(CultureInfo.InvariantCulture) };
            if (ShowUrl) text.Classes.Add("mono");
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { text, icon } };
            label.Classes.Add("label");
            var link = new Button { Content = label, CommandParameter = port };
            link.Classes.Add("link");
            ToolTip.SetTip(link, ShowUrl ? port.Text : port.Url);
            link.Click += (_, _) => { if (OpenCommand?.CanExecute(port) == true) OpenCommand.Execute(port); };
            return link;
        });
    }
}
