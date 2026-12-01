namespace Dockyard.Dashboard.Features.Resources;

// How every sorted list orders its rows: by one comparison, either way, then by the list's own order for the rows that
// comparison does not tell apart, so equal rows never swap places between two reloads.
static class RowOrder
{
    public static List<T> Sort<T>(IEnumerable<T> rows, Comparison<T> primary, bool descending, Comparison<T> then)
    {
        var list = rows.ToList();
        var sign = descending ? -1 : 1;
        list.Sort((a, b) => sign * primary(a, b) is var c and not 0 ? c : then(a, b));
        return list;
    }

    // Names as people read them: case does not matter, and only tells apart names that are otherwise the same.
    public static int Text(string a, string b) => StringComparer.OrdinalIgnoreCase.Compare(a, b) is var c and not 0 ? c : string.CompareOrdinal(a, b);
}
