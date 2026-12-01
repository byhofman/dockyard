namespace Dockyard.Dashboard.Features.Setup;

sealed record ComponentGroup(string Title, IReadOnlyList<ComponentItem> Items)
{
    public string Header => Title.ToUpperInvariant();

    // The facade's order of groups is its catalog's, which puts Dockyard first.
    public static IReadOnlyList<ComponentGroup> Of(IEnumerable<ComponentItem> items) =>
        items.GroupBy(i => i.Row.Group).Select(g => new ComponentGroup(g.Key, g.ToList())).ToList();
}
