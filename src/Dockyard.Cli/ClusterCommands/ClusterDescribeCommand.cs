using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterDescribeCommand : AsyncCommand<ClusterDescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ClusterDescribeSettings s, CancellationToken cancellation)
    {
        ClusterListCommand.Details(await new Clusters(Console.WriteLine).Describe(s.Name)).Write(AnsiConsole.Console, s);
        return 0;
    }
}
