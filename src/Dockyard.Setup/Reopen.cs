namespace Dockyard.Setup;

// The app that closed for a step it handed over, to open again with what the step did.
internal sealed record Reopen(string Exe, string Done);
