namespace Dockyard.Dashboard.Features.Containers;

// docker compose could not be started, or ended with an error; the message says which, with compose's last line.
sealed class ComposeFailedException(string message) : InvalidOperationException(message);
