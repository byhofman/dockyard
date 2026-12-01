using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dockyard.Dashboard.Controls;

// Something that failed where it happened, in the red notice, with Try again when it can be.
sealed class ProblemNotice : Border
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<ProblemNotice, string?>(nameof(Text));
    public static readonly StyledProperty<System.Windows.Input.ICommand?> CommandProperty = AvaloniaProperty.Register<ProblemNotice, System.Windows.Input.ICommand?>(nameof(Command));

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public System.Windows.Input.ICommand? Command { get => GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    protected override Type StyleKeyOverride => typeof(Border);

    readonly SelectableTextBlock text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Button retry = new() { Content = "Try again", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };

    public ProblemNotice()
    {
        Classes.Add("notice");
        Classes.Add("bad");
        retry.Classes.Add("link");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(text);
        Grid.SetColumn(retry, 1);
        row.Children.Add(retry);
        Child = row;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) text.Text = Text;
        else if (change.Property == CommandProperty)
        {
            retry.Command = Command;
            retry.IsVisible = Command is not null;
        }
    }
}
