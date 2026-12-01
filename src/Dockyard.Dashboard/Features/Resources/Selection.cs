using System.Collections.ObjectModel;

namespace Dockyard.Dashboard.Features.Resources;

// What is picked in a list, the way Explorer and Finder pick (decisions 2026-11-23): one row shows its detail, more show
// the selection bar, the header's box takes every row that can be picked, and the rows a reload makes again for the same
// things are picked again by their key.
sealed class Selection<TRow> where TRow : class
{
    readonly Func<IEnumerable<TRow>> rows;
    readonly Func<TRow, object> key;
    readonly Func<TRow, bool> pickable;
    HashSet<object> kept = [];
    bool syncing;

    public Selection(Func<IEnumerable<TRow>> rows, Func<TRow, object> key, Func<TRow, bool>? pickable = null)
    {
        this.rows = rows;
        this.key = key;
        this.pickable = pickable ?? (_ => true);
        Items.CollectionChanged += (_, _) => { if (!syncing && !IsRebuilding) Announce(); };
    }

    // What the list's own picking (the ListBox's SelectedItems) writes to.
    public ObservableCollection<object> Items { get; } = [];
    public IReadOnlyList<TRow> Picked => Items.OfType<TRow>().ToList();
    public TRow? Single { get; private set; }
    public int Count => Items.Count;
    public bool HasMany => Count > 1;
    public bool IsRebuilding { get; private set; }

    // Whether everything that can be picked is: false for nothing, null for some.
    public bool? All
    {
        get => Count == 0 ? false : Count == Pickable().Count ? true : null;
        set => Pick(value == true ? Pickable() : []);
    }

    // After every change of what is picked, with the one row picked before it.
    public event Action<TRow?>? Changed;

    public object Key(TRow row) => key(row);

    public void Pick(IEnumerable<TRow> picked)
    {
        Set(picked);
        Announce();
    }

    // The rows with this key, when the list shows them.
    public bool PickKey(object wanted)
    {
        var shown = rows().Where(r => Equals(key(r), wanted)).ToList();
        Pick(shown);
        return shown.Count > 0;
    }

    // The rows are about to be made again: what is picked now is remembered by key, and the list emptying its own
    // selection while they are replaced is not a change.
    public void Keep()
    {
        kept = Picked.Select(key).ToHashSet();
        IsRebuilding = true;
    }

    // The new rows are there: the ones with a remembered key are picked again. Announcing is left to the caller when it
    // has to decide first what the change means.
    public IReadOnlyList<TRow> Restore(bool announce = true)
    {
        IsRebuilding = false;
        var again = rows().Where(r => kept.Contains(key(r))).ToList();
        Set(again);
        if (announce) Announce();
        else Single = again.Count == 1 ? again[0] : null;
        return again;
    }

    public void Announce()
    {
        var before = Single;
        Single = Items.Count == 1 ? Items[0] as TRow : null;
        Changed?.Invoke(before);
    }

    List<TRow> Pickable() => rows().Where(pickable).ToList();

    void Set(IEnumerable<TRow> picked)
    {
        var list = picked.ToList();
        syncing = true;
        try
        {
            Items.Clear();
            foreach (var row in list) Items.Add(row);
        }
        finally { syncing = false; }
    }
}
