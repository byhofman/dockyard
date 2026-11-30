using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Dockyard.Kind;
using Dockyard.Setup;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

// The dockyard command tree: parsing and rendering over Dockyard.Setup, and the cluster commands.
static class CliApp
{
    public static CommandApp Create(CliEnvironment env)
    {
        var app = new CommandApp();
        app.Configure(c =>
        {
            c.SetApplicationName("dockyard");
            c.SetApplicationVersion(Commands.Version);
            c.PropagateExceptions();
            // Without it Spectre drops an unknown option and runs the command anyway: setup --withot kind installs.
            c.UseStrictParsing();
            c.Settings.Console = env.Console;
            c.Settings.Registrar.RegisterInstance(env);
            c.AddBranch("cluster", b =>
            {
                b.SetDescription("kind clusters as the dashboard makes them: the context in your kubeconfig, the definition kept.");
                b.AddCommand<ClusterListCommand>("ls").WithAlias("list").WithDescription("The clusters, with their storage, ports and add-ons.");
                b.AddCommand<ClusterCreateCommand>("create").WithDescription("Makes a cluster and adds its context to your kubeconfig.")
                    .WithExample("cluster", "create", "dev", "--workers", "2", "--addons", "metrics-server,traefik", "--storage", "nfs");
                b.AddCommand<ClusterRecreateCommand>("recreate").WithDescription("Deletes it, with everything in it, and makes it again from its definition or the one given.");
                b.AddCommand<ClusterUpgradeCommand>("upgrade").WithDescription("Makes it again on the next Kubernetes minor version, one at a time: its objects, Helm releases and node-local volumes are saved first and put back after.")
                    .WithExample("cluster", "upgrade", "dev", "--kubernetes", "v1.37.0");
                b.AddCommand<ClusterDeleteCommand>("delete").WithAlias("rm").WithDescription("Deletes it and takes its context out of your kubeconfig.");
        b.AddCommand<ClusterEditCommand>("edit").WithDescription("Changes the add-ons and NFS storage of a running cluster; the rest needs recreate.")
            .WithExample("cluster", "edit", "dev", "--addons", "metrics-server,traefik,headlamp", "--storage", "nfs");
        b.AddCommand<ClusterDashboardTokenCommand>("dashboard-token").WithDescription("Prints a token to sign in to Headlamp, valid for a day.");
                b.AddCommand<ClusterDescribeCommand>("describe").WithDescription("Everything about it: nodes, storage, ports, add-ons and context.");
                b.AddCommand<ClusterLoadCommand>("load").WithDescription("Copies images from the Linux engine into its nodes, so pods use them without a registry.")
                    .WithExample("cluster", "load", "dev", "myapp:1.0");
                b.AddCommand<ClusterStorageCommand>("storage").WithDescription("What its storage provisioned: each volume with its claim, size and status and where its files are, and the claims still waiting.");
                b.AddCommand<ClusterUseCommand>("use").WithDescription("Makes its context the current one.");
                b.AddCommand<ClusterKubeconfigCommand>("kubeconfig").WithDescription("Prints its kubeconfig.");
                b.AddCommand<ClusterDefinitionCommand>("definition").WithDescription("Prints the kind config it was made from.");
            });
            c.AddCommand<SetupCommand>("setup").WithDescription("Installs Dockyard, or brings an install up to date; asks which optional components, or takes --silent with --with and --without.")
                .WithExample("setup", "--silent", "--without", "tray,dashboard");
            c.AddBranch("component", b =>
            {
                b.SetDescription("The components: what Dockyard installs and where each comes from.");
                b.AddCommand<ComponentListCommand>("ls").WithAlias("list").WithDescription("The components, with their versions and source.");
                b.AddCommand<ComponentDescribeCommand>("describe").WithDescription("Everything about it: versions, source, what it needs and whether it can go.");                b.AddCommand<ComponentAddCommand>("add").WithDescription("Adds a component, by the flag ls shows.");
                b.AddCommand<ComponentRemoveCommand>("remove").WithAlias("rm").WithDescription("Removes it; an engine keeps its images unless --remove-data.");
            });
            c.AddCommand<UpdateCommand>("update").WithDescription("Brings the components up to date, or the ones named; --check only lists them.")
                .WithExample("update", "kind", "helm");
            c.AddCommand<UninstallCommand>("uninstall").WithDescription("Removes Dockyard; images and containers stay unless --remove-data.");
            c.AddBranch("settings", b =>
            {
                b.SetDescription("Dockyard's settings.");
                b.AddCommand<SettingsListCommand>("ls").WithAlias("list").WithDescription("Every setting with its value.");
                b.AddCommand<SettingsDescribeCommand>("describe").WithDescription("Everything about it: value, choices, what it does and how to change it.");                b.AddCommand<SettingsGetCommand>("get").WithDescription("Prints a setting's value.");
                b.AddCommand<SettingsSetCommand>("set").WithDescription("Changes a setting; an engine's settings open in your editor.");
            });
            c.AddBranch("domain", b =>
            {
                b.SetDescription("Domains of your own that clusters publish to through external-dns and Dockyard answers for, each with a certificate authority for it alone.");
                b.AddCommand<DomainListCommand>("ls").WithAlias("list").WithDescription("The declared domains, with each one's ClusterIssuer.");
                b.AddCommand<DomainAddCommand>("add").WithDescription("Declares a domain: asks once to trust its certificate authority and send its names to Dockyard.")
                    .WithExample("domain", "add", "dev.example.com");
                b.AddCommand<DomainRemoveCommand>("remove").WithAlias("rm").WithDescription("Takes it back: its certificate authority, the trust and the DNS rule go.");
            });
            c.AddBranch("engine", b =>
            {
                b.SetDescription("The engines: linux, and win on Windows.");
                b.AddCommand<EngineListCommand>("ls").WithAlias("list").WithDescription("The engines and whether they run; * marks the one docker uses.");
                b.AddCommand<EngineDescribeCommand>("describe").WithDescription("Everything about it: state, version, containers, context and endpoint.");                b.AddCommand<EngineStartCommand>("start").WithDescription("Starts an engine.");
                b.AddCommand<EngineStopCommand>("stop").WithDescription("Stops an engine.");
                b.AddCommand<EngineUseCommand>("use").WithDescription("Makes it the docker context.");
            });
            c.AddBranch("config", b =>
            {
                b.SetDescription("An engine's daemon.json: what you set in it, without the keys Dockyard adds.");
                b.AddCommand<ConfigShowCommand>("show").WithDescription("Prints it.");
                b.AddCommand<ConfigValidateCommand>("validate").WithDescription("Checks a file without applying it.");
                b.AddCommand<ConfigApplyCommand>("apply").WithDescription("Checks it, restarts the engine if it runs, and puts the previous one back if it will not start.");
                b.AddCommand<ConfigEditCommand>("edit").WithDescription("Opens it in your editor (VISUAL or EDITOR) and applies it.");
            });
            c.AddBranch("image", b =>
            {
                b.SetDescription("Images on the Linux engine.");
                b.AddCommand<ImageScanCommand>("scan").WithDescription("Lists its known vulnerabilities, found by Grype in a container; --fail-on exits with 3 for CI.")
                    .WithExample("image", "scan", "myapp:1.0", "--fail-on", "high");
            });
            c.AddCommand<HttpsCommand>("https").WithDescription("Shortcut for settings set trusted-https.").IsHidden();
            c.AddCommand<ImportCommand>("import").WithDescription("Copies images, volumes and containers from Docker Desktop, which keeps them.");
            c.AddCommand<CtxCommand>("ctx").WithDescription("Opens a shell on one kube context, with a kubeconfig of its own that goes when the shell closes; your current context stays as it is.")
                .WithExample("ctx", "dev");
            c.AddCommand<IssueCommand>("issue").WithDescription("Reports an issue: opens a new GitHub issue with this version and OS filled in.");
            c.AddCommand<VersionCommand>("version").WithDescription("Dockyard's version and each engine's; --version prints only the first.");
        });
        return app;
    }

