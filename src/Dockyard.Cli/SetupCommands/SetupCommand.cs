using Dockyard.Setup;
using Dockyard.Shared;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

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
        using var setup = env.Setup(parsed.Assets);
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
