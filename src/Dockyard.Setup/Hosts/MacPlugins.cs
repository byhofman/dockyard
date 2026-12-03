using static Dockyard.Hosts.MacLayout;

namespace Dockyard.Hosts;

// docker's CLI plugins on a Mac: another Docker app's linked ones are set aside for Dockyard's and put back after.
static class MacPlugins
{
    public static void SetAsideLinkedPlugin(string plugin, string linksDir)
    {
        if (new FileInfo(plugin).LinkTarget is null) return;
        Directory.CreateDirectory(linksDir);
        var kept = Path.Combine(linksDir, Path.GetFileName(plugin));
        if (new FileInfo(kept).LinkTarget is null) File.Move(plugin, kept);
        else File.Delete(plugin);
    }

    public static void RemovePlugin(string plugin, string linksDir)
    {
        if (!Directory.Exists(Path.GetDirectoryName(plugin))) return;
        // A link is another app's, back in its place: Dockyard's own are plain files. Asking twice must not take it away.
        if (new FileInfo(plugin).LinkTarget is not null) return;
        File.Delete(plugin);
        var kept = Path.Combine(linksDir, Path.GetFileName(plugin));
        if (new FileInfo(kept).LinkTarget is not null) File.Move(kept, plugin);
    }
}
