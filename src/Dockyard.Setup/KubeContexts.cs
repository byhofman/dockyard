namespace Dockyard.Setup;

public sealed record KubeContexts(IReadOnlyList<string> Names, string? Current);