    // For the help a usage error points to; a command missing here gets its group's help.
    internal static readonly Dictionary<string, string[]> Branches = new()
    {
        ["cluster"] = ["ls", "list", "describe", "create", "recreate", "upgrade", "delete", "rm", "edit", "dashboard-token", "load", "storage", "use", "kubeconfig", "definition"],
        ["component"] = ["ls", "list", "describe", "add", "remove", "rm"],
        ["settings"] = ["ls", "list", "describe", "get", "set"],
        ["engine"] = ["ls", "list", "describe", "start", "stop", "use"],
        ["config"] = ["show", "validate", "apply", "edit"],
        ["image"] = ["scan"],
    };

    internal static readonly string[] TopCommands = ["setup", "update", "uninstall", "https", "import", "ctx", "issue", "version"];
}

sealed class NameSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";

    public override ValidationResult Validate() =>
        Kind.KindNames.IsValid(Name) ? ValidationResult.Success() : ValidationResult.Error("A cluster name is lower case letters, digits, . and -");
}

sealed class CreateSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";

    [CommandOption("--workers <n>")]
    [Description("Worker nodes besides the control plane, 0 to 10")]
    public int Workers { get; init; }

    [CommandOption("--addons <names>")]
    [Description("metrics-server, traefik, cert-manager, victoria-metrics, headlamp (with Helm), comma separated")]
    public string? Addons { get; init; }

    [CommandOption("--storage <kind>")]
    [Description("Storage every node uses at once: none, host-folder or nfs (with Helm)")]
    public string? Storage { get; init; }

    [CommandOption("--no-load-balancer")]
    [Description("No load balancer for its LoadBalancer services")]
    public bool NoLoadBalancer { get; init; }

    [CommandOption("--ports <ports>")]
    [Description("Fixed ports on 127.0.0.1 for its load balancer; none when not given")]
    public string? Ports { get; init; }

    [CommandOption("-f|--file <definition>")]
    [Description("kind's cluster config to make it from, or - for standard input")]
    public string? File { get; init; }

    [CommandOption("--kubernetes <version>")]
    [Description("The Kubernetes version, one this kind brings; its default when not given")]
    public string? Kubernetes { get; init; }

    public override ValidationResult Validate() =>
        Kind.KindNames.IsValid(Name) ? ValidationResult.Success() : ValidationResult.Error("A cluster name is lower case letters, digits, . and -");
}

