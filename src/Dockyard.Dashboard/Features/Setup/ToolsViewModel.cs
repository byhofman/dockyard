using Dockyard.Dashboard.Common;
using Dockyard.Setup;
using LockingProcess = Dockyard.Core.LockingProcess;

namespace Dockyard.Dashboard.Features.Setup;

// The package manager: every component by group, where the tools come from, updates, and the import from Docker Desktop.
sealed class ToolsViewModel : Observable
{
    readonly ISetupSource source;
    readonly INotifier? notices;
    readonly ToolCheck? tools;
    IReadOnlyList<ComponentGroup> groups = [];
    SetupRun? run;
    bool isLoading, isChecking;
    // By component: the rows are made anew on every load, also while a run goes on.
    readonly Dictionary<string, string> busy = [];

    public ToolsViewModel(ISetupSource source, INotifier? notices = null, ToolCheck? tools = null)
    {
        this.source = source;
        this.notices = notices;
        this.tools = tools;
        var definition = source.SettingDefinitions.First(d => d.Key == SettingDefinitions.Source);
        SourceSetting = new SettingItem(definition, source.GetSetting(definition.Key), ChangeSource);
        var prereleases = source.SettingDefinitions.First(d => d.Key == SettingDefinitions.IncludePrereleases);
        PrereleaseSetting = new SettingItem(prereleases, source.GetSetting(prereleases.Key), ChangeWhatIsOffered);
        var cooldown = source.SettingDefinitions.First(d => d.Key == SettingDefinitions.UpdateCooldown);
        CooldownSetting = new SettingItem(cooldown, source.GetSetting(cooldown.Key), ChangeWhatIsOffered);
        RefreshCommand = new Command(Load, () => !IsBusy);
        UpdateAllCommand = new Command(UpdateAll, () => !IsBusy && HasUpdates);
        ImportCommand = new Command(AskImport, () => !IsBusy);
        AddCommand = new Command<ComponentItem>(item => Act(item, $"Adding {item.Row.Title}", "Adding…", $"Added {item.Row.Title}", p => source.Add(item.Row.Id, p)));
        UpdateCommand = new Command<ComponentItem>(UpdateOne);
        RemoveCommand = new Command<ComponentItem>(AskRemove);
        HoldCommand = new Command<ComponentItem>(AskHold);
        UninstallCommand = new Command(AskUninstall, () => !IsBusy);
        Show(source.Components());
    }

    public SettingItem SourceSetting { get; }
    public SettingItem PrereleaseSetting { get; }
    public SettingItem CooldownSetting { get; }
    public IReadOnlyList<ComponentGroup> Groups { get => groups; private set { if (Set(ref groups, value)) Raise(nameof(HasUpdates), nameof(Summary), nameof(IsEmpty)); } }
    public bool IsEmpty => groups.Count == 0 && hasLoaded;
    public bool IsLoading { get => isLoading; private set { if (Set(ref isLoading, value)) Raise(nameof(IsEmpty), nameof(Summary), nameof(ShowsProgress)); } }

    // Until the first check the rows know no versions, and would all say "Not installed".
    public bool HasLoaded { get => hasLoaded; private set { if (Set(ref hasLoaded, value)) Raise(nameof(IsEmpty), nameof(Summary)); } }
    bool hasLoaded, loadFailed;
    IEnumerable<ComponentItem> Items => groups.SelectMany(g => g.Items);
    IReadOnlyList<ComponentItem> Updatable => Items.Where(i => i.Row.CanUpdate).ToList();
    public bool HasUpdates => Updatable.Count > 0;

    public string Summary
    {
        get
        {
            if (!hasLoaded) return loadFailed ? "Could not check what is installed. Check for updates to try again." : "Checking what is installed…";
            var installed = Items.Count(i => i.Row.Installed is not null);
            var moves = Items.Count(i => i.Moves);
            var updates = Updatable.Count - moves;
            var waiting = Items.Count(i => i.WaitText is not null);
            var failed = Items.Count(i => i.Row.CheckError is not null);
            List<string> parts = [$"{installed} of {Items.Count()} installed"];
            if (updates > 0) parts.Add(updates == 1 ? "1 update available" : $"{updates} updates available");
            if (moves > 0) parts.Add($"{moves} to move to the version you chose");
            if (waiting > 0) parts.Add(waiting == 1 ? "1 update waiting" : $"{waiting} updates waiting");
            if (Items.Count(i => i.Row.HeldBack is not null) is > 0 and var heldBack) parts.Add(heldBack == 1 ? "1 update held back" : $"{heldBack} updates held back");
            if (failed > 0) parts.Add($"{failed} could not be checked");
            if (parts.Count == 1) parts.Add("all up to date");
            return string.Join(", ", parts);
        }
    }

