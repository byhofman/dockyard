using Dockyard.Core;
using Dockyard.Shared;

namespace Dockyard.Tray;

// What the tray does when an item is chosen; the menu only says which.
interface ITrayActions
{
    void StartEngine(string id);
    void StopEngine(string id);
    void UseEngine(string id);
    void Container(TrayContainer container, ContainerCommand command);
    void OpenWeb(int port);
    // The dashboard at a section, or where it was left when null.
    void OpenDashboard(SectionId? section);
    void UseKubeContext(string name);
    void OpenShell(string context);
    void Update();
    // Runs what failed last again.
    void TryAgain();
    void Quit();
}
