namespace Dockyard.Dashboard.Features.Setup;

// dockyard.internal's settings and the user's own domains, on one tab.
sealed record DomainsPage(SettingGroup BuiltIn, DomainsViewModel Own)
{
    public const string BuiltInText = "Names Dockyard gives your containers and clusters on this computer, so you open them by name instead of by port.";
}
