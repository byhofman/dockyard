using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dockyard.Dashboard.Controls;

// What a section shows with nothing in it: its icon, large and muted, an optional title, a line on what to do, and up to
// two buttons that do it, the first of them the primary one.
sealed class EmptyState : StackPanel
{
    public static readonly StyledProperty<string?> IconProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Icon));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Text));
    public static readonly StyledProperty<string?> ActionTextProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(ActionText));
    public static readonly StyledProperty<System.Windows.Input.ICommand?> CommandProperty = AvaloniaProperty.Register<EmptyState, System.Windows.Input.ICommand?>(nameof(Command));
    public static readonly StyledProperty<bool> CanActProperty = AvaloniaProperty.Register<EmptyState, bool>(nameof(CanAct), true);
    public static readonly StyledProperty<string?> SecondActionTextProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(SecondActionText));
    public static readonly StyledProperty<System.Windows.Input.ICommand?> SecondCommandProperty = AvaloniaProperty.Register<EmptyState, System.Windows.Input.ICommand?>(nameof(SecondCommand));

    public string? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? ActionText { get => GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }
    public System.Windows.Input.ICommand? Command { get => GetValue(CommandProperty); set => SetValue(CommandProperty, value); }
    // Whether the first button is shown: some actions are only there in some states.
    public bool CanAct { get => GetValue(CanActProperty); set => SetValue(CanActProperty, value); }
    public string? SecondActionText { get => GetValue(SecondActionTextProperty); set => SetValue(SecondActionTextProperty, value); }
    public System.Windows.Input.ICommand? SecondCommand { get => GetValue(SecondCommandProperty); set => SetValue(SecondCommandProperty, value); }

    protected override Type StyleKeyOverride => typeof(StackPanel);

    readonly PathIcon icon = new() { Width = 40, Height = 40, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock title = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, IsVisible = false };
    readonly TextBlock text = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    readonly Button action = new() { IsVisible = false };
    readonly Button second = new() { IsVisible = false };
    readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };

    public EmptyState()
    {
        Spacing = 10;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        MaxWidth = 460;
        title.Classes.Add("title");
        text.Classes.Add("muted");
        action.Classes.Add("primary");
        icon.Token(PathIcon.ForegroundProperty, "Muted");
        actions.Children.Add(action);
        actions.Children.Add(second);
        Children.Add(icon);
        Children.Add(title);
        Children.Add(text);
        Children.Add(actions);
        AttachedToVisualTree += (_, _) =>
        {
            if (Icon is { } key) icon.Data = this.FindResource(key) as Geometry;
        };
    }

    void ShowActions()
    {
        action.Content = ActionText;
        action.Command = Command;
        action.IsVisible = CanAct && !string.IsNullOrEmpty(ActionText) && Command is not null;
        second.Content = SecondActionText;
        second.Command = SecondCommand;
        second.IsVisible = !string.IsNullOrEmpty(SecondActionText) && SecondCommand is not null;
        actions.IsVisible = action.IsVisible || second.IsVisible;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) text.Text = Text;
        else if (change.Property == TitleProperty)
        {
            title.Text = Title;
            title.IsVisible = !string.IsNullOrEmpty(Title);
        }
        else if (change.Property == IconProperty && Icon is { } key && this.FindResource(key) is Geometry g) icon.Data = g;
        else if (change.Property == ActionTextProperty || change.Property == CommandProperty || change.Property == CanActProperty
                 || change.Property == SecondActionTextProperty || change.Property == SecondCommandProperty) ShowActions();
    }
}
