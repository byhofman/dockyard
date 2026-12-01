namespace Dockyard.Setup;

// Components: what Update, Add and Remove name; none for Update is everything with an update.
public sealed record AppCommand(AppAction Action, SetupRequest Setup, IReadOnlyList<string> Components, bool RemoveData = false, bool Silent = false);
