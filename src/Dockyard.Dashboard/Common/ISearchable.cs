namespace Dockyard.Dashboard.Common;

interface ISearchable
{
    void ApplySearch(string text);

    // Everything that matches, whatever the section's own filter is; Kind overrides the section's title.
    IEnumerable<SearchResult> Find(string text) => [];

    void Reveal(object row) { }
}
