using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ClusterDefinitionCommand : Command<NameSettings>
{
    public override int Execute(CommandContext context, NameSettings s, CancellationToken cancellation)
    {
        new Clusters(Console.WriteLine).Definition(s.Name);
        return 0;
    }
}