sealed class RecreateSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    public string Name { get; init; } = "";

    [CommandOption("-f|--file <definition>")]
    [Description("kind's cluster config to make it from instead of its own, or - for standard input")]
    public string? File { get; init; }
}

sealed class UpgradeSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    public string Name { get; init; } = "";

    [CommandOption("--kubernetes <version>")]
    [Description("The version to go to: a newer patch or the next minor version, which is taken when not given")]
    public string? Kubernetes { get; init; }
}

sealed class ClusterUpgradeCommand : AsyncCommand<UpgradeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, UpgradeSettings s, CancellationToken cancellation)
    {
        return await new Clusters(Console.WriteLine).Upgrade(Clusters.ValidName(s.Name), s.Kubernetes) ? 0 : 1;
    }
}

static class Files
{
    public static string? Read(string? file) => file is null ? null : file == "-" ? Console.In.ReadToEnd()
        : System.IO.File.Exists(file) ? System.IO.File.ReadAllText(file) : throw new UsageException($"{file} does not exist");
}

sealed class ClusterListCommand : AsyncCommand<ListSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ListSettings s, CancellationToken cancellation)
    {
        var clusters = await new Clusters(Console.WriteLine).List();
        if (clusters.Count == 0 && !s.Json && !s.Quiet)
        {
            Console.WriteLine("No clusters");
            return 0;
        }
        var list = new CliList("NAME", "KUBERNETES", "NODES", "DETAILS");
        foreach (var c in clusters) list.Add(c.Line.Name, [c.Line.Name, c.Line.Kubernetes, c.Line.Nodes, c.Line.Details], Json(c));
        list.Write(AnsiConsole.Console, s);
        return 0;
    }

    static JsonArray Nodes(ClusterInfo c) =>
        [.. c.Nodes.Select(n => (JsonNode?)new JsonObject { ["name"] = n.Name, ["role"] = n.Role, ["state"] = n.State, ["image"] = n.Image })];

    internal static JsonObject Json(ClusterInfo c) => new()
    {
        ["name"] = c.Line.Name,
        ["kubernetes"] = c.Line.Kubernetes == "-" ? null : c.Line.Kubernetes,
        ["context"] = c.Context,
        ["nodes"] = Nodes(c),
        ["madeByDockyard"] = c.Definition is not null,
        ["storage"] = c.Definition is { } d ? ClusterDefinitions.StorageKey(d.Storage) : null,
        ["loadBalancer"] = c.Definition?.LoadBalancer,
        ["ports"] = c.Definition is { } p ? new JsonArray([.. p.LoadBalancerPorts.Select(port => (JsonNode?)port)]) : null,
        ["addons"] = c.Definition is { } a ? CliList.Strings(a.AddonList.Select(x => x.Release)) : null,
    };

    internal static CliDetails Details(ClusterInfo c)
    {
        var details = new CliDetails()
            .Add("Name", "name", c.Line.Name)
            .Add("Kubernetes", "kubernetes", c.Line.Kubernetes == "-" ? null : c.Line.Kubernetes)
            .Add("Context", "context", c.Context)
            .Add("Nodes", "nodes", Nodes(c), c.Line.Nodes);
        foreach (var node in c.Nodes)
            details.AddText($"  {node.Name}", $"{node.Role}, {node.State}, {node.Image}");
        if (c.Definition is not { } d)
            return details
                .Add("Made by Dockyard", "madeByDockyard", false, "no: made elsewhere, so Dockyard has no definition of it")
                .AddJson("storage", null).AddJson("loadBalancer", null).AddJson("ports", null).AddJson("addons", null);
        return details
            .Add("Made by Dockyard", "madeByDockyard", true)
            .Add("Storage", "storage", ClusterDefinitions.StorageKey(d.Storage))
            .Add("Load balancer", "loadBalancer", d.LoadBalancer)
            .Add("Ports", "ports", new JsonArray([.. d.LoadBalancerPorts.Select(port => (JsonNode?)port)]),
                d.LoadBalancerPorts.Count == 0 ? "none fixed" : string.Join(", ", d.LoadBalancerPorts))
            .Add("Add-ons", "addons", CliList.Strings(d.AddonList.Select(x => x.Release)),
                d.AddonList.Count == 0 ? "none" : string.Join(", ", d.AddonList.Select(x => x.Title)));
    }
}

