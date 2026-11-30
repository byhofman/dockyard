using System.Text.Json;

namespace Dockyard.Shared;

// The resource saver's two settings, as dockyard-host reads them from Dockyard's settings file each time it looks: the
// engine frees its memory after FreeAfter idle, and stops after StopAfter. Null is never.
readonly record struct IdleSettings(TimeSpan? FreeAfter, TimeSpan? StopAfter)
{
    public const string FreeKey = "FreeMemoryAfterMinutes";
    public const string StopKey = "StopEngineAfterMinutes";
    public const int DefaultFreeMinutes = 5;
    public const int DefaultStopMinutes = 0;

    public static readonly string SettingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dockyard", "settings.json");

    public bool StopDue(TimeSpan? idle) => idle is { } i && StopAfter is { } after && i >= after;

    public static IdleSettings Read(string file)
    {
        int free = DefaultFreeMinutes, stop = DefaultStopMinutes;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            if (document.RootElement.TryGetProperty(FreeKey, out var f) && f.TryGetInt32(out var fm)) free = fm;
            if (document.RootElement.TryGetProperty(StopKey, out var s) && s.TryGetInt32(out var sm)) stop = sm;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return new(Minutes(free), Minutes(stop));
    }

    static TimeSpan? Minutes(int minutes) => minutes > 0 ? TimeSpan.FromMinutes(minutes) : null;
}