    // What runs now or ran last; one at a time, as the facade does.
    public SetupRun? Run { get => run; private set { if (Set(ref run, value)) Raise(nameof(IsBusy), nameof(ShowsProgress)); Refresh(); } }
    public bool IsChecking => isChecking;
    public bool IsBusy => isChecking || run is { IsRunning: true };
    public bool ShowsProgress => IsLoading || IsBusy;

    public Command RefreshCommand { get; }
    public Command UpdateAllCommand { get; }
    public Command ImportCommand { get; }
    public Command<ComponentItem> AddCommand { get; }
    public Command<ComponentItem> UpdateCommand { get; }
    public Command<ComponentItem> RemoveCommand { get; }
    public Command<ComponentItem> HoldCommand { get; }
    public Command UninstallCommand { get; }

    public Task Load() => loading is { IsCompleted: false } ? loading : loading = LoadNow();
    Task? loading;

    // A check that began before a change ended can have read what was there before it.
    async Task LoadAfterChange()
    {
        if (loading is { IsCompleted: false } earlier) await earlier;
        await (loading = LoadNow());
    }

    async Task LoadNow()
    {
        IsLoading = true;
        try
        {
            Show(await source.ComponentsAsync(CancellationToken.None));
            HasLoaded = true;
            ShowSource();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or HttpRequestException)
        {
            loadFailed = true;
            notices?.ShowError(Failures.Explain(ex, "tools"));
        }
        finally { IsLoading = false; }
    }

    void Show(IReadOnlyList<ComponentRow> rows)
    {
        Groups = ComponentGroup.Of(rows.Select(r => new ComponentItem(r, r.Id == source.SelfId) { BusyText = busy.GetValueOrDefault(r.Id) }));
    }

    // What is set, which a move that did not happen or a change from the command line makes differ from what the picker shows.
    void ShowSource()
    {
        foreach (var item in new[] { SourceSetting, PrereleaseSetting, CooldownSetting }.Where(i => !i.IsWorking))
            try { item.Show(source.GetSetting(item.Definition.Key)); }
            catch (Exception ex) when (ex is InvalidOperationException or IOException) { }
    }

    void Refresh()
    {
        RefreshCommand.Refresh();
        UpdateAllCommand.Refresh();
        ImportCommand.Refresh();
        UninstallCommand.Refresh();
    }

    Task UpdateOne(ComponentItem item) => item.Moves
        ? Act(item, $"Moving {item.Row.Title} to {item.Row.Target}", "Moving…", $"Moved {item.Row.Title} to {item.Row.Target}", p => source.Update([item.Row.Id], p), ids: [item.Row.Id])
        : Act(item, $"Updating {item.Row.Title}", "Updating…", $"Updated {item.Row.Title}", p => source.Update([item.Row.Id], p), ids: [item.Row.Id]);

    Task UpdateAll()
    {
        var items = Updatable;
        if (items.Count == 1) return UpdateOne(items[0]);
        return Act(items, $"Updating {items.Count} components", "Updating…", $"Updated {items.Count} components",
            p => source.Update(items.Select(i => i.Row.Id).ToList(), p), ids: items.Select(i => i.Row.Id).ToList());
    }

    async Task ChangeSource(SettingItem item, string value)
    {
        await Act([], $"Moving the tools to {Shown(item.Definition, value)}", "", $"Moved the tools to {Shown(item.Definition, value)}", async p =>
        {
            item.Status = $"Moving docker, kind, kubectl and helm to {Shown(item.Definition, value)}…";
            try { await source.SetSetting(item.Definition.Key, value, p); }
            finally { item.Status = null; }
        });
        ShowSource();
    }