sealed class ClusterDescribeSettings : DescribeSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";
}

sealed class ClusterDescribeCommand : AsyncCommand<ClusterDescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ClusterDescribeSettings s, CancellationToken cancellation)
    {
        ClusterListCommand.Details(await new Clusters(Console.WriteLine).Describe(Clusters.ValidName(s.Name))).Write(AnsiConsole.Console, s);
        return 0;
    }
}


sealed class ClusterCreateCommand : AsyncCommand<CreateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, CreateSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Create(s.Name, s.Workers, Clusters.Addons(s.Addons), Clusters.Storage(s.Storage), !s.NoLoadBalancer, Clusters.Ports(s.Ports), Files.Read(s.File), s.Kubernetes);
        return 0;
    }
}

sealed class ClusterRecreateCommand : AsyncCommand<RecreateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, RecreateSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Recreate(Clusters.ValidName(s.Name), Files.Read(s.File));
        return 0;
    }
}

sealed class ClusterDeleteCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Delete(s.Name);
        return 0;
    }
}

sealed class EditSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";

    [CommandOption("--addons <names>")]
    [Description("All the add-ons it should have, comma separated: metrics-server, traefik, cert-manager, victoria-metrics, headlamp; none for none")]
    public string? Addons { get; init; }

    [CommandOption("--storage <kind>")]
    [Description("none or nfs; the host folder needs recreate")]
    public string? Storage { get; init; }
}

sealed class ClusterEditCommand : AsyncCommand<EditSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EditSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Edit(s.Name, s.Addons == "none" ? "" : s.Addons, s.Storage);
        return 0;
    }
}

sealed class ClusterDashboardTokenCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).DashboardToken(s.Name);
        return 0;
    }
}

sealed class LoadSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";

    [CommandArgument(1, "<image>")]
    [Description("Images on the Linux engine, such as myapp:1.0")]
    public string[] Images { get; init; } = [];

    public override ValidationResult Validate() =>
        !Kind.KindNames.IsValid(Name) ? ValidationResult.Error("A cluster name is lower case letters, digits, . and -")
        : Images.Length == 0 ? ValidationResult.Error("Name at least one image")
        : ValidationResult.Success();
}

