using Dockyard.Shared;

namespace Dockyard.Dashboard.Common;

// Where a screen sends the person: another section, or a page in the browser.
interface INavigator
{
    void ShowSection(SectionId id);

    // Whether this screen is the one on screen.
    bool IsShown(object section);

    void OpenUrl(string url);

    // The Volumes section with this volume's files open; false when there is no such volume.
    Task<bool> OpenVolume(string name);
}
