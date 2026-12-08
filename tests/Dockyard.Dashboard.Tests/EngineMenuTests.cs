using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Core;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Hosts;
using Dockyard.Setup;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

// #426: the engine menu at the bottom right of the status bar.
[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "EngineMenu")]
public sealed class EngineMenuTests
{
    static void Set(object target, string member, object? value) =>
        target.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);

    static readonly EngineStatus LinuxRunning = new(true, "28.5.1", "linux/amd64", 7, 3);
    static readonly EngineStatus Stopped = new(false, null, null, null, null);

    // The dashboard on the Linux engine, which answers.
    static (ShellViewModel Shell, RecordingSetup Setup) Shell(HostOs host, params EngineId[] engines)
    {
        var setup = new RecordingSetup { Engines = [.. engines] };
        setup.Statuses[EngineId.Linux] = LinuxRunning;
        if (engines.Contains(EngineId.Windows)) setup.Statuses[EngineId.Windows] = Stopped;
        var shell = TestShell.New(setup, host: host);
        Set(shell.Session, nameof(EngineSession.ContextName), EngineIds.Context(EngineId.Linux) ?? "default");
        Set(shell.Session, nameof(EngineSession.State), SessionState.Connected);
        return (shell, setup);
    }

    static MainWindow Window(ShellViewModel shell, double width = 1240)
    {
        var window = new MainWindow(WindowChrome.For(HostOs.Windows)) { DataContext = shell, Width = width, Height = 760 };
        window.Show();
        Render();
        return window;
    }

    static void Render()
    {
        for (var i = 0; i < 3; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    static async Task Open(ShellViewModel shell)
    {
        shell.Engine.IsMenuOpen = true;
        await shell.Engine.Refresh();
        Render();
    }

    static async Task OpenModel(ShellViewModel shell)
    {
        shell.Engine.IsMenuOpen = true;
        await shell.Engine.Refresh();
        Dispatcher.UIThread.RunJobs();
    }

    static Border Menu(Window window) => window.FindControl<Border>("EngineMenuPanel")!;

    static List<T> Shown<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToList();

    static List<string> Texts(Visual root) => Shown<TextBlock>(root).Select(t => t.Text ?? "").Where(t => t.Length > 0).ToList();

    static EngineLine Line(ShellViewModel shell, EngineId engine) => shell.Engine.Lines.Single(l => l.Engine == engine);

    [Fact]
    public Task With_two_engines_each_is_a_choice_with_its_state_and_its_own_start_or_stop() => HeadlessUi.Run(async () =>
    {
        var (shell, _) = Shell(HostOs.Windows, EngineId.Linux, EngineId.Windows);
        var window = Window(shell);
        try
        {
            Assert.True(window.FindControl<Button>("EngineButton")!.IsEffectivelyVisible);
            await Open(shell);
            var menu = Menu(window);
            Assert.Equal("Engines", shell.Engine.MenuTitle);
            Assert.Equal([EngineId.Linux, EngineId.Windows], shell.Engine.Lines.Select(l => l.Engine));

            var choices = Shown<ChoiceRow>(menu);
            Assert.Equal(["Linux containers, Running · 7 containers, 3 running", "Windows containers, Stopped · starts when you switch to it"],
                choices.Select(c => AutomationProperties.GetName(c)));
            Assert.Equal([true, false], choices.Select(c => c.IsChecked == true));
            Assert.All(choices, c => Assert.Equal(AutomationControlType.RadioButton, ControlAutomationPeer.CreatePeerForElement(c).GetAutomationControlType()));

            var actions = Shown<Button>(menu).Where(b => b.Classes.Contains("engineaction")).ToList();
            Assert.Equal(["Stop the Linux engine", "Start the Windows engine"], actions.Select(b => AutomationProperties.GetName(b)));
            Assert.Contains("danger", actions[0].Classes);
            Assert.Contains("go", actions[1].Classes);
            Assert.DoesNotContain(Texts(menu), t => t.Contains("not installed"));
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(HostOs.Windows)]
    [InlineData(HostOs.MacOS)]
    [InlineData(HostOs.Linux)]
    public Task With_one_engine_its_start_stop_stays_and_only_Windows_offers_the_Windows_engine(HostOs host) => HeadlessUi.Run(async () =>
    {
        var (shell, _) = Shell(host, EngineId.Linux);
        Assert.Equal("Linux engine, running", shell.Engine.ButtonName);
        await OpenModel(shell);
        Assert.Equal("Engine", shell.Engine.MenuTitle);
        Assert.False(shell.Engine.HasChoice);
        var line = Assert.Single(shell.Engine.Lines);
        Assert.False(line.IsChoice);
        Assert.Equal("Linux containers", line.Title);
        Assert.Equal("Stop the Linux engine", line.ActionName);
        Assert.True(line.ToggleCommand.CanExecute(null));

        Assert.Equal(host == HostOs.Windows, shell.Engine.ShowsAddWindows);
        if (host == HostOs.Windows)
        {
            shell.Engine.AddWindowsCommand.Execute(null);
            Assert.False(shell.Engine.IsMenuOpen);
            Assert.True(shell.IsSettingsOpen);
            Assert.IsType<Dockyard.Dashboard.Features.Setup.ToolsViewModel>(shell.SettingsPage.SelectedTab!.Content);
        }
    });

    [Fact]
    public Task Choosing_the_other_engine_asks_to_switch_and_the_tick_stays_until_it_has() => HeadlessUi.Run(async () =>
    {
        var (shell, setup) = Shell(HostOs.Windows, EngineId.Linux, EngineId.Windows);
        var window = Window(shell);
        try
        {
            await Open(shell);
            var windows = Shown<ChoiceRow>(Menu(window)).Single(c => AutomationProperties.GetName(c)!.StartsWith("Windows", StringComparison.Ordinal));
            typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(windows, []);
            Render();

            Assert.False(shell.Engine.IsMenuOpen);
            Assert.Equal("Switch to Windows containers?", shell.Notices.Dialog!.Title);
            Assert.False(windows.IsChecked);
            Assert.True(Line(shell, EngineId.Linux).IsPicked);

            shell.Notices.Dialog.CancelCommand.Execute(null);
            Assert.DoesNotContain(setup.Calls, c => c.StartsWith("use", StringComparison.Ordinal));

            Line(shell, EngineId.Linux).SelectCommand.Execute(null);
            Assert.Null(shell.Notices.Dialog);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Start_and_stop_run_for_that_engine_only_and_show_starting_and_stopping_meanwhile() => HeadlessUi.Run(async () =>
    {
        var (shell, setup) = Shell(HostOs.Windows, EngineId.Linux, EngineId.Windows);
        await OpenModel(shell);
        var line = Line(shell, EngineId.Windows);

        setup.EngineHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        line.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(EngineRun.Starting, line.Run);
        Assert.Equal("Starting…", line.StateText);
        Assert.Equal("Starting", line.ActionText);
        Assert.False(line.ToggleCommand.CanExecute(null));
        Assert.True(shell.Notices.Activity.IsWorking);
        Assert.Equal(EngineRun.Running, Line(shell, EngineId.Linux).Run);

        setup.EngineHold.SetResult();
        await WaitFor(() => line.Run == EngineRun.Running);
        Assert.Equal(["start win"], setup.Calls);
        Assert.Equal("Stop the Windows engine", line.ActionName);
        Assert.True(line.ToggleCommand.CanExecute(null));

        setup.EngineHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        line.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(EngineRun.Stopping, line.Run);
        Assert.Equal("Stopping", line.ActionText);
        Assert.False(line.ToggleCommand.CanExecute(null));

        setup.EngineHold.SetResult();
        await WaitFor(() => line.Run == EngineRun.Stopped);
        Assert.Equal(["start win", "stop win"], setup.Calls);
        Assert.Equal(EngineRun.Running, Line(shell, EngineId.Linux).Run);
    });

    // #457: an engine the user stops is stopped from the first moment, not a lost connection being retried, and the
    // window keeps answering however long the stop takes.
    [Fact]
    public Task Stopping_the_shown_engine_shows_it_stopping_at_once_and_the_window_keeps_answering() => HeadlessUi.Run(async () =>
    {
        var (shell, setup) = Shell(HostOs.Windows, EngineId.Linux);
        await OpenModel(shell);
        var line = Line(shell, EngineId.Linux);

        setup.EngineHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        line.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.Equal(SessionState.Unavailable, shell.Session.State);
            Assert.False(shell.Session.IsReconnecting);
            Assert.Equal(EngineRun.Stopping, shell.Engine.ActiveRun);
            Assert.Equal("Stopping the Linux engine…", shell.Engine.DownTitle);
            Assert.True(shell.ShowsEngineDown);

            var answered = Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input).GetTask();
            Assert.Same(answered, await Task.WhenAny(answered, Task.Delay(TimeSpan.FromSeconds(2))));
            Assert.Equal(SessionState.Unavailable, shell.Session.State);
            Assert.Equal(EngineRun.Stopping, shell.Engine.ActiveRun);

            setup.EngineHold.SetResult();
            await WaitFor(() => line.Run == EngineRun.Stopped);
            Assert.Equal(["stop linux"], setup.Calls);
        }
        finally { shell.Session.Stop(); }
    });

    [Fact]
    public Task Starting_the_shown_engine_says_so_and_a_failed_start_says_why() => HeadlessUi.Run(async () =>
    {
        var (shell, setup) = Shell(HostOs.Linux, EngineId.Linux);
        Set(shell.Session, nameof(EngineSession.State), SessionState.Unavailable);
        Assert.Equal(EngineRun.Stopped, shell.Engine.ActiveRun);
        Assert.Equal("Linux engine, stopped", shell.Engine.ButtonName);

        setup.EngineHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.EngineFailure = "dockerd did not start";
        setup.Statuses[EngineId.Linux] = Stopped;
        shell.Engine.StartEngineCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(shell.Engine.IsActiveBusy);
        Assert.False(shell.Engine.CanStartEngine);
        Assert.Equal("Starting the Linux engine…", shell.Engine.DownTitle);
        Assert.Equal("Linux engine, starting", shell.Engine.ButtonName);

        setup.EngineHold.SetResult();
        await WaitFor(() => !shell.Engine.IsActiveBusy && shell.Notices.Toasts.Count > 0);
        Assert.Contains("dockerd did not start", shell.Notices.Toasts.Single().Message);
        Assert.Equal(EngineRun.Stopped, shell.Engine.ActiveRun);
    });

    [Fact]
    public Task A_stopped_engine_s_sections_point_to_the_engine_menu() => HeadlessUi.Run(() =>
    {
        var (shell, _) = Shell(HostOs.MacOS, EngineId.Linux);
        Set(shell.Session, nameof(EngineSession.State), SessionState.Unavailable);
        Assert.True(shell.ShowsEngineDown);
        Assert.Equal("The Linux engine is stopped", shell.Engine.DownTitle);
        Assert.Contains("engine menu at the bottom right", shell.Engine.DownText);
        Assert.True(shell.Engine.StartEngineCommand.CanExecute(null));
        Assert.True(shell.Engine.CanStartEngine);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Escape_closes_the_menu_and_gives_the_focus_back_to_its_button() => HeadlessUi.Run(async () =>
    {
        var (shell, _) = Shell(HostOs.Windows, EngineId.Linux, EngineId.Windows);
        var window = Window(shell);
        try
        {
            await Open(shell);
            var menu = Menu(window);
            Assert.True(menu.IsEffectivelyVisible);
            var focused = TopLevel.GetTopLevel(menu)!.FocusManager!.GetFocusedElement();
            Assert.IsType<ChoiceRow>(focused);
            Assert.True(((ChoiceRow)focused).IsChecked);

            menu.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = focused });
            Render();
            Assert.False(shell.Engine.IsMenuOpen);
            Assert.True(window.FindControl<Button>("EngineButton")!.IsFocused);
        }
        finally { window.Close(); }
    });

    public static TheoryData<double, bool> Widths => new() { { 1240, false }, { 720, false }, { 720, true } };

    [Theory]
    [MemberData(nameof(Widths))]
    public Task The_engine_button_never_overlaps_the_status_bar_and_its_menu_fits_the_window(double width, bool windowsActive) => HeadlessUi.Run(async () =>
    {
        var (shell, _) = Shell(HostOs.Windows, EngineId.Linux, EngineId.Windows);
        if (windowsActive && EngineIds.Context(EngineId.Windows) is { } context) Set(shell.Session, nameof(EngineSession.ContextName), context);
        shell.Notices.Activity.Note("Pulled contoso/a-very-long-image-name-that-goes-on-and-on:latest for the cluster northwind-staging after three retries");
        var window = Window(shell, width);
        try
        {
            Assert.Equal(width, window.Bounds.Width, 0.5);
            var parts = new Control[]
            {
                window.FindControl<Button>("ActivityButton")!,
                window.FindControl<Button>("ReportIssue")!,
                window.FindControl<Button>("EngineButton")!,
                window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == ShellViewModel.Version),
            };
            var bounds = parts.Select(p => new Rect(p.TranslatePoint(default, window)!.Value, p.Bounds.Size)).ToList();
            for (var i = 0; i < parts.Length; i++)
            {
                Assert.True(parts[i].IsEffectivelyVisible, parts[i].Name);
                Assert.True(bounds[i].X >= -0.5 && bounds[i].Right <= width + 0.5, $"{parts[i].Name} {bounds[i]} leaves the window at {width}");
                for (var j = i + 1; j < parts.Length; j++)
                    Assert.False(bounds[i].Intersects(bounds[j]), $"{parts[i].Name} {bounds[i]} overlaps {parts[j].Name ?? "version"} {bounds[j]} at {width}");
            }
            var label = window.FindControl<TextBlock>("EngineButtonText")!;
            Assert.Equal(windowsActive && EngineIds.Context(EngineId.Windows) is not null ? "Windows engine" : "Linux engine", label.Text);
            Assert.True(label.TextLayout.WidthIncludingTrailingWhitespace <= label.Bounds.Width + 0.5);
            var activity = window.FindControl<Button>("ActivityButton")!.GetVisualDescendants().OfType<TextBlock>().Single();
            Assert.True(new Rect(activity.TranslatePoint(default, window)!.Value, activity.Bounds.Size).Right <= bounds[1].X + 0.5);

            await Open(shell);
            var menu = Menu(window);
            Assert.True(bounds[2].Right - menu.Bounds.Width >= 0, $"the {menu.Bounds.Width}-wide menu, right-aligned to the button at {bounds[2].Right}, leaves the window at {width}");
        }
        finally { window.Close(); }
    });

    // #437: the longest states, at the window's minimum width, each in full inside its own part of the line, beside the
    // Start/Stop button and inside the menu.
    [Theory]
    [InlineData(RecoveryState.GaveUp)]
    [InlineData(null)]
    public Task Every_line_s_text_is_drawn_in_full_inside_its_line_and_the_menu(RecoveryState? windowsRecovery) => HeadlessUi.Run(async () =>
    {
        var (shell, setup) = Shell(HostOs.Windows, EngineId.Linux, EngineId.Windows);
        setup.Statuses[EngineId.Linux] = new(true, "28.5.1", "linux/amd64", 1278, 1046);
        setup.Statuses[EngineId.Windows] = new(false, null, null, null, null, windowsRecovery is { } state ? new EngineRecovery(state, "stopped by itself") : null);
        var window = Window(shell, 720);
        try
        {
            await Open(shell);
            var menu = Menu(window);
            var lines = Shown<Border>(menu).Where(b => b.Classes.Contains("engineline")).ToList();
            Assert.Equal(2, lines.Count);
            Assert.Contains(Texts(menu), t => t.StartsWith("Running · 1278 containers", StringComparison.Ordinal));
            Assert.Contains(Texts(menu), t => t == (windowsRecovery is null ? "Stopped · starts when you switch to it" : "Stopped by itself · did not start again"));

            Rect In(Visual visual, Visual root, Size size) => new(visual.TranslatePoint(default, root)!.Value, size);
            foreach (var line in lines)
            {
                var action = line.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("engineaction"));
                var label = line.GetVisualDescendants().OfType<Control>().First(c => c.IsEffectivelyVisible && Grid.GetColumn(c) == 0 && c.GetVisualParent()?.GetVisualParent() == line);
                foreach (var text in Shown<TextBlock>(line))
                {
                    var layout = text.TextLayout;
                    Assert.DoesNotContain(layout.TextLines, l => l.HasCollapsed);
                    Assert.True(layout.Width <= text.Bounds.Width + 0.5 && layout.Height <= text.Bounds.Height + 0.5, $"'{text.Text}' drawn {layout.Width}x{layout.Height} in {layout.TextLines.Count} lines does not fit its own box {text.Bounds.Size}");
                    var drawn = new Size(layout.Width, layout.Height);
                    var own = action.IsVisualAncestorOf(text) ? action : label;
                    var inOwn = In(text, own, drawn);
                    Assert.True(inOwn.X >= -0.5 && inOwn.Y >= -0.5 && inOwn.Right <= own.Bounds.Width + 0.5 && inOwn.Bottom <= own.Bounds.Height + 0.5,
                        $"'{text.Text}' at {inOwn} runs out of its part of the line ({own.Bounds.Size})");
                    var inMenu = In(text, menu, drawn);
                    Assert.True(inMenu.X >= 0 && inMenu.Right <= menu.Bounds.Width && inMenu.Bottom <= menu.Bounds.Height, $"'{text.Text}' at {inMenu} runs out of the menu ({menu.Bounds.Size})");
                    if (own == label) Assert.False(In(text, line, drawn).Intersects(In(action, line, action.Bounds.Size)), $"'{text.Text}' runs under {action.Name ?? "the Start/Stop button"}");
                }
            }
        }
        finally { window.Close(); }
    });

    static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(done());
    }
}
