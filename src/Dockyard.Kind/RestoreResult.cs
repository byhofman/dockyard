namespace Dockyard.Kind;

sealed record RestoreResult(int Created, int AlreadyThere, IReadOnlyList<string> NotApplied, IReadOnlyList<string> Notes, string? KeptIn)
{
    public IEnumerable<string> Lines(string cluster)
    {
        yield return $"Made again in {cluster}: {Created} objects{(AlreadyThere > 0 ? $", {AlreadyThere} {(AlreadyThere == 1 ? "was" : "were")} there already" : "")}";
        foreach (var note in Notes) yield return note;
        if (NotApplied.Count > 0)
        {
            yield return $"Did not apply ({NotApplied.Count}):";
            foreach (var line in NotApplied) yield return "  " + line;
        }
        if (KeptIn is not null) yield return $"What was saved stays in {KeptIn}: upgrading {cluster} again tries what did not apply once more; delete the folder to let it go.";
    }
}
