using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace Dockyard.Dashboard.Features.Containers;

// A log's Logs tab in a detail: the filter, Follow and Timestamps over its lines, and the button that takes it to the log panel.
public partial class LogsPane : UserControl
{
    public static readonly StyledProperty<ICommand?> OpenCommandProperty = AvaloniaProperty.Register<LogsPane, ICommand?>(nameof(OpenCommand));
    public static readonly StyledProperty<string> OpenTextProperty = AvaloniaProperty.Register<LogsPane, string>(nameof(OpenText), "Open in log panel");
    public static readonly StyledProperty<string?> OpenTipProperty = AvaloniaProperty.Register<LogsPane, string?>(nameof(OpenTip));

    public ICommand? OpenCommand { get => GetValue(OpenCommandProperty); set => SetValue(OpenCommandProperty, value); }
    public string OpenText { get => GetValue(OpenTextProperty); set => SetValue(OpenTextProperty, value); }
    public string? OpenTip { get => GetValue(OpenTipProperty); set => SetValue(OpenTipProperty, value); }

    public LogsPane() => InitializeComponent();
}
