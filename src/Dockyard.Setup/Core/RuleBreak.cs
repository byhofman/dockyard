namespace Dockyard.Core;

// A rule the versions break. Movers are the components whose version the rule is about, Others the ones it is measured
// against. Key names the rule and where it is broken, and Distance how far, so that two states can be compared.
sealed record RuleBreak(string Key, string Text, IReadOnlyList<Component> Movers, IReadOnlyList<Component> Others, int Distance = 1);
