using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Dockyard.Dashboard.Features.Resources;

namespace Dockyard.Dashboard.Controls;

// A list screen's grid: content | splitter | detail panel. The panel's width persists per key and is fitted to the window,
// so the list keeps ContentMinimum; below NarrowWidth the panel lies over the list instead of beside it.
sealed class PanelLayout
{
    public const double ContentMinimum = 600;
    public const double NarrowWidth = ContentMinimum + SplitterWidth + Minimum;
    const double DefaultWidth = 420;
    const double Minimum = 320;
    const double SplitterWidth = 8;

    readonly Grid grid;
    readonly GridSplitter splitter;
    readonly Control panel;
    readonly string key;
    bool shown;

    public PanelLayout(Grid grid, GridSplitter splitter, Control panel, string key)
    {
        this.grid = grid;
        this.splitter = splitter;
        this.panel = panel;
        this.key = key;
        // The drag target reaches past the 8 px gap into the panel's own padding, centred on its edge line.
        splitter.Margin = new Thickness(-4, 0, -12, 0);
        splitter.ZIndex = 1;
        splitter.DragCompleted += (_, _) => DashboardSettings.Current.SetPanelSize(key, grid.ColumnDefinitions[2].ActualWidth);
        grid.SizeChanged += (_, e) => { if (e.WidthChanged) Apply(shown); };
        Apply(false);
    }

    public static bool IsNarrow(double width) => width > 0 && width < NarrowWidth;

    public static double Fit(double saved, double width) =>
        width <= 0 ? saved : Math.Clamp(saved, Minimum, Math.Max(Minimum, width - SplitterWidth - ContentMinimum));

    public void Watch(INotifyPropertyChanged? source, Func<bool> visible, params string[] properties)
    {
        if (source is null) return;
        source.PropertyChanged += (_, e) =>
        {
            if (properties.Contains(e.PropertyName)) Apply(visible());
        };
        Apply(visible());
    }

    public void Apply(bool visible)
    {
        shown = visible;
        var width = grid.Bounds.Width;
        var beside = visible && !IsNarrow(width);
        splitter.IsVisible = beside;
        panel.IsVisible = visible;
        Grid.SetColumn(panel, beside ? 2 : 0);
        Grid.SetColumnSpan(panel, beside ? 1 : 3);
        var columns = grid.ColumnDefinitions;
        columns[0].MinWidth = beside ? ContentMinimum : 0;
        columns[1].Width = new GridLength(beside ? SplitterWidth : 0);
        columns[2].MinWidth = beside ? Minimum : 0;
        columns[2].Width = new GridLength(beside ? Fit(DashboardSettings.Current.PanelSize(key, DefaultWidth), width) : 0);
    }
}
