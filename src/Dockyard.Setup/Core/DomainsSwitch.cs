namespace Dockyard.Core;

// Whether dockyard-host serves container domains: on unless Dockyard.Setup said off, so they work from the first logon
// without the tray or the dashboard ever running. Kept on disk, so a dockyard-host started again keeps the choice.
static class DomainsSwitch
{
    public static readonly string OffMarker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockyard", "domains.off");

    public static bool On(string marker) => !File.Exists(marker);

    public static void Set(bool on, string marker)
    {
        if (on)
        {
            File.Delete(marker);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        File.WriteAllText(marker, "");
    }
}
