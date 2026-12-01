using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;
using Dockyard.Kind;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Features.Setup;

// Domains of the user's own that clusters publish to and Dockyard answers for. Declaring one checks public DNS first: a
// domain that exists there asks to be confirmed again before the system's approval is asked for.
sealed class DomainsViewModel : Observable
{
    public const string Text = "Use a domain of your own, such as dev.example.com, for your clusters' apps, with HTTPS this computer trusts. Dockyard answers for it here and in every container.";

    public const string Detail = "Clusters with external-dns publish their names under it; each domain gets a certificate authority valid for it alone, and a ClusterIssuer in clusters with cert-manager.";

    readonly ISetupSource source;
    readonly ShellViewModel? shell;
    IReadOnlyList<DomainItem> items = [];
    string? error;

    public DomainsViewModel(ISetupSource source, ShellViewModel? shell = null)
    {
        this.source = source;
        this.shell = shell;
        DeclareCommand = new Command(() => { AskDeclare(); return Task.CompletedTask; });
    }

    public IReadOnlyList<DomainItem> Items { get => items; private set { if (Set(ref items, value)) Raise(nameof(IsEmpty)); } }
    public string? Error { get => error; private set { if (Set(ref error, value)) Raise(nameof(HasError), nameof(IsEmpty)); } }
    public bool HasError => error is not null;
    public bool IsEmpty => error is null && items.Count == 0;
    public Command DeclareCommand { get; }

    public void Load()
    {
        try
        {
            Items = [.. source.ListDomains().Select(d => new DomainItem(d, AskRemove))];
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error = Failures.Explain(ex, "domains"); }
    }

    public Dialog AskDeclare()
    {
        var acknowledged = false;
        var field = new DialogField("Domain", "", "dev.example.com") { Validate = d => d.Trim().Length == 0 ? null : source.DomainProblem(d) };
        Dialog? dialog = null;
        field.Changed += () =>
        {
            if (!acknowledged || dialog is null) return;
            acknowledged = false;
            dialog.ConfirmText = "Add";
            dialog.IsDanger = false;
        };
        dialog = new Dialog("Add a domain", Text, "Add", async d =>
        {
            var domain = field.Value;
            if (!acknowledged)
            {
                d.Report($"Looking {domain} up in public DNS…");
                var check = await source.CheckPublic(domain);
                if (check.Exists == true)
                {
                    acknowledged = true;
                    d.ConfirmText = "Add anyway";
                    d.IsDanger = true;
                    throw new InvalidOperationException(check.Warning);
                }
                if (check.Warning is { } warning) shell?.Activity.Note(warning, ActivityKind.Detail);
            }
            d.Report("Waiting for your approval…");
            await source.DeclareDomain(domain, new DialogProgress(d));
            Load();
            shell?.ShowInfo($"Dockyard answers for {domain}");
        }, fields: [field], canConfirm: _ => field.Value.Length > 0 && !field.HasProblem);
        shell?.Open(dialog);
        return dialog;
    }

    void AskRemove(string domain)
    {
        var dialog = new Dialog($"Remove {domain}?",
            $"Its certificate authority goes from this computer's trust store, names under {domain} resolve as they did before, and clusters lose its ClusterIssuer. Asks for your approval.",
            "Remove", async d =>
            {
                d.Report($"Removing {domain}…");
                await source.RemoveDomain(domain, new DialogProgress(d));
                Load();
            }, danger: true);
        shell?.Open(dialog);
    }

    sealed class DialogProgress(Dialog dialog) : IProgress<SetupProgress>
    {
        public void Report(SetupProgress value) => dialog.Report(value.Line);
    }
}

sealed class DomainItem(string domain, Action<string> remove)
{
    public string Domain => domain;
    public string Detail => $"ClusterIssuer {CertManager.DomainIssuerName(domain)} in clusters with cert-manager";
    public Command RemoveCommand { get; } = new(() => { remove(domain); return Task.CompletedTask; });
}
