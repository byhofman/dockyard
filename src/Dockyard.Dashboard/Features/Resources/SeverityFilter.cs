using Dockyard.Dashboard.Common;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Resources;

sealed record SeverityFilter(string Text, Severity? Severity, bool IsSelected, Command<SeverityFilter> Pick);
