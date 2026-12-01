using System.ComponentModel;
using System.Text.Json.Nodes;
using Dockyard.Core;
using Dockyard.Setup;
using Dockyard.Shared;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

static class Names
{
    public static IReadOnlyList<string> Split(IEnumerable<string> values) =>
        values.SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
}

sealed class SetupSettings : CommandSettings
{
    [CommandOption("--silent")]
    [Description("Do not ask: install, or bring what is installed up to date, and report on the console")]
    public bool Silent { get; init; }

    [CommandOption("--with <name>")]
    [Description("Add this component, also on an existing install; repeat it or separate names with commas")]
    public string[] With { get; init; } = [];

    [CommandOption("--without <name>")]
    [Description("Leave this component out, or remove it from an existing install")]
    public string[] Without { get; init; } = [];

    [CommandOption("--source <source>")]
    [Description("Where docker, kind, kubectl and helm come from: dockyard or package-manager; remembered")]
    public string? Source { get; init; }

    [CommandOption("--trust-https")]
    [Description("Add Dockyard's own certificate to this computer's trust store, for HTTPS on container domains")]
    public bool TrustHttps { get; init; }

    [CommandOption("--kubectl-shell")]
    [Description("Set up kubectl in your shell: k, completion, $do and $now")]
    public bool KubectlShell { get; init; }

    [CommandOption("--shells <ids>")]
    [Description("The shells that get the kubectl setup and dockctx, as settings describe shells lists them; remembered")]
    public string[] Shells { get; init; } = [];

    [CommandOption("--no-start")]
    [Description("Do not start Dockyard afterwards")]
    public bool NoStart { get; init; }

    [CommandOption("--image <file>")]
    [Description("Windows: the Linux engine image to import instead of downloading it")]
    public string? Image { get; init; }

    [CommandOption("--remove-data")]
    [Description("With --without: remove the images and containers of what is removed too")]
    public bool RemoveData { get; init; }

    [CommandOption("--assets <folder>")]
    [Description("Take Dockyard's own release files from this folder instead of downloading them, unchecked")]
    public string? Assets { get; init; }

    [CommandOption("--resume")]
    [Description("Finish a setup that waited for a reboot; the installer schedules this itself")]
    public bool Resume { get; init; }

    [CommandOption("--open-dashboard")]
    [Description("Open the dashboard at Tools when done")]
    public bool OpenDashboard { get; init; }

    public override ValidationResult Validate()
    {
        SetupArguments.Parse(Arguments(), out var problems);
        return problems.Count == 0 ? ValidationResult.Success() : ValidationResult.Error(problems[0]);
    }

    public IReadOnlyList<string> Arguments()
    {
        var args = new List<string>();
        void Switch(bool on, string name) { if (on) args.Add(name); }
        void Value(string name, string? value) { if (value is not null) args.AddRange([name, value]); }

        Switch(Silent, "--silent");
        foreach (var name in With) Value("--with", name);
        foreach (var name in Without) Value("--without", name);
        Value("--source", Source);
        Switch(TrustHttps, "--trust-https");
        Switch(KubectlShell, "--kubectl-shell");
        foreach (var ids in Shells) Value("--shells", ids);
        Switch(NoStart, "--no-start");
        Value("--image", Image);
        Switch(RemoveData, "--remove-data");
        Value("--assets", Assets);
        Switch(Resume, "--resume");
        Switch(OpenDashboard, "--open-dashboard");
        return args;
    }
}