    // What has an update depends on it, so the components are checked again.
    async Task ChangeWhatIsOffered(SettingItem item, string value)
    {
        item.Error = null;
        try { await source.SetSetting(item.Definition.Key, value, new Progress<SetupProgress>()); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            item.Error = Failures.Explain(ex, "tools");
            ShowSource();
            return;
        }
        await LoadAfterChange();
    }

    static string Shown(SettingDefinition definition, string value) =>
        definition is { Choices: { } choices, ChoiceTitles: { } titles } && choices.ToList().IndexOf(value) is var at and >= 0 ? titles[at] : value;

    Task AskRemove(ComponentItem item)
    {
        notices?.Open(new Dialog($"Remove {item.Row.Title}?", RemoveText(item.Row), "Remove",
            d => Act(item, $"Removing {item.Row.Title}", "Removing…", $"Removed {item.Row.Title}", p => source.Remove(item.Row.Id, item.Row.HasData && d.Option, p)), danger: true,
            optionText: item.Row.HasData ? "Also remove its images and containers" : null));
        return Task.CompletedTask;
    }

    Task AskHold(ComponentItem item)
    {
        if (item.Row.NoVersionBecause is { } why)
        {
            notices?.Open(item.Row.Target is null
                ? Dialog.Notice($"Version of {item.Row.Title}", why)
                : new Dialog($"Version of {item.Row.Title}", $"It is held at {item.Row.Target}, which cannot be had here. {why}", "Follow the newest", async _ =>
                {
                    await source.SetTargetVersion(item.Row.Id, null);
                    await LoadAfterChange();
                }));
            return Task.CompletedTask;
        }
        var goBack = item.Row.Previous is { } previous ? $"Go back to {previous}" : null;
        var updates = new DialogField("Updates", choices: goBack is null ? [FollowNewest, HoldAt] : [FollowNewest, HoldAt, goBack]) { Choice = item.Row.Target is null ? FollowNewest : HoldAt };
        var version = new DialogField("Version", item.Row.Target ?? item.Row.Installed ?? "", "1.2.3") { Validate = HoldProblem, IsShown = item.Row.Target is not null };
        // A version that breaks a rule is the user's to choose, once they have read which: confirming the same again sets it.
        string? warnedOf = null;
        void Warn(Dialog d, IReadOnlyList<string> warnings, string choice)
        {
            if (warnings.Count == 0 || warnedOf == choice) return;
            warnedOf = choice;
            d.ConfirmText = "Do it anyway";
            d.IsDanger = true;
            throw new InvalidOperationException(string.Join(" ", warnings));
        }
        var dialog = new Dialog($"Version of {item.Row.Title}", HoldText(item.Row), "Set", async d =>
        {
            if (goBack is not null && updates.Choice == goBack)
            {
                var plan = await source.PlanRollBack(item.Row.Id);
                Warn(d, plan.Warnings, goBack);
                var moves = string.Join(" and ", plan.Moves.Select(m => $"{m.Title} to {m.To}"));
                // Once this dialog is gone, since the run can ask about programs that use the files. Hide may have closed it already.
                void Run() => _ = Act(Items.Where(i => plan.Moves.Any(m => m.Id == i.Row.Id)).ToList(), $"Moving {moves}", "Moving…", $"Moved {moves}, and held there", p => source.RollBack(plan, p), plan.Moves.Select(m => m.Id).ToList());
                if (d.IsClosed) Run();
                else d.Closed += Run;
                return;
            }
            var held = updates.Choice == HoldAt ? Typed(version.Value) : null;
            if (held is not null) Warn(d, await source.VersionWarnings(item.Row.Id, held), held);
            await source.SetTargetVersion(item.Row.Id, held);
            await LoadAfterChange();
            notices?.ShowInfo(held is null ? $"{item.Row.Title} follows the newest version"
                : held == item.Row.Installed ? $"{item.Row.Title} stays at {held}"
                : $"{item.Row.Title} is held at {held}. Move brings it there.");
        }, fields: [updates, version], canConfirm: _ => updates.Choice != HoldAt || version.Value.Length > 0 && HoldProblem(version.Value) is null);
        void Changed()
        {
            version.IsShown = updates.Choice == HoldAt;
            warnedOf = null;
            dialog.ConfirmText = "Set";
            dialog.IsDanger = false;
        }
        updates.Changed += Changed;
        version.Changed += Changed;
        notices?.Open(dialog);
        return Task.CompletedTask;
    }

