using System.Collections.ObjectModel;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Controls;

// What FollowingLogList needs of a log: its rows, whether it follows, the scrolls it asks for and where a person scrolled to.
interface IFollowedLog
{
    ObservableCollection<LogRow> Rows { get; }
    bool Follow { get; }
    event Action? ScrollToEndRequested;
    event Action<DateTimeOffset>? ScrollToTimeRequested;

    // moment: the time of the top row in view, null when no row there has one. atEnd: the newest row is in view.
    void ReportScroll(DateTimeOffset? moment, bool atEnd);
}
