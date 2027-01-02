namespace Dockyard.Setup;

// Going back to the versions before the last update: what moves, and the rules about versions that it breaks.
public sealed record RollBackPlan(IReadOnlyList<(string Id, string Title, string? From, string To)> Moves, IReadOnlyList<string> Warnings);