sealed class SetupCommand(CliEnvironment env) : AsyncCommand<SetupSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, SetupSettings s, CancellationToken cancellation)
    {
        var parsed = SetupArguments.Parse(s.Arguments(), out _);
        var asks = !parsed.Silent;
        if (asks && !env.HasTerminal)
        {
            env.Error.WriteLine("Setup asks which components you want, and there is no terminal to ask in: run dockyard setup in a terminal, or add --silent to install without asking.");
            return DockyardSetup.WrongArguments;
        }
        if (parsed.Assets is not null) DockyardSetup.LocalAssets = parsed.Assets;

        using var setup = env.Setup();
        var request = parsed with { Headless = !env.HasDesktop };
        if (asks && env.HasTerminal && request.With.Count == 0 && request.Without.Count == 0)
        {
            var (with, without) = Ask(setup);
            request = request with { With = with, Without = without };
            if (!setup.IsInstalled && request.Shells is null && AskShells(setup) is { } shells) request = request with { Shells = shells };
        }
        var code = await setup.Setup(request, new ProgressRenderer(env.Console, env.Error), cancellation);
        if (code == DockyardSetup.Ok && (parsed.OpenDashboard || asks && env.HasDesktop && setup.HasDashboard))
            env.Dashboard.Open(setup.DashboardExe, SectionId.Tools);
        return code;
    }

    // A new install on a computer without a desktop is not offered the tray and the dashboard; the library leaves them out.
    (IReadOnlyList<string> With, IReadOnlyList<string> Without) Ask(DockyardSetup setup)
    {
        var offered = setup.Components().Where(c => c.Flag is not null).ToList();
        if (!setup.IsInstalled && !env.HasDesktop)
            offered = offered.Where(c => c.Flag is not (DockyardSetup.TrayFlag or DockyardSetup.DashboardFlag)).ToList();
        if (offered.Count == 0) return ([], []);

        var prompt = new MultiSelectionPrompt<ComponentRow>()
            .Title("Which optional components should Dockyard have?")
            .NotRequired()
            .InstructionsText("[grey](space toggles, enter installs)[/]")
            .UseConverter(row => Markup.Escape($"{row.Title} ({row.Flag})"));
        foreach (var row in offered)
        {
            var item = prompt.AddChoice(row);
            if (row.Default) item.Select();
        }
        var chosen = env.Console.Prompt(prompt).Select(c => c.Flag!).ToList();
        return (chosen, offered.Select(c => c.Flag!).Where(f => !chosen.Contains(f)).ToList());
    }

    // Only where there is more than one shell to choose from.
    IReadOnlyList<string>? AskShells(DockyardSetup setup)
    {
        if (setup.SettingDefinitions.FirstOrDefault(d => d.Key == SettingDefinitions.Shells) is not { Choices: { Count: > 1 } ids, ChoiceTitles: { } titles }) return null;
        var current = setup.GetSetting(SettingDefinitions.Shells).Split(',');
        var prompt = new MultiSelectionPrompt<int>()
            .Title("Which shells should get dockctx, and kubectl's setup when it is on?")
            .InstructionsText("[grey](space toggles, enter goes on)[/]")
            .UseConverter(i => Markup.Escape(titles[i]));
        for (var i = 0; i < ids.Count; i++)
        {
            var item = prompt.AddChoice(i);
            if (current.Contains(ids[i])) item.Select();
        }
        return env.Console.Prompt(prompt).Select(i => ids[i]).ToList();
    }
}

class ComponentNameSettings : CommandSettings
{
    [CommandArgument(0, "<flag>")]
    [Description("The component, by the name component ls shows")]
    public string Flag { get; init; } = "";
}

sealed class ComponentRemoveSettings : ComponentNameSettings
{
    [CommandOption("--remove-data")]
    [Description("Take the images and containers of an engine along")]
    public bool RemoveData { get; init; }
}

sealed class ComponentListCommand(CliEnvironment env) : AsyncCommand<ListSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ListSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var list = new CliList("NAME", "COMPONENT", "INSTALLED", "NEWEST", "SOURCE", "NOTE");
        foreach (var row in await setup.ComponentsAsync(cancellation))
            list.Add(row.Name, [row.Name, row.Title, row.Installed ?? "not installed", row.Newest, row.Source, Note(row)], Json(row));
        list.Write(env.Console, s);
        return 0;
    }

    // As the dashboard's Tools says it: why a component has to stay, or what it needs.
    internal static string? Note(ComponentRow row) =>
        row.RequiredBecause is { Length: > 0 } why ? $"Required: {why}" : row.Needs;

    internal static JsonObject Json(ComponentRow row) => new()
    {
        ["name"] = row.Name,
        ["title"] = row.Title,
        ["group"] = row.Group,
        ["installed"] = row.Installed,
        ["newest"] = row.Newest,
        ["updateAvailable"] = row.CanUpdate,
        ["source"] = row.Source,
        ["requiredBecause"] = row.RequiredBecause,
        ["note"] = row.Needs,
        ["canAdd"] = row.CanAdd,
        ["canRemove"] = row.CanRemove,
        ["keepsData"] = row.HasData,
    };
}

sealed class ComponentDescribeSettings : DescribeSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The component, by the name component ls shows")]
    public string Name { get; init; } = "";
}

sealed class ComponentDescribeCommand(CliEnvironment env) : AsyncCommand<ComponentDescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ComponentDescribeSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var rows = await setup.ComponentsAsync(cancellation);
        var row = rows.FirstOrDefault(r => string.Equals(r.Name, s.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Id, s.Name, StringComparison.OrdinalIgnoreCase))
            ?? throw new UsageException($"There is no {s.Name} here. Components: {string.Join(", ", rows.Select(r => r.Name))}");
        Details(row).Write(env.Console, s);
        return 0;
    }

    internal static CliDetails Details(ComponentRow row) => new CliDetails()
        .Add("Name", "name", row.Name)
        .Add("Component", "title", row.Title)
        .Add("Group", "group", row.Group)
        .Add("Installed", "installed", row.Installed, row.Installed ?? "not installed")
        .Add("Newest", "newest", row.Newest)
        .Add("Status", "updateAvailable", row.CanUpdate, UpdateCommand.Status(row))
        .Add("Source", "source", row.Source)
        .Add("Required", "requiredBecause", row.RequiredBecause, row.RequiredBecause ?? "no")
        .Add("Note", "note", row.Needs)
        .Add("Can be added", "canAdd", row.CanAdd)
        .Add("Can be removed", "canRemove", row.CanRemove)
        .Add("Removing takes data along", "keepsData", row.HasData, row.HasData ? "its images and containers, with --remove-data" : "no");
}

