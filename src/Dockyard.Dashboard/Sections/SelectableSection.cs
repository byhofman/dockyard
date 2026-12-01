using System.Collections.ObjectModel;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Sections;

// A list where any number of rows can be picked: with Ctrl or Shift, or the row's box. One picked row shows its detail;
// more than one shows the selection bar with what can be done to all of them.
abstract class SelectableSection<TRow> : SectionViewModel, ISearchable where TRow : class
{
    readonly Selection<TRow> selection;

    protected SelectableSection(INotifier notices, EngineSession session) : base(notices, session)
    {
        selection = new Selection<TRow>(() => Rows, Key);
        selection.Changed += OnPicked;
        Rows.CollectionChanged += (_, _) => { if (!Rebuilding) Raise(nameof(Summary)); };
        ClearSelectionCommand = new Command(() => { Selected = null; return Task.CompletedTask; });
    }

    public ObservableCollection<TRow> Rows { get; } = [];
    // The line under the section's title: how many there are, whatever the search shows.
    public virtual string Summary => "";
    public ObservableCollection<object> SelectedItems => selection.Items;
    public Command ClearSelectionCommand { get; }
    public IReadOnlyList<TRow> Picked => selection.Picked;
    public int SelectionCount => selection.Count;
    public bool HasMany => selection.HasMany;
    public string SelectionText => $"{SelectionCount} selected";

    public TRow? Selected
    {
        get => selection.Single;
        set
        {
            if (Rebuilding) return;
            Pick(value is null ? [] : [value]);
        }
    }

    public bool HasSelection => Selected is not null;

    public bool? AllSelected
    {
        get => selection.All;
        set => selection.All = value;
    }

    protected abstract object Key(TRow row);

    protected virtual void OnSelectionChanged(TRow? before) { }

    protected void Pick(IEnumerable<TRow> rows) => selection.Pick(rows);

    protected abstract IEnumerable<TRow> All { get; }
    public override bool IsEmpty => Loaded && !All.Any();
    protected abstract string?[] Words(TRow row);
    protected abstract SearchResult Describe(TRow row);

    protected virtual bool Shows(TRow row) => true;
    protected virtual void ShowEverything() { }

    // The order the rows are shown in, whatever the search or filter lets through.
    protected virtual IEnumerable<TRow> Ordered(IEnumerable<TRow> rows) => rows;

    protected override void ApplyFilter() => ReplaceRows(Ordered(All.Where(r => Shows(r) && Matches(Filter, Words(r)))));

    public IEnumerable<SearchResult> Find(string text) => All.Where(r => Matches(text, Words(r))).Select(Describe);

    public void Reveal(object row)
    {
        if (row is not TRow wanted) return;
        var key = Key(wanted);
        if (!Rows.Any(r => Equals(Key(r), key))) ShowEverything();
        selection.PickKey(key);
    }

    // New rows for the same things after a reload keep what was picked.
    protected void ReplaceRows(IEnumerable<TRow> rows)
    {
        selection.Keep();
        Replace(Rows, rows);
        selection.Restore();
    }

    void OnPicked(TRow? before)
    {
        Raise(nameof(Selected), nameof(HasSelection), nameof(SelectionCount), nameof(HasMany), nameof(SelectionText), nameof(AllSelected));
        OnSelectionChanged(before);
    }
}
