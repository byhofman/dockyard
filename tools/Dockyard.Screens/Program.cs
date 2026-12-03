using System.Globalization;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard;
using Dockyard.Screens;

// dotnet run --project tools/Dockyard.Screens -- [--scale <n>] <folder> [<name prefix>]: every screen, or those whose name
// starts with the prefix, in light and dark, at the window's default and its minimum size, as PNGs in that folder, drawn at
// n pixels per point (1 when left out; 2 for a sharp shot on a website).
var scale = 1.0;
var rest = args;
if (args.FirstOrDefault() == "--scale")
{
    scale = args.Length > 1 && double.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0;
    rest = [.. args.Skip(2)];
}
if (scale == 0 || rest.Length is not (1 or 2))
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/Dockyard.Screens -- [--scale <n>] <folder> [<name prefix>]");
    return 2;
}
Screens.Scale = scale;
var folder = rest[0];
var only = rest.Length == 2 ? rest[1] : "";
folder = Path.GetFullPath(folder);
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
Directory.CreateDirectory(folder);
AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();

var definitions = Directory.CreateTempSubdirectory("dockyard-screens-clusters-");
ClusterDefinitions.Folder = definitions.FullName;
ClusterDefinitions.Save("dev", Screens.DevDefinition);
try
{
    foreach (var name in Screens.SectionNames.Where(Wanted)) Screens.RenderSections(name, folder);
    foreach (var name in Screens.SetupNames.Where(Wanted)) Screens.RenderSetup(name, folder);
    foreach (var name in Screens.FileNames.Where(Wanted)) Screens.RenderFile(name, folder);
    foreach (var name in Screens.ErrorNames.Where(Wanted)) Wait(Screens.RenderError(name, folder));
    foreach (var name in Screens.EngineNames.Where(Wanted)) Screens.RenderEngine(name, folder);
}
finally { definitions.Delete(recursive: true); }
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

bool Wanted(string name) => name.StartsWith(only, StringComparison.Ordinal);
