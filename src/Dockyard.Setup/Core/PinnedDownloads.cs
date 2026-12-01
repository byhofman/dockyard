namespace Dockyard.Core;

// Fetches what Pinned names, with the client of the host that owns it.
sealed class PinnedDownloads(HttpClient http)
{
    public Task Download(Release release, string target) => Download(release.DownloadUrl!, Pinned.Sha256Of(release.DownloadUrl!), target);

    // Only a file that matches ever reaches the target, executable; on a mismatch whatever was there stays.
    internal async Task Download(string url, string sha256, string target)
    {
        var incoming = target + ".verify";
        try
        {
            await Downloads.File(http, url, incoming);
            Checksums.VerifyHash(incoming, sha256, Path.GetFileName(new Uri(url).LocalPath));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(incoming, (UnixFileMode)0b111_101_101);
            File.Move(incoming, target, overwrite: true);
        }
        finally
        {
            File.Delete(incoming);
        }
    }

    // kind, kubectl or helm, out of its archive where it comes in one.
    public async Task Tool(CliTool tool, string target)
    {
        var release = Tools.Pinned(tool);
        if (Tools.ArchiveEntry(tool) is not { } entry)
        {
            await Download(release, target);
            return;
        }
        var archive = target + ".archive";
        try
        {
            await Download(release, archive);
            Archives.Extract(archive, entry, target);
        }
        finally
        {
            File.Delete(archive);
        }
    }
}
