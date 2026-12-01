using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Features.Resources;

// The order of a list by one of its columns (#339): a click on a column's header sorts by it, the next click reverses
// it, and the choice is remembered per list. A column starts the way people mostly want it (sizes and dates from the
// largest and newest); rows that compare equal keep the list's own order after it.
sealed class ListSort<TColumn> : Observable, IListSort where TColumn : struct, Enum
{
    readonly string list;
    readonly DashboardSettings settings;
    readonly Func<TColumn, bool> startsDescending;
    TColumn column;
    bool descending;

    public ListSort(string list, TColumn fallback, DashboardSettings settings, Func<TColumn, bool>? startsDescending = null)
    {
        this.list = list;
        this.settings = settings;
        this.startsDescending = startsDescending ?? (_ => false);
        if (settings.Sorts.TryGetValue(list, out var saved) && Enum.TryParse<TColumn>(saved.Column, out var known) && Enum.IsDefined(known))
            (column, descending) = (known, saved.Descending);
        else
            (column, descending) = (fallback, this.startsDescending(fallback));
    }

    public TColumn Column => column;
    public bool Descending => descending;
    object IListSort.Column => column;

    public event Action? Changed;

    public void Toggle(TColumn by)
    {
        descending = EqualityComparer<TColumn>.Default.Equals(by, column) ? !descending : startsDescending(by);
        column = by;
        settings.Sorts[list] = new SavedSort { Column = by.ToString(), Descending = descending };
        settings.Save();
        Raise(nameof(Column), nameof(Descending));
        Changed?.Invoke();
    }

    void IListSort.Toggle(object by)
    {
        if (by is TColumn known) Toggle(known);
    }

    // The rows by this column, then by the list's own order for those the column does not tell apart.
    public List<T> Order<T>(IEnumerable<T> rows, Func<TColumn, Comparison<T>> by, Comparison<T> then) =>
        RowOrder.Sort(rows, by(column), descending, then);
}
