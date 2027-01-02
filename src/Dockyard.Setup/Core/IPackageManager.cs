namespace Dockyard.Core;

// The system's own way of installing a tool, so that the tool updates the way the user updates everything else.
interface IPackageManager
{
    string Name { get; }
    Task<bool> IsAvailable();
    bool Carries(CliTool tool) => true;
    // The version this package manager put in place, or null when it did not install the tool.
    Task<SemVer?> Installed(CliTool tool);
    // The version it would install or upgrade to.
    Task<SemVer?> Available(CliTool tool);
    // Installs the tool, or upgrades it when it is there.
    Task Install(Action<string> log, CliTool tool);
    bool CanChoose(CliTool tool) => true;
    // That version, which a package manager that cannot choose one refuses.
    Task Install(Action<string> log, CliTool tool, SemVer? version) =>
        version is null ? Install(log, tool) : throw new InvalidOperationException($"{Name} cannot install a chosen version of {tool.Title}");
    // Whether its source has that version; null when it cannot tell before the tool is installed.
    Task<bool?> HasVersion(CliTool tool, SemVer version) => Task.FromResult<bool?>(null);
    Task Remove(Action<string> log, CliTool tool);
}
