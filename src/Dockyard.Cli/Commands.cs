using System.Reflection;
using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

static class Commands
{
    public static string Version =>
        (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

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
        // Whatever else went wrong, as a network, a process or a file can: its message, never a stack trace.
        catch (Exception e)
        {
            error = e.Message;
            env.Error.WriteLine(e.Message);
            return DockyardSetup.Failed;
        }
    }

    internal static string HelpFor(IReadOnlyList<string> args)
    {
        var words = args.TakeWhile(a => !a.StartsWith('-')).Take(2).ToList();
        var path = words.Count > 0 && CliApp.Branches.ContainsKey(words[0]) ? words
            : words.Count > 0 && CliApp.TopCommands.Contains(words[0]) ? words.Take(1).ToList() : [];
        if (path.Count == 2 && !CliApp.Branches[path[0]].Contains(path[1])) path.RemoveAt(1);
        return string.Join(" ", ["dockyard", .. path, "--help"]);
    }
}
