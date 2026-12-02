using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

public sealed class SearchWidthTests
{
    public static TheoryData<double> Widths => new() { 1240, 1000, 860, 760, 720 };

    static MainWindow Window(bool reducedMotion, double width = 1240)
    {
        var shell = new ShellViewModel(new RecordingSetup(), new ToolCheck(_ => Task.FromResult(true)));
        var window = new MainWindow(WindowChrome.ForThisMachine, () => Task.FromResult(reducedMotion)) { DataContext = shell, Width = width, Height = 760 };
        window.Show();
        shell.ShowSection(SectionId.Images);
        Settle(window);
        return window;
    }

    static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    // The render timer drives the animation clock; each tick is a frame.
    static void Frames(Window window, int count)
    {
        for (var i = 0; i < count; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Settle(window);
        }
    }

    static TextBox Search(Window window) => window.FindControl<TextBox>("SearchBox")!;

    static Rect InWindow(Visual visual, Window window) => new(visual.TranslatePoint(default, window)!.Value, visual.Bounds.Size);

    [Fact]
    public Task The_search_box_widens_smoothly_while_focused_and_shrinks_back_when_focus_leaves() => HeadlessUi.Run(() =>
    {
        var window = Window(reducedMotion: false);
        try
        {
            var box = Search(window);
            Assert.Equal(SearchWidth.Rest, box.Bounds.Width, 0.5);

            var transition = Assert.IsType<DoubleTransition>(Assert.Single(box.Transitions!));
            Assert.Equal(Layoutable.MaxWidthProperty, transition.Property);
            Assert.Equal(SearchWidth.Duration, transition.Duration);
            Assert.IsType<CubicEaseOut>(transition.Easing);

            // The animation clock moves only on a frame, by the time that really passed; without a frame the box has not jumped.
            box.Focus();
            Settle(window);
            Assert.True(box.IsFocused);
            Assert.Equal(SearchWidth.Rest, box.Bounds.Width, 0.5);
            Frames(window, 30);
            Assert.Equal(SearchWidth.Focused, box.Bounds.Width, 0.5);

            window.FindControl<Button>("Gear")!.Focus();
            Settle(window);
            Assert.Equal(SearchWidth.Focused, box.Bounds.Width, 0.5);
            Frames(window, 30);
            Assert.Equal(SearchWidth.Rest, box.Bounds.Width, 0.5);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task With_reduced_motion_the_search_box_changes_width_at_once() => HeadlessUi.Run(() =>
    {
        var window = Window(reducedMotion: true);
        try
        {
            var box = Search(window);
            Assert.Null(box.Transitions);
            box.Focus();
            Settle(window);
            Assert.Equal(SearchWidth.Focused, box.Bounds.Width, 0.5);
            window.FindControl<Button>("Gear")!.Focus();
            Settle(window);
            Assert.Equal(SearchWidth.Rest, box.Bounds.Width, 0.5);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Theory]
    [MemberData(nameof(Widths))]
    public Task The_widened_search_box_never_reaches_the_other_title_row_controls(double width) => HeadlessUi.Run(() =>
    {
        var window = Window(reducedMotion: false, width);
        try
        {
            var box = Search(window);
            var reconnecting = window.FindControl<Border>("Reconnecting")!;
            reconnecting.IsVisible = true;
            box.Focus();
            Frames(window, 30);

            var others = new Control[] { window.FindControl<StackPanel>("Logo")!, reconnecting, window.FindControl<Button>("Gear")! };
            var search = InWindow(box, window);
            Assert.True(search.Width > 0);
            foreach (var other in others)
            {
                Assert.True(other.IsEffectivelyVisible, $"{other.Name} is hidden at {width}");
                Assert.False(search.Intersects(InWindow(other, window)), $"search {search} overlaps {other.Name} {InWindow(other, window)} at {width}");
            }
            Assert.True(InWindow(others[^1], window).Right <= window.Bounds.Width + 0.5, $"the gear runs off the window at {width}");
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });
}
