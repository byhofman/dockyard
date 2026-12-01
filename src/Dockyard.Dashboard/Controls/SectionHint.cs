using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dockyard.Dashboard.Controls;

// A section's line on what is missing or what to do, with a link to act on it when there is one.
sealed class SectionHint : StackPanel
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<SectionHint, string?>(nameof(Text));
    public static readonly StyledProperty<string?> LinkTextProperty = AvaloniaProperty.Register<SectionHint, string?>(nameof(LinkText));
    public static readonly StyledProperty<System.Windows.Input.ICommand?> LinkCommandProperty = AvaloniaProperty.Register<SectionHint, System.Windows.Input.ICommand?>(nameof(LinkCommand));

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? LinkText { get => GetValue(LinkTextProperty); set => SetValue(LinkTextProperty, value); }
    public System.Windows.Input.ICommand? LinkCommand { get => GetValue(LinkCommandProperty); set => SetValue(LinkCommandProperty, value); }

    protected override Type StyleKeyOverride => typeof(StackPanel);

    readonly TextBlock text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Button link = new() { IsVisible = false };

    public SectionHint()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 10;
        text.Classes.Add("muted");
        link.Classes.Add("link");
        Children.Add(text);
        Children.Add(link);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) text.Text = Text;
        else if (change.Property == LinkTextProperty || change.Property == LinkCommandProperty)
        {
            link.Content = LinkText;
            link.Command = LinkCommand;
            link.IsVisible = !string.IsNullOrEmpty(LinkText) && LinkCommand is not null;
        }
    }
}
