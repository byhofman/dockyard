using System.Collections.ObjectModel;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Features.Resources;

sealed class DiskViewModel : SectionViewModel
{
    bool loading;

    public DiskViewModel(ShellViewModel shell, EngineSession session) : base(shell, session)
    {
        RemoveCommand = new Command<DiskCategory>(c =>
        {
            var (title, message) = Confirm(c);
            Ask(title, message, "Remove", async d =>
            {
                d.Report($"Removing {Thing(c.Name)}…");
                var reclaimed = await Prune(Client, c.Name);
                Shell.ShowInfo($"Freed {Format.Bytes(reclaimed)}");
                await Reload();
            });
            return Task.CompletedTask;
        });
        RemoveAllCommand = new Command(() =>
        {
            Ask("Remove all unused?", ConfirmAll(Categories), "Remove all", async d =>
            {
                long total = 0;
                foreach (var name in new[] { "Containers", "Images", "Volumes", "Build cache" })
                {
                    d.Report($"Removing {Thing(name)}…");
                    total += await Prune(Client, name);
                }
                d.Report("Removing unused networks…");
                await Client.PruneNetworksAsync();
                Shell.ShowInfo($"Freed {Format.Bytes(total)}");
                await Reload();
            });
            return Task.CompletedTask;
        }, () => Categories.Any(c => c.CanRemove));
        ShowCommand = new Command<DiskCategory>(c => { Show(c); return Task.CompletedTask; });
        RefreshCommand = new Command(Reload);
        session.Connected += () => { if (IsShown) _ = Reload(); };
        session.ResourceChanged += _ => { if (IsShown) ScheduleReload(); };
    }

    public ObservableCollection<DiskCategory> Categories { get; } = [];
    public Command<DiskCategory> RemoveCommand { get; }
    public Command RemoveAllCommand { get; }
    public Command<DiskCategory> ShowCommand { get; }
    public Command RefreshCommand { get; }
    public bool IsLoading { get => loading; private set => Set(ref loading, value); }
    public string TotalText => Format.Bytes(Categories.Sum(c => c.Total));
    public string ReclaimableText => Format.Bytes(Categories.Sum(c => c.Reclaimable));

    bool IsShown => Shell.CurrentSection.Content == this;

    public override void OnShown()
    {
        if (!IsLoading) _ = Reload();
    }

    protected override void ApplyFilter() { }

    protected override void EngineGone()
    {
        Categories.Clear();
        Changed();
    }

    public override async Task Reload()
    {
        IsLoading = true;
        await SafeReload(async c =>
        {
            var df = await c.DiskUsageAsync();
            Categories.Clear();
            foreach (var cat in DiskSummary.From(df, Session.Containers.Items)) Categories.Add(cat);
            Changed();
        });
        IsLoading = false;
    }

    void Changed()
    {
        Raise(nameof(TotalText), nameof(ReclaimableText));
        RemoveAllCommand.Refresh();
    }

    void Show(DiskCategory category)
    {
        if (category.Section is not { } id || Shell.Sections.FirstOrDefault(s => s.Id == id) is not { } section) return;
        var usage = section.Content switch
        {
            ImagesViewModel images => images.Usage,
            VolumesViewModel volumes => volumes.Usage,
            _ => null,
        };
        if (usage is not null) usage.Current = UsageFilter.Kind.Unused;
        Shell.ShowSection(id);
    }

    static string Thing(string category) => category switch
    {
        "Containers" => "stopped containers",
        "Build cache" => "the unused build cache",
        _ => $"unused {category.ToLowerInvariant()}",
    };

    internal static (string Title, string Message) Confirm(DiskCategory c)
    {
        var names = Names(c.Unused);
        var frees = $"Frees {c.ReclaimableText}.";
        return c.Name switch
        {
            "Images" => ("Remove all unused images?",
                $"Removes {Count(c.Unused.Count, "image", "images")} no container uses, tagged ones too: {names}. One you built yourself is gone until you build it again. {frees}"),
            "Containers" => ("Remove stopped containers?",
                $"Removes {Count(c.Unused.Count, "stopped container", "stopped containers")}: {names}. What they wrote outside a volume is lost. {frees}"),
            "Volumes" => ("Remove unused volumes?",
                $"Removes {Count(c.Unused.Count, "volume", "volumes")} no container uses: {names}. Their data is deleted and cannot be recovered. {frees}"),
            _ => ("Remove the unused build cache?",
                $"Removes {Count(c.Unused.Count, "cache entry", "cache entries")} no build is using. The next builds take longer while the cache fills again. {frees}"),
        };
    }

    internal static string ConfirmAll(IEnumerable<DiskCategory> categories)
    {
        var by = categories.ToDictionary(c => c.Name);
        int N(string name) => by.TryGetValue(name, out var c) ? c.Unused.Count : 0;
        var frees = Format.Bytes(by.Values.Sum(c => c.Reclaimable));
        return $"Removes {Count(N("Containers"), "stopped container", "stopped containers")}, then every image and volume no remaining container uses "
            + $"({Count(N("Images"), "image", "images")}, tagged ones too, and {Count(N("Volumes"), "volume", "volumes")} now), the unused build cache and unused networks. "
            + $"Volume data is deleted and cannot be recovered. What a running container uses stays. Frees at least {frees}.";
    }

    static async Task<long> Prune(DockerClient client, string category) => category switch
    {
        "Containers" => (await client.PruneContainersAsync()).SpaceReclaimed,
        "Images" => (await client.PruneImagesAsync(danglingOnly: false)).SpaceReclaimed,
        "Volumes" => (await client.PruneVolumesAsync()).SpaceReclaimed,
        "Build cache" => (await client.PruneBuildCacheAsync()).SpaceReclaimed,
        _ => 0,
    };
}
