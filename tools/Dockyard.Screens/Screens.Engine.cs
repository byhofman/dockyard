using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Dashboard.Tests;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Screens;

// #426, #437: the engine menu open over the status bar, with long and short states, opened by the mouse and by the keyboard.
static partial class Screens
{
    public static readonly string[] EngineNames = ["engine-menu-long", "engine-menu-recovery", "engine-menu-short", "engine-menu-keyboard", "engine-logs"];

    public static void RenderEngine(string screen, string folder)
    {
        var app = Application.Current!;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                foreach (var size in Sizes)
                {
                    app.RequestedThemeVariant = theme;
                    RenderEngineMenu(screen, $"{screen}-{theme.Key.ToString()!.ToLowerInvariant()}-{size.Name}", size.Width, size.Height, folder);
                }
        }
        finally { app.RequestedThemeVariant = ThemeVariant.Default; }
    }

    static void RenderEngineMenu(string screen, string file, double width, double height, string folder)
    {
        var setup = new RecordingSetup { Engines = [EngineId.Linux, EngineId.Windows] };
        setup.Statuses[EngineId.Linux] = screen == "engine-menu-short" ? new(true, "28.5.1", "linux/amd64", null, null) : new(true, "28.5.1", "linux/amd64", 127, 98);
        setup.Statuses[EngineId.Windows] = screen == "engine-menu-recovery"
            ? new(false, null, null, null, null, new EngineRecovery(RecoveryState.GaveUp, "The Windows engine stopped by itself"))
            : new(false, null, null, null, null);
        var logs = Path.Combine(Path.GetTempPath(), "dy-screens-engine.log");
        File.WriteAllText(logs, "[    0.000000] Booting Linux on physical CPU 0x0000000000\n[    0.412893] EXT4-fs (vda): mounted filesystem\n[219604.118220] BUG: unable to handle page fault\n[219604.118231] Kernel panic - not syncing: Fatal exception\n");
        setup.LogFiles = [new("Latest run", logs, true), new("Run until 9 Dec 2026 14:05:06", logs, false)];
        var shell = TestShell.New(setup, host: HostOs.Windows);
        SetProperty(shell.Session, nameof(EngineSession.ContextName), EngineIds.Context(EngineId.Linux) ?? "default");
        SetProperty(shell.Session, nameof(EngineSession.State), SessionState.Connected);
        shell.Notices.Activity.Note("Pulled contoso/web:2.4");

        var window = new MainWindow(WindowChrome.For(HostOs.Windows)) { DataContext = shell, Width = width, Height = height };
        Show(window);
        Dispatcher.UIThread.RunJobs();

        var button = window.FindControl<Button>("EngineButton")!;
        button.Focus(screen == "engine-menu-keyboard" ? NavigationMethod.Tab : NavigationMethod.Pointer);
        button.Command!.Execute(null);
        Wait(shell.Engine.Refresh());
        if (screen == "engine-logs")
        {
            shell.Engine.LogsCommand.Execute(null);
            var until = DateTime.UtcNow.AddSeconds(10);
            while (shell.Logs.Selected.Logs!.Rows.Count == 0 && DateTime.UtcNow < until)
            {
                Thread.Sleep(20);
                Dispatcher.UIThread.RunJobs();
            }
        }
        if (screen == "engine-menu-short")
        {
            setup.EngineHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            shell.Engine.Lines.Single(l => l.Engine == EngineId.Windows).ToggleCommand.Execute(null);
        }
        for (var i = 0; i < 4; i++)
        {
            Thread.Sleep(40);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }

        if (screen == "engine-logs")
        {
            using var shown = window.CaptureRenderedFrame()!;
            shown.Save(Path.Combine(folder, file + ".png"), new PngBitmapEncoderOptions());
            shell.Logs.Selected.Dispose();
            window.Close();
            return;
        }
        var menu = window.FindControl<Border>("EngineMenuPanel")!;
        if (!menu.IsEffectivelyVisible) throw new InvalidOperationException($"{screen} did not open the engine menu");
        Save(window, menu, Path.Combine(folder, file + ".png"));
        window.Close();
        setup.EngineHold?.TrySetResult();
    }

    // The menu is a popup of its own; it is drawn onto the window's frame where it shows on screen.
    static void Save(Window window, Visual menu, string path)
    {
        using var frame = window.CaptureRenderedFrame()!;
        var popup = TopLevel.GetTopLevel(menu);
        if (popup is null || popup == window)
        {
            frame.Save(path, new PngBitmapEncoderOptions());
            return;
        }
        using var drawn = popup.CaptureRenderedFrame()!;
        var at = popup.PointToScreen(default);
        var origin = window.PointToScreen(default);
        using var target = new RenderTargetBitmap(frame.PixelSize, frame.Dpi);
        using (var context = target.CreateDrawingContext())
        {
            context.DrawImage(frame, new Rect(frame.Size));
            context.DrawImage(drawn, new Rect(new Point(at.X - origin.X, at.Y - origin.Y), drawn.Size));
        }
        target.Save(path, new PngBitmapEncoderOptions());
    }

    static void SetProperty(object target, string member, object? value) =>
        target.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);
}
