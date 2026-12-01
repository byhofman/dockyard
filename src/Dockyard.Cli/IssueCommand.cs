using Dockyard.Setup;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

// The issue form on GitHub with this version and OS filled in, in the browser where there is one; the address either way.
sealed class IssueCommand(CliEnvironment env) : Command
{
    public override int Execute(CommandContext context, CancellationToken cancellation)
    {
        var url = IssueReport.Url("CLI", Commands.Version);
        var opened = env.HasDesktop && env.Browser(url);
        env.Console.WriteLine(opened ? $"Opened in your browser: {url}" : url);
        return 0;
    }
}
