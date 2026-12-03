using Dockyard.Core;
using Dockyard.Hosts;
using static Dockyard.Setup.SettingDefinitions;

namespace Dockyard.Setup;

public sealed partial class DockyardSetup
{
    public IReadOnlyList<SettingDefinition> SettingDefinitions => [.. SettingEntries().Select(s => s.Definition)];

    IReadOnlyList<Setting> SettingEntries() => Entries(host.Engines, shell.Available());

    Setting Setting(string key) => SettingEntries() is var all && all.FirstOrDefault(s => s.Definition.Key == key) is { } setting ? setting
        : throw new ArgumentException($"There is no setting {key}. Settings: {string.Join(", ", all.Select(s => s.Definition.Key))}");

    SettingDefinition Definition(string key) => Setting(key).Definition;

    // What a setting reads and changes, reloaded first.
    internal Settings Saved => settings;

    // As SetSetting takes it: on or off, one of the choices, or an engine's daemon.json.
    public string GetSetting(string key)
    {
        var setting = Setting(key);
        settings.Reload();
        return setting.Get(this);
    }

    // Why SetSetting would refuse this value, or null when it would take it.
    public async Task<string?> CheckSetting(string key, string value)
    {
        var setting = Setting(key);
        if ((ValueProblem(setting.Definition, value) ?? StateProblem(setting.Definition, value)) is { } problem) return problem;
        return setting.Engine is { } engine ? await host.ValidateEngineSettings(engine, value) : null;
    }

    // The keys of an engine's settings that Dockyard sets itself, so that these replace the ones given.
    public IReadOnlyList<string> Overridden(string key, string json) =>
        EngineSettings.Overridden(Setting(key).Engine ?? throw new ArgumentException($"{key} is not an engine's settings"), json);

    // Validates, saves and applies. A setting that needs an administrator asks for one where the system does.
    public async Task SetSetting(string key, string value, IProgress<SetupProgress> progress)
    {
        var setting = Setting(key);
        // Another front end may have changed them since this one started.
        settings.Reload();
        if (ValueProblem(setting.Definition, value) is { } wrong) throw new ArgumentException(wrong);
        if (StateProblem(setting.Definition, value) is { } refused) throw new InvalidOperationException(refused);
        await setting.Set(this, value, progress);
    }

    internal async Task SetContainerDomains(bool on, IProgress<SetupProgress> progress)
    {
        if (settings.ContainerDomains == on) return;
        settings.ContainerDomains = on;
        settings.Save();
        if (host.IsInstalled) await Https.SetNames(host, on, Log(progress));
    }

    internal async Task SetTrustedHttps(bool on, IProgress<SetupProgress> progress)
    {
        if (settings.HttpsEnabled == on) return;
        if (on) await Https.Enable(host, settings, Log(progress), silent: false);
        else await Https.Disable(host, settings, Log(progress), silent: false);
    }

    internal Task SetKubectlShell(bool on, IProgress<SetupProgress> progress)
    {
        settings.KubectlShell = on;
        settings.Save();
        if (!host.IsInstalled) return Task.CompletedTask;
        var log = Log(progress);
        ApplyShell(log);
        if (settings.KubectlShell) log($"kubectl is set up in your shell: open a new terminal for k, completion, {ShellSetup.DoAndNowHere}");
        return Task.CompletedTask;
    }

    internal Task SetDockctx(bool on, IProgress<SetupProgress> progress)
    {
        settings.Dockctx = on;
        settings.Save();
        if (!host.IsInstalled) return Task.CompletedTask;
        var log = Log(progress);
        ApplyShell(log);
        if (settings.Dockctx) log("dockctx is set up in your shell: open a new terminal for it");
        return Task.CompletedTask;
    }

    internal string ShellsValue() => string.Join(",", ChosenShells(shell.Available()));

    internal Task SetShells(string value, IProgress<SetupProgress> progress)
    {
        var log = Log(progress);
        ChooseShells(Picked(Definition(global::Dockyard.Setup.SettingDefinitions.Shells), value), log);
        if (host.IsInstalled) ApplyShell(log);
        return Task.CompletedTask;
    }

    internal async Task SetSource(ToolSource source, IProgress<SetupProgress> progress)
    {
        if (settings.Source == source) return;
        settings.Source = source;
        settings.Save();
        if (host.IsInstalled) await MoveTools(Log(progress));
    }

    internal string ReadEngineFile(EngineId engine) =>
        Task.Run(() => host.ReadEngineSettings(engine)).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException($"The {EngineIds.Name(engine)} engine's settings are not Dockyard's to show");

    internal async Task ApplyEngineFile(EngineId engine, string value, IProgress<SetupProgress> progress)
    {
        if (await host.ValidateEngineSettings(engine, value) is { } problem) throw new InvalidOperationException(problem);
        foreach (var overridden in EngineSettings.Overridden(engine, value))
            progress.Report(new SetupProgress($"{overridden}: Dockyard sets this one itself, so yours is replaced", SetupProgressKind.Warning));
        await host.ApplyEngineSettings(Log(progress), engine, value);
    }

    static string? ValueProblem(SettingDefinition definition, string value) => definition.Kind switch
    {
        SettingKind.Toggle when value is not (On or Off) => $"{definition.Key} is {On} or {Off}",
        SettingKind.Choice when !definition.Choices!.Contains(value, StringComparer.OrdinalIgnoreCase) => $"{definition.Key} is one of: {string.Join(", ", definition.Choices!)}",
        SettingKind.Many when Split(value) is var picked && (picked.Length == 0 || picked.Any(p => !definition.Choices!.Contains(p, StringComparer.OrdinalIgnoreCase))) =>
            $"{definition.Key} is one or more of: {string.Join(", ", definition.Choices!)}, separated by commas",
        _ => null,
    };

    static string[] Split(string value) => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // As the choices spell them, each once, in their order.
    static IReadOnlyList<string> Picked(SettingDefinition definition, string value) =>
        definition.Choices!.Where(c => Split(value).Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();

    string? StateProblem(SettingDefinition definition, string value)
    {
        if (value != On) return null;
        if (definition.LinuxEngineOnly && !HasLinuxEngine)
            return $"{definition.Title}: for the Linux engine only, and there is no Linux engine here. Add the Linux engine first.";
        if (definition.Key == TrustedHttps && !settings.ContainerDomains)
            return "Trusted HTTPS is for container domains, which are off: turn them on first.";
        return null;
    }

    bool HasLinuxEngine => host.Engines.Any(e => e.Engine == EngineId.Linux && (e.Component is not { } id || !RemovedComponents.Contains(id)));

    // Every tool that is there comes from the new source at once, so there is never one of each on the PATH.
    async Task MoveTools(Action<string> log)
    {
        log(settings.Source == ToolSource.PackageManager ? "Moving the tools to the package manager" : "Moving the tools to Dockyard");
        List<(Component Component, Release? Release)> present = [];
        // On Linux docker, Compose and Buildx are the distribution's packages whatever this says.
        foreach (var tool in OperatingSystem.IsLinux() ? Tools.Standalone : Tools.All)
            if (await host.Installed(tool.Id) is not null) present.Add((tool.Id, null));
        if (present.Count > 0 && await host.Update(log, present)) ExitRequested?.Invoke();
    }
}
