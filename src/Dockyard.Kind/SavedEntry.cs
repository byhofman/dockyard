namespace Dockyard.Kind;

sealed record SavedEntry(RestoreStep Step, string Kind, string? Namespace, string Name, string File, string? Manager)
{
    public string Title => Namespace is null ? $"{Kind} {Name}" : $"{Kind} {Namespace}/{Name}";
}
