using Spectre.Console.Cli;

namespace Dockyard.Cli;

// The dockyard command tree. Every command is registered from Tree, and the help a usage error points to is read from it.
static class CliApp
{
    static CliCommand<T> Command<T>(string name, string description) where T : class, ICommandLimiter<CommandSettings> => new(name, description);

    internal static readonly IReadOnlyList<CliNode> Tree =
    [
        new CliBranch("cluster", "kind clusters as the dashboard makes them: the context in your kubeconfig, the definition kept.",
        [
            Command<ClusterListCommand>("ls", "The clusters, with their storage, ports and add-ons.") with { Aliases = ["list"] },
            Command<ClusterCreateCommand>("create", "Makes a cluster and adds its context to your kubeconfig.")
                with { Examples = [["cluster", "create", "dev", "--workers", "2", "--addons", "metrics-server,traefik", "--storage", "nfs"]] },
            Command<ClusterRecreateCommand>("recreate", "Deletes it, with everything in it, and makes it again from its definition or the one given."),
            Command<ClusterUpgradeCommand>("upgrade", "Makes it again on the next Kubernetes minor version, one at a time: its objects, Helm releases and node-local volumes are saved first and put back after.")
                with { Examples = [["cluster", "upgrade", "dev", "--kubernetes", "v1.37.0"]] },
            Command<ClusterDeleteCommand>("delete", "Deletes it and takes its context out of your kubeconfig.") with { Aliases = ["rm"] },
            Command<ClusterEditCommand>("edit", "Changes the add-ons and NFS storage of a running cluster; the rest needs recreate.")
                with { Examples = [["cluster", "edit", "dev", "--addons", "metrics-server,traefik,headlamp", "--storage", "nfs"]] },
            Command<ClusterDashboardTokenCommand>("dashboard-token", "Prints a token to sign in to Headlamp, valid for a day."),
            Command<ClusterDescribeCommand>("describe", "Everything about it: nodes, storage, ports, add-ons and context."),
            Command<ClusterLoadCommand>("load", "Copies images from the Linux engine into its nodes, so pods use them without a registry.")
                with { Examples = [["cluster", "load", "dev", "myapp:1.0"]] },
            Command<ClusterStorageCommand>("storage", "What its storage provisioned: each volume with its claim, size and status and where its files are, and the claims still waiting."),
            Command<ClusterUseCommand>("use", "Makes its context the current one."),
            Command<ClusterKubeconfigCommand>("kubeconfig", "Prints its kubeconfig."),
            Command<ClusterDefinitionCommand>("definition", "Prints the kind config it was made from."),
        ]),
        Command<SetupCommand>("setup", "Installs Dockyard, or brings an install up to date; asks which optional components, or takes --silent with --with and --without.")
            with { Examples = [["setup", "--silent", "--without", "tray,dashboard"]] },
        new CliBranch("component", "The components: what Dockyard installs and where each comes from.",
        [
            Command<ComponentListCommand>("ls", "The components, with their versions and source.") with { Aliases = ["list"] },
            Command<ComponentDescribeCommand>("describe", "Everything about it: versions, source, what it needs and whether it can go."),
            Command<ComponentAddCommand>("add", "Adds a component, by the flag ls shows."),
            Command<ComponentTargetCommand>("target", "Holds a component at a version, or with no version says which; latest follows the newest again.")
                with { Examples = [["component", "target", "docker", "29.10.1"]] },
            Command<ComponentRollbackCommand>("rollback", "Goes back to the version before its last update, and holds it there."),
            Command<ComponentRemoveCommand>("remove", "Removes it; an engine keeps its images unless --remove-data.") with { Aliases = ["rm"] },
        ]),
        Command<UpdateCommand>("update", "Brings the components up to date, or the ones named; --check only lists them.")
            with { Examples = [["update", "kind", "helm"]] },
        Command<UninstallCommand>("uninstall", "Removes Dockyard; images and containers stay unless --remove-data."),
        new CliBranch("settings", "Dockyard's settings.",
        [
            Command<SettingsListCommand>("ls", "Every setting with its value.") with { Aliases = ["list"] },
            Command<SettingsDescribeCommand>("describe", "Everything about it: value, choices, what it does and how to change it."),
            Command<SettingsGetCommand>("get", "Prints a setting's value."),
            Command<SettingsSetCommand>("set", "Changes a setting; an engine's settings open in your editor."),
        ]),
        new CliBranch("domain", "Domains of your own that clusters publish to through external-dns and Dockyard answers for, each with a certificate authority for it alone.",
        [
            Command<DomainListCommand>("ls", "The declared domains, with each one's ClusterIssuer.") with { Aliases = ["list"] },
            Command<DomainAddCommand>("add", "Declares a domain: asks once to trust its certificate authority and send its names to Dockyard.")
                with { Examples = [["domain", "add", "dev.example.com"]] },
            Command<DomainRemoveCommand>("remove", "Takes it back: its certificate authority, the trust and the DNS rule go.") with { Aliases = ["rm"] },
        ]),
        new CliBranch("engine", "The engines: linux, and win on Windows.",
        [
            Command<EngineListCommand>("ls", "The engines and whether they run; * marks the one docker uses.") with { Aliases = ["list"] },
            Command<EngineDescribeCommand>("describe", "Everything about it: state, version, containers, context and endpoint."),
            Command<EngineStartCommand>("start", "Starts an engine."),
            Command<EngineStopCommand>("stop", "Stops an engine."),
            Command<EngineUseCommand>("use", "Makes it the docker context."),
        ]),
        new CliBranch("config", "An engine's daemon.json: what you set in it, without the keys Dockyard adds.",
        [
            Command<ConfigShowCommand>("show", "Prints it."),
            Command<ConfigValidateCommand>("validate", "Checks a file without applying it."),
            Command<ConfigApplyCommand>("apply", "Checks it, restarts the engine if it runs, and puts the previous one back if it will not start."),
            Command<ConfigEditCommand>("edit", "Opens it in your editor (VISUAL or EDITOR) and applies it."),
        ]),
        new CliBranch("image", "Images on the Linux engine.",
        [
            Command<ImageScanCommand>("scan", "Lists its known vulnerabilities, found by Grype in a container; --fail-on exits with 3 for CI.")
                with { Examples = [["image", "scan", "myapp:1.0", "--fail-on", "high"]] },
        ]),
        Command<HttpsCommand>("https", "Shortcut for settings set trusted-https.") with { Hidden = true },
        Command<ImportCommand>("import", "Copies images, volumes and containers from Docker Desktop, which keeps them."),
        Command<CtxCommand>("ctx", "Opens a shell on one kube context, with a kubeconfig of its own that goes when the shell closes; your current context stays as it is.")
            with { Examples = [["ctx", "dev"]] },
        Command<IssueCommand>("issue", "Reports an issue: opens a new GitHub issue with this version and OS filled in."),
        Command<VersionCommand>("version", "Dockyard's version and each engine's; --version prints only the first."),
    ];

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
            foreach (var node in Tree)
            {
                if (node is CliCommand command) command.AddTo(c);
                else if (node is CliBranch branch)
                    c.AddBranch(branch.Name, b =>
                    {
                        b.SetDescription(branch.Description);
                        foreach (var sub in branch.Commands) sub.AddTo(b);
                    });
            }
        });
        return app;
    }

    // Each group's commands by every name they answer to.
    internal static readonly Dictionary<string, string[]> Branches =
        Tree.OfType<CliBranch>().ToDictionary(b => b.Name, b => b.Commands.SelectMany(c => c.Names).ToArray());

    internal static readonly string[] TopCommands = [.. Tree.OfType<CliCommand>().SelectMany(c => c.Names)];
}