sealed class ClusterLoadCommand : AsyncCommand<LoadSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, LoadSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Load(s.Name, s.Images);
        return 0;
    }
}

sealed class ClusterStorageSettings : ListSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The cluster: lower case letters, digits, . and -")]
    public string Name { get; init; } = "";
}

sealed class ClusterStorageCommand : AsyncCommand<ClusterStorageSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ClusterStorageSettings s, CancellationToken cancellation)
    {
        var volumes = await new Clusters(Console.WriteLine).Volumes(Clusters.ValidName(s.Name));
        if (volumes.Count == 0 && !s.Json && !s.Quiet)
        {
            Console.WriteLine("No volumes and no claims");
            return 0;
        }
        var list = new CliList("CLAIM", "CLASS", "SIZE", "ACCESS", "STATUS", "FILES");
        foreach (var v in volumes)
            list.Add(v.Name ?? v.ClaimText, [v.ClaimText, v.StorageClass ?? "-", v.Size ?? "-", v.AccessText, v.Status, Clusters.HostFolder(v) ?? v.Where], Json(v));
        list.Write(AnsiConsole.Console, s);
        return 0;
    }

    internal static JsonObject Json(ClusterVolume v) => new()
    {
        ["volume"] = v.Name,
        ["namespace"] = v.Namespace,
        ["claim"] = v.Claim,
        ["storageClass"] = v.StorageClass,
        ["size"] = v.Size,
        ["accessModes"] = CliList.Strings(v.AccessModes),
        ["status"] = v.Status,
        ["provider"] = v.Name is null ? null : v.Provider switch { VolumeProvider.Nfs => "nfs", VolumeProvider.SharedFolder => "host-folder", VolumeProvider.NodeLocal => "node", _ => "other" },
        ["location"] = v.Name is null ? null : v.Where,
        ["engineFolder"] = v.EnginePath,
        ["hostFolder"] = Clusters.HostFolder(v),
    };
}

sealed class ClusterUseCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Use(s.Name);
        return 0;
    }
}

sealed class ClusterKubeconfigCommand : AsyncCommand<NameSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        await new Clusters(Console.WriteLine).Kubeconfig(s.Name);
        return 0;
    }
}

sealed class ClusterDefinitionCommand : Command<NameSettings>
{
    public override int Execute(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        new Clusters(Console.WriteLine).Definition(s.Name);
        return 0;
    }
}

// As docker version: this command, and each engine as it reports itself. dockyard --version stays the bare number.
sealed class VersionCommand(CliEnvironment env) : AsyncCommand<DescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, DescribeSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var engines = new List<(string Id, EngineStatus Status)>();
        if (setup.IsInstalled)
            foreach (var engine in setup.Engines) engines.Add((engine.Id, await setup.Status(engine.Id)));
        var details = new CliDetails()
            .Add("Dockyard", "dockyard", Commands.Version)
            .Add("OS", "os", $"{RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()})")
            .AddJson("engines", new JsonArray([.. engines.Select(e => (JsonNode?)new JsonObject
            {
                ["engine"] = e.Id,
                ["running"] = e.Status.Running,
                ["version"] = e.Status.Version,
                ["platform"] = e.Status.Platform,
            })]));
        if (!setup.IsInstalled) details.AddText("Engines", "none: Dockyard is not installed");
        foreach (var (id, status) in engines)
            details.AddText($"Engine {id}", status.Running ? $"{status.Version ?? "version unknown"}, {status.Platform ?? "-"}, running" : "stopped");
        details.Write(env.Console, s);
        return 0;
    }
}

// The issue form on GitHub with this version and OS filled in, in the browser where there is one; the address either way.
sealed class IssueCommand(CliEnvironment env) : Command
{
    public override int Execute(CommandContext context, CancellationToken cancellation)
    {
        var url = IssueReport.Url("CLI", Commands.Version);
        var opened = env.HasDesktop && env.Browser(url);
        env.Console.WriteLine(opened ? $"Opened in your browser: {url}" : url);
        return 0;
    }
}
