using System.Formats.Tar;
using System.IO.Compression;

namespace Dockyard.Core;

static class GuestBundle
{
    public const string ResourceName = "guest.tar.gz";

    // The agent out of the bundle Dockyard carries; null for a build without one.
    public static async Task<string?> ExtractAgent(string directory)
    {
        await using var resource = typeof(Paths).Assembly.GetManifestResourceStream(ResourceName);
        if (resource is null) return null;
        await using var gzip = new GZipStream(resource, CompressionMode.Decompress);
        await using var tar = new TarReader(gzip);
        while (await tar.GetNextEntryAsync() is { } entry)
        {
            if (!entry.Name.EndsWith("/dockyard-agent", StringComparison.Ordinal) || entry.DataStream is null) continue;
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "dockyard-agent");
            await using var file = File.Create(path);
            await entry.DataStream.CopyToAsync(file);
            return path;
        }
        return null;
    }

    // Each file in a bundle by its path in the distro, with its SHA-256 as sha256sum writes it.
    public static async Task<Dictionary<string, string>> FileHashes(Stream bundle)
    {
        Dictionary<string, string> hashes = new(StringComparer.Ordinal);
        await using var gzip = new GZipStream(bundle, CompressionMode.Decompress, leaveOpen: true);
        await using var tar = new TarReader(gzip);
        while (await tar.GetNextEntryAsync() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null) continue;
            var path = "/" + entry.Name.TrimStart('.').TrimStart('/');
            hashes[path] = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(entry.DataStream));
        }
        return hashes;
    }
}
