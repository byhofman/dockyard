using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Dockyard.Dashboard.Controls;

// Start or stop: the stop icon while it runs, play while it does not.
sealed class StartStopButton : Button
{
    public static readonly StyledProperty<bool> IsRunningProperty = AvaloniaProperty.Register<StartStopButton, bool>(nameof(IsRunning));

    public bool IsRunning { get => GetValue(IsRunningProperty); set => SetValue(IsRunningProperty, value); }

    protected override Type StyleKeyOverride => typeof(Button);

    readonly PathIcon stop = new();
    readonly PathIcon play = new();

    public StartStopButton()
    {
        Classes.Add("iconbtn");
        Content = new Panel { Children = { stop, play } };
        AttachedToVisualTree += (_, _) =>
        {
            stop.Data = this.FindResource("IconStop") as Geometry;
            play.Data = this.FindResource("IconPlay") as Geometry;
            Show();
        };
    }

    void Show()
    {
        stop.IsVisible = IsRunning;
        play.IsVisible = !IsRunning;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsRunningProperty) Show();
    }
}
