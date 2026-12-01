using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Sections;

// The panel across the bottom of the window, where a screen opens logs as tabs or side by side.
interface ILogPanel
{
    void Open(string key, string title, DockerClient client, IReadOnlyList<LogSource> sources);

    void OpenSideBySide(DockerClient client, IReadOnlyList<(string Title, LogSource Source)> containers);
}
