namespace Dockyard.Core;

// The CLI and the dashboard are equal apps over this library; the tray and anything else (a test host) run it too.
enum RunningApp { Cli, Dashboard, Tray, Other }
