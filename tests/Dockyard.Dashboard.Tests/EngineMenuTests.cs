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
        var shell = new ShellViewModel(setup, host: host);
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
    public Task With_one_engine_the_button_and_its_start_stop_stay_and_only_Windows_offers_the_Windows_engine(HostOs host) => HeadlessUi.Run(async () =>
    {
        var (shell, _) = Shell(host, EngineId.Linux);
        var window = Window(shell);
        try
        {
            var button = window.FindControl<Button>("EngineButton")!;
            Assert.True(button.IsEffectivelyVisible);
            Assert.Equal("Linux engine, running", AutomationProperties.GetName(button));
            await Open(shell);
            var menu = Menu(window);
            Assert.Equal("Engine", shell.Engine.MenuTitle);
            Assert.Empty(Shown<ChoiceRow>(menu));
            Assert.Contains("Linux containers", Texts(menu));
            Assert.Contains(Shown<Button>(menu), b => AutomationProperties.GetName(b) == "Stop the Linux engine");

            var mentionsWindows = Texts(menu).Any(t => t.Contains("Windows")) || Shown<Button>(menu).Any(b => b.Content is string s && s.Contains("Windows"));
            Assert.Equal(host == HostOs.Windows, shell.Engine.ShowsAddWindows);
            if (host == HostOs.Windows)
            {
                Assert.Contains("Windows containers are not installed.", Texts(menu));
                Assert.True(window.FindControl<Button>("AddWindowsEngine")!.IsEffectivelyVisible);
                shell.Engine.AddWindowsCommand.Execute(null);
                Assert.False(shell.Engine.IsMenuOpen);
                Assert.True(shell.IsSettingsOpen);
                Assert.IsType<Dockyard.Dashboard.Features.Setup.ToolsViewModel>(shell.SettingsPage.SelectedTab!.Content);
            }
            else Assert.False(mentionsWindows, string.Join(" | ", Texts(menu)));
        }
        finally { window.Close(); }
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
        var window = Window(shell);
        try
        {
            await Open(shell);
            var line = Line(shell, EngineId.Windows);
            Button Action() => Shown<Button>(Menu(window)).Single(b => b.Classes.Contains("engineaction") && b.DataContext == line);

            setup.EngineHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            line.ToggleCommand.Execute(null);
            Render();
            Assert.Equal(EngineRun.Starting, line.Run);
            Assert.Equal("Starting…", line.StateText);
            Assert.Equal("Starting", line.ActionText);
            Assert.False(Action().IsEffectivelyEnabled);
            Assert.True(shell.Notices.Activity.IsWorking);
            Assert.Equal(EngineRun.Running, Line(shell, EngineId.Linux).Run);

            setup.EngineHold.SetResult();
            await WaitFor(() => line.Run == EngineRun.Running);
            Render();
            Assert.Equal(["start win"], setup.Calls);
            Assert.Equal("Stop the Windows engine", AutomationProperties.GetName(Action()));
            Assert.True(Action().IsEffectivelyEnabled);

            setup.EngineHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            line.ToggleCommand.Execute(null);
            Render();
            Assert.Equal(EngineRun.Stopping, line.Run);
            Assert.Equal("Stopping", line.ActionText);
            Assert.False(Action().IsEffectivelyEnabled);

            setup.EngineHold.SetResult();
            await WaitFor(() => line.Run == EngineRun.Stopped);
            Assert.Equal(["start win", "stop win"], setup.Calls);
            Assert.Equal(EngineRun.Running, Line(shell, EngineId.Linux).Run);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task The_button_pulses_while_the_shown_engine_starts_and_a_failed_start_says_why() => HeadlessUi.Run(async () =>
    {
        var (shell, setup) = Shell(HostOs.Linux, EngineId.Linux);
        Set(shell.Session, nameof(EngineSession.State), SessionState.Unavailable);
        var window = Window(shell);
        try
        {
            Assert.Equal(EngineRun.Stopped, shell.Engine.ActiveRun);
            Assert.Equal("Linux engine, stopped", AutomationProperties.GetName(window.FindControl<Button>("EngineButton")!));

            setup.EngineHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            setup.EngineFailure = "dockerd did not start";
            setup.Statuses[EngineId.Linux] = Stopped;
            shell.Engine.StartEngineCommand.Execute(null);
            Render();
            Assert.True(shell.Engine.IsActiveBusy);
            Assert.False(shell.Engine.CanStartEngine);
            Assert.Equal("Starting the Linux engine…", shell.Engine.DownTitle);
            var dot = window.FindControl<Button>("EngineButton")!.GetVisualDescendants().OfType<StatusDot>().Single();
            Assert.Contains("busy", dot.Classes);
            Assert.Equal("Linux engine, starting", AutomationProperties.GetName(window.FindControl<Button>("EngineButton")!));

            setup.EngineHold.SetResult();
            await WaitFor(() => !shell.Engine.IsActiveBusy && shell.Notices.Toasts.Count > 0);
            Assert.Contains("dockerd did not start", shell.Notices.Toasts.Single().Message);
            Assert.Equal(EngineRun.Stopped, shell.Engine.ActiveRun);
            Render();
            Assert.DoesNotContain("busy", dot.Classes);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task A_stopped_engine_s_sections_point_to_the_engine_menu() => HeadlessUi.Run(() =>
    {
        var (shell, _) = Shell(HostOs.MacOS, EngineId.Linux);
        Set(shell.Session, nameof(EngineSession.State), SessionState.Unavailable);
        var window = Window(shell);
        try
        {
            Assert.True(shell.ShowsEngineDown);
            var empty = Shown<EmptyState>(window).Single();
            var texts = Texts(empty);
            Assert.Contains("The Linux engine is stopped", texts);
            Assert.Contains(texts, t => t.Contains("engine menu at the bottom right"));
            Assert.Contains(Shown<Button>(empty), b => b.IsEffectivelyEnabled);
        }
        finally { window.Close(); }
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

    [Fact]
    public Task The_title_row_has_no_engine_switch_any_more() => HeadlessUi.Run(() =>
    {
        var (shell, _) = Shell(HostOs.Windows, EngineId.Linux, EngineId.Windows);
        var window = Window(shell);
        try
        {
            var titleRow = window.FindControl<Border>("TitleRow")!;
            Assert.DoesNotContain(Shown<Button>(titleRow), b => b.Content is "Linux" or "Windows" || b.Classes.Contains("segment"));
            Assert.Equal(["Settings"], Shown<Button>(titleRow).Select(b => AutomationProperties.GetName(b)));
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    public static TheoryData<double, bool> Widths => new() { { 1240, false }, { 960, false }, { 720, false }, { 1240, true }, { 720, true } };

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
            foreach (var text in Shown<TextBlock>(menu))
                Assert.True(text.TextLayout.WidthIncludingTrailingWhitespace <= text.Bounds.Width + 0.5 || text.TextWrapping == Avalonia.Media.TextWrapping.Wrap,
                    $"'{text.Text}' is cut in the menu at {width}");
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