    internal const string FollowNewest = "Follow the newest", HoldAt = "Hold at a version";

    // A release's tag as it is copied from its page.
    static string Typed(string text) => text.Trim() is ['v' or 'V', >= '0' and <= '9', ..] tag ? tag[1..] : text.Trim();

    internal static string HoldText(ComponentRow row) =>
        $"{row.Installed} is installed{(row.Target is null && row.Newest is { } newest ? newest == row.Installed ? ", the newest" : $"; {newest} is the newest" : "")}. "
        + "Held at a version, updates move it there, also from a newer one, and leave it there."
        + (row.Group == "Dockyard" ? " An older Dockyard can lack what you use now, and forgets settings it does not know." : "");

    internal static string? HoldProblem(string text) =>
        text.Trim().Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(Typed(text), @"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$") ? null : "Use a version such as 1.2.3";

    // What goes and what stays.
    internal static string RemoveText(ComponentRow row)
    {
        var how = row.Source == SettingDefinitions.DockyardSource ? "" : $" through {row.Source}";
        var stays = row.HasData ? "Its images and containers stay unless you choose otherwise below." : "Your images, containers and settings stay.";
        var without = row.UsedBy.Count == 0 ? "" : $" Without it these stop working: {string.Join(", ", row.UsedBy)}.";
        return $"{row.Title} is taken off this computer{how}.{without} {stays} You can add it again here later.";
    }

    Task AskUninstall()
    {
        var keepable = Keepable;
        var fields = keepable.Select(i => DialogField.Check(KeepLabel(i.Row))).ToList();
        IReadOnlyList<string> Kept(Dialog d) => keepable.Where(i => d.Field(KeepLabel(i.Row)).IsChecked).Select(i => i.Row.Id).ToList();
        var dialog = new Dialog("Uninstall Dockyard?",
            keepable.Count == 0 ? UninstallText : UninstallText + " What you tick below stays installed and keeps working without Dockyard; a kept engine keeps its images.",
            "Uninstall", d =>
            {
                var keep = Kept(d);
                return Act(Items.Where(i => i.IsSelf).ToList(), "Uninstalling Dockyard", "Uninstalling…", "Uninstalled Dockyard", p => source.Uninstall(d.Option, keep, p));
            }, danger: true, fields: fields, optionText: DeleteDataText([]));
        foreach (var field in fields) field.Changed += () => dialog.OptionText = DeleteDataText(Kept(dialog));
        notices?.Open(dialog);
        return Task.CompletedTask;
    }

    // What deleting images and containers can still take: those of the engines that go, none when every engine stays.
    internal string? DeleteDataText(IReadOnlyCollection<string> kept)
    {
        var engines = Items.Where(i => i.Row.Installed is not null && i.Row.HoldsContainers).ToList();
        var going = engines.Where(e => !kept.Contains(e.Row.Id)).ToList();
        if (going.Count == engines.Count) return "Also delete my images and containers";
        return going.Count == 0 ? null : $"Also delete the images and containers of {string.Join(" and ", going.Select(e => e.Row.Title))}";
    }

    // Installed by Dockyard and able to work without it: what the package manager brought stays anyway.
    internal IReadOnlyList<ComponentItem> Keepable =>
        Items.Where(i => source.KeepableOnUninstall.Contains(i.Row.Id) && i.Row.Installed is not null && i.Row.Source == SettingDefinitions.DockyardSource).ToList();

    static string KeepLabel(ComponentRow row) => $"Keep {row.Title}";

    Task AskImport()
    {
        notices?.Open(new Dialog("Import from Docker Desktop?", ImportText, "Import", _ => Act([], "Importing from Docker Desktop", "", "Imported from Docker Desktop", source.Import)));
        return Task.CompletedTask;
    }

    public const string UninstallText = "Removes Dockyard, its engines, the tools it downloaded and the docker contexts. Tools your package manager installed stay; remove those with the package manager.";

    public const string ImportText = "Copy your images, volumes and containers from Docker Desktop. It is started if it is not running, and keeps everything. Containers arrive stopped.";

