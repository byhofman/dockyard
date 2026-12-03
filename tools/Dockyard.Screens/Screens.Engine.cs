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
    public static readonly string[] EngineNames = ["engine-menu-long", "engine-menu-recovery", "engine-menu-short", "engine-menu-keyboard"];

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
        var shell = TestShell.New(setup, host: HostOs.Windows);
        SetProperty(shell.Session, nameof(EngineSession.ContextName), EngineIds.Context(EngineId.Linux) ?? "default");
        SetProperty(shell.Session, nameof(EngineSession.State), SessionState.Connected);
        shell.Notices.Activity.Note("Pulled contoso/web:2.4");

        var window = new MainWindow(WindowChrome.For(HostOs.Windows)) { DataContext = shell, Width = width, Height = height };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var button = window.FindControl<Button>("EngineButton")!;
        button.Focus(screen == "engine-menu-keyboard" ? NavigationMethod.Tab : NavigationMethod.Pointer);
        button.Command!.Execute(null);
        Wait(shell.Engine.Refresh());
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
