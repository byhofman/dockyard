using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Resources;

// Grype's report of each image scanned, by image id: the same content always has the same id, so a scan stays true for
// it until the vulnerability database learns more, and a rebuilt image is a new id without one.
sealed class ImageScans(string folder)
{
    public static string DefaultFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dockyard", "scans");

    public (ScanReport Report, DateTimeOffset At)? Load(string imageId, string image)
    {
        var file = File(imageId);
        if (!System.IO.File.Exists(file)) return null;
        try { return (VulnerabilityScanner.Parse(image, System.IO.File.ReadAllText(file)), System.IO.File.GetLastWriteTimeUtc(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    public void Save(string imageId, string grypeJson)
    {
        try
        {
            Directory.CreateDirectory(folder);
            System.IO.File.WriteAllText(File(imageId), grypeJson);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    string File(string imageId) =>
        Path.Combine(folder, string.Concat(imageId.Replace("sha256:", "", StringComparison.Ordinal).Where(char.IsAsciiLetterOrDigit)) + ".json");
}
