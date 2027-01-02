namespace Dockyard.Core;

// Fetches what Pinned names, or a version the user chose, with the client of the host that owns it.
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

    // A tool, out of its archive where it comes in one: the pinned version, or the one chosen. Returns what it fetched.
    public async Task<Release> Tool(CliTool tool, Release pin, SemVer? chosen, string target)
    {
        var release = chosen is null || chosen == pin.Version ? pin : PublishedVersions.Of(pin, chosen);
        var sha256 = release == pin ? Pinned.Sha256Of(pin.DownloadUrl!) : await PublishedSum(tool, release.DownloadUrl!);
        if (Tools.ArchiveEntry(tool) is not { } entry)
        {
            await Download(release.DownloadUrl!, sha256, target);
            return release;
        }
        var archive = target + ".archive";
        try
        {
            await Download(release.DownloadUrl!, sha256, archive);
            Archives.Extract(archive, entry, target);
        }
        finally
        {
            File.Delete(archive);
        }
        return release;
    }

    public async Task<bool> IsPublished(CliTool tool, Release pin, SemVer version)
    {
        if (version == pin.Version) return true;
        try
        {
            await PublishedSum(tool, PublishedVersions.Of(pin, version).DownloadUrl!);
            return true;
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return false; }
    }

    async Task<string> PublishedSum(CliTool tool, string url)
    {
        var sums = PublishedVersions.ChecksumUrl(tool, url);
        using var response = await http.GetAsync(sums);
        Downloads.EnsureSuccess(response, sums);
        return Checksums.Published(await response.Content.ReadAsStringAsync(), Path.GetFileName(new Uri(url).LocalPath));
    }
}
