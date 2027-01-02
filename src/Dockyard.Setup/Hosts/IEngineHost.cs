using Dockyard.Core;

namespace Dockyard.Hosts;

interface IEngineHost
{
    IReadOnlyList<EngineInfo> Engines { get; }
    IReadOnlyList<ComponentInfo> Components { get; }
    bool IsInstalled { get; }

    Task<bool> IsRunning(EngineId engine);

    // Only Windows' Linux engine is started again by Dockyard when it stops by itself.
    Task<EngineRecovery?> Recovery(EngineId engine) => Task.FromResult<EngineRecovery?>(null);
    Task Start(EngineId engine);
    Task Stop(EngineId engine);
    EngineId ActiveEngine();
    Task UseContext(EngineId engine);

    Task<SemVer?> Installed(Component component);
    Task<Release?> Latest(Component component);

    // Why no version can be chosen for it here, null when one can.
    string? NoVersionBecause(Component component) => null;
    // Whether a version can be had, as far as its source says so without installing it.
    Task<bool> HasVersion(Component component, SemVer version) => Task.FromResult(true);

    // Returns true when Dockyard itself is being replaced and should exit.
    Task<bool> Update(Action<string> log, IReadOnlyList<(Component Component, Release? Release)> components);

    // Installs, or brings an existing install up to date and in line with the request, keeping images and containers.
    // Returns true when a reboot is needed to finish.
    Task<bool> Install(Action<string> log, InstallRequest request);

    // The steps Install runs for this request, in order; it logs InstallPhases.Start as it enters each one.
    IReadOnlyList<string> InstallPlan(InstallRequest request) => ["Installing Dockyard"];

    // Finishes an install that had to wait for a reboot.
    Task Resume(Action<string> log) => Task.CompletedTask;

    // Puts the settings in place, restarting the engine if it runs: it reads them only when it starts.
    Task ApplyEngineConfiguration(Action<string> log) => Task.CompletedTask;

    // Where an installed component came from, as people know it: winget, Homebrew, apt, dnf, or Dockyard for the Dockyard source.
    Task<string?> Source(Component component) => Task.FromResult<string?>(null);

    // An engine's daemon.json as the user edits it, without what Dockyard adds; null where it cannot be edited here.
    Task<string?> ReadEngineSettings(EngineId engine) => Task.FromResult<string?>(null);
    // Null when the engine accepts them, otherwise why not.
    Task<string?> ValidateEngineSettings(EngineId engine, string json) => Task.FromResult(Core.EngineSettings.Problem(json));
    // Puts them in place, restarting the engine if it runs. Settings it does not start with are taken back.
    Task ApplyEngineSettings(Action<string> log, EngineId engine, string json) =>
        throw new InvalidOperationException($"The {engine} engine's settings cannot be changed here");

    // Where Linux containers imported from another engine go, started if need be; and the socket Dockyard itself links, if any.
    string ImportTarget => Engines[0].Endpoint;
    string? OwnSocket => null;

    string CaDirectory => Path.Combine(Core.Paths.SettingsDir, "ca");
    Core.ICaKeyStore CaKeys => new Core.FileCaKey(CaDirectory);
    // Returns false when the user or the system declined. Silent: nothing may pop up, so only what works without a prompt.
    Task<bool> TrustCa(Action<string> log, string certificateFile, bool silent) => Task.FromResult(false);
    Task UntrustCa(Action<string> log, string certificateFile, bool silent) => Task.CompletedTask;

    // Beside the local CA's folder, not in it: turning trusted HTTPS off deletes that one.
    string DomainCaRoot => Path.Combine(Path.GetDirectoryName(CaDirectory)!, "domain-ca");
    string DomainCaDirectory(string domain) => Path.Combine(DomainCaRoot, domain);
    Core.ICaKeyStore DomainCaKeys(string domain) => new Core.FileCaKey(DomainCaDirectory(domain));
    // A declared domain's root in the trust store and the DNS rule that sends the domain to Dockyard, with as few approvals
    // as the system allows. Returns false when the trust store did not take the root; a declined approval throws.
    Task<bool> DeclareDomain(Action<string> log, string domain, string certificateFile) =>
        throw new InvalidOperationException("Declared domains are not supported here");
    Task RemoveDomain(Action<string> log, string domain, string certificateFile, bool silent) => Task.CompletedTask;

    // What only the tray keeps running, for as long as it runs. warn: what did not start.
    void StartTrayServices(Action<string> warn) { }

    void StartApp();
    // As the user who runs setup, never elevated, with its window shown.
    void StartDashboard();
    string DoneMessage(bool reboot);

    // True for the installed copy; false for dockyard setup run from a download.
    bool RunsFromInstallLocation { get; }

    // The component that is Dockyard itself for updates and for the installed version: the app that runs.
    Component SelfComponent => Core.ThisApp.SelfComponent(Core.ThisApp.Current, HasDashboard);
    // Whether updating Dockyard itself stops the tray or the dashboard, as where one bundle or package holds them all.
    bool SelfUpdateStops(Component app) => true;

    bool HasDashboard { get; }
    // Where the dashboard is, or would be; null when this host has no fixed place for it.
    string? DashboardExe => null;
    // Where the dockyard command is, or would be.
    string CliExe { get; }
    // Returns true when Dockyard itself is being replaced and should exit.
    Task<bool> SetDashboard(Action<string> log, bool installed);
    // Adds or removes any component with a flag. Returns true when Dockyard itself is being replaced and should exit.
    // Removing an engine keeps its images unless removeData says otherwise.
    Task<bool> SetComponent(Action<string> log, Component component, bool installed, bool removeData = false) =>
        component == Component.Dashboard ? SetDashboard(log, installed) : throw new InvalidOperationException($"{component} cannot be changed here");
    Task Uninstall(Action<string> log, bool removeData, bool silent, IReadOnlyCollection<Component> keep);
    IReadOnlyList<Component> KeepableOnUninstall => [];

    void ReleaseResources();
}
