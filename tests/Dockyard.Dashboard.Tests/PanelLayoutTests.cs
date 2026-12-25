using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Ui")]
[Trait("Kind", "Unit")]
[Trait("Component", "HeaderRow")]
[Trait("Component", "PanelLayout")]
public sealed class PanelLayoutTests
{
    [Fact]
    public void A_saved_detail_width_is_fitted_so_the_list_keeps_its_minimum()
    {
        Assert.Equal(420, PanelLayout.Fit(420, 1200));
        Assert.Equal(1000 - 8 - PanelLayout.ContentMinimum, PanelLayout.Fit(900, 1000));
        Assert.Equal(320, PanelLayout.Fit(100, 1200));
        Assert.Equal(900, PanelLayout.Fit(900, 0));
        Assert.True(PanelLayout.IsNarrow(PanelLayout.NarrowWidth - 1));
        Assert.False(PanelLayout.IsNarrow(PanelLayout.NarrowWidth));
    }

    [Fact]
    public void The_log_panel_leaves_the_page_room_on_a_small_window()
    {
        Assert.Equal(LogPanel.MinHeight, LogPanel.MaxHeightFor(0));
        Assert.Equal(167, LogPanel.MaxHeightFor(407));
        Assert.Equal(560, LogPanel.MaxHeightFor(800));
        Assert.Equal(300 + LogPanel.KeyStep, LogPanel.Fit(300 + LogPanel.KeyStep, 800));
        Assert.Equal(560, LogPanel.Fit(600, 800));
        Assert.Equal(LogPanel.MinHeight, LogPanel.Fit(LogPanel.MinHeight - LogPanel.KeyStep, 800));
    }

    static (Window Window, Grid Grid, Border Panel, PanelLayout Layout) Shown(double width, string key)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,420") };
        var list = new Border();
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns };
        var panel = new Border();
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(panel, 2);
        grid.Children.Add(list);
        grid.Children.Add(splitter);
        grid.Children.Add(panel);
        var layout = new PanelLayout(grid, splitter, panel, key);
        var window = new Window { Width = width, Height = 500, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, grid, panel, layout);
    }

    [Fact]
    public async Task The_detail_lies_over_the_list_on_a_narrow_screen_and_beside_it_on_a_wide_one()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(PanelLayoutTests).Assembly);
        await session.Dispatch(() =>
        {
            DashboardSettings.Current.SetPanelSize("test.wide", 2000);
            var (window, grid, panel, layout) = Shown(1100, "test.wide");
            layout.Apply(true);
            window.UpdateLayout();
            Assert.Equal(2, Grid.GetColumn(panel));
            Assert.True(grid.ColumnDefinitions[0].ActualWidth >= PanelLayout.ContentMinimum);

            window.Width = 600;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(panel.IsVisible);
            Assert.Equal(0, Grid.GetColumn(panel));
            Assert.Equal(3, Grid.GetColumnSpan(panel));
            Assert.Equal(600, panel.Bounds.Width);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_header_row_stays_one_line_and_shows_only_icons_when_the_labels_do_not_fit()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(PanelLayoutTests).Assembly);
        await session.Dispatch(() =>
        {
            var title = new Border { Width = 200, Height = 30 };
            var label = new TextBlock { Text = "Pull image…", Width = 240 };
            var button = new Button { Content = new StackPanel { Classes = { "label" }, Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { new PathIcon { Width = 16, Height = 16 }, label } } };
            var row = new HeaderRow { Children = { title, button } };
            var window = new Window { Width = 800, Height = 300, Content = row };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.False(row.IsCompact);
            Assert.True(label.IsVisible);
            Assert.Equal(800, button.Bounds.Right, 0.6);

            window.Width = 400;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(row.IsCompact);
            Assert.False(label.IsVisible);
            Assert.Equal("Pull image…", ToolTip.GetTip(button));
            Assert.Equal(title.Bounds.Center.Y, button.Bounds.Center.Y, 1.0);
            Assert.Equal(400, button.Bounds.Right, 0.6);
            Assert.True(title.Bounds.Width <= 400 - button.Bounds.Width - 8);

            window.Width = 800;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(row.IsCompact);
            Assert.True(label.IsVisible);
        }, TestContext.Current.CancellationToken);
    }
}
