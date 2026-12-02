using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;

namespace Dockyard.Dashboard.Controls;

// The light in front of a row: filled green while the thing runs or is ready, filled red when it ended with an error,
// an empty ring when it is stopped, and amber, pulsing, while it starts or stops. Its state in words is its tooltip and what a screen reader says.
sealed class StatusDot : Ellipse
{
    public static readonly StyledProperty<bool> IsOnProperty = AvaloniaProperty.Register<StatusDot, bool>(nameof(IsOn));
    public static readonly StyledProperty<bool> IsErrorProperty = AvaloniaProperty.Register<StatusDot, bool>(nameof(IsError));
    public static readonly StyledProperty<bool> IsBusyProperty = AvaloniaProperty.Register<StatusDot, bool>(nameof(IsBusy));
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<StatusDot, string?>(nameof(Label));

    public bool IsOn { get => GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
    public bool IsError { get => GetValue(IsErrorProperty); set => SetValue(IsErrorProperty, value); }
    public bool IsBusy { get => GetValue(IsBusyProperty); set => SetValue(IsBusyProperty, value); }
    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    protected override Type StyleKeyOverride => typeof(Ellipse);

    public StatusDot()
    {
        Classes.Add("dot");
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOnProperty) Classes.Set("on", IsOn);
        else if (change.Property == IsErrorProperty) Classes.Set("error", IsError);
        else if (change.Property == IsBusyProperty) Classes.Set("busy", IsBusy);
        else if (change.Property == LabelProperty)
        {
            ToolTip.SetTip(this, Label);
            Avalonia.Automation.AutomationProperties.SetName(this, Label);
        }
    }
}
