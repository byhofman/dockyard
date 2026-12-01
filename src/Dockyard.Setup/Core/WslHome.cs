namespace Dockyard.Core;

// A WSL distro's home folder as Windows reaches it, and its user's login shell.
sealed record WslHome(string Home, string LoginShell);
