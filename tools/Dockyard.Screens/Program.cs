using System.Globalization;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard;
using Dockyard.Screens;

// dotnet run --project tools/Dockyard.Screens -- [--scale <n>] [--os macos|windows] <folder> [<name prefix>]: every screen,
// or those whose name starts with the prefix, in light and dark, at the window's default and its minimum size, as PNGs in
// that folder, drawn at n pixels per point (1 when left out; 2 for a sharp shot on a website), on a Mac or a Windows PC
// (macos when left out).
var scale = 1.0;
var os = Dockyard.Dashboard.Common.HostOs.MacOS;
var rest = new List<string>();
var usable = true;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--scale":
            usable &= i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out scale) && scale > 0;
            break;
        case "--os":
            usable &= i + 1 < args.Length && args[++i] is "macos" or "windows";
            if (usable) os = args[i] == "windows" ? Dockyard.Dashboard.Common.HostOs.Windows : Dockyard.Dashboard.Common.HostOs.MacOS;
            break;
        default:
            usable &= !args[i].StartsWith("--", StringComparison.Ordinal);
            rest.Add(args[i]);
            break;
    }
}
if (!usable || rest.Count is not (1 or 2))
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/Dockyard.Screens -- [--scale <n>] [--os macos|windows] <folder> [<name prefix>]");
    return 2;
}
Screens.Scale = scale;
Screens.Os = os;
var folder = rest[0];
var only = rest.Count == 2 ? rest[1] : "";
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
