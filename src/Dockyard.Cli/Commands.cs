using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

static class Commands
{
    public static string Version => Shared.AppVersion.Current;

    public static int Main(string[] args)
    {
        if (DockyardSetup.IsElevatedWorker(args)) return DockyardSetup.RunElevatedWorker(args);
        var code = Execute(args, CliEnvironment.ForThisMachine(), out var error);
        return Dockyard.Setup.HandedOver.Finish(code, error);
    }

    public static int Execute(IReadOnlyList<string> args, CliEnvironment env) => Execute(args, env, out _);

    static int Execute(IReadOnlyList<string> args, CliEnvironment env, out string? error)
    {
        error = null;
        try
        {
            return CliApp.Create(env).Run(args);
        }
        catch (Exception e) when (e is UsageException or CommandAppException or ArgumentException)
        {
            error = e.Message;
            env.Error.WriteLine(e.Message);
            env.Error.WriteLine($"{HelpFor(args)} shows how it is used.");
            return DockyardSetup.WrongArguments;
        }
        catch (Exception e)
        {
            error = env.Errors.Explain(e, string.Join(" ", ["dockyard", .. CommandPath(args)]));
            env.Error.WriteLine(error);
            return DockyardSetup.Failed;
        }
    }

    internal static string HelpFor(IReadOnlyList<string> args) => string.Join(" ", ["dockyard", .. CommandPath(args), "--help"]);

    // Only the command's own words: its arguments can hold what does not belong in a log.
    static List<string> CommandPath(IReadOnlyList<string> args)
    {
        var words = args.TakeWhile(a => !a.StartsWith('-')).Take(2).ToList();
        var path = words.Count > 0 && CliApp.Branches.ContainsKey(words[0]) ? words
            : words.Count > 0 && CliApp.TopCommands.Contains(words[0]) ? words.Take(1).ToList() : [];
        if (path.Count == 2 && !CliApp.Branches[path[0]].Contains(path[1])) path.RemoveAt(1);
        return path;
    }
}
