using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Resources;

static class DiskSummary
{
    public static List<DiskCategory> From(SystemDf df, IEnumerable<ContainerItem> containers)
    {
        var usedImages = containers.Select(c => c.ImageId).ToHashSet();
        var images = df.Images ?? [];
        var dfContainers = df.Containers ?? [];
        var volumes = df.Volumes ?? [];
        var cache = df.BuildCache ?? [];
        var unusedImages = images.Where(i => !usedImages.Contains(i.Id)).ToList();
        var stopped = dfContainers.Where(c => c.State is not ("running" or "paused" or "restarting")).ToList();
        var unusedVolumes = volumes.Where(v => v.UsageData?.RefCount == 0).ToList();
        var unusedCache = cache.Where(b => !b.InUse).ToList();
        List<DiskCategory> categories =
        [
            new(DiskKind.Images, images.Sum(i => i.Size), unusedImages.Sum(i => i.Size), images.Count, unusedImages.Select(ImageName).ToList()),
            new(DiskKind.Containers, dfContainers.Sum(c => c.SizeRw), stopped.Sum(c => c.SizeRw), dfContainers.Count,
                stopped.Select(c => c.Names.FirstOrDefault()?.TrimStart('/') ?? c.Id[..Math.Min(12, c.Id.Length)]).ToList()),
            new(DiskKind.Volumes, volumes.Sum(v => Math.Max(0, v.UsageData?.Size ?? 0)), unusedVolumes.Sum(v => Math.Max(0, v.UsageData?.Size ?? 0)), volumes.Count,
                unusedVolumes.Select(v => new VolumeRow(v.Name, v.Driver, v.Mountpoint, null, [], new Dictionary<string, string>()).DisplayName).ToList()),
            new(DiskKind.BuildCache, cache.Sum(b => b.Size), unusedCache.Sum(b => b.Size), cache.Count, unusedCache.Select(b => b.ID).ToList()),
        ];
        var largest = Math.Max(1, categories.Max(c => c.Total));
        return categories.Select(c => c with { Largest = largest }).ToList();
    }

    static string ImageName(ImageSummary image) =>
        image.RepoTags?.FirstOrDefault(t => t != "<none>:<none>") is { } tag ? tag
        : image.Id.StartsWith("sha256:", StringComparison.Ordinal) ? image.Id[7..Math.Min(19, image.Id.Length)] : image.Id[..Math.Min(12, image.Id.Length)];
}
