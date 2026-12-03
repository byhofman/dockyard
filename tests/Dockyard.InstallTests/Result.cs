namespace Dockyard.InstallTests;

public sealed record Result(int Exit, string Output)
{
    public override string ToString() => $"exit {Exit}\n{Output}";
}