    Task Act(ComponentItem item, string heading, string busyText, string doneText, Func<IProgress<SetupProgress>, Task> act, IReadOnlyList<string>? ids = null) =>
        Act([item], heading, busyText, doneText, act, ids);

    Task Act(IReadOnlyList<ComponentItem> items, string heading, string busyText, string doneText, Func<IProgress<SetupProgress>, Task> act, IReadOnlyList<string>? ids) =>
        ids is null ? Act(items, heading, busyText, doneText, act) : ActUnlocked(items, heading, busyText, doneText, act, ids);

    // An update that a running process would make fail is not started: the processes are shown, and what the user agrees to
    // stop is stopped first. Without agreement nothing is changed.
    async Task ActUnlocked(IReadOnlyList<ComponentItem> items, string heading, string busyText, string doneText, Func<IProgress<SetupProgress>, Task> act, IReadOnlyList<string> ids)
    {
        if (IsBusy) return;
        IReadOnlyList<LockingProcess> locking;
        Checking(items, true);
        try { locking = await source.LockingProcesses(ids); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            notices?.ShowInfo("Could not check whether a running program uses these files. If the update fails, close what uses them and try again.");
            locking = [];
        }
        finally { Checking(items, false); }
        if (locking.Count == 0)
        {
            await Act(items, heading, busyText, doneText, act);
            return;
        }
        notices?.Open(new Dialog("Stop running processes?", LockText(locking), "Stop and update", async d =>
        {
            d.Report("Stopping…");
            await source.StopProcesses(locking);
            await Act(items, heading, busyText, doneText, act);
        }, danger: true));
    }

    // Asking Windows which programs use the files can take a while, and the click must not look lost.
    void Checking(IReadOnlyList<ComponentItem> items, bool on)
    {
        isChecking = on;
        foreach (var i in items)
        {
            if (on) busy[i.Row.Id] = CheckingText;
            else busy.Remove(i.Row.Id);
            foreach (var shown in Items.Append(i).Where(s => s.Row.Id == i.Row.Id)) shown.BusyText = on ? CheckingText : null;
        }
        Raise(nameof(IsChecking), nameof(IsBusy), nameof(ShowsProgress));
        Refresh();
    }

    public const string CheckingText = "Checking what uses its files…";

    internal static string LockText(IReadOnlyList<LockingProcess> processes)
    {
        var shown = processes.Take(8).Select(p => $"{p.Name} ({p.Id}){(string.IsNullOrWhiteSpace(p.CommandLine) ? "" : ": " + Shorten(p.CommandLine))}");
        var more = processes.Count > 8 ? $"\nand {processes.Count - 8} more" : "";
        return "Windows does not let the update replace files that are in use, and it would fail and leave the tool without its command. "
            + $"These processes use them:\n{string.Join("\n", shown)}{more}\nStopping them ends whatever they are doing.";
    }

    static string Shorten(string line) => line.Length <= 120 ? line : line[..117] + "…";

    // The rows and the page show that it runs and the step at hand; what it writes goes to the activity log, and how it
    // ended is said once it has.
    async Task Act(IReadOnlyList<ComponentItem> items, string heading, string busyText, string doneText, Func<IProgress<SetupProgress>, Task> act)
    {
        if (IsBusy) return;
        var now = new SetupRun(heading, notices?.Activity);
        Run = now;
        foreach (var i in items)
        {
            busy[i.Row.Id] = busyText;
            i.BusyText = busyText;
        }
        using var working = notices?.Activity.Working(heading);
        try
        {
            await act(now);
            now.Finish();
        }
        catch (Exception ex) { now.Finish(Failures.Explain(ex, "tools")); }
        finally
        {
            foreach (var i in items) busy.Remove(i.Row.Id);
            foreach (var i in Items.Where(i => items.Any(done => done.Row.Id == i.Row.Id))) i.BusyText = null;
            Raise(nameof(IsBusy), nameof(ShowsProgress));
            Refresh();
        }
        if (tools is not null) _ = tools.Refresh();
        // Also after a failure: part of it may have happened, as one update of several.
        await LoadAfterChange();
        if (now.Error is { } error) notices?.ShowError(error);
        else notices?.ShowInfo(doneText);
    }
}
