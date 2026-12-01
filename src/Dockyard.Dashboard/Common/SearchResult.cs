namespace Dockyard.Dashboard.Common;

sealed record SearchResult(string Title, string Detail, object Row, string? Kind = null, string? Icon = null);
