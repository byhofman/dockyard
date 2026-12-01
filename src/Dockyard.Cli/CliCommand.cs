using Spectre.Console.Cli;

namespace Dockyard.Cli;

abstract record CliCommand(string Name, string Description) : CliNode(Name, Description)
{
    public string[] Aliases { get; init; } = [];
    public string[][] Examples { get; init; } = [];
    public bool Hidden { get; init; }

    public IEnumerable<string> Names => [Name, .. Aliases];

    public abstract Type Settings { get; }

    public abstract ICommandConfigurator AddTo(IConfigurator app);

    public abstract ICommandConfigurator AddTo(IConfigurator<CommandSettings> branch);

    protected ICommandConfigurator Describe(ICommandConfigurator command)
    {
        command.WithDescription(Description);
        foreach (var alias in Aliases) command.WithAlias(alias);
        foreach (var example in Examples) command.WithExample(example);
        if (Hidden) command.IsHidden();
        return command;
    }
}

sealed record CliCommand<T>(string Name, string Description) : CliCommand(Name, Description) where T : class, ICommandLimiter<CommandSettings>
{
    public override Type Settings => typeof(T).GetInterfaces()
        .First(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>)).GetGenericArguments()[0];

    public override ICommandConfigurator AddTo(IConfigurator app) => Describe(app.AddCommand<T>(Name));

    public override ICommandConfigurator AddTo(IConfigurator<CommandSettings> branch) => Describe(branch.AddCommand<T>(Name));
}
