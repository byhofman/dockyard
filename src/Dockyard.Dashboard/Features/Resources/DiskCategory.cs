using Dockyard.Dashboard.Shell;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Features.Resources;

// What one kind of thing takes on disk, and what of it nothing uses: the names of those, and their bar beside the others.
sealed record DiskCategory(string Name, long Total, long Reclaimable, int Count, IReadOnlyList<string> Unused)
{
    // The largest category's total, which every bar is measured against so the bars compare sizes.
    public long Largest { get; init; } = 1;

    public string TotalText => Format.Bytes(Total);
    public string ReclaimableText => Format.Bytes(Reclaimable);
    public string InUseText => Format.Bytes(Math.Max(0, Total - Reclaimable));
    public double Share => Largest > 0 ? (double)Total / Largest : 0;
    public double ReclaimableShare => Largest > 0 ? (double)Reclaimable / Largest : 0;
    public bool CanRemove => Reclaimable > 0 || Unused.Count > 0;
    public SectionId? Section => Name switch
    {
        "Containers" => SectionId.Containers,
        "Images" => SectionId.Images,
        "Volumes" => SectionId.Volumes,
        _ => null,
    };
    public bool HasSection => Section is not null;
    public string RemoveText => Name == "Containers" ? "Remove stopped…" : "Remove unused…";
    public string ShowText => Name == "Containers" ? "Show containers" : $"Show unused {Name.ToLowerInvariant()}";
    public string ShowTip => Name == "Containers" ? "Open Containers" : $"Open {Name} with only the unused ones";
}
