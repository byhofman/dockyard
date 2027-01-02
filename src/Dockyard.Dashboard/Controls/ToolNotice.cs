using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dockyard.Dashboard.Controls;

// A warning with the way out of it: a missing tool and Updates & components, the same wherever it shows, or a lost cluster to make again.
sealed class ToolNotice : Border
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<ToolNotice, string?>(nameof(Text));
    public static readonly StyledProperty<System.Windows.Input.ICommand?> CommandProperty = AvaloniaProperty.Register<ToolNotice, System.Windows.Input.ICommand?>(nameof(Command));
    public static readonly StyledProperty<string> LinkTextProperty = AvaloniaProperty.Register<ToolNotice, string>(nameof(LinkText), "Open Updates & components");
    public static readonly StyledProperty<string?> SecondLinkTextProperty = AvaloniaProperty.Register<ToolNotice, string?>(nameof(SecondLinkText));
    public static readonly StyledProperty<System.Windows.Input.ICommand?> SecondCommandProperty = AvaloniaProperty.Register<ToolNotice, System.Windows.Input.ICommand?>(nameof(SecondCommand));

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public System.Windows.Input.ICommand? Command { get => GetValue(CommandProperty); set => SetValue(CommandProperty, value); }
    public string LinkText { get => GetValue(LinkTextProperty); set => SetValue(LinkTextProperty, value); }
    public string? SecondLinkText { get => GetValue(SecondLinkTextProperty); set => SetValue(SecondLinkTextProperty, value); }
    public System.Windows.Input.ICommand? SecondCommand { get => GetValue(SecondCommandProperty); set => SetValue(SecondCommandProperty, value); }

    protected override Type StyleKeyOverride => typeof(Border);

    readonly TextBlock text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Button link = new() { Content = "Open Updates & components", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly Button second = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };

    public ToolNotice()
    {
        Classes.Add("notice");
        link.Classes.Add("link");
        second.Classes.Add("link");
        text.Token(TextBlock.ForegroundProperty, "Warn");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        var icon = new PathIcon { Width = 14, Height = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }.Token(PathIcon.ForegroundProperty, "Warn");
        AttachedToVisualTree += (_, _) => { if (this.FindResource("IconTools") is Geometry g) icon.Data = g; };
        row.Children.Add(icon);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        Grid.SetColumn(link, 2);
        row.Children.Add(link);
        Grid.SetColumn(second, 3);
        row.Children.Add(second);
        Child = row;
        this.Token(BackgroundProperty, "WarnBg");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) text.Text = Text;
        else if (change.Property == CommandProperty)
        {
            link.Command = Command;
            link.IsVisible = Command is not null;
        }
        else if (change.Property == LinkTextProperty) link.Content = LinkText;
        else if (change.Property == SecondLinkTextProperty) second.Content = SecondLinkText;
        else if (change.Property == SecondCommandProperty)
        {
            second.Command = SecondCommand;
            second.IsVisible = SecondCommand is not null;
        }
    }
}
