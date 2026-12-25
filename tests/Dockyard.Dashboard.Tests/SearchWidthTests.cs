using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Ui")]
[Trait("Component", "GlobalSearch")]
public sealed class SearchWidthTests
{
    public static TheoryData<double> Widths => new() { 1240, 860, 720 };

    static MainWindow Window(bool reducedMotion, double width = 1240)
    {
        var shell = TestShell.New();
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

    // Pointer input and InputHitTest find controls in the last rendered frame, not in the layout: before a frame has been
    // rendered they find nothing, and after a layout change they find where things were.
    static void Render(Window window)
    {
        Settle(window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Settle(window);
    }

    // A render timer tick is a frame, and the animation clock moves by the time that really passed between frames. Every
    // headless test shares one UI thread, so this ticks only until the box has its width, then once more in case it would
    // still move; a transition that never ends fails at the deadline instead.
    static void Animate(Window window, Control box, double width)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (Math.Abs(box.Bounds.Width - width) > 0.5 && DateTime.UtcNow < until) Tick();
        Tick();

        void Tick()
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Settle(window);
            Thread.Sleep(5);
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

            box.Focus();
            Assert.True(box.IsFocused);
            Animate(window, box, SearchWidth.Focused);
            Assert.Equal(SearchWidth.Focused, box.Bounds.Width, 0.5);

            window.FindControl<Button>("Gear")!.Focus();
            Animate(window, box, SearchWidth.Rest);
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
    public Task The_widened_search_box_takes_what_room_there_is_and_never_reaches_the_other_title_row_controls(double width) => HeadlessUi.Run(() =>
    {
        var window = Window(reducedMotion: true, width);
        try
        {
            var box = Search(window);
            var reconnecting = window.FindControl<Border>("Reconnecting")!;
            reconnecting.IsVisible = true;
            Settle(window);
            double Room() => ((Grid)box.Parent!).ColumnDefinitions[1].ActualWidth - box.Margin.Left - box.Margin.Right;
            Assert.Equal(Math.Min(SearchWidth.Rest, Room()), box.Bounds.Width, 0.5);
            box.Focus();
            Settle(window);
            Assert.Equal(Math.Min(SearchWidth.Focused, Room()), box.Bounds.Width, 0.5);
            if (width == 720) Assert.True(Room() < SearchWidth.Focused, $"{width} leaves room for the whole widened box, so the narrow case is not tried");

            var others = new Control[] { window.FindControl<StackPanel>("Logo")!, reconnecting, window.FindControl<Button>("ThemeToggle")!, window.FindControl<Button>("Gear")! };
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

    [Fact]
    public Task A_press_outside_the_search_box_or_Escape_takes_focus_off_it_and_a_pressed_control_gets_focus() => HeadlessUi.Run(() =>
    {
        var window = Window(reducedMotion: true);
        try
        {
            var box = Search(window);
            var shell = (ShellViewModel)window.DataContext!;
            void Press(Point at)
            {
                Render(window);
                window.MouseMove(at);
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                Settle(window);
            }
            void FocusSearch()
            {
                box.Focus();
                Settle(window);
                Assert.Equal(SearchWidth.Focused, box.Bounds.Width, 0.5);
            }

            FocusSearch();
            var activity = window.FindControl<Button>("ActivityButton")!;
            var gap = activity.TranslatePoint(new Point(activity.Bounds.Width + 40, activity.Bounds.Height / 2), window)!.Value;
            Render(window);
            Assert.DoesNotContain(((Visual)window.InputHitTest(gap)!).GetSelfAndVisualAncestors().TakeWhile(v => v != window), v => v is InputElement { Focusable: true });
            Press(gap);
            Assert.False(box.IsFocused);
            Assert.Equal(SearchWidth.Rest, box.Bounds.Width, 0.5);

            FocusSearch();
            var entry = window.FindControl<ListBox>("SectionList")!.GetVisualDescendants().OfType<ListBoxItem>().First();
            Press(entry.TranslatePoint(new Point(entry.Bounds.Width / 2, entry.Bounds.Height / 2), window)!.Value);
            Assert.True(entry.IsFocused);
            Assert.Equal(SearchWidth.Rest, box.Bounds.Width, 0.5);

            FocusSearch();
            box.Text = "web";
            Settle(window);
            Assert.True(shell.IsSearchOpen);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle(window);
            Assert.False(box.IsFocused);
            Assert.False(shell.IsSearchOpen);
            Assert.Equal("web", box.Text);
            Assert.Equal(SearchWidth.Rest, box.Bounds.Width, 0.5);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });
}