sealed class ComponentAddCommand(CliEnvironment env) : AsyncCommand<ComponentNameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ComponentNameSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.Add(s.Flag, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}

sealed class ComponentRemoveCommand(CliEnvironment env) : AsyncCommand<ComponentRemoveSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ComponentRemoveSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.Remove(s.Flag, s.RemoveData, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}

sealed class UpdateSettings : ListSettings
{
    [CommandArgument(0, "[component]")]
    [Description("Only these, by the name component ls shows; without one, everything with an update")]
    public string[] Components { get; init; } = [];

    [CommandOption("--check")]
    [Description("Only list the versions and what has an update, of all components or the ones named; update nothing. With -q, the names of those with an update")]
    public bool Check { get; init; }

    public override ValidationResult Validate() =>
        (Json || Quiet) && !Check ? ValidationResult.Error("--format and --quiet go with --check") : base.Validate();
}

sealed class UpdateCommand(CliEnvironment env) : AsyncCommand<UpdateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, UpdateSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        if (s.Components.Length > 0 && !s.Check)
        {
            await setup.Update(Names.Split(s.Components), new ProgressRenderer(env.Console, env.Error));
            return 0;
        }
        var checks = await setup.CheckUpdates(s.Components.Length > 0 ? Names.Split(s.Components) : null, cancellation);
        var list = new CliList("NAME", "COMPONENT", "INSTALLED", "NEWEST", "SOURCE", "STATUS");
        foreach (var check in checks)
        {
            if (check.Error is { } problem) { env.Error.WriteLine($"{check.Row.Title}: {problem}"); continue; }
            if (s.Quiet && !check.Row.CanUpdate) continue;
            list.Add(check.Row.Name, [check.Row.Name, check.Row.Title, check.Row.Installed ?? "not installed", check.Row.Newest, check.Row.Source, Status(check.Row)], ComponentListCommand.Json(check.Row));
        }
        list.Write(env.Console, s);
        var updatable = checks.Where(c => c.Error is null && c.Row.CanUpdate).Select(c => c.Row.Name).ToList();
        if (s.Check && !s.Json && !s.Quiet && updatable.Count > 0) env.Error.WriteLine($"dockyard update {string.Join(" ", updatable)} brings {(updatable.Count == 1 ? "it" : "them")} up to date");
        if (!s.Check) await setup.UpdateAvailable(checks, new ProgressRenderer(env.Console, env.Error));
        return checks.Any(c => c.Error is not null) ? DockyardSetup.Failed : DockyardSetup.Ok;
    }

    internal static string Status(ComponentRow row) =>
        row.Installed is null ? "-" : row.CanUpdate ? "update available" : row.Newest is null ? "no release found" : "up to date";
}

sealed class UninstallSettings : CommandSettings
{
    [CommandOption("--silent")]
    [Description("Do not ask anything, also in a terminal")]
    public bool Silent { get; init; }

    [CommandOption("--remove-data")]
    [Description("Remove the images and containers too; they stay otherwise")]
    public bool RemoveData { get; init; }

    [CommandOption("--keep <name>")]
    [Description("Leave this component installed and working, such as an engine, docker, compose, buildx, kind, kubectl or helm; repeat it or separate names with commas")]
    public string[] Keep { get; init; } = [];
}

sealed class UninstallCommand(CliEnvironment env) : AsyncCommand<UninstallSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, UninstallSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.Uninstall(s.RemoveData, new ProgressRenderer(env.Console, env.Error), SetupArguments.Silent(s.Silent, env.HasTerminal), [.. s.Keep.SelectMany(k => k.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))]);
        return 0;
    }
}

sealed class ImportSettings : CommandSettings
{
    [CommandOption("--from <endpoint>")]
    [Description("The engine to copy from instead of Docker Desktop: unix://, npipe:// or tcp://")]
    public string? From { get; init; }
}

sealed class ImportCommand(CliEnvironment env) : AsyncCommand<ImportSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ImportSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.Import(new ProgressRenderer(env.Console, env.Error), s.From);
        return 0;
    }
}
