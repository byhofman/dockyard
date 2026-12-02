using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard;
using Dockyard.Screens;

// dotnet run --project tools/Dockyard.Screens -- <folder>: every screen in light and dark, at the window's default and its
// minimum size, as PNGs in that folder.
if (args is not [var folder])
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/Dockyard.Screens -- <folder>");
    return 2;
}
folder = Path.GetFullPath(folder);
Directory.CreateDirectory(folder);
AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();

foreach (var name in Screens.SectionNames) Screens.RenderSections(name, folder);
foreach (var name in Screens.SetupNames) Screens.RenderSetup(name, folder);
foreach (var name in Screens.FileNames) Screens.RenderFile(name, folder);
foreach (var name in Screens.ErrorNames) Wait(Screens.RenderError(name, folder));
Console.WriteLine($"{Directory.GetFiles(folder, "*.png").Length} screens in {folder}");
return 0;

// The dispatcher runs on this thread, so a screen that awaits is driven here until it is done.
static void Wait(Task task)
{
    while (!task.IsCompleted)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(5);
    }
    task.GetAwaiter().GetResult();
}
