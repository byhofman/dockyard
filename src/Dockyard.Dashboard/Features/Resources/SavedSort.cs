namespace Dockyard.Dashboard.Features.Resources;

// A list's order as dashboard.json keeps it: the column's name, so a column that is gone falls back to the list's default.
sealed class SavedSort
{
    public string Column { get; set; } = "";
    public bool Descending { get; set; }
}
