namespace Dockyard.Core;

// A tool comes from the package manager wherever there is one, and then takes the place of a copy Dockyard put there
// earlier. Only without one, or when the user chose the source Dockyard, does the Dockyard source put its pinned copy in place.
// source is that choice, read each time so that a change applies at once. A version the user chose that the package manager
// cannot bring, as Homebrew cannot, comes from the Dockyard source for that tool alone.
// ledger holds what Dockyard itself installed through the package manager.
sealed class ToolComponents(IPackageManager? packages, IDockyardSource dockyard, Func<ToolSource>? source = null, ToolLedger? ledger = null, Func<CliTool, SemVer?>? target = null)
{
    bool ChoseDockyard => source?.Invoke() == ToolSource.Dockyard;

    public IPackageManager? Packages => ChoseDockyard ? null : packages;

    bool Carries(CliTool tool) => Packages is { } manager && manager.Carries(tool) && !ComesFromDockyard(tool);

    bool ComesFromDockyard(CliTool tool) => target?.Invoke(tool) is not null && Packages is { } manager && !manager.CanChoose(tool) && dockyard.CanChoose(tool);

    SemVer? Chosen(CliTool tool) => Carries(tool) || dockyard.CanChoose(tool) ? target?.Invoke(tool) : null;

    public async Task<bool> HasVersion(CliTool tool, SemVer version, PinnedDownloads downloads)
    {
        if (Packages is { } manager && manager.Carries(tool) && manager.CanChoose(tool) && await manager.HasVersion(tool, version) is { } known) return known;
        return !PublishedVersions.Has(tool) || dockyard.Pinned(tool) is not { } pin || await downloads.IsPublished(tool, pin, version);
    }

    // The package manager's, also for a tool held at a version that is to come from Dockyard, until an update brings that.
    public async Task<bool> IsManaged(CliTool tool) =>
        Carries(tool) ? await packages!.Installed(tool) is not null
        : ComesFromDockyard(tool) && await dockyard.Installed(tool) is null && await packages!.Installed(tool) is not null;

    public async Task<string?> Source(CliTool tool) =>
        await IsManaged(tool) ? packages!.Name : await dockyard.Installed(tool) is not null ? "Dockyard" : null;

    public async Task<SemVer?> Installed(CliTool tool) => await IsManaged(tool) ? await packages!.Installed(tool) : await dockyard.Installed(tool);

    // The version chosen, also while Dockyard's copy stands in for it; what the package manager would upgrade to, for a tool
    // it manages; otherwise the pinned version.
    public async Task<Release?> Latest(CliTool tool)
    {
        if (Chosen(tool) is { } held) return new Release(held, held.ToString(), null);
        if (!await IsManaged(tool)) return dockyard.Pinned(tool);
        return await packages!.Available(tool) is { } version ? new Release(version, version.ToString(), null) : null;
    }

    // Returns true when the package manager has it.
    public Task<bool> Install(Action<string> log, CliTool tool) => Bring(log, tool, onlyIfChanged: false);

    // Setup, on every run: only what has something newer changes.
    public Task<bool> Ensure(Action<string> log, CliTool tool) => Bring(log, tool, onlyIfChanged: true);

    async Task<bool> Bring(Action<string> log, CliTool tool, bool onlyIfChanged)
    {
        if (await FromPackageManager(log, tool, onlyIfChanged))
        {
            if (await dockyard.Installed(tool) is not null) await dockyard.Remove(log, tool);
            return true;
        }
        if (dockyard.Pinned(tool) is not { } pinned) throw new InvalidOperationException($"{tool.Title} needs {packages?.Name ?? "a package manager"}");
        var chosen = dockyard.CanChoose(tool) ? Chosen(tool) : null;
        if (chosen is null && Chosen(tool) is { } held && held != pinned.Version)
        {
            if (!onlyIfChanged) throw new InvalidOperationException($"{tool.Title} {held} comes from {packages!.Name}, which is not available here");
            log($"{tool.Title} {held} could not be installed, so Dockyard's {pinned.Version} is in place until an update brings it");
        }
        if (!onlyIfChanged || await dockyard.Installed(tool) != (chosen ?? pinned.Version)) await dockyard.Install(log, tool, chosen);
        if (ChoseDockyard || ComesFromDockyard(tool)) await RemovePackage(log, tool);
        return false;
    }

    // Moving to the source Dockyard, or one tool of it: the package Dockyard installed goes, so only one copy is on the PATH. One the user
    // installed before Dockyard stays theirs.
    async Task RemovePackage(Action<string> log, CliTool tool)
    {
        if (packages is null) return;
        if (ledger?.Has(ComponentIds.Name(tool.Id)) != true)
        {
            if (ComesFromDockyard(tool) && await packages.Installed(tool) is { } yours)
                log($"{tool.Title} {yours} from {packages.Name} stays, since Dockyard did not install it: a terminal runs whichever comes first on its PATH");
            return;
        }
        try
        {
            if (packages.Carries(tool) && await packages.IsAvailable() && await packages.Installed(tool) is not null)
                await packages.Remove(log, tool);
            ledger.Remove(ComponentIds.Name(tool.Id));
        }
        catch (InvalidOperationException e) { log($"{tool.Title} from {packages.Name} stays ({e.Message}); Dockyard's copy is in place next to it"); }
    }

    // The package manager's half alone, for a host that takes away Dockyard's copies in a step of its own. Returns true when
    // the package manager has the tool; a failure is logged and leaves it to Dockyard's copy.
    public async Task<bool> FromPackageManager(Action<string> log, CliTool tool, bool onlyIfChanged = true)
    {
        if (!Carries(tool) || !await packages!.IsAvailable()) return false;
        SemVer? before = null;
        try
        {
            before = await packages.Installed(tool);
            // A held version is installed when it is not the one there, older or newer; otherwise only a newer one.
            var held = Chosen(tool);
            if (!onlyIfChanged || before is null || (held ?? await packages.Available(tool)) is not { } wanted || (held is null ? wanted > before : wanted != before))
            {
                await packages.Install(log, tool, held);
                if (before is null) ledger?.Add(ComponentIds.Name(tool.Id));
            }
            return true;
        }
        // Asked for that version, not for whichever one works: only Dockyard's copy of the same version stands in for it.
        catch (InvalidOperationException e) when (!onlyIfChanged && Chosen(tool) is { } held && (before is not null || dockyard.Pinned(tool)?.Version != held && !dockyard.CanChoose(tool)))
        {
            throw new InvalidOperationException($"{tool.Title} {held} could not be installed: {e.Message}", e);
        }
        catch (InvalidOperationException e)
        {
            // An upgrade that failed leaves the package that was there, which stays the one in use.
            var kept = await packages.Installed(tool) is not null;
            log(kept ? $"The installed {tool.Title} stays: {e.Message}" : $"Dockyard's own copy of {tool.Title} is put in place instead: {e.Message}");
            return kept;
        }
    }

    // For a tool left out of an install: only what Dockyard put there itself, since the package manager's may be the user's own.
    public async Task RemoveDockyardCopy(Action<string> log, CliTool tool)
    {
        if (await dockyard.Installed(tool) is not null) await dockyard.Remove(log, tool);
    }

    // Both, so that removing a tool leaves no copy behind whichever way it came.
    public async Task Remove(Action<string> log, CliTool tool)
    {
        if (await IsManaged(tool)) await packages!.Remove(log, tool);
        ledger?.Remove(ComponentIds.Name(tool.Id));
        if (await dockyard.Installed(tool) is not null) await dockyard.Remove(log, tool);
    }
}
