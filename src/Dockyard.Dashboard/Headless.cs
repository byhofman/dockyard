using Dockyard.Dashboard.Common;
using Dockyard.Setup;
using Dockyard.Shared;

namespace Dockyard.Dashboard;

// The dashboard's own install, update and uninstall without a window, for winget, Homebrew and the steps the dashboard hands
// over to a copy of itself. Exit codes are the installer's.
static class Headless
{
    public static int Run(AppCommand command, IReadOnlyList<string> problems, Launch launch, out string? error)
    {
        error = null;
        if (problems.Count > 0)
        {
            return Wrong(problems, launch);
        }
        var progress = new Lines(launch.Out, launch.Error);
        try
        {
            using var setup = launch.Setup(command.Setup.Assets);
            switch (command.Action)
            {
                case AppAction.Setup:
                    {
                        var code = setup.Setup(command.Setup with { Headless = !launch.HasDesktop }, progress, CancellationToken.None).GetAwaiter().GetResult();
                        if (code == DockyardSetup.Ok && command.Setup.OpenDashboard) launch.OpenDashboard(SectionId.Tools);
                        return code;
                    }
                case AppAction.Update:
                    setup.Update(command.Components.Count == 0 ? null : command.Components, progress).GetAwaiter().GetResult();
                    break;
                case AppAction.Add:
                    setup.Add(command.Components[0], progress).GetAwaiter().GetResult();
                    break;
                case AppAction.Remove:
                    setup.Remove(command.Components[0], command.RemoveData, progress).GetAwaiter().GetResult();
                    break;
                default:
                    setup.Uninstall(command.RemoveData, progress, SetupArguments.Silent(command.Silent, launch.HasTerminal()), command.Components).GetAwaiter().GetResult();
                    break;
            }
            return DockyardSetup.Ok;
        }
        catch (ArgumentException e)
        {
            error = e.Message;
            launch.Error.WriteLine(e.Message);
            return DockyardSetup.WrongArguments;
        }
        // Whatever else went wrong, as a network, a process or a file can: in words, the details in the dashboard's log.
        catch (Exception e)
        {
            error = Failures.Explain(e, "headless");
            launch.Error.WriteLine(error);
            return DockyardSetup.Failed;
        }
    }

    public static int Wrong(IReadOnlyList<string> problems, Launch launch)
    {
        foreach (var problem in problems) launch.Error.WriteLine(problem);
        launch.Error.WriteLine("dockyard-dashboard --help shows what it takes.");
        return DockyardSetup.WrongArguments;
    }

    // Opening the window takes nothing but --section <name>.
    public static SectionId? Section(IReadOnlyList<string> args, out IReadOnlyList<string> problems)
    {
        List<string> found = [];
        SectionId? section = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--section")
            {
                if (i + 1 < args.Count && !args[i + 1].StartsWith('-'))
                {
                    section = DashboardPipe.Section(args[++i]);
                    if (section is null) found.Add($"Unknown section {args[i]}: one of {DashboardPipe.Names}");
                }
                else found.Add("--section needs a value");
            }
            else found.Add(args[i].StartsWith('-') ? $"Unknown option {args[i]}" : $"Unexpected argument {args[i]}");
        }
        problems = found;
        return section;
    }

    sealed class Lines(TextWriter output, TextWriter error) : IProgress<SetupProgress>
    {
        public void Report(SetupProgress value)
        {
            var line = value.Step is { } step && value.Steps is { } steps ? $"[{step}/{steps}] {value.Line}" : value.Line;
            (value.Kind is SetupProgressKind.Warning or SetupProgressKind.Error ? error : output).WriteLine(line);
        }
    }
}
