using System.ComponentModel;
using Dockyard.Setup;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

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
    [Description("Open the dashboard at Settings > Updates & components when done")]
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
