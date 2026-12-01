using System.Text.Json;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Features.Setup;

// A row per setting definition but the download source and prereleases, which are set in Tools beside the tools and the
// updates they change. A change applies at once; an engine's daemon.json is edited in a dialog and applied there. A tab
// per group of settings, the domains one with the user's own domains under dockyard.internal's, then the registries docker
// is logged in to, and Tools last.
sealed class SettingsViewModel : Observable
{
    readonly ISetupSource source;
    readonly ShellViewModel? shell;
    SettingsTab? selectedTab;

    public SettingsViewModel(ISetupSource source, ShellViewModel? shell = null, ToolsViewModel? tools = null, RegistriesViewModel? registries = null,
        DomainsViewModel? domains = null)
    {
        this.source = source;
        this.shell = shell;
        Items = source.SettingDefinitions
            .Where(d => d.Key is not (SettingDefinitions.Source or SettingDefinitions.IncludePrereleases))
            .Select(d => new SettingItem(d, d.Kind == SettingKind.EngineFile ? "" : source.GetSetting(d.Key), Change, Edit))
            .ToList();
        // The facade's order keeps a group's settings together.
        Groups = Items.GroupBy(i => i.Definition.Group).Select(g => new SettingGroup(g.Key, g.ToList())).ToList();
        Tools = tools;
        Tabs =
        [
            .. Groups.Select(g => g.Title == SettingDefinitions.DomainsGroup && domains is not null
                ? new SettingsTab(g.Title, new DomainsPage(g, domains)) : new SettingsTab(g.Title, g)),
            .. registries is null ? Array.Empty<SettingsTab>() : [new SettingsTab("Registries", registries)],
            .. tools is null ? Array.Empty<SettingsTab>() : [new SettingsTab(SettingDefinitions.ToolsGroup, tools)],
        ];
        selectedTab = Tabs.FirstOrDefault();
    }

    public IReadOnlyList<SettingItem> Items { get; }
    public IReadOnlyList<SettingGroup> Groups { get; }
    public ToolsViewModel? Tools { get; }
    public IReadOnlyList<SettingsTab> Tabs { get; }

    public SettingsTab? SelectedTab
    {
        get => selectedTab;
        set
        {
            if (value is null || !Set(ref selectedTab, value)) return;
            if (value.Content is ToolsViewModel tools) _ = tools.Load();
            if (value.Content is RegistriesViewModel registries) _ = registries.Load();
            if (value.Content is DomainsPage domains) domains.Own.Load();
        }
    }

    public void ShowTools()
    {
        if (Tabs.FirstOrDefault(t => t.Content is ToolsViewModel) is { } tab) SelectedTab = tab;
    }

    public void ShowRegistries()
    {
        if (Tabs.FirstOrDefault(t => t.Content is RegistriesViewModel) is { } tab) SelectedTab = tab;
    }

    // A setting can change elsewhere meanwhile, from the command line or the tray; one that is applying keeps its value.
    public void Load()
    {
        foreach (var item in Items.Where(i => i.Definition.Kind != SettingKind.EngineFile && !i.IsWorking))
            try { item.Show(source.GetSetting(item.Definition.Key)); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException) { item.Error = Failures.Explain(ex, "settings"); }
    }

    async Task Change(SettingItem item, string value)
    {
        item.Error = null;
        item.Status = item.Definition.NeedsAdmin ? "Waiting for your approval…" : "Applying…";
        using var working = shell?.Activity.Working(item.Definition.Title);
        try
        {
            await source.SetSetting(item.Definition.Key, value, new Progress(item, shell));
        }
        catch (Exception ex)
        {
            item.Error = Failures.Explain(ex, "settings");
            item.Show(source.GetSetting(item.Definition.Key));
        }
        finally { item.Status = null; }
    }

    Task Edit(SettingItem item)
    {
        string text;
        try { text = source.GetSetting(item.Definition.Key); }
        catch (InvalidOperationException ex) { shell?.ShowError(Failures.Explain(ex, "settings")); return Task.CompletedTask; }
        ExternalEdit? external = null;
        DialogField field = null!;
        field = DialogField.Code("daemon.json", text, Dockyard.Shared.CodeLanguage.Json, JsonProblem,
            "Open in editor", new Command(async () =>
            {
                external ??= ExternalEditor(item.Definition.Key[SettingDefinitions.EngineFilePrefix.Length..], saved =>
                {
                    field.Text = saved;
                    field.Note = $"Your editor saved it at {DateTime.Now:t}. Apply applies it.";
                });
                var current = field.Text;
                try
                {
                    await Task.Run(() => external.Open(current));
                    field.Note = $"Open in your editor as {external.File}. Each save there shows here; Apply applies it.";
                }
                catch (ObjectDisposedException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    field.Note = $"Could not open it in an editor: {Failures.Explain(ex, "editor")}";
                }
            }));
        var dialog = new Dialog(item.Definition.Title, item.Definition.Description, "Apply",
            d => source.SetSetting(item.Definition.Key, d.Fields[0].Text, new DialogProgress(d)), fields: [field]);
        dialog.Closed += () => external?.Dispose();
        shell?.Open(dialog);
        return Task.CompletedTask;
    }

    // Where an engine's daemon.json is edited outside the dashboard; the action is called with each save there.
    internal Func<string, Action<string>, ExternalEdit> ExternalEditor { get; set; } =
        (engine, saved) => new ExternalEdit(ExternalEdit.FolderFor(engine), "daemon.json", saved);

    internal Dialog? LastDialog { get; private set; }

    static string? JsonProblem(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.ValueKind == JsonValueKind.Object ? null : "daemon.json holds one JSON object, in { }.";
        }
        catch (JsonException ex) { return $"This is not valid JSON: line {ex.LineNumber + 1}, position {ex.BytePositionInLine + 1}."; }
    }

    sealed class Progress(SettingItem item, ShellViewModel? shell) : IProgress<SetupProgress>
    {
        public void Report(SetupProgress value)
        {
            shell?.Activity.Note(value.Line, value.Kind == SetupProgressKind.Error ? ActivityKind.Error : ActivityKind.Detail);
            if (value.Kind == SetupProgressKind.Info) item.Status = value.Line;
        }
    }

    sealed class DialogProgress(Dialog dialog) : IProgress<SetupProgress>
    {
        public void Report(SetupProgress value) => dialog.Report(value.Line);
    }
}

sealed record SettingGroup(string Title, IReadOnlyList<SettingItem> Items)
{
    public string Header => Title.ToUpperInvariant();
}

sealed record SettingsTab(string Title, object Content);

// dockyard.internal's settings and the user's own domains, on one tab.
sealed record DomainsPage(SettingGroup BuiltIn, DomainsViewModel Own)
{
    public const string BuiltInText = "Names Dockyard gives your containers and clusters on this computer, so you open them by name instead of by port.";
}
